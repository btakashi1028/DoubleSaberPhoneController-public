using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

/// <summary>
/// Pressing Play in the Editor starts the phone server and the HTTPS tunnel, and
/// leaving Play mode stops them, so the Editor needs no separately launched build.
/// If something already listens on the port (e.g. Start-Game.cmd), it is reused and
/// left untouched.
/// </summary>
[InitializeOnLoad]
public static class PhoneServerLauncher
{
    const int Port = 8765;
    const double TunnelUrlTimeout = 60;
    const double HealthTimeout = 90;
    // State lives in SessionState because entering Play mode reloads the domain.
    const string ServerPidKey = "PhoneServer.ServerPid";
    const string TunnelPidKey = "PhoneServer.TunnelPid";
    const string StartTimeKey = "PhoneServer.StartTime";
    const string CandidateKey = "PhoneServer.Candidate";
    const string CandidateTimeKey = "PhoneServer.CandidateTime";

    static readonly string Root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
    static readonly string RuntimeDir = Path.Combine(Root, ".runtime");
    static readonly string PublicUrlFile = Path.Combine(RuntimeDir, "public-url.txt");
    static readonly string TunnelLog = Path.Combine(RuntimeDir, "editor-tunnel.log");

    static UnityWebRequest healthRequest;
    static double nextPoll;

