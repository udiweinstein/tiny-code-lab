using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Source-to-source translation between the C# and Java spellings of the teaching subset.
// The interpreter only understands C#; Java code is translated to C# (keeping every line
// where it was, so error line numbers stay correct) before it runs.
namespace TinyCodeLab.Interp
{
    public enum Language { CSharp, Java }

    public sealed class TranslationResult
    {
        public string Code;
        public List<string> Warnings;
    }

    public static class Translate
    {
        /// <summary>forExecution: the result is only fed to the interpreter (never shown), so names can stay as written.</summary>
        public static TranslationResult Code(string source, Language from, Language to, bool forExecution = false)
        {
            if (from == to) return new TranslationResult { Code = source, Warnings = new List<string>() };
            var t = new Translator(source, from) { ForExecution = forExecution };
            return from == Language.CSharp ? t.CsToJava(false) : t.JavaToCs();
        }
    }

    enum RK { Ident, Number, String, Char, Interp, Op }

    sealed class RTok
    {
        public string Text; public RK Kind; public string Lead;
        public RTok(string text, RK kind, string lead) { Text = text; Kind = kind; Lead = lead; }
        public RTok Clone() { return new RTok(Text, Kind, Lead); }
    }

    sealed class TInfo
    {
        public string Name; public int Rank;
        public TInfo(string n, int r) { Name = n; Rank = r; }
    }

    sealed partial class Translator
    {
        static bool IsDig(char c) { return c >= '0' && c <= '9'; }

