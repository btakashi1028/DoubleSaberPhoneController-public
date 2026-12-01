'use strict';

const http = require('http');
const path = require('path');
const fs = require('fs');
const QRCode = require('qrcode');
const { WebSocketServer, WebSocket } = require('ws');
const { URL } = require('url');

const PORT = Number(process.env.PORT || 8765);
const rooms = new Map();
// Phone -> game: sensor data, touch pad, buttons, game selection.
const PHONE_TYPES = new Set(['motion', 'recenter', 'touch', 'button', 'select']);
// Game -> phone: which controller layout to show, and vibration.
const UNITY_TYPES = new Set(['mode', 'haptic']);
// Close code telling a client that a newer connection took its place (do not reconnect).
const REPLACED = 4000;
const PHONE_HTML = fs.readFileSync(path.join(__dirname, 'public', 'index.html'));
const STARTED_AT = Date.now();

/**
 * Why the HTTPS tunnel has no URL yet, read from the cloudflared logs written since this
 * server started (by Start-Game.ps1 or the Unity Editor launcher): 'rate_limited' when
 * Cloudflare refuses new quick tunnels for a while, 'failed' for other errors, '' otherwise.
 */
function tunnelError() {
  const dir = path.join(__dirname, '..', '.runtime');
  let newest = null;
  try {
    for (const name of fs.readdirSync(dir)) {
      if (!/tunnel(-\d+)?\.log$/.test(name)) continue;
      const stat = fs.statSync(path.join(dir, name));
      if (stat.mtimeMs >= STARTED_AT - 5000 && (!newest || stat.mtimeMs > newest.time)) newest = { name, time: stat.mtimeMs };
    }
    if (!newest) return '';
    const text = fs.readFileSync(path.join(dir, newest.name), 'utf8');
    if (/status 429|Too Many Requests/i.test(text)) return 'rate_limited';
    if (/provisioning failed|failed to request quick Tunnel|ERR /.test(text)) return 'failed';
  } catch { /* no logs yet */ }
  return '';
}

