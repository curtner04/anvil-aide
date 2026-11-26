using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace AnvilAide.Remote
{
    public sealed class WebAsset
    {
        public string Path;
        public byte[] Bytes;
        public string ContentType;
        public string ETag;
    }

    /// <summary>
    /// The mobile web app's files. In the shipped exe they are embedded resources named "web/&lt;relative path&gt;" (Build.ps1);
    /// in tests and development they come from a web folder on disk. Only files that exist under web\ can ever be served.
    /// </summary>
    public sealed class WebAssets
    {
        readonly Assembly assembly;
        readonly string directory;
        readonly HashSet<string> embedded;
        readonly Dictionary<string, WebAsset> cache = new Dictionary<string, WebAsset>(StringComparer.Ordinal);

        public WebAssets(Assembly assembly, string directory)
        {
            this.assembly = assembly;
            this.directory = string.IsNullOrWhiteSpace(directory) ? null : directory;
            embedded = new HashSet<string>(
                assembly == null ? new string[0] : assembly.GetManifestResourceNames().Where(n => n.StartsWith("web/", StringComparison.Ordinal)),
                StringComparer.Ordinal);
        }

        /// <summary>Embedded resources of the running app, with an optional folder fallback (a web\ folder next to the exe or one level up).</summary>
        public static WebAssets ForApp(string webRoot = null)
        {
            string dir = webRoot;
            if (string.IsNullOrWhiteSpace(dir))
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                dir = new[] { Path.Combine(baseDir, "web"), Path.Combine(baseDir, "..", "web") }.FirstOrDefault(Directory.Exists);
            }
            return new WebAssets(typeof(WebAssets).Assembly, dir);
        }

        public bool UsesEmbedded { get { return embedded.Count > 0; } }

        /// <summary>Every servable file as a relative path with forward slashes.</summary>
        public IEnumerable<string> Names()
        {
            if (embedded.Count > 0) return embedded.Select(n => n.Substring(4)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (directory == null || !Directory.Exists(directory)) return new string[0];
            string root = Path.GetFullPath(directory);
            return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(f => f.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/')).OrderBy(n => n, StringComparer.Ordinal).ToList();
        }

        /// <summary>The asset for a URL path ("/" means index.html), or null.</summary>
        public WebAsset Get(string urlPath)
        {
            string rel = (urlPath ?? "/").TrimStart('/');
            if (rel.Length == 0) rel = "index.html";
            if (rel.Length > 200 || rel.IndexOf("..", StringComparison.Ordinal) >= 0 || rel.IndexOf('\\') >= 0 || rel.IndexOf(':') >= 0 || rel.IndexOf('\0') >= 0)
                return null;
            lock (cache)
            {
                WebAsset hit;
                if (cache.TryGetValue(rel, out hit)) return hit;
                byte[] bytes = Read(rel);
                if (bytes == null) return null;
                string hash = BitConverter.ToString(MD5.Create().ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                var asset = new WebAsset { Path = rel, Bytes = bytes, ContentType = ContentTypeFor(rel), ETag = "\"" + hash + "\"" };
                if (cache.Count < 64) cache[rel] = asset;
                return asset;
            }
        }

        byte[] Read(string rel)
        {
            if (embedded.Count > 0)
            {
                if (!embedded.Contains("web/" + rel)) return null;
                using (Stream s = assembly.GetManifestResourceStream("web/" + rel))
                {
                    if (s == null) return null;
                    var ms = new MemoryStream();
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
            if (directory == null) return null;
            string root = Path.GetFullPath(directory);
            string full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return null;
            try { return File.ReadAllBytes(full); } catch (IOException) { return null; }
        }

        public static string ContentTypeFor(string path)
        {
            switch ((Path.GetExtension(path) ?? "").ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": return "text/javascript; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".json": return "application/json; charset=utf-8";
                case ".webmanifest": return "application/manifest+json; charset=utf-8";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".svg": return "image/svg+xml";
                case ".ico": return "image/x-icon";
                case ".txt": return "text/plain; charset=utf-8";
                default: return "application/octet-stream";
            }
        }
    }
}
