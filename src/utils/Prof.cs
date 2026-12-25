using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace CliAnything.WinCC.Utils
{
    /// <summary>
    /// Optional profile: set WINCC_CLI_PROFILE=1 and every Prof.Scope("label") is counted and timed; the table (stderr) is printed when the command ends.
    /// Costs nothing when off. Labels nest freely (a scope's time includes the scopes inside it).
    /// </summary>
    public static class Prof
    {
        public static readonly bool On = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINCC_CLI_PROFILE"));
        static readonly Dictionary<string, long[]> acc = new Dictionary<string, long[]>(StringComparer.Ordinal);   // label -> count, ticks, max ticks

        sealed class Handle : IDisposable
        {
            readonly string label; readonly long start;
            public Handle(string l) { label = l; start = Stopwatch.GetTimestamp(); }
            public void Dispose()
            {
                long t = Stopwatch.GetTimestamp() - start;
                long[] a;
                if (!acc.TryGetValue(label, out a)) { a = new long[3]; acc[label] = a; }
                a[0]++; a[1] += t; if (t > a[2]) a[2] = t;
            }
        }

        sealed class Nop : IDisposable { public void Dispose() { } }
        static readonly IDisposable nop = new Nop();

        public static IDisposable Scope(string label) { return On ? (IDisposable)new Handle(label) : nop; }

        public static void Report()
        {
            if (!On || acc.Count == 0) return;
            double f = 1000.0 / Stopwatch.Frequency;
            Console.Error.WriteLine("profile (ms)         total    count   avg      max   label");
            foreach (var kv in acc.OrderByDescending(k => k.Value[1]))
                Console.Error.WriteLine("  {0,14:N1} {1,8} {2,8:N2} {3,8:N1}   {4}", kv.Value[1] * f, kv.Value[0], kv.Value[1] * f / kv.Value[0], kv.Value[2] * f, kv.Key);
        }
    }
}