const server = http.createServer(async (req, res) => {
  const url = new URL(req.url, `http://${req.headers.host || 'localhost'}`);
  if (req.method === 'GET' && (url.pathname === '/' || url.pathname === '/index.html')) {
    res.writeHead(200, {
      'Content-Type': 'text/html; charset=utf-8',
      'Cache-Control': 'no-store',
      'X-Content-Type-Options': 'nosniff',
    });
    return res.end(PHONE_HTML);
  }
  if (req.method === 'GET' && url.pathname === '/health') {
    res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
    return res.end(JSON.stringify({ ok: true, rooms: rooms.size }));
  }
  if (req.method === 'GET' && url.pathname === '/config') {
    // Keep launcher configuration on the PC; the phone only needs its room URL.
    if (!/^(localhost|127\.0\.0\.1)(:\d+)?$/i.test(req.headers.host || '')) {
      res.writeHead(403); return res.end('Local access only');
    }
    const configPath = path.join(__dirname, '..', '.runtime', 'public-url.txt');
    const publicBaseUrl = fs.existsSync(configPath) ? fs.readFileSync(configPath, 'utf8').trim() : '';
    res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
    return res.end(JSON.stringify({ publicBaseUrl, tunnelError: publicBaseUrl ? '' : tunnelError() }));
  }
  if (req.method === 'GET' && url.pathname === '/qr') {
    const room = (url.searchParams.get('room') || '').toUpperCase();
    const base = (url.searchParams.get('base') || '').replace(/\/+$/, '');
    if (!/^[A-F0-9]{8}$/.test(room) || !/^https:\/\/[^\s/?#]+(?:\:[0-9]+)?$/.test(base)) {
      res.writeHead(400, { 'Content-Type': 'text/plain; charset=utf-8' });
      return res.end('room or https base URL is invalid');
    }
    try {
      const png = await QRCode.toBuffer(`${base}/?room=${room}`, {
        type: 'png', margin: 2, width: 420,
        color: { dark: '#07121aff', light: '#ffffffff' },
      });
      res.writeHead(200, { 'Content-Type': 'image/png', 'Cache-Control': 'no-store' });
      return res.end(png);
    } catch (error) {
      console.error(error);
      res.writeHead(500);
      return res.end('QR generation failed');
    }
  }
  res.writeHead(404);
  res.end('Not found');
});

const wss = new WebSocketServer({ noServer: true, maxPayload: 4096, perMessageDeflate: false });

function send(ws, obj) {
  if (ws && ws.readyState === WebSocket.OPEN) ws.send(JSON.stringify(obj));
}
function cleanRoom(room, ws, role) {
  const info = rooms.get(room);
  if (!info) return;
  if (role === 'unity' && info.unity === ws) {
    if (info.phone) {
      send(info.phone, { type: 'status', state: 'unity_offline' });
      info.phone.close(1001, 'Unity disconnected');
    }
    rooms.delete(room);
  } else if (role === 'phone' && info.phone === ws) {
    info.phone = null;
    send(info.unity, { type: 'status', state: 'phone_disconnected' });
  }
}

server.on('upgrade', (req, socket, head) => {
  let url;
  try { url = new URL(req.url, `http://${req.headers.host || 'localhost'}`); }
  catch { socket.destroy(); return; }
  if (url.pathname !== '/ws') { socket.destroy(); return; }
  const role = url.searchParams.get('role');
  const room = (url.searchParams.get('room') || '').toUpperCase();
  if (!/^[A-F0-9]{8}$/.test(room) || !['unity', 'phone'].includes(role)) {
    socket.write('HTTP/1.1 400 Bad Request\r\n\r\n'); socket.destroy(); return;
  }
  // The Unity host must connect through the local loopback URL, not the public tunnel URL.
  // This is a development-only separation, not production-grade authentication.
  if (role === 'unity' && !/^(localhost|127\.0\.0\.1)(:\d+)?$/i.test(req.headers.host || '')) {
    socket.write('HTTP/1.1 403 Forbidden\r\n\r\n'); socket.destroy(); return;
  }
  wss.handleUpgrade(req, socket, head, ws => {
    const info = rooms.get(room);
    if (role === 'unity') {
      // A game that reconnects takes its room back, keeping the phone that is already in it.
      const phone = info && info.phone && info.phone.readyState === WebSocket.OPEN ? info.phone : null;
      if (info && info.unity !== ws && info.unity.readyState === WebSocket.OPEN) info.unity.close(REPLACED, 'Replaced');
      rooms.set(room, { unity: ws, phone });
      console.log(`Unity room ready: ${room}`);
      send(ws, { type: 'status', state: phone ? 'phone_connected' : 'waiting_for_phone' });
    } else {
      if (!info || info.unity.readyState !== WebSocket.OPEN) {
        send(ws, { type: 'error', message: 'Unityのゲームが接続されていません' });
        ws.close(1008, 'Room not found');
        return;
      }
      // A phone that rejoins replaces its old socket: after a network drop the old one can
      // look open for a while, and refusing the newcomer would lock the player out.
      if (info.phone && info.phone.readyState === WebSocket.OPEN) info.phone.close(REPLACED, 'Replaced');
      info.phone = ws;
      send(info.unity, { type: 'status', state: 'phone_connected' });
      send(ws, { type: 'status', state: 'connected' });
    }
    ws.on('message', (data, isBinary) => {
      if (isBinary || data.length > 4096) return;
      const current = rooms.get(room);
      if (!current) return;
      // Only relay known packet types, each in its own direction.
      let msg;
      try { msg = JSON.parse(data.toString('utf8')); } catch { return; /* ignore invalid input */ }
      if (!msg) return;
      if (role === 'phone' && current.phone === ws) {
        if (PHONE_TYPES.has(msg.type)) send(current.unity, msg);
      } else if (role === 'unity' && current.unity === ws) {
        if (UNITY_TYPES.has(msg.type)) send(current.phone, msg);
      }
    });
    ws.isAlive = true;
    ws.on('pong', () => { ws.isAlive = true; });
    ws.on('close', () => cleanRoom(room, ws, role));
    ws.on('error', error => console.warn('WebSocket error:', error.message));
  });
});

// Drop sockets that stopped answering pings, so a vanished phone frees its seat quickly.
setInterval(() => {
  for (const ws of wss.clients) {
    if (ws.isAlive === false) { ws.terminate(); continue; }
    ws.isAlive = false;
    ws.ping();
  }
}, 4000);

// Bind to localhost only. cloudflared connects to this local port and exposes HTTPS/WSS.
server.listen(PORT, '127.0.0.1', () => {
  console.log(`Local server: http://127.0.0.1:${PORT}`);
  console.log('Start tunnel: cloudflared tunnel --url http://127.0.0.1:' + PORT);
});
