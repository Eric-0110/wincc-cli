using System;
using System.Collections.Generic;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Modules.SeqButton
{
    /// <summary>
    /// Frame count of each sequence comes from its graphic list (configuration DB, read-only), so swapping in a
    /// sequence with more or fewer pictures needs no script edit. An explicit "last" in the config must agree.
    /// </summary>
    public static class Frames
    {
        public static List<string> Resolve()
        {
            var problems = new List<string>();
            foreach (var s in Spec.Sequences)
            {
                var rows = Backend.Query(
                    "SELECT COUNT(*) AS n, MIN(d.RANGE_FROM) AS lo, MAX(d.RANGE_TO) AS hi FROM ResourceList l " +
                    "JOIN ResourceListData d ON d.RLISTID = l.RLISTID WHERE l.RLISTNAME = @p0", s.List);
                int n = Convert.ToInt32(rows[0]["n"]);
                if (n == 0) { problems.Add(s.Name + ": graphic list " + s.List + " missing or empty"); continue; }
                int lo = (int)Math.Round(Convert.ToDouble(rows[0]["lo"])), hi = (int)Math.Round(Convert.ToDouble(rows[0]["hi"]));
                if (lo != 0 || hi != n - 1) problems.Add(s.Name + ": " + s.List + " indexes are not 0.." + (n - 1) + " (found " + lo + ".." + hi + ")");
                if (s.Last < 0) s.Last = hi;
                else if (s.Last != hi) problems.Add(s.Name + ": config \"last\": " + s.Last + " but " + s.List + " has frames 0.." + hi + " (remove \"last\" to follow the list)");
            }
            return problems;
        }
    }
}