    static PhoneServerLauncher()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        EditorApplication.quitting += Stop;
        if (SessionState.GetInt(TunnelPidKey, 0) != 0) WatchTunnel();
    }

    static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.ExitingEditMode) StartIfNeeded();
        else if (change == PlayModeStateChange.EnteredEditMode) Stop();
    }

    static void StartIfNeeded()
    {
        if (SessionState.GetInt(ServerPidKey, 0) != 0) return;
        if (IsPortListening())
        {
            Debug.Log("[PhoneServer] Port " + Port + " is already served (Start-Game.cmd?). Reusing it.");
            return;
        }
        string serverDir = Path.Combine(Root, "Server");
        string cloudflared = Path.Combine(Root, ".tools", "cloudflared.exe");
        if (!File.Exists(Path.Combine(serverDir, "server.js")) || !File.Exists(cloudflared))
        {
            Debug.LogWarning("[PhoneServer] Server/server.js or .tools/cloudflared.exe not found under " + Root);
            return;
        }
        Directory.CreateDirectory(RuntimeDir);
        File.Delete(PublicUrlFile); // the game waits until the new tunnel URL is written
        File.Delete(TunnelLog);

        int serverPid = StartHidden(serverDir, "node server.js > " + Quote(Path.Combine(RuntimeDir, "server.log")) +
                                               " 2> " + Quote(Path.Combine(RuntimeDir, "server-error.log")));
        SessionState.SetInt(ServerPidKey, serverPid);
        // The game opens its WebSocket in Start(), so the server must be up before Play begins.
        bool ready = false;
        for (int i = 0; i < 80 && !ready; i++)
        {
            Thread.Sleep(100);
            ready = IsPortListening();
        }
        if (!ready)
        {
            Debug.LogError("[PhoneServer] Server did not start. Is Node.js on PATH? See .runtime/server-error.log");
            Stop();
            return;
        }
        int tunnelPid = StartHidden(Root, Quote(cloudflared) +
            " tunnel --url http://127.0.0.1:" + Port + " --protocol http2 --no-autoupdate > " +
            Quote(Path.Combine(RuntimeDir, "editor-tunnel-output.log")) + " 2> " + Quote(TunnelLog));
        SessionState.SetInt(TunnelPidKey, tunnelPid);
        SessionState.SetFloat(StartTimeKey, (float)EditorApplication.timeSinceStartup);
        SessionState.SetString(CandidateKey, "");
        Debug.Log("[PhoneServer] Server started. Preparing HTTPS tunnel...");
        WatchTunnel();
    }

    static void WatchTunnel()
    {
        EditorApplication.update -= PollTunnel;
        EditorApplication.update += PollTunnel;
    }

    static void PollTunnel()
    {
        double now = EditorApplication.timeSinceStartup;
        if (now < nextPoll) return;
        nextPoll = now + 0.5;

        int tunnelPid = SessionState.GetInt(TunnelPidKey, 0);
        if (tunnelPid == 0) { StopWatching(); return; }

        string candidate = SessionState.GetString(CandidateKey, "");
        if (candidate.Length == 0)
        {
            Match match = Regex.Match(ReadShared(TunnelLog), @"https://[a-z0-9-]+\.trycloudflare\.com");
            if (match.Success)
            {
                SessionState.SetString(CandidateKey, match.Value);
                SessionState.SetFloat(CandidateTimeKey, (float)now);
            }
            else if (!IsAlive(tunnelPid) || now - SessionState.GetFloat(StartTimeKey, 0f) > TunnelUrlTimeout)
            {
                Debug.LogError("[PhoneServer] HTTPS tunnel did not produce a URL. See .runtime/editor-tunnel.log");
                StopWatching();
            }
            return;
        }

        // A new Quick Tunnel can take a while to appear in DNS; publish it once reachable.
        if (healthRequest == null)
        {
            healthRequest = UnityWebRequest.Get(candidate + "/health");
            healthRequest.timeout = 3;
            healthRequest.SendWebRequest();
            return;
        }
        if (!healthRequest.isDone) return;
        bool ok = healthRequest.result == UnityWebRequest.Result.Success &&
                  healthRequest.downloadHandler.text.Contains("\"ok\":true");
        healthRequest.Dispose();
        healthRequest = null;
        bool timedOut = now - SessionState.GetFloat(CandidateTimeKey, 0f) > HealthTimeout;
        if (!ok && !timedOut) { nextPoll = now + 2; return; }

        File.WriteAllText(PublicUrlFile, candidate);
        if (ok) Debug.Log("[PhoneServer] Phone URL ready: " + candidate);
        else Debug.LogWarning("[PhoneServer] Could not confirm " + candidate + " from this PC; showing the QR anyway.");
        StopWatching();
    }

    static void StopWatching()
    {
        EditorApplication.update -= PollTunnel;
        if (healthRequest != null) { healthRequest.Dispose(); healthRequest = null; }
    }

    static void Stop()
    {
        StopWatching();
        int serverPid = SessionState.GetInt(ServerPidKey, 0);
        int tunnelPid = SessionState.GetInt(TunnelPidKey, 0);
        if (serverPid == 0 && tunnelPid == 0) return; // nothing of ours is running
        KillTree(tunnelPid);
        KillTree(serverPid);
        SessionState.SetInt(ServerPidKey, 0);
        SessionState.SetInt(TunnelPidKey, 0);
        SessionState.SetString(CandidateKey, "");
        try { File.Delete(PublicUrlFile); } catch (IOException) { }
        Debug.Log("[PhoneServer] Server and HTTPS tunnel stopped.");
    }

    // Runs through cmd.exe so output goes to log files without pipes that would
    // break when the domain reloads.
    static int StartHidden(string workingDirectory, string commandLine)
    {
        var info = new ProcessStartInfo("cmd.exe", "/c \"" + commandLine + "\"")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using (Process process = Process.Start(info)) return process.Id;
    }

    static void KillTree(int pid)
    {
        if (pid == 0) return;
        try
        {
            var info = new ProcessStartInfo("taskkill.exe", "/PID " + pid + " /T /F")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using (Process killer = Process.Start(info)) killer.WaitForExit(5000);
        }
        catch (Exception e) { Debug.LogWarning("[PhoneServer] Could not stop process " + pid + ": " + e.Message); }
    }

    static bool IsAlive(int pid)
    {
        try { using (Process p = Process.GetProcessById(pid)) return !p.HasExited; }
        catch (Exception) { return false; }
    }

    static bool IsPortListening()
    {
        return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == Port);
    }

    static string ReadShared(string path)
    {
        try
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }
        catch (IOException) { return ""; }
    }

    static string Quote(string path) { return "\"" + path + "\""; }
}
