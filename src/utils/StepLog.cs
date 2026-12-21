using System;
using System.Globalization;
using System.IO;

namespace CliAnything.WinCC.Utils
{
    /// <summary>Optional step log for diagnosing Graphics Designer crashes: set WINCC_TRACE to a file path. Each line is on disk before the next COM call.</summary>
    public static class StepLog
    {
        static readonly string path = Environment.GetEnvironmentVariable("WINCC_TRACE");
        public static bool On { get { return !string.IsNullOrEmpty(path); } }
        public static void Write(string s)
        {
            if (!On) return;
            File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + s + Environment.NewLine);
        }
    }
}