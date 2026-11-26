using System;
using System.IO;
using System.Text;

namespace AnvilAide.Core
{
    /// <summary>
    /// Crash-safe file writes: data goes to a temp file first, then replaces the target in one step.
    /// The replaced file is kept as "&lt;name&gt;.previous" so one bad write never loses the last good copy.
    /// </summary>
    public static class AtomicFile
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static void WriteAllText(string path, string text)
        {
            WriteAllBytes(path, Utf8.GetBytes(text));
        }

        public static void WriteAllBytes(string path, byte[] bytes)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(directory);
            string temp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, path + ".previous");
                else File.Move(temp, path);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
            }
        }

        /// <summary>Reads the file as UTF-8 text; null when it does not exist.</summary>
        public static string ReadAllTextOrNull(string path)
        {
            return File.Exists(path) ? File.ReadAllText(path, Utf8) : null;
        }

        public static string PreviousPath(string path)
        {
            return path + ".previous";
        }
    }
}
