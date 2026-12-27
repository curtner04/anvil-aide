using System;
using System.IO;
using AnvilAide.Core;

namespace AnvilAide.Remote
{
    /// <summary>
    /// Phone-access settings, kept in remote.json beside settings.json (the shell may also map them from Settings).
    /// The server is opt-in: <see cref="Enabled"/> is false until the user turns phone access on.
    /// </summary>
    public sealed class RemoteOptions
    {
        public bool Enabled = false;
        public string BindAddress = "0.0.0.0";
        public int Port = 8765;
        /// <summary>While phone access is on: a small helper waits while Anvil Aide is closed, so buttons on the phone page can start it.</summary>
        public bool PhoneStartsApp = true;
        /// <summary>When true, requests from this PC itself need no token. Off by default.</summary>
        public bool LoopbackExempt = false;
        /// <summary>Overrides the folder used for static files when the embedded web resources are missing (development).</summary>
        public string WebRoot = "";

        public static string FilePath { get { return Path.Combine(Paths.Data, "remote.json"); } }

        public void Normalize()
        {
            if (string.IsNullOrWhiteSpace(BindAddress)) BindAddress = "0.0.0.0";
            if (Port < 0 || Port > 65535) Port = 8765;
            if (WebRoot == null) WebRoot = "";
        }

        public static RemoteOptions Load() { return Load(FilePath); }

        public static RemoteOptions Load(string path)
        {
            RemoteOptions o;
            try
            {
                string text = AtomicFile.ReadAllTextOrNull(path);
                if (text == null || !Json.TryDeserialize(text, out o)) o = new RemoteOptions();
            }
            catch (Exception) { o = new RemoteOptions(); }
            o.Normalize();
            return o;
        }

        public void Save() { Save(FilePath); }

        public void Save(string path)
        {
            Normalize();
            AtomicFile.WriteAllText(path, Json.SerializeIndented(this));
        }
    }
}
