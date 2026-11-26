using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AnvilAide.Core;

namespace AnvilAide.Remote
{
    /// <summary>A paired phone as stored on disk. Only the SHA-256 of its token is kept.</summary>
    public sealed class PairedDevice
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Hash { get; set; }
        public long CreatedMs { get; set; }
        public long LastSeenMs { get; set; }
        public string LastAddress { get; set; }
    }

    /// <summary>What the phone and desktop may see of a paired device (never the hash).</summary>
    public sealed class DeviceInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public long CreatedMs { get; set; }
        public long LastSeenMs { get; set; }
        public string LastAddress { get; set; }
    }

    sealed class TokenFile
    {
        public int Schema { get; set; }
        public List<PairedDevice> Devices { get; set; } = new List<PairedDevice>();
    }

    /// <summary>
    /// Paired devices and their tokens. A token is 128 random bits shown once as 32 hex characters; the store keeps only its
    /// SHA-256. Tokens unused for <see cref="IdleDays"/> days stop working. The file lives under Core.Paths.Data.
    /// </summary>
    public sealed class TokenStore
    {
        public const int MaxDevices = 25;
        public int IdleDays = 180;

        readonly object gate = new object();
        readonly string path;
        readonly IClock clock;
        List<PairedDevice> devices = new List<PairedDevice>();
        DateTime lastSave;

        public TokenStore(string path, IClock clock = null)
        {
            this.path = path;
            this.clock = clock ?? SystemClock.Instance;
            Load();
        }

        public static string DefaultPath { get { return System.IO.Path.Combine(Paths.Data, "remote-tokens.json"); } }

        void Load()
        {
            if (path == null) return;
            try
            {
                string text = AtomicFile.ReadAllTextOrNull(path);
                TokenFile file;
                if (text != null && Json.TryDeserialize(text, out file) && file.Devices != null)
                    devices = file.Devices.Where(d => d != null && !string.IsNullOrEmpty(d.Id) && IsHash(d.Hash)).ToList();
                else if (text != null) Log.Warn("Phone pairing file was unreadable; all phones must pair again.");
            }
            catch (Exception ex) { Log.Warn("Phone pairing file could not be read: " + ex.Message); }
        }

        void Save()
        {
            lastSave = clock.UtcNow;
            if (path == null) return;
            try { AtomicFile.WriteAllText(path, Json.SerializeIndented(new TokenFile { Schema = 1, Devices = devices })); }
            catch (Exception ex) { Log.Warn("Phone pairing file could not be saved: " + ex.Message); }
        }

        public static string Hash(string token)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(token))).Replace("-", "").ToLowerInvariant();
        }

        static bool IsHash(string s) { return s != null && s.Length == 64 && s.All(Uri.IsHexDigit); }
        public static bool LooksLikeToken(string s) { return s != null && s.Length == 32 && s.All(Uri.IsHexDigit); }

        public static string CleanName(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name ?? "") if (!char.IsControl(c) && sb.Length < 40) sb.Append(c);
            string s = sb.ToString().Trim();
            return s.Length == 0 ? "Phone" : s;
        }

        /// <summary>Creates a device and returns its token (the only time it exists in clear).</summary>
        public string Issue(string deviceName, string address, out DeviceInfo info)
        {
            var bytes = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            string token = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            var idBytes = new byte[6];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(idBytes);
            long now = Epoch.Ms(clock.UtcNow);
            var device = new PairedDevice
            {
                Id = BitConverter.ToString(idBytes).Replace("-", "").ToLowerInvariant(), Name = CleanName(deviceName),
                Hash = Hash(token), CreatedMs = now, LastSeenMs = now, LastAddress = address
            };
            lock (gate)
            {
                devices.Add(device);
                while (devices.Count > MaxDevices) devices.Remove(devices.OrderBy(d => d.LastSeenMs).First());
                Save();
            }
            info = ToInfo(device);
            return token;
        }

        /// <summary>The device a token belongs to, or null (unknown, revoked or idle for too long).</summary>
        public DeviceInfo Validate(string token, string address = null)
        {
            if (!LooksLikeToken(token)) return null;
            string hash = Hash(token);
            lock (gate)
            {
                PairedDevice d = devices.FirstOrDefault(x => x.Hash == hash);
                if (d == null) return null;
                long now = Epoch.Ms(clock.UtcNow);
                if (now - d.LastSeenMs > TimeSpan.FromDays(IdleDays).TotalMilliseconds) { devices.Remove(d); Save(); return null; }
                if (now - d.LastSeenMs > 60000) { d.LastSeenMs = now; if (address != null) d.LastAddress = address; }
                if ((clock.UtcNow - lastSave).TotalMinutes > 10) Save();
                return ToInfo(d);
            }
        }

        public bool Revoke(string id)
        {
            lock (gate)
            {
                int n = devices.RemoveAll(d => d.Id == id);
                if (n > 0) Save();
                return n > 0;
            }
        }

        public int RevokeAll()
        {
            lock (gate)
            {
                int n = devices.Count;
                devices.Clear();
                if (n > 0) Save();
                return n;
            }
        }

        public List<DeviceInfo> List()
        {
            lock (gate) { return devices.OrderByDescending(d => d.LastSeenMs).Select(ToInfo).ToList(); }
        }

        static DeviceInfo ToInfo(PairedDevice d)
        {
            return new DeviceInfo { Id = d.Id, Name = d.Name, CreatedMs = d.CreatedMs, LastSeenMs = d.LastSeenMs, LastAddress = d.LastAddress };
        }
    }

    public sealed class PinInfo
    {
        public string Pin { get; set; }
        public DateTime ExpiresUtc { get; set; }
    }

    public enum PairStatus { Ok, BadPin, NoPin, Expired, LockedOut, Invalid }

    public sealed class PairResult
    {
        public PairStatus Status;
        public string Token;
        public DeviceInfo Device;
        public int AttemptsLeft;
        public int RetryAfterSeconds;
    }

    /// <summary>
    /// The 6-digit PIN flow. The desktop asks for a PIN (<see cref="CreatePin"/>), shows it, and the phone posts it back within
    /// five minutes. A PIN works once. Wrong guesses are limited per phone address (lockout) and per PIN (the PIN is burned
    /// after <see cref="MaxAttemptsPerPin"/> wrong guesses from anyone), so brute force of the million combinations is impractical.
    /// </summary>
    public sealed class PairingService
    {
        public int PinMinutes = 5;
        public int MaxAttemptsPerPin = 5;
        public int MaxFailuresPerAddress = 5;
        public int LockoutMinutes = 5;

        sealed class Failures { public int Count; public DateTime LockedUntil; public DateTime Last; }

        readonly object gate = new object();
        readonly IClock clock;
        readonly TokenStore store;
        readonly Dictionary<string, Failures> byAddress = new Dictionary<string, Failures>();
        string pin;
        DateTime pinExpires;
        int pinFailures;

        public PairingService(TokenStore store, IClock clock = null)
        {
            this.store = store;
            this.clock = clock ?? SystemClock.Instance;
        }

        public PinInfo CreatePin()
        {
            lock (gate)
            {
                pin = RandomPin();
                pinExpires = clock.UtcNow.AddMinutes(PinMinutes);
                pinFailures = 0;
                return new PinInfo { Pin = pin, ExpiresUtc = pinExpires };
            }
        }

        public void CancelPin() { lock (gate) { pin = null; } }

        /// <summary>The PIN currently shown on the desktop, or null when none is valid.</summary>
        public PinInfo Current
        {
            get
            {
                lock (gate)
                {
                    if (pin == null || clock.UtcNow >= pinExpires) return null;
                    return new PinInfo { Pin = pin, ExpiresUtc = pinExpires };
                }
            }
        }

        static string RandomPin()
        {
            using (var rng = RandomNumberGenerator.Create())
            {
                var b = new byte[4];
                while (true)
                {
                    rng.GetBytes(b);
                    uint v = BitConverter.ToUInt32(b, 0);
                    if (v >= 4294000000u) continue;   // reject the biased tail: 4294000000 is a multiple of 1,000,000
                    return (v % 1000000u).ToString("D6");
                }
            }
        }

        public PairResult TryPair(string candidate, string deviceName, string address)
        {
            string key = address ?? "?";
            lock (gate)
            {
                DateTime now = clock.UtcNow;
                Prune(now);
                Failures f;
                if (!byAddress.TryGetValue(key, out f)) byAddress[key] = f = new Failures();
                if (f.LockedUntil > now)
                    return new PairResult { Status = PairStatus.LockedOut, RetryAfterSeconds = (int)Math.Ceiling((f.LockedUntil - now).TotalSeconds) };
                // Old typos are forgiven: only failures within one lockout period add up, so a few mistakes spread over weeks never lock anyone out.
                if (f.Count > 0 && (now - f.Last).TotalMinutes > LockoutMinutes) f.Count = 0;

                PairStatus status;
                bool wrongGuess = false;
                if (candidate == null || candidate.Length != 6 || !candidate.All(c => c >= '0' && c <= '9')) status = PairStatus.Invalid;
                else if (pin == null) status = PairStatus.NoPin;
                else if (now >= pinExpires) { pin = null; status = PairStatus.Expired; }
                else if (!ConstantTimeEquals(candidate, pin)) { status = PairStatus.BadPin; wrongGuess = true; }
                else status = PairStatus.Ok;

                if (status == PairStatus.Ok)
                {
                    pin = null;
                    byAddress.Remove(key);
                    DeviceInfo info;
                    string token = store.Issue(deviceName, address, out info);
                    return new PairResult { Status = PairStatus.Ok, Token = token, Device = info };
                }

                f.Count++;
                f.Last = now;
                int left = Math.Max(0, MaxAttemptsPerPin - pinFailures);
                if (wrongGuess)
                {
                    pinFailures++;
                    left = Math.Max(0, MaxAttemptsPerPin - pinFailures);
                    if (pinFailures >= MaxAttemptsPerPin) { pin = null; status = PairStatus.BadPin; }   // burned: the desktop must show a new PIN
                }
                if (f.Count >= MaxFailuresPerAddress)
                {
                    f.LockedUntil = now.AddMinutes(LockoutMinutes);
                    f.Count = 0;
                    return new PairResult { Status = PairStatus.LockedOut, RetryAfterSeconds = LockoutMinutes * 60 };
                }
                return new PairResult { Status = status, AttemptsLeft = Math.Min(left, MaxFailuresPerAddress - f.Count) };
            }
        }

        void Prune(DateTime now)
        {
            if (byAddress.Count < 256) return;
            foreach (string k in byAddress.Where(kv => kv.Value.LockedUntil <= now && (now - kv.Value.Last).TotalMinutes > LockoutMinutes).Select(kv => kv.Key).ToList())
                byAddress.Remove(k);
        }

        static bool ConstantTimeEquals(string a, string b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }
}
