using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AnvilAide.Core;

namespace AnvilAide.Device
{
    /// <summary>The result of one adb invocation.</summary>
    public sealed class AdbResult
    {
        public int ExitCode;
        public byte[] Output = new byte[0];
        public string Error = "";
        public bool TimedOut;

        public bool Ok { get { return !TimedOut && ExitCode == 0; } }
        public string Text { get { return Encoding.UTF8.GetString(Output).Replace("\r\n", "\n").TrimEnd(); } }
    }

    /// <summary>What the reconnect ladder did, for diagnostics.</summary>
    public sealed class AdbConnectResult
    {
        public bool Connected;
        public string State = "";
        public readonly List<string> Steps = new List<string>();
        public string Failure = "";
    }

    /// <summary>
    /// Runs BlueStacks' bundled HD-Adb.exe against one instance on Anvil Aide's own adb server (-P 5038 by
    /// default), so it never competes with other adb users for the default server on port 5037. Killing or
    /// restarting that private server therefore cannot disturb anything else.
    /// </summary>
    public sealed class AdbClient
    {
        public const int ConnectTimeoutMs = 10000;
        public const int QuickTimeoutMs = 6000;
        public const int CaptureTimeoutMs = 20000;

        /// <summary>The adb server shared with other tools. Anvil Aide never stops or restarts it.</summary>
        public const int DefaultServerPort = 5037;

        public readonly string AdbPath;
        public readonly int ServerPort;
        public readonly string Host;
        public readonly int DevicePort;

        public AdbClient(string adbPath, int devicePort, int serverPort = Settings.DefaultAdbServerPort, string host = "127.0.0.1")
        {
            if (string.IsNullOrEmpty(adbPath) || !File.Exists(adbPath)) throw new FileNotFoundException("adb was not found.", adbPath);
            if (devicePort <= 0 || devicePort > 65535) throw new ArgumentOutOfRangeException("devicePort");
            AdbPath = adbPath; DevicePort = devicePort; ServerPort = serverPort; Host = host;
        }

        /// <summary>The device name adb uses, for example "127.0.0.1:5575".</summary>
        public string Serial { get { return Host + ":" + DevicePort; } }

        // ---------------------------------------------------------------- running adb

        /// <summary>Runs `adb -P port [-s serial] args...`. stdout is captured as raw bytes (screenshots are binary).</summary>
        public AdbResult Run(IEnumerable<string> args, int timeoutMs, bool deviceScoped = true)
        {
            var command = new List<string> { "-P", ServerPort.ToString() };
            if (deviceScoped) { command.Add("-s"); command.Add(Serial); }
            command.AddRange(args);

            var start = new ProcessStartInfo(AdbPath, JoinArguments(command))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(AdbPath)
            };
            var result = new AdbResult();
            var watch = Stopwatch.StartNew();
            using (var process = Process.Start(start))
            {
                // Copy stdout/stderr on worker threads so a full pipe never stalls adb.
                var stdout = new MemoryStream();
                var errors = new MemoryStream();
                Task outTask = Pump(process.StandardOutput.BaseStream, stdout);
                Task errTask = Pump(process.StandardError.BaseStream, errors);

                if (!process.WaitForExit(timeoutMs))
                {
                    result.TimedOut = true;
                    try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
                    try { process.WaitForExit(2000); } catch (InvalidOperationException) { }
                }
                else
                {
                    result.ExitCode = process.ExitCode;
                }
                // When adb starts its server, the server can inherit the pipes and keep them open; the process
                // is already finished, so only wait briefly for the tail of the output.
                Task.WaitAll(new[] { outTask, errTask }, 1500);
                lock (stdout) result.Output = stdout.ToArray();
                lock (errors) result.Error = Encoding.UTF8.GetString(errors.ToArray()).Trim();
            }
            // Slow or failing calls leave a trace so connection trouble can be diagnosed from the log.
            if (watch.ElapsedMilliseconds > 1500 || !result.Ok)
                Log.Warn("adb " + JoinArguments(command) + " took " + watch.ElapsedMilliseconds + " ms" + (result.TimedOut ? " (timed out)" : ", exit " + result.ExitCode) + (result.Error.Length > 0 ? ": " + result.Error : ""));
            return result;
        }

        public AdbResult Run(params string[] args)
        {
            return Run(args, QuickTimeoutMs, true);
        }

