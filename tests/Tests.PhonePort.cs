using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Remote;

// Phone port: sockets are not inheritable, an inherited listener on the phone port is closed at startup, and a busy port is retried.
public static partial class Tests
{
    static int PpFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    // Every socket in these tests is on loopback. A listener on all interfaces makes Windows Firewall ask about AnvilAide.Tests.exe,
    // and it asks again for each new build folder (every workflow worktree). SocketGuard matches sockets by port only, so loopback
    // tests the same code.
    static bool PpCanBind(int port)
    {
        try { var l = new TcpListener(IPAddress.Loopback, port); l.Start(); l.Stop(); return true; }
        catch (SocketException) { return false; }
    }

    static bool PpWait(Func<bool> done, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) { if (done()) return true; Thread.Sleep(20); }
        return done();
    }

    static RemoteService PpService(int port, out int[] attempts)
    {
        var counter = new int[1];
        attempts = counter;
        var clock = new ManualClock(new DateTime(2026, 11, 11, 12, 0, 0, DateTimeKind.Utc));
        string tokens = System.IO.Path.Combine(scratch, "pp-" + Guid.NewGuid().ToString("N").Substring(0, 8), "tokens.json");
        var svc = new RemoteService(new FakeRemoteHost(clock), new RemoteOptions { BindAddress = "127.0.0.1", Port = port },
            clock, new WebAssets(null, System.IO.Path.Combine(project, "web")), new TokenStore(tokens, clock));
        svc.CloseInheritedSockets = false;   // the holder in these tests is inheritable on purpose; only the retry is under test
        svc.RetryDelay = n => { Interlocked.Increment(ref counter[0]); return TimeSpan.FromMilliseconds(30); };
        return svc;
    }

    [TestGroup("PhonePort")]
    static void PhonePortTests()
    {
        // ---- sockets made through the helper are not inheritable ----
        var plain = new TcpListener(IPAddress.Loopback, 0);
        plain.Start();
        Check(SocketGuard.IsInheritable(plain.Server), "a plain TcpListener socket is inheritable (the bug)");
        plain.Stop();
        var made = SocketGuard.CreateListener(IPAddress.Loopback, 0);
        Check(!SocketGuard.IsInheritable(made.Server), "a listener from SocketGuard.CreateListener is not inheritable");
        var probe = new TcpClient();
        probe.Connect(IPAddress.Loopback, ((IPEndPoint)made.LocalEndpoint).Port);
        var accepted = made.AcceptTcpClient();
        Check(SocketGuard.IsInheritable(accepted.Client), "an accepted socket is inheritable until made not");
        Check(SocketGuard.MakeNonInheritable(accepted.Client) && !SocketGuard.IsInheritable(accepted.Client), "MakeNonInheritable clears the flag on an accepted socket");
        accepted.Close(); probe.Close(); made.Stop();

        // ---- the cleanup closes an inherited listener on the phone port and nothing else ----
        int portA = PpFreePort();
        int portB = PpFreePort();
        if (portB == portA) portB = PpFreePort();
        var inheritedA = new TcpListener(IPAddress.Loopback, portA);   // inheritable, as a restarted app would receive it
        inheritedA.Start();
        var other = new TcpListener(IPAddress.Loopback, portB);
        other.Start();
        var idle = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);   // bound, not listening
        idle.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        int idlePort = ((IPEndPoint)idle.LocalEndPoint).Port;
        var protectedListener = SocketGuard.CreateListener(IPAddress.Loopback, 0);   // listening on another port, not inheritable
        int protectedPort = ((IPEndPoint)protectedListener.LocalEndpoint).Port;
        Check(!PpCanBind(portA), "the port is held before the cleanup");
        Equal(0, SocketGuard.CloseInheritedListeners(idlePort), "a bound but non-listening socket on the port is left alone");
        Check(!PpCanBind(portA), "the cleanup of another port did not release this one");
        Equal(1, SocketGuard.CloseInheritedListeners(portA), "the cleanup closed exactly one socket");
        Check(PpCanBind(portA), "the port can be bound again after the cleanup");
        Check(!PpCanBind(portB), "a listening socket on another port is left alone");
        Check(idle.IsBound, "the non-listening socket is still bound");
        Equal(0, SocketGuard.CloseInheritedListeners(protectedPort), "a non-inheritable listener is never touched");
        Check(!PpCanBind(protectedPort), "the non-inheritable listener still holds its port");
        Equal(0, SocketGuard.CloseInheritedListeners(0), "port 0 closes nothing");
        try { inheritedA.Stop(); } catch (Exception) { }
        other.Stop(); idle.Close(); protectedListener.Stop();

        // ---- a child started with redirected output (like the Restart button or adb) does not keep the port alive ----
        foreach (bool guarded in new[] { false, true })
        {
            int childPort = PpFreePort();
            TcpListener l = guarded ? SocketGuard.CreateListener(IPAddress.Loopback, childPort) : new TcpListener(IPAddress.Loopback, childPort);
            if (!guarded) l.Start();
            var psi = new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 6 127.0.0.1") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using (var child = System.Diagnostics.Process.Start(psi))
            {
                try
                {
                    l.Stop();   // the listener closes in this process; an inherited copy in the child would keep the port busy
                    Thread.Sleep(100);
                    Check(PpCanBind(childPort) == guarded, guarded ? "after the owner stops, a redirected child does not hold the port" : "control: an inheritable listener stays bound by a redirected child");
                }
                finally { try { child.Kill(); } catch (Exception) { } }
            }
        }

        // ---- a busy port is retried until it frees ----
        int port = PpFreePort();
        var holder = new TcpListener(IPAddress.Loopback, port);
        holder.Start();
        int[] attempts;
        var svc = PpService(port, out attempts);
        Check(!svc.Start(), "Start fails while the port is held");
        Check(svc.IsWaiting && svc.WaitingText == "Waiting for port " + port + " (in use)...", "the service reports it is waiting: " + svc.WaitingText);
        Check(PpWait(() => Volatile.Read(ref attempts[0]) >= 3, 3000), "it keeps retrying while the port is busy");
        Check(!svc.IsRunning, "still not running while busy");
        holder.Stop();
        Check(PpWait(() => svc.IsRunning, 3000), "it binds once the port frees");
        Check(!svc.IsWaiting && svc.LastError == null, "waiting ends after the bind");
        Check(svc.Port == port, "it listens on the requested port");
        svc.Dispose();

        // ---- turning phone access off stops the retrying ----
        holder = new TcpListener(IPAddress.Loopback, port);
        holder.Start();
        svc = PpService(port, out attempts);
        svc.Start();
        Check(PpWait(() => Volatile.Read(ref attempts[0]) >= 2, 3000), "retrying before it is turned off");
        svc.Stop();
        Check(!svc.IsWaiting, "Stop ends the wait");
        int after = Volatile.Read(ref attempts[0]);
        holder.Stop();
        Thread.Sleep(300);
        Check(!svc.IsRunning && Volatile.Read(ref attempts[0]) <= after + 1, "no retry binds the port after phone access is turned off");

        // ---- changing the port stops waiting for the old one ----
        holder = new TcpListener(IPAddress.Loopback, port);
        holder.Start();
        svc.Start();
        Check(svc.IsWaiting, "waiting again on the held port");
        int newPort = PpFreePort();
        svc.SetPort(newPort);
        Check(!svc.IsWaiting, "a port change ends the wait");
        Check(svc.Start() && svc.Port == newPort, "Start then binds the new port");
        svc.Dispose();
        holder.Stop();
    }
}
