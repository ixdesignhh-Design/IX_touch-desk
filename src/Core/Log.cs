using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace IXTouchDesk.Core
{
    /// <summary>Thread-safe file log in %LOCALAPPDATA%\IXTouchDesk\logs. Repeated messages are rate limited.</summary>
    public static class Log
    {
        static readonly object sync = new object();
        static readonly Dictionary<string, DateTime> lastSeen = new Dictionary<string, DateTime>();
        static readonly Dictionary<string, int> suppressed = new Dictionary<string, int>();
        public static string DataDir { get; private set; }
        public static string LogDir { get; private set; }
        public static string LogFile { get; private set; }

        public static void Init(string dataDirOverride = null)
        {
            lock (sync)
            {
                DataDir = dataDirOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IXTouchDesk");
                LogDir = Path.Combine(DataDir, "logs");
                try { Directory.CreateDirectory(LogDir); } catch { }
                LogFile = Path.Combine(LogDir, "ixtouchdesk_" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
            }
            Info("==== IX TouchDesk " + AppInfo.Version + " start, " + Environment.OSVersion + ", 64-bit process: " + Environment.Is64BitProcess);
        }

        public static void Info(string msg) { Write("INFO ", msg); }
        public static void Warn(string msg) { Write("WARN ", msg); }
        public static void Error(string where, Exception ex)
        {
            string key = where + "|" + ex.GetType().Name + "|" + ex.Message;
            lock (sync)
            {
                DateTime last;
                if (lastSeen.TryGetValue(key, out last) && (DateTime.Now - last).TotalSeconds < 10)
                {
                    int n; suppressed.TryGetValue(key, out n); suppressed[key] = n + 1; return;
                }
                lastSeen[key] = DateTime.Now;
                int s; if (suppressed.TryGetValue(key, out s) && s > 0) { suppressed[key] = 0; where += " (+" + s + " repeats suppressed)"; }
            }
            Write("ERROR", where + ": " + ex);
        }

        static void Write(string level, string msg)
        {
            if (LogFile == null) return;
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + level + " " + msg + Environment.NewLine;
            lock (sync)
            {
                try { File.AppendAllText(LogFile, line, Encoding.UTF8); } catch { }
            }
        }
    }

    public static class AppInfo
    {
        public const string Version = "V5.0 BETA";
        public const string Title = "IX TouchDesk " + Version;
    }
}