        static Task Pump(Stream source, MemoryStream sink)
        {
            return Task.Run(() =>
            {
                var buffer = new byte[64 * 1024];
                try
                {
                    int n;
                    while ((n = source.Read(buffer, 0, buffer.Length)) > 0)
                        lock (sink) sink.Write(buffer, 0, n);
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            });
        }

        /// <summary>Quotes arguments for CreateProcess (spaces and quotes only; adb arguments here are simple).</summary>
        public static string JoinArguments(IEnumerable<string> args)
        {
            var sb = new StringBuilder();
            foreach (string arg in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) { sb.Append(arg); continue; }
                sb.Append('"').Append(arg.Replace("\"", "\\\"")).Append('"');
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- device helpers

        /// <summary>True when something accepts connections on the device port (the BlueStacks instance is up with ADB enabled).</summary>
        public bool PortOpen(int timeoutMs = 800)
        {
            try
            {
                using (var tcp = new TcpClient())
                {
                    var connect = tcp.ConnectAsync(Host, DevicePort);
                    return connect.Wait(timeoutMs) && tcp.Connected;
                }
            }
            catch (Exception) { return false; }
        }

        /// <summary>`adb get-state`: "device", "offline", ... or "" when the device is unknown.</summary>
        public string GetState()
        {
            AdbResult r = Run(new[] { "get-state" }, QuickTimeoutMs);
            return r.Ok ? r.Text.Trim() : "";
        }

        /// <summary>Runs a command on the device with exec-out (raw bytes, no CRLF translation).</summary>
        public AdbResult ExecOut(string command, int timeoutMs = CaptureTimeoutMs)
        {
            return Run(new[] { "exec-out", command }, timeoutMs);
        }

        // There is deliberately no Shell() here: device shell commands (and so input) go through AdbDevice, which
        // refuses everything but observation commands unless it was created with input rights.

        /// <summary>
        /// Gets the device into the "device" state, escalating only as far as needed:
        /// 1) already connected, 2) connect, 3) disconnect and connect, 4) restart Anvil Aide's private adb server.
        /// </summary>
        public AdbConnectResult EnsureConnected()
        {
            var result = new AdbConnectResult();
            Func<bool> check = () =>
            {
                result.State = GetState();
                return result.State == "device";
            };

            if (check()) { result.Connected = true; result.Steps.Add("already connected"); return result; }
            if (!PortOpen())
            {
                result.Failure = "Nothing is listening on " + Serial + ". Start the BlueStacks instance and enable Settings > Advanced > Android Debug Bridge.";
                result.Steps.Add("port closed");
                return result;
            }

            Func<string, bool> connect = label =>
            {
                AdbResult r = Run(new[] { "connect", Serial }, ConnectTimeoutMs, false);
                result.Steps.Add(label + ": " + (r.TimedOut ? "timed out" : r.Text));
                return check();
            };

            if (connect("connect")) { result.Connected = true; return result; }

            Run(new[] { "disconnect", Serial }, QuickTimeoutMs, false);
            result.Steps.Add("disconnect");
            if (connect("reconnect")) { result.Connected = true; return result; }

            // Last resort: our own server only (-P port). The default server on 5037 is never touched, even if
            // this client was (wrongly) pointed at it.
            if (ServerPort != DefaultServerPort)
            {
                Run(new[] { "kill-server" }, QuickTimeoutMs, false);
                Thread.Sleep(500);
                Run(new[] { "start-server" }, ConnectTimeoutMs, false);
                result.Steps.Add("restarted adb server on port " + ServerPort);
                if (connect("connect after restart")) { result.Connected = true; return result; }
            }

            result.Failure = "adb could not reach " + Serial + " (state: " + (result.State.Length == 0 ? "unknown" : result.State) + ").";
            return result;
        }

        /// <summary>Stops Anvil Aide's private adb server. Safe: it never touches other adb servers.</summary>
        public void StopServer()
        {
            KillServer(AdbPath, ServerPort);
        }

        /// <summary>
        /// Stops the adb server on <paramref name="serverPort"/> (Anvil Aide's own, never the default 5037).
        /// Called when the app closes, because the server process would otherwise outlive it.
        /// </summary>
        public static void KillServer(string adbPath, int serverPort)
        {
            ServerCommand(adbPath, serverPort, "kill-server", QuickTimeoutMs);
        }

        /// <summary>
        /// Starts Anvil Aide's private adb server (port 5038 by default). BlueStacks' adb needs about five seconds
        /// to bring a server up, so the window does this in the background when it opens.
        /// </summary>
        public static void StartServer(string adbPath, int serverPort)
        {
            ServerCommand(adbPath, serverPort, "start-server", ConnectTimeoutMs * 2);
        }

        static void ServerCommand(string adbPath, int serverPort, string verb, int timeoutMs)
        {
            if (serverPort == DefaultServerPort) return;   // the default server belongs to other tools
            try
            {
                var info = new ProcessStartInfo(adbPath, "-P " + serverPort + " " + verb)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(adbPath)
                };
                using (var p = Process.Start(info))
                {
                    var drain = Task.Run(() => { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); });
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch (InvalidOperationException) { } }
                    drain.Wait(1000);
                }
            }
            catch (Exception ex) { Log.Warn("adb " + verb + " on port " + serverPort + " failed: " + ex.Message); }
        }
    }
}