        public static List<RTok> RawTokenize(string src, out string tail)
        {
            var s = src;
            int i = 0;
            var toks = new List<RTok>();
            var lead = new StringBuilder();
            Func<char, bool> idStart = c => c == '_' || char.IsLetter(c);
            Func<char, bool> idPart = c => c == '_' || char.IsLetter(c) || char.IsDigit(c);
            var twoOps = new HashSet<string> { "++", "--", "+=", "-=", "*=", "/=", "%=", "==", "!=", "<=", ">=", "&&", "||", "=>", "->", "::", "<<", ">>" };
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\n' || c == '\r') { lead.Append(c); i++; continue; }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
                {
                    while (i < s.Length && s[i] != '\n') { lead.Append(s[i]); i++; }
                    continue;
                }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
                {
                    lead.Append("/*"); i += 2;
                    while (i < s.Length)
                    {
                        if (s[i] == '*' && i + 1 < s.Length && s[i + 1] == '/') { lead.Append("*/"); i += 2; break; }
                        lead.Append(s[i]); i++;
                    }
                    continue;
                }
                int start = i;
                Action<RK> push = kind =>
                {
                    toks.Add(new RTok(s.Substring(start, i - start), kind, lead.ToString()));
                    lead.Clear();
                };
                int j = i;
                bool interp = false, verbatim = false;
                while (j < s.Length && (s[j] == '$' || s[j] == '@'))
                {
                    if (s[j] == '$') interp = true; else verbatim = true;
                    j++;
                }
                if (j < s.Length && s[j] == '"' && j - i <= 2)
                {
                    i = j + 1;
                    if (verbatim)
                    {
                        while (i < s.Length)
                        {
                            if (s[i] == '"') { if (i + 1 < s.Length && s[i + 1] == '"') { i += 2; continue; } i++; break; }
                            i++;
                        }
                    }
                    else if (interp)
                    {
                        while (i < s.Length && s[i] != '"')
                        {
                            if (s[i] == '\\') { i += 2; continue; }
                            if (s[i] == '{')
                            {
                                if (i + 1 < s.Length && s[i + 1] == '{') { i += 2; continue; }
                                i++;
                                while (i < s.Length && s[i] != '}')
                                {
                                    if (s[i] == '"') { i++; while (i < s.Length && s[i] != '"') { if (s[i] == '\\') i++; i++; } }
                                    i++;
                                }
                            }
                            i++;
                        }
                        i++;
                    }
                    else
                    {
                        while (i < s.Length && s[i] != '"' && s[i] != '\n') { if (s[i] == '\\') i++; i++; }
                        i++;
                    }
                    i = Math.Min(i, s.Length);
                    push(interp ? RK.Interp : RK.String);
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < s.Length && s[i] != '\'' && s[i] != '\n') { if (s[i] == '\\') i++; i++; }
                    i = Math.Min(i + 1, s.Length);
                    push(RK.Char);
                    continue;
                }
                if (IsDig(c))
                {
                    while (i < s.Length && (IsDig(s[i]) || s[i] == '_')) i++;
                    if (i + 1 < s.Length && s[i] == '.' && IsDig(s[i + 1])) { i++; while (i < s.Length && IsDig(s[i])) i++; }
                    if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
                    {
                        int k = i + 1;
                        if (k < s.Length && (s[k] == '+' || s[k] == '-')) k++;
                        if (k < s.Length && IsDig(s[k])) { i = k; while (i < s.Length && IsDig(s[i])) i++; }
                    }
                    while (i < s.Length && "fFdDlLmM".IndexOf(s[i]) >= 0) i++;
                    push(RK.Number);
                    continue;
                }
                if (idStart(c))
                {
                    while (i < s.Length && idPart(s[i])) i++;
                    push(RK.Ident);
                    continue;
                }
                if (i + 1 < s.Length && twoOps.Contains(s.Substring(i, 2)))
                {
                    i += 2;
                    push(RK.Op);
                    continue;
                }
                i++;
                push(RK.Op);
            }
            tail = lead.ToString();
            return toks;
        }

        List<RTok> toks;
        string tail;
        readonly Language from;
        public List<string> Warnings = new List<string>();
        List<int> lineOf = new List<int>();

        public Dictionary<string, TInfo> VarType = new Dictionary<string, TInfo>();
        public HashSet<string> MethodNames = new HashSet<string>();
        public Dictionary<string, TInfo> MethodRet = new Dictionary<string, TInfo>();
        public HashSet<string> ClassNames = new HashSet<string>();
        HashSet<string> scannerNames = new HashSet<string>();

        List<RTok> outp = new List<RTok>();
        string carry = "";
        public bool ForExecution;
        bool forceSpace, forceNoSpace;
        bool needScanner, needRandom;

        public Translator(string source, Language from)
        {
            toks = RawTokenize(source, out tail);
            this.from = from;
            int ln = 1;
            foreach (var t in toks) { ln += t.Lead.Count(ch => ch == '\n'); lineOf.Add(ln); }
            ScanSymbols();
        }

        // ---------- helpers ----------

        string Txt(int i) { return i >= 0 && i < toks.Count ? toks[i].Text : ""; }
        bool IsIdent(int i) { return i >= 0 && i < toks.Count && toks[i].Kind == RK.Ident; }
        string LastText() { return outp.Count == 0 ? null : outp[outp.Count - 1].Text; }

        int MatchClose(int i)
        {
            string open = Txt(i);
            string close = open == "(" ? ")" : open == "[" ? "]" : "}";
            int d = 0;
            for (int k = i; k < toks.Count; k++)
            {
                if (toks[k].Kind == RK.Op)
                {
                    if (toks[k].Text == open) d++;
                    else if (toks[k].Text == close) { d--; if (d == 0) return k; }
                }
            }
            return toks.Count - 1;
        }

        static bool IsOpen(string t) { return t == "(" || t == "[" || t == "{"; }
        static bool IsCloseB(string t) { return t == ")" || t == "]" || t == "}"; }

        /// <summary>Splits the argument list that starts at the "(" at open; ranges (start, endExclusive) and the index of ")".</summary>
        List<int[]> SplitArgs(int open, out int closeIdx)
        {
            int close = MatchClose(open);
            closeIdx = close;
            var args = new List<int[]>();
            if (close == open + 1) return args;
            int d = 0, start = open + 1;
            for (int k = open + 1; k < close; k++)
            {
                var t = toks[k];
                if (t.Kind == RK.Op)
                {
                    if (IsOpen(t.Text)) d++;
                    else if (IsCloseB(t.Text)) d--;
                    else if (t.Text == "," && d == 0) { args.Add(new[] { start, k }); start = k + 1; }
                }
            }
            args.Add(new[] { start, close });
            return args;
        }

        void Warn(int i, string msg)
        {
            int line = i >= 0 && i < lineOf.Count ? lineOf[i] : 0;
            string w = "שורה " + line + ": " + msg;
            if (!Warnings.Contains(w)) Warnings.Add(w);
        }

        void CarryAdd(string lead)
        {
            string l = lead.TrimEnd(' ', '\t');
            if (l.Contains("\n") || l.Contains("/")) carry += l;
        }

        string ApplyCarry(string lead)
        {
            string l = lead;
            if (forceSpace) { forceSpace = false; if (l.Length == 0) l = " "; }
            if (forceNoSpace) { forceNoSpace = false; if (!l.Contains("\n")) l = ""; }
            if (carry.Length == 0) return l;
            string r = carry + l;
            carry = "";
            return r;
        }

        void Copy(int i) { var t = toks[i].Clone(); t.Lead = ApplyCarry(t.Lead); outp.Add(t); }
        void Drop(int i) { CarryAdd(toks[i].Lead); }
        void Emit(string text, RK kind = RK.Ident, string lead = "") { outp.Add(new RTok(text, kind, ApplyCarry(lead))); }
        void EmitAt(int i, string text, RK kind = RK.Ident) { outp.Add(new RTok(text, kind, ApplyCarry(toks[i].Lead))); }

        static string LowerFirst(string s) { return s.Length == 0 ? s : s.Substring(0, 1).ToLowerInvariant() + s.Substring(1); }
        static string UpperFirst(string s) { return s.Length == 0 ? s : s.Substring(0, 1).ToUpperInvariant() + s.Substring(1); }

        // ---------- symbol scan ----------

        HashSet<string> TypeWords()
        {
            var w = from == Language.CSharp
                ? new HashSet<string> { "int", "double", "char", "string", "bool", "var", "void", "Random" }
                : new HashSet<string> { "int", "double", "char", "String", "boolean", "var", "void", "Random", "Scanner" };
            foreach (var c in ClassNames) w.Add(c);
            return w;
        }

        static string NormType(string n) { return n == "String" ? "string" : n == "boolean" ? "bool" : n; }

        void ScanSymbols()
        {
            for (int i = 0; i < toks.Count; i++)
                if (toks[i].Text == "class" && IsIdent(i + 1)) ClassNames.Add(toks[i + 1].Text);
            var tw = TypeWords();
            var keywordsNotTypes = new HashSet<string> { "return", "new", "else", "case", "in", "throw" };
            int idx = 0;
            while (idx < toks.Count)
            {
                var t = toks[idx];
                if (!(t.Kind == RK.Ident && tw.Contains(t.Text) && !keywordsNotTypes.Contains(t.Text) && Txt(idx - 1) != "." && Txt(idx - 1) != "new")) { idx++; continue; }
                int j = idx + 1;
                int rank = 0;
                if (from == Language.CSharp)
                {
                    if (Txt(j) == "[" && Txt(j + 1) == "]") { rank = 1; j += 2; }
                    else if (Txt(j) == "[" && Txt(j + 1) == "," && Txt(j + 2) == "]") { rank = 2; j += 3; }
                }
                else
                {
                    if (Txt(j) == "[" && Txt(j + 1) == "]")
                    {
                        rank = 1; j += 2;
                        if (Txt(j) == "[" && Txt(j + 1) == "]") { rank = 2; j += 2; }
                    }
                }
                if (!(IsIdent(j) && Txt(j) != "in" && Txt(j) != "new")) { idx++; continue; }
                string name = toks[j].Text;
                string follow = Txt(j + 1);
                if (follow == "(")
                {
                    if (!(t.Text == "void" || t.Text == "return") || t.Text == "void")
                    {
                        MethodNames.Add(name);
                        MethodRet[name] = new TInfo(NormType(t.Text), rank);
                    }
                }
                else if (follow == "=" || follow == ";" || follow == "," || follow == ")" || follow == ":" || follow == "in")
                {
                    string type = NormType(t.Text);
                    int r = rank;
                    if (type == "var" && follow == "=")
                    {
                        int k = j + 2;
                        if (k >= 0 && k < toks.Count)
                        {
                            if (toks[k].Kind == RK.String || toks[k].Kind == RK.Interp) type = "string";
                            else if (Txt(k) == "new" && IsIdent(k + 1))
                            {
                                type = NormType(toks[k + 1].Text);
                                if (Txt(k + 2) == "[")
                                {
                                    int close = MatchClose(k + 2);
                                    int dims = 1;
                                    if (from == Language.CSharp)
                                    {
                                        bool hasComma = false;
                                        for (int q = k + 3; q < Math.Max(k + 3, close); q++) if (toks[q].Text == ",") { hasComma = true; break; }
                                        if (hasComma || Txt(k + 3) == ",") dims = 2;
                                    }
                                    else if (Txt(close + 1) == "[") dims = 2;
                                    r = dims;
                                }
                            }
                        }
                    }
                    if (!VarType.ContainsKey(name)) VarType[name] = new TInfo(type, r);
                    if (type == "Scanner") scannerNames.Add(name);
                }
                idx = j + 1;
            }
        }

        // ---------- kinds of expressions ----------

        static readonly HashSet<string> StringMethods = new HashSet<string> {
            "ToUpper", "ToLower", "Trim", "Substring", "ToString", "ReadLine", "Replace",
            "toUpperCase", "toLowerCase", "trim", "substring", "toString", "nextLine", "next", "replace", "valueOf", "format" };

        /// <summary>What kind of thing is the expression that ends right before token dot?</summary>
        TInfo OwnerKind(int dot)
        {
            int p = dot - 1;
            if (p < 0) return null;
            var t = toks[p];
            if (t.Kind == RK.String || t.Kind == RK.Interp) return new TInfo("string", 0);
            if (t.Kind == RK.Ident) { TInfo v; return VarType.TryGetValue(t.Text, out v) ? v : null; }
            if (t.Text == "]")
            {
                int d = 0, k = p;
                while (k >= 0)
                {
                    if (toks[k].Text == "]") d++; else if (toks[k].Text == "[") { d--; if (d == 0) break; }
                    k--;
                }
                TInfo v;
                if (k > 0 && IsIdent(k - 1) && VarType.TryGetValue(toks[k - 1].Text, out v))
                {
                    if (v.Rank == 1) return new TInfo(v.Name, 0);
                    if (v.Rank == 2) return new TInfo(v.Name, 1);
                }
                return null;
            }
            if (t.Text == ")")
            {
                int d = 0, k = p;
                while (k >= 0)
                {
                    if (toks[k].Text == ")") d++; else if (toks[k].Text == "(") { d--; if (d == 0) break; }
                    k--;
                }
                if (k > 0 && IsIdent(k - 1))
                {
                    string name = toks[k - 1].Text;
                    TInfo r;
                    if (MethodRet.TryGetValue(name, out r) && IsIdent(k - 1) && Txt(k - 2) != ".") return r;
                    if (StringMethods.Contains(name)) return new TInfo("string", 0);
                }
            }
            return null;
        }

        // ---------- output ----------

        TranslationResult Finish(string prefix = "")
        {
            var sb = new StringBuilder(prefix);
            foreach (var t in outp) sb.Append(t.Lead).Append(t.Text);
            sb.Append(carry).Append(tail);
            return new TranslationResult { Code = sb.ToString(), Warnings = Warnings };
        }

        static readonly HashSet<string> MemberModifiers = new HashSet<string> {
            "static", "const", "readonly", "override", "final", "abstract", "virtual", "sealed",
            "public", "private", "protected", "internal", "async", "extern" };
        static readonly HashSet<string> AccessWords = new HashSet<string> { "public", "private", "protected", "internal" };

        /// <summary>True when token i begins a class member (field, method, constructor) that has no access modifier.</summary>
        bool MemberWithoutAccess(int i)
        {
            if (!IsIdent(i)) return false;
            string p = Txt(i - 1);
            if (!(i == 0 || p == "{" || p == "}" || p == ";" || (i >= 2 && Txt(i - 2) == "@"))) return false;
            int j = i;
            while (IsIdent(j) && MemberModifiers.Contains(Txt(j)))
            {
                if (AccessWords.Contains(Txt(j))) return false;
                j++;
            }
            return Txt(j) != "class" && Txt(j) != "using" && IsIdent(j);
        }

        bool IsScannerDeclaration(int i)
        {
            int j = i;
            while (Txt(j) == "public" || Txt(j) == "private" || Txt(j) == "protected" || Txt(j) == "static" || Txt(j) == "final") j++;
            return Txt(j) == "Scanner" && IsIdent(j + 1) && Txt(j + 2) == "=" && Txt(j + 3) == "new" && Txt(j + 4) == "Scanner";
        }

        bool IsSwitchBrace(int i)
        {
            if (Txt(i - 1) != ")") return false;
            int d = 0, k = i - 1;
            while (k >= 0)
            {
                if (toks[k].Text == ")") d++; else if (toks[k].Text == "(") { d--; if (d == 0) break; }
                k--;
            }
            return k > 0 && Txt(k - 1) == "switch";
        }

        bool IsClassBrace(int i)
        {
            int j = i - 1;
            while (j >= 0 && toks[j].Text != "{" && toks[j].Text != "}" && toks[j].Text != ";")
            {
                if (toks[j].Text == "class") return true;
                j--;
            }
            return false;
        }

        int OpenerIndex(int k)
        {
            string close = outp[k].Text;
            string open = close == ")" ? "(" : close == "]" ? "[" : "{";
            int d = 0, j = k;
            while (j >= 0)
            {
                if (outp[j].Kind == RK.Op)
                {
                    if (outp[j].Text == close) d++; else if (outp[j].Text == open) { d--; if (d == 0) return j; }
                }
                j--;
            }
            return 0;
        }

        /// <summary>Start (index in out) of the postfix expression that ends at out[last].</summary>
        int ReceiverStart(int last)
        {
            int k = last;
            while (k >= 0)
            {
                if (outp[k].Text == ")" || outp[k].Text == "]")
                {
                    k = OpenerIndex(k);
                    k--;
                    if (k < 0) return 0;
                    if (outp[k].Text == ")" || outp[k].Text == "]") continue;
                }
                if (k - 2 >= 0 && outp[k - 1].Text == ".") { k -= 2; continue; }
                return k;
            }
            return 0;
        }

        // ---------- format strings ----------

        /// <summary>C# composite format ("{0} {1:F2}") -> Java printf format. null when it cannot be converted.</summary>
        string CsFormatToJava(string raw, bool newline)
        {
            if (!(raw.StartsWith("\"") && raw.EndsWith("\"") && raw.Length >= 2)) return null;
            string body = raw.Substring(1, raw.Length - 2);
            var o = new StringBuilder();
            int i = 0, nextIndex = 0;
            while (i < body.Length)
            {
                char c = body[i];
                if (c == '\\') { o.Append(c); if (i + 1 < body.Length) o.Append(body[i + 1]); i += 2; continue; }
                if (c == '%') { o.Append("%%"); i++; continue; }
                if (c == '{')
                {
                    if (i + 1 < body.Length && body[i + 1] == '{') { o.Append('{'); i += 2; continue; }
                    int close = body.IndexOf('}', i);
                    if (close < 0) return null;
                    string inner = body.Substring(i + 1, close - i - 1);
                    string spec = null;
                    int ci = inner.IndexOf(':');
                    if (ci >= 0) { spec = inner.Substring(ci + 1); inner = inner.Substring(0, ci); }
                    string width = "";
                    ci = inner.IndexOf(',');
                    if (ci >= 0) { width = inner.Substring(ci + 1).Trim(' ', '\t'); inner = inner.Substring(0, ci); }
                    int idx;
                    if (!int.TryParse(inner.Trim(' ', '\t'), out idx) || idx != nextIndex) return null;
                    nextIndex++;
                    string conv = "s", prec = "", flags = "";
                    if (!string.IsNullOrEmpty(spec))
                    {
                        string k = spec.Substring(0, 1).ToUpperInvariant();
                        string n = spec.Substring(1);
                        switch (k)
                        {
                            case "F": conv = "f"; prec = "." + (n.Length == 0 ? "2" : n); break;
                            case "N": conv = "f"; prec = "." + (n.Length == 0 ? "2" : n); flags = ","; break;
                            case "D":
                                conv = "d";
                                int w;
                                if (int.TryParse(n, out w) && w > 0) { flags = "0"; width = width.Length == 0 ? w.ToString() : width; }
                                break;
                        }
                    }
                    string spec2 = "%" + flags;
                    if (width.StartsWith("-")) spec2 = "%-" + flags + width.Substring(1); else spec2 += width;
                    o.Append(spec2 + prec + conv);
                    i = close + 1;
                    continue;
                }
                if (c == '}') { if (i + 1 < body.Length && body[i + 1] == '}') { o.Append('}'); i += 2; continue; } }
                o.Append(c);
                i++;
            }
            if (newline) o.Append("%n");
            return "\"" + o + "\"";
        }

        /// <summary>Java printf format -> C# composite format. null when it cannot be converted.</summary>
        string JavaFormatToCs(string raw)
        {
            if (!(raw.StartsWith("\"") && raw.EndsWith("\"") && raw.Length >= 2)) return null;
            string body = raw.Substring(1, raw.Length - 2);
            var o = new StringBuilder();
            int i = 0, idx = 0;
            while (i < body.Length)
            {
                char c = body[i];
                if (c == '\\') { o.Append(c); if (i + 1 < body.Length) o.Append(body[i + 1]); i += 2; continue; }
                if (c == '{') { o.Append("{{"); i++; continue; }
                if (c == '}') { o.Append("}}"); i++; continue; }
                if (c == '%')
                {
                    int j = i + 1;
                    var flags = new StringBuilder();
                    while (j < body.Length && "-0+, #".IndexOf(body[j]) >= 0) { flags.Append(body[j]); j++; }
                    var width = new StringBuilder();
                    while (j < body.Length && char.IsDigit(body[j])) { width.Append(body[j]); j++; }
                    var prec = new StringBuilder();
                    if (j < body.Length && body[j] == '.') { j++; while (j < body.Length && char.IsDigit(body[j])) { prec.Append(body[j]); j++; } }
                    if (j >= body.Length) return null;
                    char conv = body[j];
                    i = j + 1;
                    switch (conv)
                    {
                        case 'n': o.Append("\\n"); break;
                        case '%': o.Append('%'); break;
                        case 'd': case 's': case 'c': case 'b': case 'f':
                        {
                            string w = width.ToString();
                            string fl = flags.ToString();
                            if (fl.Contains("-") && w.Length > 0) w = "-" + w;
                            string spec = "";
                            if (conv == 'f') spec = (fl.Contains(",") ? "N" : "F") + (prec.Length == 0 ? "6" : prec.ToString());
                            else if (conv == 'd')
                            {
                                if (fl.Contains(",")) spec = "N0";
                                else if (fl.Contains("0") && width.Length > 0) { spec = "D" + width; w = ""; }
                            }
                            o.Append("{" + idx + (w.Length == 0 ? "" : "," + w) + (spec.Length == 0 ? "" : ":" + spec) + "}");
                            idx++;
                            break;
                        }
                        default: return null;
                    }
                    continue;
                }
                o.Append(c);
                i++;
            }
            return "\"" + o + "\"";
        }
    }
}
