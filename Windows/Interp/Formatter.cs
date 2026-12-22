using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TinyCodeLab.Interp
{
    public static class CodeFormatter
    {
        /// <summary>Adds line breaks around block braces and after statements. Array initializers, { get; set; },
        /// for(;;) headers, strings and comments stay as they are. Same logic as the Mac formatter.</summary>
        static string SplitBraces(string s)
        {
            int n = s.Length;
            var o = new StringBuilder();
            var inline = new Stack<bool>();   // per open brace: true = stays on its line
            int paren = 0, i = 0;
            bool property = false;            // inside an inline { get; set; }
            char last = ' ';                  // last code character (not space, not comment)

            Func<int, char> at = k => k < n ? s[k] : '\0';
            Action<int> copy = end => { int e = Math.Min(end, n); o.Append(s, i, e - i); i = e; };
            Func<int, int> skipBlanks = k => { while (at(k) == ' ' || at(k) == '\t') k++; return k; };

            // End (exclusive) of the string literal whose opening quote is at q.
            Func<int, int> stringEnd = null;
            stringEnd = q =>
            {
                bool verbatim = false, interp = false;
                for (int p = q - 1; p >= 0 && (s[p] == '@' || s[p] == '$'); p--) { if (s[p] == '@') verbatim = true; else interp = true; }
                int j = q + 1, hole = 0;
                while (j < n)
                {
                    char c = s[j];
                    if (c == '\n' && !verbatim) return j;
                    if (c == '\\' && !verbatim) { j += 2; continue; }
                    if (interp && c == '{') { if (hole == 0 && at(j + 1) == '{') { j += 2; continue; } hole++; }
                    else if (interp && c == '}' && hole > 0) hole--;
                    else if (c == '"')
                    {
                        if (hole > 0) { j = stringEnd(j); continue; }
                        if (verbatim && at(j + 1) == '"') { j += 2; continue; }
                        return j + 1;
                    }
                    j++;
                }
                return n;
            };
            Action newLineBeforeBrace = () =>
            {
                int k = o.Length - 1;
                while (k >= 0 && (o[k] == ' ' || o[k] == '\t')) k--;
                if (k >= 0 && o[k] != '\n') { o.Length = k + 1; o.Append('\n'); }
            };
            Action breakAfter = () =>
            {
                int j = skipBlanks(i);
                if (j >= n || s[j] == '\n' || (s[j] == '/' && (at(j + 1) == '/' || at(j + 1) == '*'))) return;
                o.Append('\n'); i = j;
            };
            Func<int, bool> isAutoProperty = open =>
            {
                int j = open + 1;
                while (j < n && s[j] != '}' && s[j] != '{') j++;
                if (at(j) != '}') return false;
                return Regex.IsMatch(s.Substring(open + 1, j - open - 1), @"^\s*((public|private|protected|internal)?\s*(get|set)\s*;\s*)+$");
            };

            while (i < n)
            {
                char c = s[i];
                if (c == '/' && at(i + 1) == '/') { int j = i; while (j < n && s[j] != '\n') j++; copy(j); continue; }
                if (c == '/' && at(i + 1) == '*') { int j = i + 2; while (j < n && !(s[j] == '*' && at(j + 1) == '/')) j++; copy(j + 2); continue; }
                if (c == '"') { last = c; copy(stringEnd(i)); continue; }
                if (c == '\'')
                {
                    int j = i + 1; while (j < n && s[j] != '\'' && s[j] != '\n') { if (s[j] == '\\') j++; j++; }
                    last = c; copy(j + 1); continue;
                }
                if (c == '(' || c == '[') paren++;
                if (c == ')' || c == ']') paren = Math.Max(0, paren - 1);
                if (c == '{')
                {
                    bool stays = last == '=' || last == ']' || last == ',' || last == '(' || (inline.Count > 0 && inline.Peek()) || isAutoProperty(i);
                    if (isAutoProperty(i)) property = true;
                    inline.Push(stays);
                    last = c;
                    if (stays) { copy(i + 1); continue; }
                    paren = 0;
                    newLineBeforeBrace(); copy(i + 1); breakAfter(); continue;
                }
                if (c == '}')
                {
                    bool stays = inline.Count > 0 && inline.Pop();
                    last = c;
                    if (stays)
                    {
                        copy(i + 1);
                        // the next member goes on its own line, unless the property has an initial value
                        if (property) { property = false; if (at(skipBlanks(i)) != '=' && at(skipBlanks(i)) != '}') breakAfter(); }
                        continue;
                    }
                    newLineBeforeBrace(); copy(i + 1);
                    char next = at(skipBlanks(i));
                    if (next != ';' && next != ',' && next != ')') breakAfter();
                    continue;
                }
                if (c == ';')
                {
                    last = c; copy(i + 1);
                    if (paren == 0 && !(inline.Count > 0 && inline.Peek())) breakAfter();
                    continue;
                }
                if (c != ' ' && c != '\t' && c != '\n') last = c;
                copy(i + 1);
            }
            return o.ToString();
        }

        /// <summary>Puts every block brace and statement on its own line (Allman), re-indents with 4 spaces,
        /// trims trailing spaces and collapses blank lines. Also used for Java.</summary>
        public static string Format(string source)
        {
            var lines = SplitBraces(source.Replace("\r\n", "\n")).Split('\n');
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
