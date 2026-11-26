using System;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using AnvilAide.Core;

namespace AnvilAide.Remote
{
    /// <summary>
    /// Keeps phone-access sockets from leaking into other processes. Windows hands every inheritable handle of a process to the child it
    /// starts with redirected output (the Restart button's relaunch, the adb children), and a .NET Framework socket is inheritable by
    /// default. So a restarted Anvil Aide used to inherit the old instance's listening socket and could not bind its own port.
    /// <see cref="MakeNonInheritable(Socket)"/> stops that for sockets this build creates; <see cref="CloseInheritedListeners"/> cures
    /// a socket already inherited from an older build.
    /// </summary>
    public static class SocketGuard
    {
        const uint HANDLE_FLAG_INHERIT = 1;
        const int SOL_SOCKET = 0xffff;
        const int SO_ACCEPTCONN = 0x0002;
        const int SO_TYPE = 0x1008;
        const int SOCK_STREAM = 1;
        const int AF_INET = 2;
        const int AF_INET6 = 23;
        /// <summary>Handle values are multiples of 4; an inherited handle keeps its number. This covers the first 32768 handles.</summary>
        const int MaxHandleValue = 0x20000;

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetHandleInformation(IntPtr handle, out uint flags);

        [DllImport("ws2_32.dll", SetLastError = true)]
        static extern int getsockopt(IntPtr s, int level, int optname, out int optval, ref int optlen);

        [DllImport("ws2_32.dll", SetLastError = true)]
        static extern int getsockname(IntPtr s, byte[] name, ref int namelen);

        [DllImport("ws2_32.dll", SetLastError = true)]
        static extern int closesocket(IntPtr s);

        /// <summary>Creates and starts a listener whose socket is not inheritable. Throws SocketException (for example when the port is taken).</summary>
        public static TcpListener CreateListener(System.Net.IPAddress address, int port, int backlog = 64)
        {
            var l = new TcpListener(address, port);
            l.Start(backlog);
            MakeNonInheritable(l.Server);
            return l;
        }

        /// <summary>Clears the inherit flag on a socket's handle. Returns false (never throws) when that was not possible.</summary>
        public static bool MakeNonInheritable(Socket socket)
        {
            try
            {
                if (socket == null) return false;
                return SetHandleInformation(socket.Handle, HANDLE_FLAG_INHERIT, 0);
            }
            catch (Exception ex) { Log.Warn("Could not make a phone-access socket non-inheritable: " + ex.Message); return false; }
        }

        /// <summary>True when a child process started with inherited handles would receive this socket.</summary>
        public static bool IsInheritable(Socket socket)
        {
            uint flags;
            return GetHandleInformation(socket.Handle, out flags) && (flags & HANDLE_FLAG_INHERIT) != 0;
        }

        static bool done;

        /// <summary>Runs <see cref="CloseInheritedListeners"/> once per process, before phone access opens its port.</summary>
        public static void CloseInheritedListenersOnce(int port)
        {
            lock (typeof(SocketGuard))
            {
                if (done || port <= 0) return;
                done = true;
            }
            CloseInheritedListeners(port);
        }

        /// <summary>
        /// Closes sockets this process inherited that are listening on <paramref name="port"/>. Only inheritable handles that are TCP
        /// stream sockets in the listening state and bound to exactly that port are touched; every other handle is left alone. Any
        /// failure is logged and ignored. Returns how many sockets were closed.
        /// </summary>
        public static int CloseInheritedListeners(int port)
        {
            int closed = 0;
            if (port <= 0 || port > 65535) return 0;
            try
            {
                using (new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) { }   // makes sure Winsock is started
                for (int h = 4; h <= MaxHandleValue; h += 4)
                {
                    try
                    {
                        var handle = new IntPtr(h);
                        uint flags;
                        if (!GetHandleInformation(handle, out flags) || (flags & HANDLE_FLAG_INHERIT) == 0) continue;
                        int value, len = 4;
                        if (getsockopt(handle, SOL_SOCKET, SO_TYPE, out value, ref len) != 0 || value != SOCK_STREAM) continue;
                        len = 4;
                        if (getsockopt(handle, SOL_SOCKET, SO_ACCEPTCONN, out value, ref len) != 0 || value == 0) continue;
                        var name = new byte[128];
                        int nameLen = name.Length;
                        if (getsockname(handle, name, ref nameLen) != 0 || nameLen < 4) continue;
                        int family = name[0] | (name[1] << 8);
                        if (family != AF_INET && family != AF_INET6) continue;
                        int boundPort = (name[2] << 8) | name[3];
                        if (boundPort != port) continue;
                        if (closesocket(handle) == 0)
                        {
                            closed++;
                            Log.Info("Closed a phone-access socket left by the previous Anvil Aide.");
                        }
                        else Log.Warn("Could not close a phone-access socket left by the previous Anvil Aide (error " + Marshal.GetLastWin32Error() + ").");
                    }
                    catch (Exception ex) { Log.Warn("Checking an inherited handle failed: " + ex.Message); }
                }
            }
            catch (Exception ex) { Log.Warn("Looking for a leftover phone-access socket failed: " + ex.Message); }
            return closed;
        }
    }
}
