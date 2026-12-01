using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TinyCodeLab.Interp
{
    public enum CKind { Keyword, Type, Class, Method, Property, Variable, Snippet }

    public sealed class CItem
    {
        public string Text; public CKind Kind; public string Detail;
        public CItem(string t, CKind k, string d) { Text = t; Kind = k; Detail = d; }
    }

    public static class CompletionData
    {
        public static readonly string[] Keywords = { "using", "namespace", "class", "static", "void", "const", "if", "else", "switch", "case", "break", "default",
            "for", "while", "do", "foreach", "in", "continue", "return", "new", "true", "false", "null", "public", "private", "this", "override" };
        public static readonly string[] Types = { "int", "double", "char", "string", "bool", "var" };
        public static readonly string[] Classes = { "Console", "Math", "Convert", "Random" };

        public static CItem[] Items(CKind k, params string[] pairs)
        {
            var l = new List<CItem>();
            for (int i = 0; i + 1 < pairs.Length; i += 2) l.Add(new CItem(pairs[i], k, pairs[i + 1]));
            return l.ToArray();
        }
        static CItem M(string n, string d) { return new CItem(n, CKind.Method, d); }
        static CItem P(string n, string d) { return new CItem(n, CKind.Property, d); }

        public static readonly Dictionary<string, CItem[]> StaticMembers = new Dictionary<string, CItem[]> {
            { "Console", new[] { M("WriteLine", "(value) — מדפיס ויורד שורה"), M("Write", "(value) — מדפיס בלי לרדת שורה"),
                M("ReadLine", "() → string — קורא שורה"), M("Clear", "() — מנקה את החלון") } },
            { "Math", new[] { M("Abs", "(x) — ערך מוחלט"), M("Max", "(a, b)"), M("Min", "(a, b)"), M("Pow", "(x, y) → double"), M("Sqrt", "(x) → double"),
                M("Floor", "(x) → double"), M("Ceiling", "(x) → double"), M("Round", "(x) → double"), M("Truncate", "(x) → double"), M("Sign", "(x) → int"),
                M("Sin", "(x)"), M("Cos", "(x)"), M("Tan", "(x)"), M("Log", "(x) / (x, base)"), M("Log10", "(x)"), M("Log2", "(x)"), P("PI", "double"),
                P("E", "double"), M("Exp", "(x) → e^x"), M("Cbrt", "(x) → שורש שלישי"), M("Asin", "(x)"), M("Acos", "(x)"), M("Atan", "(x)"),
                M("Atan2", "(y, x)"), M("Clamp", "(value, min, max)") } },
            { "int", new[] { M("Parse", "(string) → int"), P("MaxValue", "int"), P("MinValue", "int") } },
            { "double", new[] { M("Parse", "(string) → double"), P("MaxValue", "double"), P("MinValue", "double") } },
            { "char", new[] { M("IsDigit", "(c) → bool"), M("IsLetter", "(c) → bool"), M("IsUpper", "(c) → bool"), M("IsLower", "(c) → bool"),
                M("IsWhiteSpace", "(c) → bool"), M("ToUpper", "(c) → char"), M("ToLower", "(c) → char") } },
            { "string", new[] { M("IsNullOrEmpty", "(s) → bool") } },
            { "Random", new[] { P("Shared", "Random — מופע משותף") } },
            { "Convert", new[] { M("ToInt32", "(value) → int"), M("ToDouble", "(value) → double") } },
        };
        public static readonly CItem[] StringMembers = {
            P("Length", "int — אורך המחרוזת"), M("ToUpper", "() → string"), M("ToLower", "() → string"), M("Trim", "() → string"),
            M("Substring", "(start, length) → string"), M("IndexOf", "(text) → int"), M("Contains", "(text) → bool"), M("StartsWith", "(text) → bool"),
            M("EndsWith", "(text) → bool"), M("Replace", "(old, new) → string"), M("Split", "(separator) → string[]"), M("Equals", "(other) → bool"),
            M("ToString", "() → string") };
        public static readonly CItem[] ArrayMembers = { P("Length", "int — מספר האיברים"), M("GetLength", "(dimension) → int") };
        public static readonly CItem[] RandomMembers = { M("Next", "() / (max) / (min, max) → int"), M("NextDouble", "() → double בין 0 ל-1") };
        public static readonly CItem[] OtherMembers = { M("ToString", "() → string") };

        // ---- Java
        public static readonly string[] JavaKeywords = { "import", "class", "static", "final", "if", "else", "switch", "case", "break", "default", "for", "while", "do",
            "continue", "return", "new", "true", "false", "null", "public", "private", "protected", "this" };
        public static readonly string[] JavaTypes = { "int", "double", "char", "boolean", "String", "var" };
        public static readonly string[] JavaClasses = { "System", "Math", "Integer", "Double", "Character", "Scanner", "Random" };
        public static readonly Dictionary<string, CItem[]> JavaStatic = new Dictionary<string, CItem[]> {
            { "System", new[] { P("out", "PrintStream — פלט"), P("in", "InputStream — קלט"), M("exit", "(code)") } },
            { "out", new[] { M("println", "(value) — מדפיס ויורד שורה"), M("print", "(value) — מדפיס בלי לרדת שורה"), M("printf", "(format, args...)") } },
            { "Math", new[] { M("abs", "(x)"), M("max", "(a, b)"), M("min", "(a, b)"), M("pow", "(x, y) → double"), M("sqrt", "(x) → double"),
                M("floor", "(x) → double"), M("ceil", "(x) → double"), M("round", "(x)"), M("random", "() → double"), M("signum", "(x)"), M("sin", "(x)"),
                M("cos", "(x)"), M("tan", "(x)"), M("log", "(x)"), M("log10", "(x)"), M("exp", "(x)"), M("cbrt", "(x)"), P("PI", "double"), P("E", "double") } },
            { "Integer", new[] { M("parseInt", "(String) → int"), P("MAX_VALUE", "int"), P("MIN_VALUE", "int"), M("toString", "(int) → String") } },
            { "Double", new[] { M("parseDouble", "(String) → double"), P("MAX_VALUE", "double"), P("MIN_VALUE", "double") } },
            { "Character", new[] { M("isDigit", "(c) → boolean"), M("isLetter", "(c) → boolean"), M("isUpperCase", "(c) → boolean"),
                M("isLowerCase", "(c) → boolean"), M("isWhitespace", "(c) → boolean"), M("toUpperCase", "(c) → char"), M("toLowerCase", "(c) → char") } },
            { "String", new[] { M("valueOf", "(x) → String"), M("format", "(format, args...)"), M("join", "(sep, items...)") } },
        };
        public static readonly CItem[] JavaStringMembers = {
            M("length", "() → int"), M("charAt", "(index) → char"), M("substring", "(begin, end) → String"), M("indexOf", "(text) → int"),
            M("contains", "(text) → boolean"), M("startsWith", "(text) → boolean"), M("endsWith", "(text) → boolean"), M("equals", "(other) → boolean"),
            M("isEmpty", "() → boolean"), M("toUpperCase", "() → String"), M("toLowerCase", "() → String"), M("trim", "() → String"),
            M("replace", "(old, new) → String"), M("split", "(separator) → String[]"), M("toCharArray", "() → char[]") };
        public static readonly CItem[] JavaArrayMembers = { P("length", "int — מספר האיברים") };
        public static readonly CItem[] JavaRandomMembers = { M("nextInt", "(bound) / (min, max) → int"), M("nextDouble", "() → double בין 0 ל-1") };
        public static readonly CItem[] JavaScannerMembers = {
            M("nextLine", "() → String — שורה שלמה"), M("next", "() → String — מילה"), M("nextInt", "() → int"), M("nextDouble", "() → double"),
            M("hasNext", "() → boolean"), M("hasNextLine", "() → boolean"), M("close", "()") };
    }

    /// <summary>The completion logic (no UI): what to suggest at a caret position.</summary>
    public sealed class CompletionEngine
    {
        public bool IsJava;
        public static bool IsIdentChar(char c) { return char.IsLetter(c) || c == '_' || (c >= '0' && c <= '9'); }

        static bool InStringOrComment(string text, int caret)
        {
            int ls = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
            string line = text.Substring(ls, caret - ls);
            bool inStr = false, inChar = false;
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (!inStr && !inChar && c == '/' && i + 1 < line.Length && line[i + 1] == '/') return true;
                if (inStr || inChar)
                {
                    if (c == '\\') { i += 2; continue; }
                    if (inStr && c == '"') inStr = false;
                    if (inChar && c == '\'') inChar = false;
                }
                else if (c == '"') inStr = true;
                else if (c == '\'') inChar = true;
                i++;
            }
            return inStr || inChar;
        }


        /// <summary>The suggestions at the caret, or null when nothing should be shown. wordStart = where the typed word begins.</summary>
        public List<CItem> Suggest(string text, int caret, bool force, out int wordStart)
        {
            wordStart = caret;
            int start = caret;
            while (start > 0 && IsIdentChar(text[start - 1])) start--;
            string prefix = text.Substring(start, caret - start);
            bool afterDot = start > 0 && text[start - 1] == '.';
            if (InStringOrComment(text, caret)) return null;
            if (prefix.Length > 0 && prefix[0] >= '0' && prefix[0] <= '9') return null;
            if (prefix.Length == 0 && !afterDot && !force) return null;
            var list = Candidates(text, start, afterDot);
            string p = prefix.ToLowerInvariant();
            if (p.Length > 0)
            {
                var starts = list.Where(x => x.Text.ToLowerInvariant().StartsWith(p, StringComparison.Ordinal)).ToList();
                var contains = list.Where(x => !x.Text.ToLowerInvariant().StartsWith(p, StringComparison.Ordinal) && x.Text.ToLowerInvariant().Contains(p)).ToList();
                list = starts.Concat(p.Length >= 2 ? contains : new List<CItem>()).ToList();
            }
            if (list.Count == 1 && list[0].Text == prefix) return null;
            if (list.Count == 0) return null;
            wordStart = start;
            return list.Take(60).ToList();
        }

        // ---------- candidates ----------

        sealed class ClassInfo { public string Name; public int Start, End; }
        sealed class Member { public string Name, Type, Detail; public bool IsStatic, IsPublic, IsMethod; }
        sealed class TypeInfo2 { public string Name; public int Rank; }

        string[] DKeywords { get { return IsJava ? CompletionData.JavaKeywords : CompletionData.Keywords; } }
        string[] DTypes { get { return IsJava ? CompletionData.JavaTypes : CompletionData.Types; } }
        string[] DClasses { get { return IsJava ? CompletionData.JavaClasses : CompletionData.Classes; } }
        Dictionary<string, CItem[]> DStatic { get { return IsJava ? CompletionData.JavaStatic : CompletionData.StaticMembers; } }
        CItem[] DString { get { return IsJava ? CompletionData.JavaStringMembers : CompletionData.StringMembers; } }
        CItem[] DArray { get { return IsJava ? CompletionData.JavaArrayMembers : CompletionData.ArrayMembers; } }
        CItem[] DRandom { get { return IsJava ? CompletionData.JavaRandomMembers : CompletionData.RandomMembers; } }
        string[] BaseTypeNames
        {
            get
            {
                return IsJava ? new[] { "int", "double", "char", "boolean", "String", "var", "void", "Random", "Scanner" }
                              : new[] { "int", "double", "char", "string", "bool", "var", "void", "Random" };
            }
        }

        /// <summary>Same text with comments and string contents blanked out (same length), so brace scanning is reliable.</summary>
        static string Blanked(string text)
        {
            var o = text.ToCharArray();
            int n = o.Length, i = 0;
            Action<int> blank = k => { if (o[k] != '\n') o[k] = ' '; };
            while (i < n)
            {
                char c = o[i];
                if (c == '/' && i + 1 < n && o[i + 1] == '/') { while (i < n && o[i] != '\n') { blank(i); i++; } }
                else if (c == '/' && i + 1 < n && o[i + 1] == '*')
                {
                    while (i < n && !(o[i] == '*' && i + 1 < n && o[i + 1] == '/')) { blank(i); i++; }
                    if (i < n) { blank(i); i++; }
                    if (i < n) { blank(i); i++; }
                }
                else if (c == '"')
                {
                    i++;
                    while (i < n && o[i] != '"' && o[i] != '\n') { if (o[i] == '\\') { blank(i); i++; } if (i < n) blank(i); i++; }
                    i++;
                }
                else i++;
            }
            return new string(o);
        }

        static List<ClassInfo> ClassInfos(string clean)
        {
            var outp = new List<ClassInfo>();
            foreach (Match m in Regex.Matches(clean, @"\bclass\s+([A-Za-z_][A-Za-z_0-9]*)[^{]*\{"))
            {
                int open = m.Index + m.Length, depth = 1, i = open;
                while (i < clean.Length && depth > 0)
                {
                    char c = clean[i];
                    if (c == '{') depth++; else if (c == '}') depth--;
                    i++;
                }
                outp.Add(new ClassInfo { Name = m.Groups[1].Value, Start = open, End = Math.Max(open, i - 1) });
            }
            return outp;
        }

        List<Member> MembersOf(ClassInfo info, string clean)
        {
            var res = new List<Member>();
            int i = info.Start, end = info.End;
            var head = new StringBuilder();
            char[] ws = { ' ', '\n', '\t', '\r' };
            Action<string> analyze = raw =>
            {
                string h = raw.Trim();
                if (h.Length == 0) return;
                int paren = h.IndexOf('(');
                if (paren >= 0)
                {
                    var words = h.Substring(0, paren).Split(ws, StringSplitOptions.RemoveEmptyEntries);
                    if (words.Length < 2) return;     // constructor
                    string name = words[words.Length - 1], type = words[words.Length - 2];
                    var mods = new HashSet<string>(words.Take(words.Length - 2));
                    string prms = "";
                    int close = h.LastIndexOf(')');
                    if (close > paren) prms = h.Substring(paren + 1, close - paren - 1);
                    res.Add(new Member { Name = name, Type = type, Detail = "(" + prms + ") → " + type, IsStatic = mods.Contains("static"),
                        IsPublic = IsJava ? !mods.Contains("private") : mods.Contains("public"), IsMethod = true });
                }
                else
                {
                    var words = h.Split(ws, StringSplitOptions.RemoveEmptyEntries);
                    if (words.Length < 2) return;
                    string name = words[words.Length - 1], type = words[words.Length - 2];
                    var mods = new HashSet<string>(words.Take(words.Length - 2));
                    res.Add(new Member { Name = name, Type = type, Detail = type, IsStatic = mods.Contains("static") || mods.Contains("const"),
                        IsPublic = IsJava ? !mods.Contains("private") : mods.Contains("public"), IsMethod = false });
                }
            };
            while (i < end)
            {
                char c = clean[i];
                if (c == '{')
                {
                    analyze(head.ToString()); head.Clear();
                    int d = 1; i++;
                    while (i < end && d > 0) { char ch = clean[i]; if (ch == '{') d++; else if (ch == '}') d--; i++; }
                    continue;
                }
                if (c == ';') { analyze(head.ToString()); head.Clear(); i++; continue; }
                if (c == '=')
                {
                    analyze(head.ToString()); head.Clear();
                    int d = 0; i++;
                    while (i < end)
                    {
                        char ch = clean[i];
                        if (ch == '{' || ch == '(' || ch == '[') d++; else if (ch == '}' || ch == ')' || ch == ']') d--;
                        else if (ch == ';' && d <= 0) break;
                        i++;
                    }
                    i++;
                    continue;
                }
                head.Append(c);
                i++;
            }
            return res;
        }

        List<CItem> Candidates(string text, int wStart, bool afterDot)
        {
            string clean = Blanked(text);
            var infos = ClassInfos(clean);
            var classNames = infos.Select(x => x.Name).ToList();
            var enclosing = infos.FirstOrDefault(x => wStart >= x.Start && wStart < x.End);

            Func<ClassInfo, bool, bool, List<CItem>> memberItems = (info, wantStatic, includePrivate) =>
                MembersOf(info, clean).Where(m => m.IsStatic == wantStatic && (includePrivate || m.IsPublic))
                    .Select(m => new CItem(m.Name, m.IsMethod ? CKind.Method : CKind.Property, m.Detail)).ToList();

            if (afterDot)
            {
                int s = wStart - 1, end = s;
                while (s > 0 && IsIdentChar(text[s - 1])) s--;
                string owner = text.Substring(s, end - s);
                if (owner.Length == 0) return DString.Concat(DArray).ToList();
                if (owner == "this" && enclosing != null) return memberItems(enclosing, false, true);
                var declared = DeclaredType(owner, text, classNames);
                if (declared == null)
                {
                    var info = infos.FirstOrDefault(x => x.Name == owner);
                    if (info != null) return memberItems(info, true, enclosing != null && enclosing.Name == owner);
                    CItem[] st;
                    if (DStatic.TryGetValue(owner, out st)) return st.ToList();
                    return DString.Concat(DArray).ToList();
                }
                var t = declared;
                if (t.Rank > 0) return DArray.ToList();
                if (t.Name == "string" || t.Name == "String") return DString.ToList();
                if (t.Name == "Random") return DRandom.ToList();
                if (t.Name == "Scanner") return CompletionData.JavaScannerMembers.ToList();
                if (t.Name == "var") return DString.Concat(DArray).ToList();
                var ci = infos.FirstOrDefault(x => x.Name == t.Name);
                if (ci != null) return memberItems(ci, false, enclosing != null && enclosing.Name == t.Name);
                return CompletionData.OtherMembers.ToList();
            }

            var outp = new List<CItem>();
            outp.Add(new CItem("cw", CKind.Snippet, IsJava ? "System.out.println();" : "Console.WriteLine();"));
            outp.Add(new CItem("cr", CKind.Snippet, IsJava ? "sc.nextLine();" : "Console.ReadLine();"));
            if (IsJava) outp.Add(new CItem("sout", CKind.Snippet, "System.out.println();"));
            outp.AddRange(DClasses.Select(x => new CItem(x, CKind.Class, "class")));
            outp.AddRange(DTypes.Select(x => new CItem(x, CKind.Type, "type")));
            outp.AddRange(DKeywords.Select(x => new CItem(x, CKind.Keyword, "keyword")));
            var seen = new HashSet<string>(outp.Select(x => x.Text));
            foreach (var n in classNames) if (seen.Add(n)) outp.Add(new CItem(n, CKind.Class, "class"));
            if (enclosing != null)
                foreach (var m in MembersOf(enclosing, clean))
                    if (seen.Add(m.Name)) outp.Add(new CItem(m.Name, m.IsMethod ? CKind.Method : CKind.Property, m.Detail));
            // local variables and parameters declared in the file
            string typeAlt = string.Join("|", BaseTypeNames.Concat(classNames).Select(Regex.Escape));
            foreach (Match m in Regex.Matches(text, @"\b(?:" + typeAlt + @")(?:\[,?\])?\s+([A-Za-z_][A-Za-z_0-9]*)\s*(\()?"))
            {
                var g = m.Groups[1];
                if (wStart >= g.Index && wStart < g.Index + g.Length + 1) continue;
                string name = g.Value;
                if (!seen.Add(name)) continue;
                bool isMethod = m.Groups[2].Success;
                outp.Add(new CItem(name, isMethod ? CKind.Method : CKind.Variable, isMethod ? "function" : "variable"));
            }
            return outp.OrderBy(x => x.Text.ToLowerInvariant(), StringComparer.Ordinal).ToList();
        }

        TypeInfo2 DeclaredType(string name, string text, List<string> classes)
        {
            string alt = string.Join("|", BaseTypeNames.Concat(classes).Select(Regex.Escape));
            var m = Regex.Match(text, @"\b(" + alt + @")(\[,?\])?\s+" + Regex.Escape(name) + @"\b(\s*=\s*([^;]*))?");
            if (!m.Success) return null;
            string t = m.Groups[1].Value;
            int rank = 0;
            if (m.Groups[2].Success) rank = m.Groups[2].Value.Contains(",") ? 2 : 1;
            if (t == "var" && m.Groups[4].Success)
            {
                string init = m.Groups[4].Value.Trim(' ', '\t');
                if (init.StartsWith("\"") || init.StartsWith("$\"")) t = "string";
                else
                {
                    var nm = Regex.Match(init, @"^new\s+([A-Za-z_][A-Za-z_0-9]*)\s*([(\[])");
                    if (nm.Success)
                    {
                        t = nm.Groups[1].Value;
                        if (nm.Groups[2].Value == "[") rank = init.Contains(",") ? 2 : 1;
                    }
                }
            }
            return new TypeInfo2 { Name = t, Rank = rank };
        }
    }
}
