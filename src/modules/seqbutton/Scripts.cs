using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CliAnything.WinCC.Modules.SeqButton
{
    /// <summary>
    /// Runtime VBS. State lives in the button status displays: Index 0 = normal, 1 = running (selected), 2 = done (disabled).
    /// </summary>
    public static class Scripts
    {
        static string Q(string s) { return "\"" + s.Replace("\"", "\"\"") + "\""; }
        static string N(int v) { return v.ToString(CultureInfo.InvariantCulture); }

        /// <summary>OnLButtonDown of the button and of its text: start only from the normal state and when the partner is idle.</summary>
        public static string Press(ButtonSpec b)
        {
            ButtonSpec partner = Spec.Button(b.Partner);
            var s = new StringBuilder();
            s.Append("Dim b, p\r\n");
            s.Append("Set b = ScreenItems(").Append(Q(b.Name)).Append(")\r\n");
            s.Append("Set p = ScreenItems(").Append(Q(partner.Name)).Append(")\r\n");
            s.Append("If b.Index <> 0 Or p.Index = 1 Then Exit Sub\r\n");
            s.Append("b.Index = 1\r\n");
            s.Append("ScreenItems(").Append(Q(b.TextName)).Append(").ForeColor = ").Append(N(Spec.ActiveColor)).Append("\r\n");
            if (b.SubObj != null) s.Append("ScreenItems(").Append(Q(b.SubName)).Append(").ForeColor = ").Append(N(Spec.SubActiveColor)).Append("\r\n");
            foreach (string h in b.Hide)
                s.Append("ScreenItems(").Append(Q(h)).Append(").Visible = False\r\n");
            if (b.Step)
                foreach (string d in b.Show)
                {
                    s.Append("ScreenItems(").Append(Q(d)).Append(").Index = 0\r\n");
                    s.Append("ScreenItems(").Append(Q(d)).Append(").Visible = True\r\n");
                }
            return s.ToString();
        }

        /// <summary>Table row: button|partner|S or J|last frame or target|display[,display]</summary>
        static string Row(ButtonSpec b)
        {
            int n = b.Step ? Spec.Seq(b.Show[0]).Last : b.Target;
            return Spec.Button(b.Partner).Name.Length == 0 ? "" :
                b.Name + "|" + Spec.Button(b.Partner).Name + "|" + (b.Step ? "S" : "J") + "|" + N(n) + "|" + string.Join(",", b.Show)
                + "|" + (b.SubObj != null ? "1" : "0") + "|" + (Spec.Button(b.Partner).SubObj != null ? "1" : "0");   // has subtitle: self | partner
        }

        /// <summary>Text dynamic of the clock object, 250 ms cycle: advances running buttons and finishes them.</summary>
        public static string Clock()
        {
            var s = new StringBuilder();
            s.Append("Dim t, e, i, k, b, p, q, ids, done\r\n");
            s.Append("t = Array( _\r\n");
            List<string> rows = Spec.Buttons.Select(b => "  " + Q(Row(b))).ToList();
            s.Append(string.Join(", _\r\n", rows)).Append(")\r\n");
            s.Append("For i = 0 To UBound(t)\r\n");
            s.Append("  e = Split(t(i), \"|\")\r\n");
            s.Append("  Set b = ScreenItems(e(0))\r\n");
            s.Append("  If b.Index = 1 Then\r\n");
            s.Append("    ids = Split(e(4), \",\")\r\n");
            s.Append("    done = True\r\n");
            s.Append("    If e(2) = \"S\" Then\r\n");
            s.Append("      Set q = ScreenItems(ids(0))\r\n");
            s.Append("      If q.Index < CLng(e(3)) Then\r\n");
            s.Append("        q.Index = q.Index + 1\r\n");
            s.Append("        done = False\r\n");
            s.Append("      End If\r\n");
            s.Append("    Else\r\n");
            s.Append("      For k = 0 To UBound(ids)\r\n");
            s.Append("        ScreenItems(ids(k)).Index = CLng(e(3))\r\n");
            s.Append("      Next\r\n");
            s.Append("    End If\r\n");
            s.Append("    If done Then\r\n");
            s.Append(Status.DoneCases());
            s.Append("      b.Index = 2\r\n");
            s.Append("      ScreenItems(e(0) & \"_Txt\").ForeColor = ").Append(N(Spec.DisabledColor)).Append("\r\n");
            s.Append("      If e(5) = \"1\" Then ScreenItems(e(0) & \"_Sub\").ForeColor = ").Append(N(Spec.SubDisabledColor)).Append("\r\n");
            s.Append("      Set p = ScreenItems(e(1))\r\n");
            s.Append("      If p.Index = 2 Then\r\n");
            s.Append("        p.Index = 0\r\n");
            s.Append("        ScreenItems(e(1) & \"_Txt\").ForeColor = ").Append(N(Spec.NormalColor)).Append("\r\n");
            s.Append("        If e(6) = \"1\" Then ScreenItems(e(1) & \"_Sub\").ForeColor = ").Append(N(Spec.SubNormalColor)).Append("\r\n");
            s.Append("      End If\r\n");
            s.Append("    End If\r\n");
            s.Append("  End If\r\n");
            s.Append("Next\r\n");
            s.Append("$RESULT = \"\"\r\n");
            return s.ToString();
        }
    }
}
