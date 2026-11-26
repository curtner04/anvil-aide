using System;
using System.IO;
using System.Text;

namespace AnvilAide.Core
{
    public enum LogLevel { Info, Warn, Error }

    public sealed class LogEntry
    {
        public LogEntry(DateTime time, LogLevel level, string message) { Time = time; Level = level; Message = message; }
        public readonly DateTime Time;
        public readonly LogLevel Level;
        public readonly string Message;
        public override string ToString()
        {
            return Time.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + Level.ToString().ToUpperInvariant().PadRight(5) + " " + Message;
        }
    }

    /// <summary>
    /// Thread-safe file log with size-based rotation (aa.log, aa.1.log ... aa.4.log) plus an event the UI can show.
    /// Logging never throws: a full disk must not stop the engine.
    /// </summary>
    public static class Log
    {
        public const long MaxBytes = 1024 * 1024;
        public const int Keep = 5;
        const string BaseName = "aa";

        static readonly object Gate = new object();
        static string folder;

        /// <summary>Raised after each entry is written, on the calling thread. Handlers must be quick and must marshal to the UI themselves.</summary>
        public static event Action<LogEntry> Written;

        /// <summary>Directs the log to a folder. Until called, entries only raise the event.</summary>
        public static void Configure(string logFolder)
        {
            lock (Gate) { folder = logFolder; }
        }

        public static string Folder { get { lock (Gate) { return folder; } } }
        public static string CurrentFile { get { lock (Gate) { return folder == null ? null : Path.Combine(folder, BaseName + ".log"); } } }

        public static void Info(string message) { Write(LogLevel.Info, message); }
        public static void Warn(string message) { Write(LogLevel.Warn, message); }
        public static void Error(string message) { Write(LogLevel.Error, message); }
        public static void Error(string message, Exception ex) { Write(LogLevel.Error, message + ": " + ex.GetType().Name + ": " + ex.Message); }

        public static void Write(LogLevel level, string message)
        {
            var entry = new LogEntry(DateTime.Now, level, message ?? "");
            lock (Gate)
            {
                if (folder != null)
                {
                    try
                    {
                        Directory.CreateDirectory(folder);
                        string file = Path.Combine(folder, BaseName + ".log");
                        Rotate(file);
                        File.AppendAllText(file, entry + Environment.NewLine, Encoding.UTF8);
                    }
                    catch (Exception) { /* logging must never fail the caller */ }
                }
            }
            var handler = Written;
            if (handler != null)
            {
                try { handler(entry); } catch (Exception) { }
            }
        }

        static void Rotate(string file)
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length < MaxBytes) return;
            string dir = Path.GetDirectoryName(file);
            string oldest = Path.Combine(dir, BaseName + "." + (Keep - 1) + ".log");
            if (File.Exists(oldest)) File.Delete(oldest);
            for (int i = Keep - 2; i >= 1; i--)
            {
                string from = Path.Combine(dir, BaseName + "." + i + ".log");
                if (File.Exists(from)) File.Move(from, Path.Combine(dir, BaseName + "." + (i + 1) + ".log"));
            }
            File.Move(file, Path.Combine(dir, BaseName + ".1.log"));
        }
    }
}
