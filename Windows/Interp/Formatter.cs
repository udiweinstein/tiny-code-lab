using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TinyCodeLab.Interp
{
    public static class CodeFormatter
    {
        /// <summary>Re-indents C# code (4 spaces), trims trailing spaces, collapses blank lines. Does not move braces.</summary>
        public static string Format(string source)
        {
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var outp = new List<string>();
            int depth = 0, extra = 0, blank = 0;
            bool inBlockComment = false, pendingSwitch = false;
            var switches = new List<int[]>();   // [openDepth, inCase(0/1)]

            Action openBrace = () =>
            {
                depth++;
                if (pendingSwitch) { switches.Add(new[] { depth, 0 }); pendingSwitch = false; }
            };
            Action closeBrace = () =>
            {
                if (switches.Count > 0)
                {
                    var top = switches[switches.Count - 1];
                    if (depth - top[1] == top[0])
                    {
                        if (top[1] == 1) depth--;
                        switches.RemoveAt(switches.Count - 1);
                    }
                }
                depth = Math.Max(0, depth - 1);
            };

            foreach (var raw in lines)
            {
                string trimmed = raw.Trim(' ', '\t', '\r');
                if (trimmed.Length == 0)
                {
                    blank++;
                    if (blank <= 1 && outp.Count > 0) outp.Add("");
                    continue;
                }
                blank = 0;

                var code = new StringBuilder();
                int i = 0;
                bool startedInComment = inBlockComment;
                while (i < trimmed.Length)
                {
                    char c = trimmed[i];
                    if (inBlockComment)
                    {
                        if (c == '*' && i + 1 < trimmed.Length && trimmed[i + 1] == '/') { inBlockComment = false; i += 2; continue; }
                        i++; continue;
                    }
                    if (c == '/' && i + 1 < trimmed.Length && trimmed[i + 1] == '/') break;
                    if (c == '/' && i + 1 < trimmed.Length && trimmed[i + 1] == '*') { inBlockComment = true; i += 2; continue; }
                    if (c == '"')
                    {
                        i++;
                        while (i < trimmed.Length && trimmed[i] != '"') { if (trimmed[i] == '\\') i++; i++; }
                        i++; code.Append(' '); continue;
                    }
                    if (c == '\'')
                    {
                        i++;
                        while (i < trimmed.Length && trimmed[i] != '\'') { if (trimmed[i] == '\\') i++; i++; }
                        i++; code.Append(' '); continue;
                    }
                    code.Append(c); i++;
                }
                string t = code.ToString().Trim(' ', '\t');

                if (startedInComment && t.Length == 0)
                {
                    outp.Add(new string(' ', 4 * (depth + extra)) + (trimmed.StartsWith("*") ? " " : "") + trimmed);
                    continue;
                }

                bool isLabel = switches.Count > 0 && (t.StartsWith("case ") || t.StartsWith("default:") || t.StartsWith("default :") || t == "default");
                if (isLabel && switches[switches.Count - 1][1] == 1)
                {
                    depth--;
                    switches[switches.Count - 1][1] = 0;
                }
                if (t.StartsWith("switch")) pendingSwitch = true;

                int ri = 0;
                while (ri < t.Length && (t[ri] == '}' || t[ri] == ' '))
                {
                    if (t[ri] == '}') closeBrace();
                    ri++;
                }
                bool startsWithBrace = t.StartsWith("{");
                int level = Math.Max(0, depth + (startsWithBrace ? Math.Max(extra - 1, 0) : extra));
                outp.Add(new string(' ', 4 * level) + trimmed);

                for (int k = ri; k < t.Length; k++)
                {
                    if (t[k] == '{') openBrace(); else if (t[k] == '}') closeBrace();
                }
                if (isLabel && switches.Count > 0)
                {
                    depth++;
                    switches[switches.Count - 1][1] = 1;
                }

                bool isHeader;
                if (t.EndsWith("{") || t.EndsWith(";") || t.EndsWith("}")) isHeader = false;
                else if (t == "else" || t == "do") isHeader = true;
                else
                {
                    string[] hs = { "if", "for", "foreach", "while", "else if" };
                    isHeader = hs.Any(h => t.StartsWith(h + " (") || t.StartsWith(h + "(")) && t.EndsWith(")");
                }
                if (isHeader) extra++; else extra = 0;
            }
            while (outp.Count > 0 && outp[outp.Count - 1] == "") outp.RemoveAt(outp.Count - 1);
            return string.Join("\n", outp) + "\n";
        }
    }
}
