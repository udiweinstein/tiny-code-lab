using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TinyCodeLab.Interp
{
    sealed partial class Translator
    {
        static readonly Dictionary<string, string> CsMember = new Dictionary<string, string> {
            { "ToUpper", "toUpperCase" }, { "ToLower", "toLowerCase" }, { "Trim", "trim" }, { "Substring", "substring" }, { "IndexOf", "indexOf" },
            { "LastIndexOf", "lastIndexOf" }, { "Contains", "contains" }, { "StartsWith", "startsWith" }, { "EndsWith", "endsWith" },
            { "Replace", "replace" }, { "Equals", "equals" }, { "Split", "split" }, { "ToString", "toString" }, { "Next", "nextInt" }, { "NextDouble", "nextDouble" },
        };
        static readonly Dictionary<string, string> CsQualified = new Dictionary<string, string> {
            { "int.Parse", "Integer.parseInt" }, { "double.Parse", "Double.parseDouble" }, { "int.MaxValue", "Integer.MAX_VALUE" },
            { "int.MinValue", "Integer.MIN_VALUE" }, { "double.MaxValue", "Double.MAX_VALUE" }, { "double.MinValue", "Double.MIN_VALUE" },
            { "Convert.ToInt32", "Integer.parseInt" }, { "Convert.ToDouble", "Double.parseDouble" }, { "Convert.ToString", "String.valueOf" },
            { "char.IsDigit", "Character.isDigit" }, { "char.IsLetter", "Character.isLetter" }, { "char.IsUpper", "Character.isUpperCase" },
            { "char.IsLower", "Character.isLowerCase" }, { "char.IsWhiteSpace", "Character.isWhitespace" },
            { "char.ToUpper", "Character.toUpperCase" }, { "char.ToLower", "Character.toLowerCase" }, { "string.Join", "String.join" },
            { "Math.Abs", "Math.abs" }, { "Math.Max", "Math.max" }, { "Math.Min", "Math.min" }, { "Math.Pow", "Math.pow" }, { "Math.Sqrt", "Math.sqrt" },
            { "Math.Floor", "Math.floor" }, { "Math.Ceiling", "Math.ceil" }, { "Math.Round", "Math.round" }, { "Math.Sign", "Math.signum" },
            { "Math.Sin", "Math.sin" }, { "Math.Cos", "Math.cos" }, { "Math.Tan", "Math.tan" }, { "Math.Log", "Math.log" }, { "Math.Log10", "Math.log10" },
            { "Math.Exp", "Math.exp" }, { "Math.Cbrt", "Math.cbrt" }, { "Math.Asin", "Math.asin" }, { "Math.Acos", "Math.acos" }, { "Math.Atan", "Math.atan" },
            { "Math.Atan2", "Math.atan2" }, { "Math.PI", "Math.PI" }, { "Math.E", "Math.E" }, { "Environment.Exit", "System.exit" },
        };
        static readonly Dictionary<string, string> CsWarnQualified = new Dictionary<string, string> {
            { "Math.Clamp", "Math.Clamp אין ל-Java מקבילה פשוטה (בדוק ידנית)" }, { "Math.Truncate", "Math.Truncate אין ל-Java מקבילה פשוטה" },
            { "Math.Log2", "Math.Log2 אין ל-Java מקבילה פשוטה" }, { "string.IsNullOrEmpty", "string.IsNullOrEmpty: כתוב בדיקה ידנית (s == null || s.isEmpty())" },
            { "int.TryParse", "int.TryParse אין ל-Java מקבילה" }, { "Console.Clear", "Console.Clear אין ל-Java מקבילה" },
            { "Console.ReadKey", "Console.ReadKey אין ל-Java מקבילה" }, { "Random.Shared", "Random.Shared אין ל-Java; צור Random עם new Random()" },
        };

        string JsStringFromVerbatim(string raw, int i)
        {
            string body = raw;
            if (body.StartsWith("$")) body = body.Substring(1);
            body = body.Substring(2);           // @"
            body = body.Substring(0, body.Length - 1);
            if (body.Contains("\n")) Warn(i, "מחרוזת @\"...\" מרובת שורות הומרה בצורה חלקית");
            string esc = body.Replace("\\", "\\\\").Replace("\"\"", "\\\"").Replace("\n", "\\n");
            return "\"" + esc + "\"";
        }

        string ConvertInterp(string raw, int i)
        {
            var s = raw.Substring(2);           // $"
            if (s.Length > 0) s = s.Substring(0, s.Length - 1);
            var pieces = new List<string>();
            var text = new StringBuilder();
            int k = 0;
            Action flushText = () => { if (text.Length > 0) { pieces.Add("\"" + text + "\""); text.Clear(); } };
            while (k < s.Length)
            {
                char c = s[k];
                if (c == '\\') { text.Append(c); if (k + 1 < s.Length) text.Append(s[k + 1]); k += 2; continue; }
                if (c == '{')
                {
                    if (k + 1 < s.Length && s[k + 1] == '{') { text.Append('{'); k += 2; continue; }
                    var code = new StringBuilder();
                    k++;
                    while (k < s.Length && s[k] != '}')
                    {
                        if (s[k] == '"')
                        {
                            code.Append(s[k]); k++;
                            while (k < s.Length && s[k] != '"') { if (s[k] == '\\') { code.Append(s[k]); k++; } code.Append(s[k]); k++; }
                        }
                        if (k < s.Length) { code.Append(s[k]); k++; }
                    }
                    k++;
                    flushText();
                    string codeS = code.ToString();
                    int depth = 0, colon = -1;
                    for (int n = 0; n < codeS.Length; n++)
                    {
                        char ch = codeS[n];
                        if ("([{".IndexOf(ch) >= 0) depth++; else if (")]}".IndexOf(ch) >= 0) depth--;
                        else if (ch == ':' && depth == 0) { colon = n; break; }
                    }
                    string exprText = colon >= 0 ? codeS.Substring(0, colon) : codeS;
                    string spec = colon >= 0 ? codeS.Substring(colon + 1) : null;
                    string width = "";
                    int d2 = 0;
                    string ec = exprText;
                    for (int n = 0; n < ec.Length; n++)
                    {
                        char ch = ec[n];
                        if ("([{".IndexOf(ch) >= 0) d2++; else if (")]}".IndexOf(ch) >= 0) d2--;
                        else if (ch == ',' && d2 == 0) { width = ec.Substring(n + 1).Trim(' ', '\t'); ec = ec.Substring(0, n); break; }
                    }
                    exprText = ec;
                    string inner = Fragment(exprText);
                    if (spec == null && width.Length == 0)
                    {
                        bool simple = Regex.IsMatch(inner, "^[A-Za-z_][A-Za-z0-9_.]*$");
                        pieces.Add(simple ? inner : "(" + inner + ")");
                    }
                    else
                    {
                        string conv = "s", prec = "", flags = "";
                        if (!string.IsNullOrEmpty(spec))
                        {
                            string kd = spec.Substring(0, 1).ToUpperInvariant(), n = spec.Substring(1);
                            if (kd == "F") { conv = "f"; prec = "." + (n.Length == 0 ? "2" : n); }
                            else if (kd == "N") { conv = "f"; prec = "." + (n.Length == 0 ? "2" : n); flags = ","; }
                            else if (kd == "D") { conv = "d"; int w; if (int.TryParse(n, out w) && w > 0) { flags = "0"; width = w.ToString(); } }
                        }
                        string fmt = "%" + flags + width + prec + conv;
                        pieces.Add("String.format(\"" + fmt + "\", " + inner + ")");
                    }
                    continue;
                }
                if (c == '}') { if (k + 1 < s.Length && s[k + 1] == '}') { text.Append('}'); k += 2; continue; } }
                text.Append(c);
                k++;
            }
            flushText();
            if (pieces.Count == 0) return "\"\"";
            if (!pieces[0].StartsWith("\"")) pieces.Insert(0, "\"\"");
            return string.Join(" + ", pieces);
        }

        /// <summary>Translates a code fragment (an expression from inside an interpolated string).</summary>
        string Fragment(string code)
        {
            var sub = new Translator(code, Language.CSharp);
            foreach (var kv in VarType) sub.VarType[kv.Key] = kv.Value;       // parent wins
            foreach (var m in MethodNames) sub.MethodNames.Add(m);
            foreach (var kv in MethodRet) sub.MethodRet[kv.Key] = kv.Value;
            sub.ClassNames = ClassNames;
            var r = sub.CsToJava(true);
            if (sub.needScanner) needScanner = true;
            if (sub.needRandom) needRandom = true;
            foreach (var w in r.Warnings.Where(w => !Warnings.Contains(w)).ToList()) Warnings.Add(w);
            return r.Code.Trim();
        }

        sealed class CsBrace { public bool IsClass; public int OutIndex; public bool UsesScanner; }

        public TranslationResult CsToJava(bool fragment)
        {
            var stack = new List<CsBrace>();
            var replaceText = new Dictionary<int, string>();
            var commaToBracket = new HashSet<int>();
            var insertBefore = new Dictionary<int, string[]>();
            var inToColon = new HashSet<int>();
            var scannerClasses = new List<int>();
            var thisChain = new List<int>();
            bool pendingChainBrace = false;
            var skip = new HashSet<int>();

            Action markScanner = () =>
            {
                needScanner = true;
                for (int q = stack.Count - 1; q >= 0; q--) if (stack[q].IsClass) { stack[q].UsesScanner = true; break; }
            };
            Func<bool> inClass = () => stack.Count > 0 && stack[stack.Count - 1].IsClass;

            int i = 0;
            while (i < toks.Count)
            {
                if (skip.Contains(i)) { Drop(i); i++; continue; }
                var t = toks[i];
                string text = t.Text;

                string rep;
                if (replaceText.TryGetValue(i, out rep))
                {
                    if (rep == "; }") { EmitAt(i, ";", RK.Op); Emit("}", RK.Op, " "); } else EmitAt(i, rep, t.Kind);
                    i++;
                    continue;
                }
                string[] ins;
                if (insertBefore.TryGetValue(i, out ins))
                    foreach (var w in ins) Emit(w, (w == "." || w == "(" || w == ")") ? RK.Op : RK.Ident, "");

                if (!fragment && inClass() && MemberWithoutAccess(i))
                {
                    Emit("private", RK.Ident, toks[i].Lead);
                    toks[i].Lead = " ";
                }

                if (text == "using" && stack.Count == 0 && !fragment)
                {
                    int j = i;
                    while (j < toks.Count && toks[j].Text != ";") { Drop(j); j++; }
                    if (j < toks.Count) Drop(j);
                    i = j + 1;
                    continue;
                }
                if (text == "namespace") Warn(i, "namespace אין צורך ב-Java (הוסר רק אם תמחק ידנית)");

                // ---- Console / System
                if (text == "Console" && Txt(i + 1) == "." && IsIdent(i + 2))
                {
                    string m = Txt(i + 2);
                    if (m == "WriteLine" || m == "Write")
                    {
                        bool nl = m == "WriteLine";
                        int dummy;
                        var args = SplitArgs(i + 3, out dummy);
                        bool printf = false;
                        string conv;
                        if (args.Count >= 2 && args[0][1] - args[0][0] == 1 && toks[args[0][0]].Kind == RK.String && toks[args[0][0]].Text.Contains("{")
                            && (conv = CsFormatToJava(toks[args[0][0]].Text, nl)) != null)
                        {
                            replaceText[args[0][0]] = conv;
                            printf = true;
                        }
                        else if (args.Count >= 2) Warn(i, "Console." + m + " עם כמה ערכים - בדוק את ההמרה");
                        EmitAt(i, "System"); Emit(".", RK.Op); Emit("out"); Emit(".", RK.Op);
                        Emit(printf ? "printf" : (nl ? "println" : "print"));
                        i += 3;
                        continue;
                    }
                    if (m == "ReadLine")
                    {
                        markScanner();
                        EmitAt(i, "sc"); Emit(".", RK.Op); Emit("nextLine");
                        i += 3;
                        continue;
                    }
                }
                if (text == "string" && Txt(i + 1) == "." && Txt(i + 2) == "Format" && Txt(i + 3) == "(")
                {
                    int dummy;
                    var args = SplitArgs(i + 3, out dummy);
                    string conv;
                    if (args.Count >= 1 && args[0][1] - args[0][0] == 1 && toks[args[0][0]].Kind == RK.String
                        && (conv = CsFormatToJava(toks[args[0][0]].Text, false)) != null)
                        replaceText[args[0][0]] = conv;
                    else Warn(i, "string.Format - בדוק את ההמרה");
                    EmitAt(i, "String"); Emit(".", RK.Op); Emit("format");
                    i += 3;
                    continue;
                }
                if (t.Kind == RK.Ident && Txt(i + 1) == "." && IsIdent(i + 2) && Txt(i - 1) != ".")
                {
                    string key = text + "." + Txt(i + 2);
                    string mapped, w2;
                    if (CsQualified.TryGetValue(key, out mapped))
                    {
                        var parts = mapped.Split('.');
                        EmitAt(i, parts[0]); Emit(".", RK.Op); Emit(parts[1]);
                        i += 3;
                        continue;
                    }
                    if (CsWarnQualified.TryGetValue(key, out w2)) Warn(i, w2);
                }

                // ---- keywords and types
                    if (text == "Program" && t.Kind == RK.Ident && ClassNames.Contains("Program") && !ClassNames.Contains("Main") && !fragment)
                { EmitAt(i, "Main"); i++; continue; }
                else if (text == "class" && t.Kind == RK.Ident && Txt(i + 1) == "Program" && !ClassNames.Contains("Main") && LastText() != "public" && !fragment)
                { EmitAt(i, "public"); Emit("class", RK.Ident, " "); i++; continue; }
                else if (text == "string" && t.Kind == RK.Ident && Txt(i - 1) != ".") { EmitAt(i, "String"); i++; continue; }
                else if (text == "bool" && t.Kind == RK.Ident) { EmitAt(i, "boolean"); i++; continue; }
                else if (text == "readonly") { EmitAt(i, "final"); i++; continue; }
                else if (text == "internal")
                {
                    if (i + 1 < toks.Count && !toks[i + 1].Lead.Contains("\n")) toks[i + 1].Lead = t.Lead; else Drop(i);
                    i++;
                    continue;
                }
                else if (text == "const")
                {
                    if (inClass()) { EmitAt(i, "static"); Emit("final", RK.Ident, " "); } else EmitAt(i, "final");
                    i++;
                    continue;
                }
                else if (text == "Random" && t.Kind == RK.Ident && Txt(i - 1) != ".") { needRandom = true; }
                else if (text == "foreach")
                {
                    if (Txt(i + 1) == "(")
                    {
                        int close = MatchClose(i + 1);
                        int d = 0, j = i + 2;
                        int inIdx = -1;
                        while (j < close)
                        {
                            if (toks[j].Kind == RK.Op) { if (IsOpen(toks[j].Text)) d++; else if (IsCloseB(toks[j].Text)) d--; }
                            if (d == 0 && toks[j].Text == "in" && toks[j].Kind == RK.Ident) { inIdx = j; break; }
                            j++;
                        }
                        if (inIdx >= 0)
                        {
                            inToColon.Add(inIdx);
                            TInfo v;
                            if (close - inIdx == 2 && IsIdent(inIdx + 1) && VarType.TryGetValue(toks[inIdx + 1].Text, out v) && v.Name == "string" && v.Rank == 0)
                                insertBefore[close] = new[] { ".", "toCharArray", "(", ")" };
                        }
                        EmitAt(i, "for");
                        i++;
                        continue;
                    }
                }
                else if (text == "in" && inToColon.Contains(i)) { EmitAt(i, ":", RK.Op); i++; continue; }
                else if (text == "override")
                {
                    int k = outp.Count;
                    while (k > 0 && outp[k - 1].Text != "{" && outp[k - 1].Text != "}" && outp[k - 1].Text != ";") k--;
                    string indent = "";
                    if (k < outp.Count)
                    {
                        string l = outp[k].Lead;
                        int r = l.LastIndexOf('\n');
                        indent = r >= 0 ? l.Substring(r + 1) : l;
                    }
                    string origLead = k < outp.Count ? outp[k].Lead : "";
                    outp.Insert(k, new RTok("@Override", RK.Ident, origLead));
                    if (k + 1 < outp.Count) outp[k + 1].Lead = "\n" + indent;
                    Drop(i);
                    i++;
                    continue;
                }

                // ---- strings
                if (t.Kind == RK.Interp) { EmitAt(i, ConvertInterp(text, i), RK.String); i++; continue; }
                if (t.Kind == RK.String && text.StartsWith("@")) { EmitAt(i, JsStringFromVerbatim(text, i), RK.String); i++; continue; }

                // ---- identifiers after a dot
                if (t.Kind == RK.Ident && Txt(i - 1) == ".")
                {
                    if (text == "Length")
                    {
                        var k = OwnerKind(i - 1);
                        if (k != null && k.Name == "string" && k.Rank == 0) { EmitAt(i, "length"); Emit("(", RK.Op); Emit(")", RK.Op); }
                        else EmitAt(i, "length");
                        i++;
                        continue;
                    }
                    if (text == "GetLength" && Txt(i + 1) == "(" && Txt(i + 3) == ")")
                    {
                        if (Txt(i + 2) == "0") { EmitAt(i, "length"); i += 4; continue; }
                        if (Txt(i + 2) == "1")
                        {
                            string dotLead = "";
                            if (LastText() == ".") { dotLead = outp[outp.Count - 1].Lead; outp.RemoveAt(outp.Count - 1); }
                            Emit("[", RK.Op, dotLead); Emit("0", RK.Number); Emit("]", RK.Op); Emit(".", RK.Op); Emit("length");
                            i += 4;
                            continue;
                        }
                    }
                    if (text == "Substring" && Txt(i + 1) == "(")
                    {
                        int close;
                        var args = SplitArgs(i + 1, out close);
                        if (args.Count == 2)
                        {
                            Func<int[], List<RTok>> raw = r =>
                            {
                                var l = new List<RTok>();
                                for (int q = r[0]; q < r[1]; q++)
                                {
                                    var c2 = toks[q].Clone();
                                    if (q == r[0]) c2.Lead = ""; else if (c2.Lead.Contains("\n")) c2.Lead = " ";
                                    l.Add(c2);
                                }
                                return l;
                            };
                            var a = raw(args[0]); var b = raw(args[1]);
                            EmitAt(i, "substring"); Emit("(", RK.Op);
                            outp.AddRange(a); Emit(",", RK.Op);
                            if (a.Count == 1 && a[0].Text == "0")
                            {
                                for (int q = 0; q < b.Count; q++) { var c2 = b[q].Clone(); if (q == 0) c2.Lead = " "; outp.Add(c2); }
                            }
                            else
                            {
                                for (int q = 0; q < a.Count; q++) { var c2 = a[q].Clone(); if (q == 0) c2.Lead = " "; outp.Add(c2); }
                                Emit("+", RK.Op, " ");
                                bool wrapB = b.Count > 1;
                                if (wrapB) Emit("(", RK.Op, " ");
                                for (int q = 0; q < b.Count; q++) { var c2 = b[q].Clone(); if (q == 0 && !wrapB) c2.Lead = " "; outp.Add(c2); }
                                if (wrapB) Emit(")", RK.Op);
                            }
                            Emit(")", RK.Op);
                            i = close + 1;
                            continue;
                        }
                    }
                    string jm;
                    if (CsMember.TryGetValue(text, out jm))
                    {
                        EmitAt(i, jm);
                        if (text == "ToString" && Txt(i + 1) == "(" && Txt(i + 2) == ")")
                        {
                            var k = OwnerKind(i - 1);
                            if (k != null && (k.Name == "int" || k.Name == "double" || k.Name == "char" || k.Name == "bool") && k.Rank == 0)
                                Warn(i, "ב-Java אי אפשר לקרוא ToString על מספר: כתוב String.valueOf(x)");
                        }
                        i++;
                        continue;
                    }
                    if (MethodNames.Contains(text) && !VarType.ContainsKey(text) && text != "Main" && text != "ToString")
                    { EmitAt(i, LowerFirst(text)); i++; continue; }
                }

                // ---- declarations
                if (t.Kind == RK.Ident && Txt(i - 1) != "." && MethodNames.Contains(text) && !VarType.ContainsKey(text) && Txt(i + 1) == "(")
                {
                    if (text == "Main" && LastText() == "void")
                    {
                        int k = outp.Count - 2;
                        var mods = new HashSet<string> { "static", "public", "private", "protected", "final" };
                        while (k >= 0 && mods.Contains(outp[k].Text)) k--;
                        int runStart = k + 1;
                        int pIdx = -1;
                        for (int q = runStart; q < outp.Count - 1; q++) if (outp[q].Text == "private") { pIdx = q; break; }
                        if (pIdx >= 0)
                        {
                            string lead = outp[pIdx].Lead;
                            outp.RemoveAt(pIdx);
                            if (pIdx == runStart && runStart < outp.Count) outp[runStart].Lead = lead;
                        }
                        bool hasPublic = false;
                        for (int q = runStart; q < outp.Count - 1; q++) if (outp[q].Text == "public") { hasPublic = true; break; }
                        if (!hasPublic)
                        {
                            string lead = outp[runStart].Lead;
                            outp.Insert(runStart, new RTok("public", RK.Ident, lead));
                            outp[runStart + 1].Lead = " ";
                        }
                        EmitAt(i, "main");
                        if (Txt(i + 2) == ")")
                        {
                            Emit("(", RK.Op); Emit("String"); Emit("[", RK.Op); Emit("]", RK.Op); Emit("args", RK.Ident, " "); Emit(")", RK.Op);
                            i += 3;
                        }
                        else i++;
                        continue;
                    }
                    if (text == "ToString") { EmitAt(i, "toString"); i++; continue; }
                    EmitAt(i, LowerFirst(text)); i++; continue;
                }
                if (t.Kind == RK.Ident && Txt(i - 1) != "." && MethodNames.Contains(text) && !VarType.ContainsKey(text) && text != "Main" && text != "ToString"
                    && !ClassNames.Contains(text) && Txt(i + 1) == "(")
                { EmitAt(i, LowerFirst(text)); i++; continue; }

                // ---- brackets
                if (text == "[")
                {
                    if (Txt(i + 1) == "," && Txt(i + 2) == "]")
                    {
                        EmitAt(i, "[", RK.Op); Emit("]", RK.Op); Emit("[", RK.Op); Emit("]", RK.Op);
                        i += 3;
                        continue;
                    }
                    int close = MatchClose(i);
                    int d = 0;
                    for (int k = i + 1; k < close; k++)
                    {
                        if (toks[k].Kind == RK.Op)
                        {
                            if (IsOpen(toks[k].Text)) d++; else if (IsCloseB(toks[k].Text)) d--;
                            else if (toks[k].Text == "," && d == 0) commaToBracket.Add(k);
                        }
                    }
                }
                if (text == "," && commaToBracket.Contains(i))
                {
                    EmitAt(i, "]", RK.Op); Emit("[", RK.Op);
                    forceNoSpace = true;
                    i++;
                    continue;
                }

                // ---- braces: classes, properties, constructor chains
                if (text == "{")
                {
                    bool isCls = IsClassBrace(i);
                    if (!isCls && inClass() && i > 0 && IsIdent(i - 1))
                    {
                        int close = MatchClose(i);
                        var inner = new List<string>();
                        for (int q = i + 1; q < close; q++) inner.Add(toks[q].Text);
                        var accessorWords = new HashSet<string> { "get", "set", ";", "private", "public", "protected", "internal" };
                        if (inner.Count > 0 && inner.All(accessorWords.Contains) && inner.Contains("get"))
                        {
                            for (int j = i; j <= close; j++) Drop(j);
                            if (Txt(close + 1) != "=") Emit(";", RK.Op);
                            i = close + 1;
                            continue;
                        }
                        else if (inner.Contains("get") || inner.Contains("set"))
                            Warn(i, "תכונה עם get/set מותאמים אין ב-Java: כתוב שדה ופונקציות getX()/setX()");
                    }
                    Copy(i);
                    stack.Add(new CsBrace { IsClass = isCls, OutIndex = outp.Count - 1 });
                    if (pendingChainBrace)
                    {
                        pendingChainBrace = false;
                        string ind = "";
                        int k = outp.Count - 2;
                        while (k >= 0)
                        {
                            int r = outp[k].Lead.LastIndexOf('\n');
                            if (r >= 0) { ind = outp[k].Lead.Substring(r + 1); break; }
                            k--;
                        }
                        Emit("this", RK.Ident, "\n" + ind + "    ");
                        foreach (int j in thisChain) Emit(toks[j].Text, toks[j].Kind, toks[j].Lead.Contains("\n") ? " " : toks[j].Lead);
                        Emit(";", RK.Op);
                    }
                    i++;
                    continue;
                }
                if (text == "}")
                {
                    if (stack.Count > 0)
                    {
                        var b = stack[stack.Count - 1];
                        stack.RemoveAt(stack.Count - 1);
                        if (b.IsClass && b.UsesScanner) scannerClasses.Add(b.OutIndex);
                    }
                    Copy(i);
                    i++;
                    continue;
                }
                if (text == ":" && Txt(i - 1) == ")" && Txt(i + 1) == "this" && Txt(i + 2) == "(")
                {
                    int close = MatchClose(i + 2);
                    thisChain = new List<int>();
                    for (int q = i + 2; q <= close; q++) thisChain.Add(q);
                    pendingChainBrace = true;
                    for (int j = i; j <= close; j++) Drop(j);
                    i = close + 1;
                    continue;
                }
                if (text == "=>" && LastText() == ")" && inClass())
                {
                    bool isVoid = false;
                    int op = OpenerIndex(outp.Count - 1);
                    if (op >= 2 && outp[op - 2].Text == "void") isVoid = true;
                    int j = i + 1, d = 0;
                    while (j < toks.Count)
                    {
                        if (toks[j].Kind == RK.Op)
                        {
                            if (IsOpen(toks[j].Text)) d++; else if (IsCloseB(toks[j].Text)) d--;
                            else if (toks[j].Text == ";" && d == 0) break;
                        }
                        j++;
                    }
                    EmitAt(i, "{", RK.Op);
                    if (!isVoid) Emit("return", RK.Ident, " ");
                    replaceText[j] = "; }";
                    i++;
                    continue;
                }
                if (text == "=>") Warn(i, "ביטוי עם => (lambda או תכונה) אין המרה אוטומטית ל-Java");

                Copy(i);
                i++;
            }

            foreach (int idx in scannerClasses.OrderByDescending(x => x))
            {
                var ws = new[] { "static", "Scanner", "sc", "=", "new", "Scanner", "(", "System", ".", "in", ")", ";" };
                var insT = new List<RTok>();
                var opWords = new HashSet<string> { "=", "(", ".", ")", ";" };
                var noLead = new HashSet<string> { "(", ".", ")", ";", "System", "in" };
                for (int n = 0; n < ws.Length; n++)
                {
                    var kind = opWords.Contains(ws[n]) ? RK.Op : RK.Ident;
                    string lead = n == 0 ? "\n    " : (noLead.Contains(ws[n]) ? "" : " ");
                    insT.Add(new RTok(ws[n], kind, lead));
                }
                outp.InsertRange(idx + 1, insT);
            }
            string prefix = "";
            if (!fragment)
            {
                if (needRandom) prefix += "import java.util.Random;\n";
                if (needScanner) prefix += "import java.util.Scanner;\n";
                if (prefix.Length > 0) prefix += "\n";
            }
            if (!fragment && outp.Count > 0) outp[0].Lead = outp[0].Lead.TrimStart('\n', '\r', ' ', '\t');
            return Finish(prefix);
        }
    }
}
