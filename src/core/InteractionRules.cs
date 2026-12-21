using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CliAnything.WinCC.Core
{
    public sealed class InteractionRule { public string Id, Verdict, Title, Why, How; }

    /// <summary>
    /// When an interaction is configured as a direct connection / dynamic dialog and when it stays a script.
    /// Generators follow these rules; 'picture scripts' classifies existing pictures with them.
    /// </summary>
    public static class InteractionRules
    {
        public static readonly List<InteractionRule> All = new List<InteractionRule>
        {
            new InteractionRule { Id = "D1", Verdict = "direct", Title = "constant write",
                Why = "an event only writes constants to one property or tag (e.g. open a picture in a picture window)",
                How = "direct connection: constant -> object property / tag (one per event; OnClick, OnLButtonDown, OnLButtonUp give at most three)" },
            new InteractionRule { Id = "D2", Verdict = "direct", Title = "frame navigation",
                Why = "station tabs, level-2 bar and sidebar each live in their own frame picture, so every click only opens one picture in the window below it",
                How = "direct connection: constant picture name -> picture window PictureName (Mouse click) + constant code -> Nav_Page (Release left); frames write their code on open; nav apply" },
            new InteractionRule { Id = "D3", Verdict = "direct", Title = "display follows a value",
                Why = "a property only depends on a tag value",
                How = "dynamic dialog (ranges -> values) or tag connection, trigger 'on change' (default 2 s would lag)" },
            new InteractionRule { Id = "S1", Verdict = "script", Title = "timed / cyclic",
                Why = "clocks, frame-by-frame sequence playback and the simulation run on a cycle; direct connections only react to events",
                How = "keep the cyclic VBS (Seq_Clock 250 ms, Sim_Clock 1 s, Nav_Clock* 1 s)" },
            new InteractionRule { Id = "S2", Verdict = "script", Title = "interlocked sequence buttons",
                Why = "press logic checks its own and the partner's state, and the playback script writes the same properties; table-driven dynamics would fight with it",
                How = "keep the VBS press scripts of Btn_* (seqbutton)" },
            new InteractionRule { Id = "S3", Verdict = "script", Title = "method call",
                Why = "methods such as ScreenItems(..).Activate (input focus) are not properties and cannot be a direct-connection target",
                How = "keep the VBS (iofield click strips IO_*_HitL/_HitR)" },
            new InteractionRule { Id = "S4", Verdict = "review", Title = "other logic",
                Why = "not recognised: conditions, loops or several targets", How = "check by hand; convert only if it reduces to D1-D3" },
        };

        public static InteractionRule Get(string id) { return All.First(r => r.Id == id); }

        static readonly Regex Assign = new Regex("^ScreenItems\\(\"[^\"]+\"\\)\\.\\w+\\s*=\\s*(\"[^\"]*\"|-?[0-9.]+|True|False)$", RegexOptions.IgnoreCase);
        static readonly Regex TagWrite = new Regex("^HMIRuntime\\.Tags\\(\"[^\"]+\"\\)\\.Write\\s*\\(?\\s*(\"[^\"]*\"|-?[0-9.]+|True|False)\\s*\\)?$", RegexOptions.IgnoreCase);

        /// <summary>Rule for a script on an object; event = true for event actions, false for property dynamics.</summary>
        public static InteractionRule Classify(string objectName, bool isEvent, string source)
        {
            string s = source ?? "";
            if (s.Contains("' navmeiwo:")) return Get("D2");
            if (s.Contains("' iofields: focus") || Regex.IsMatch(s, "\\.Activate\\b")) return Get("S3");
            if (!isEvent) return Get("S1");   // cyclic VBS dynamics: clocks, playback, simulation
            if (objectName.StartsWith("Btn_", StringComparison.Ordinal)) return Get("S2");
            var lines = s.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("'") && !l.StartsWith("Dim ", StringComparison.OrdinalIgnoreCase)).ToList();
            if (lines.Count > 0 && lines.Count <= 3 && lines.All(l => Assign.IsMatch(l) || TagWrite.IsMatch(l))) return Get("D1");
            return Get("S4");
        }
    }
}
