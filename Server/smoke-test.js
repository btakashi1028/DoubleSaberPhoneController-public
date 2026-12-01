'use strict';
const assert = require('node:assert/strict');
const { WebSocket } = require('ws');
const base = process.env.TEST_BASE || 'http://127.0.0.1:8765';
const sockets = [];
async function connect(role, room) {
  const socket = new WebSocket(`${base.replace('http', 'ws')}/ws?role=${role}&room=${room}`);
  sockets.push(socket);
  const messages = [];
  socket.on('message', bytes => messages.push(JSON.parse(bytes)));
  await new Promise((resolve, reject) => { socket.once('open', resolve); socket.once('error', reject); });
  return { socket, messages };
}
async function until(test) {
  for (let i = 0; i < 100; i++) {
    if (test()) return;
    await new Promise(resolve => setTimeout(resolve, 20));
  }
  throw Error('Timed out waiting for relay message');
}
(async () => {
  assert.equal((await (await fetch(`${base}/health`)).json()).ok, true);
  const host = await connect('unity', 'ABCD1234');
  await until(() => host.messages.some(x => x.state === 'waiting_for_phone'));
  const phone = await connect('phone', 'ABCD1234');
  await until(() => host.messages.some(x => x.state === 'phone_connected'));
  const motion = { type: 'motion', qx: 0, qy: 0, qz: 0, qw: 1, ax: 1, ay: 0, az: 0, spin: 90 };
  phone.socket.send(JSON.stringify(motion));
  await until(() => host.messages.some(x => x.type === 'motion'));
  assert.deepEqual(host.messages.find(x => x.type === 'motion'), motion);
  phone.socket.send(JSON.stringify({ type: 'recenter' }));
  await until(() => host.messages.some(x => x.type === 'recenter'));
  phone.socket.send(JSON.stringify({ type: 'touch', down: true }));
  await until(() => host.messages.some(x => x.type === 'touch' && x.down === true));
  phone.socket.send(JSON.stringify({ type: 'select', game: 'blade' }));
  await until(() => host.messages.some(x => x.type === 'select' && x.game === 'blade'));
  host.socket.send(JSON.stringify({ type: 'mode', mode: 'blade' }));
  await until(() => phone.messages.some(x => x.type === 'mode' && x.mode === 'blade'));
  host.socket.send(JSON.stringify({ type: 'haptic', ms: 30 }));
  await until(() => phone.messages.some(x => x.type === 'haptic' && x.ms === 30));
  // Unknown types and wrong directions are dropped.
  phone.socket.send(JSON.stringify({ type: 'mode', mode: 'menu' }));
  phone.socket.send(JSON.stringify({ type: 'recenter' }));
  await until(() => host.messages.filter(x => x.type === 'recenter').length === 2);
  assert.equal(host.messages.some(x => x.type === 'mode'), false);
  const qr = await fetch(`${base}/qr?room=ABCD1234&base=https%3A%2F%2Fexample.com`);
  assert.equal(qr.headers.get('content-type'), 'image/png');
  assert.equal(Buffer.from(await qr.arrayBuffer()).subarray(0, 8).toString('hex'), '89504e470d0a1a0a');
  // A phone that rejoins takes the seat; the stale socket is told it was replaced.
  const replaced = new Promise(resolve => phone.socket.once('close', resolve));
  const phone2 = await connect('phone', 'ABCD1234');
  assert.equal(await replaced, 4000);
  phone2.socket.send(JSON.stringify({ type: 'button', id: 'next' }));
  await until(() => host.messages.some(x => x.type === 'button' && x.id === 'next'));
  assert.equal(host.messages.some(x => x.state === 'phone_disconnected'), false);
  // A game that reconnects keeps the phone already in the room.
  const host2 = await connect('unity', 'ABCD1234');
  await until(() => host2.messages.some(x => x.state === 'phone_connected'));
  phone2.socket.send(JSON.stringify({ type: 'recenter' }));
  await until(() => host2.messages.some(x => x.type === 'recenter'));
  phone2.socket.close();
  await until(() => host2.messages.some(x => x.state === 'phone_disconnected'));
  console.log('PASS: health, room pairing, motion, recenter, touch, select, mode, haptic, filtering, QR PNG, rejoin, disconnect');
})().catch(error => { console.error(error); process.exitCode = 1; })
  .finally(() => { for (const socket of sockets) socket.close(); });
