using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TinyCodeLab.Interp
{
    sealed partial class Translator
    {
        static readonly Dictionary<string, string> JavaMember = new Dictionary<string, string> {
            { "toUpperCase", "ToUpper" }, { "toLowerCase", "ToLower" }, { "trim", "Trim" }, { "substring", "Substring" }, { "indexOf", "IndexOf" },
            { "contains", "Contains" }, { "startsWith", "StartsWith" }, { "endsWith", "EndsWith" }, { "replace", "Replace" },
            { "equals", "Equals" }, { "split", "Split" }, { "toString", "ToString" }, { "nextInt", "Next" }, { "nextDouble", "NextDouble" },
        };
        static readonly Dictionary<string, string> JavaQualified = new Dictionary<string, string> {
            { "Integer.parseInt", "int.Parse" }, { "Double.parseDouble", "double.Parse" }, { "Integer.MAX_VALUE", "int.MaxValue" },
            { "Integer.MIN_VALUE", "int.MinValue" }, { "Double.MAX_VALUE", "double.MaxValue" }, { "Double.MIN_VALUE", "double.MinValue" },
            { "Integer.toString", "Convert.ToString" }, { "Double.toString", "Convert.ToString" }, { "String.valueOf", "Convert.ToString" },
            { "Character.isDigit", "char.IsDigit" }, { "Character.isLetter", "char.IsLetter" }, { "Character.isUpperCase", "char.IsUpper" },
            { "Character.isLowerCase", "char.IsLower" }, { "Character.isWhitespace", "char.IsWhiteSpace" },
            { "Character.toUpperCase", "char.ToUpper" }, { "Character.toLowerCase", "char.ToLower" },
            { "Math.abs", "Math.Abs" }, { "Math.max", "Math.Max" }, { "Math.min", "Math.Min" }, { "Math.pow", "Math.Pow" }, { "Math.sqrt", "Math.Sqrt" },
            { "Math.floor", "Math.Floor" }, { "Math.ceil", "Math.Ceiling" }, { "Math.round", "Math.Round" }, { "Math.signum", "Math.Sign" },
            { "Math.sin", "Math.Sin" }, { "Math.cos", "Math.Cos" }, { "Math.tan", "Math.Tan" }, { "Math.log", "Math.Log" }, { "Math.log10", "Math.Log10" },
            { "Math.exp", "Math.Exp" }, { "Math.cbrt", "Math.Cbrt" }, { "Math.asin", "Math.Asin" }, { "Math.acos", "Math.Acos" }, { "Math.atan", "Math.Atan" },
            { "Math.atan2", "Math.Atan2" }, { "Math.PI", "Math.PI" }, { "Math.E", "Math.E" },
        };

        sealed class JBrace { public bool IsClass; public bool IsSwitch; }

        public TranslationResult JavaToCs()
        {
            var stack = new List<JBrace>();
            var closeBracket = new Dictionary<int, string>();
            var inColon = new HashSet<int>();
            var skip = new HashSet<int>();
            var chainClose = new Dictionary<int, bool>();
            bool pendingOverride = false;

            Func<int, bool> isStatementStart = k => k == 0 || Txt(k - 1) == ";" || Txt(k - 1) == "{" || Txt(k - 1) == "}";
            Func<bool> inClass = () => stack.Count > 0 && stack[stack.Count - 1].IsClass;

            int i = 0;
            while (i < toks.Count)
            {
                if (skip.Contains(i)) { Drop(i); i++; continue; }
                var t = toks[i];
                string text = t.Text;

                string cb;
                if (closeBracket.TryGetValue(i, out cb)) { EmitAt(i, cb, RK.Op); i++; continue; }

                if (inClass() && MemberWithoutAccess(i) && !IsScannerDeclaration(i))
                {
                    Emit("internal", RK.Ident, toks[i].Lead);
                    toks[i].Lead = " ";
                }

                if ((text == "import" || text == "package") && stack.Count == 0)
                {
                    int j = i;
                    while (j < toks.Count && toks[j].Text != ";") { Drop(j); j++; }
                    if (j < toks.Count) Drop(j);
                    i = j + 1;
                    continue;
                }
                if (text == "@" && IsIdent(i + 1))
                {
                    if (Txt(i + 1) == "Override") pendingOverride = true;
                    Drop(i); Drop(i + 1);
                    i += 2;
                    continue;
                }
                if (isStatementStart(i) && t.Kind == RK.Ident)
                {
                    int j = i;
                    while (Txt(j) == "public" || Txt(j) == "private" || Txt(j) == "protected" || Txt(j) == "static" || Txt(j) == "final") j++;
                    if (Txt(j) == "Scanner" && IsIdent(j + 1) && Txt(j + 2) == "=" && Txt(j + 3) == "new" && Txt(j + 4) == "Scanner")
                    {
                        int e = j;
                        while (e < toks.Count && toks[e].Text != ";") e++;
                        for (int k = i; k <= Math.Min(e, toks.Count - 1); k++) Drop(k);
                        i = e + 1;
                        continue;
                    }
                }
                if (text == "System" && Txt(i + 1) == "." && (Txt(i + 2) == "out" || Txt(i + 2) == "err") && Txt(i + 3) == "." && IsIdent(i + 4))
                {
                    string m = Txt(i + 4);
                    if (m == "println" || m == "print")
                    {
                        EmitAt(i, "Console"); Emit(".", RK.Op); Emit(m == "println" ? "WriteLine" : "Write");
                        i += 5;
                        continue;
                    }
                    if (m == "printf" || m == "format")
                    {
                        int dummy;
                        var args = SplitArgs(i + 5, out dummy);
                        string conv;
                        if (args.Count >= 1 && args[0][1] - args[0][0] == 1 && toks[args[0][0]].Kind == RK.String
                            && (conv = JavaFormatToCs(toks[args[0][0]].Text)) != null)
                            toks[args[0][0]].Text = conv;
                        else Warn(i, "printf עם פורמט שאינו מחרוזת קבועה - בדוק את ההמרה");
                        EmitAt(i, "Console"); Emit(".", RK.Op); Emit("Write");
                        i += 5;
                        continue;
                    }
                }
                if (text == "System" && Txt(i + 1) == "." && Txt(i + 2) == "exit") Warn(i, "System.exit אין לו מקבילה בסביבה הזאת");
                if (text == "System" && Txt(i + 1) == "." && Txt(i + 2) == "in") Warn(i, "System.in מותר רק בהגדרת Scanner");

                if (t.Kind == RK.Ident && scannerNames.Contains(text) && Txt(i + 1) == "." && IsIdent(i + 2) && Txt(i - 1) != ".")
                {
                    string m = Txt(i + 2);
                    bool emptyCall = Txt(i + 3) == "(" && Txt(i + 4) == ")";
                    if ((m == "nextLine" || m == "next") && emptyCall)
                    {
                        EmitAt(i, "Console"); Emit(".", RK.Op); Emit("ReadLine");
                        i += 3;
                        continue;
                    }
                    if ((m == "nextInt" || m == "nextDouble") && emptyCall)
                    {
                        EmitAt(i, m == "nextInt" ? "int" : "double"); Emit(".", RK.Op); Emit("Parse"); Emit("(", RK.Op);
                        Emit("Console"); Emit(".", RK.Op); Emit("ReadLine"); Emit("(", RK.Op); Emit(")", RK.Op); Emit(")", RK.Op);
                        i += 5;
                        continue;
                    }
                    if (m == "close" && emptyCall && Txt(i + 5) == ";")
                    {
                        for (int k = i; k <= i + 5; k++) Drop(k);
                        i += 6;
                        continue;
                    }
                    Warn(i, text + "." + m + "() אין לו מקבילה (נתמכים: nextLine, next, nextInt, nextDouble)");
                }
                if (t.Kind == RK.Ident && Txt(i + 1) == "." && IsIdent(i + 2) && Txt(i - 1) != ".")
                {
                    string key = text + "." + Txt(i + 2);
                    if (key == "Math.random")
                    {
                        EmitAt(i, "Random"); Emit(".", RK.Op); Emit("Shared"); Emit(".", RK.Op); Emit("NextDouble");
                        i += 3;
                        continue;
                    }
                    if (key == "String.format" && Txt(i + 3) == "(")
                    {
                        int dummy;
                        var args = SplitArgs(i + 3, out dummy);
                        string conv;
                        if (args.Count >= 1 && args[0][1] - args[0][0] == 1 && toks[args[0][0]].Kind == RK.String
                            && (conv = JavaFormatToCs(toks[args[0][0]].Text)) != null)
                            toks[args[0][0]].Text = conv;
                        else Warn(i, "String.format - בדוק את ההמרה");
                        EmitAt(i, "string"); Emit(".", RK.Op); Emit("Format");
                        i += 3;
                        continue;
                    }
                    string mapped;
                    if (JavaQualified.TryGetValue(key, out mapped))
                    {
                        var parts = mapped.Split('.');
                        EmitAt(i, parts[0]); Emit(".", RK.Op); Emit(parts[1]);
                        i += 3;
                        continue;
                    }
                }

                // types, modifiers
                if (text == "String" && t.Kind == RK.Ident && Txt(i - 1) != ".") { EmitAt(i, "string"); i++; continue; }
                if (text == "boolean" && t.Kind == RK.Ident) { EmitAt(i, "bool"); i++; continue; }
                if (text == "Main" && t.Kind == RK.Ident && !ForExecution) { EmitAt(i, "Program"); i++; continue; }
                if (text == "main" && LastText() == "void" && Txt(i + 1) == "(") { EmitAt(i, "Main"); i++; continue; }
                if (text == "static" && inClass())
                {
                    int k = outp.Count - 1;
                    int readonlyAt = -1;
                    var mods = new HashSet<string> { "readonly", "internal", "public", "private", "protected" };
                    while (k >= 0 && mods.Contains(outp[k].Text))
                    {
                        if (outp[k].Text == "readonly") readonlyAt = k;
                        k--;
                    }
                    if (readonlyAt >= 0)
                    {
                        outp.RemoveAt(readonlyAt);
                        EmitAt(i, "const");
                        i++;
                        continue;
                    }
                }
                if (text == "final")
                {
                    if (inClass())
                    {
                        int k = outp.Count - 1;
                        int staticAt = -1;
                        var mods = new HashSet<string> { "static", "public", "private", "protected" };
                        while (k >= 0 && mods.Contains(outp[k].Text))
                        {
                            if (outp[k].Text == "static") staticAt = k;
                            k--;
                        }
                        if (staticAt >= 0)
                        {
                            string lead = outp[staticAt].Lead;
                            outp.RemoveAt(staticAt);
                            Emit("const", RK.Ident, lead.Length == 0 ? " " : lead);
                        }
                        else EmitAt(i, "readonly");
                    }
                    else
                    {
                        int j = i + 1; bool hasInit = false;
                        while (j < toks.Count && toks[j].Text != ";") { if (toks[j].Text == "=") { hasInit = true; break; } j++; }
                        if (hasInit) EmitAt(i, "const"); else Drop(i);
                    }
                    i++;
                    continue;
                }
                if (text == "for" && Txt(i + 1) == "(")
                {
                    int close = MatchClose(i + 1);
                    int d = 0, colon = -1;
                    bool hasSemi = false;
                    for (int j = i + 2; j < close; j++)
                    {
                        var tj = toks[j];
                        if (tj.Kind == RK.Op)
                        {
                            if (IsOpen(tj.Text)) d++; else if (IsCloseB(tj.Text)) d--;
                            else if (tj.Text == ";" && d == 0) hasSemi = true;
                            else if (tj.Text == ":" && d == 0 && colon < 0) colon = j;
                        }
                    }
                    if (colon >= 0 && !hasSemi)
                    {
                        inColon.Add(colon);
                        if (close - colon >= 5 && Txt(close - 1) == ")" && Txt(close - 2) == "(" && Txt(close - 3) == "toCharArray" && Txt(close - 4) == ".")
                            for (int k = close - 4; k <= close - 1; k++) skip.Add(k);
                        EmitAt(i, "foreach");
                        i++;
                        continue;
                    }
                }
                if (text == ":" && inColon.Contains(i)) { EmitAt(i, "in"); i++; continue; }

                // after a dot
                if (t.Kind == RK.Ident && Txt(i - 1) == ".")
                {
                    if (text == "length")
                    {
                        if (Txt(i + 1) == "(" && Txt(i + 2) == ")") { EmitAt(i, "Length"); i += 3; continue; }
                        TInfo bse = null;
                        bool isRow = false;
                        int p = i - 2;
                        if (p >= 0)
                        {
                            if (toks[p].Kind == RK.Ident) { TInfo v; if (VarType.TryGetValue(toks[p].Text, out v)) bse = v; }
                            else if (toks[p].Text == "]")
                            {
                                int d = 0, k = p;
                                while (k >= 0) { if (toks[k].Text == "]") d++; else if (toks[k].Text == "[") { d--; if (d == 0) break; } k--; }
                                if (k > 0 && IsIdent(k - 1)) { TInfo v; if (VarType.TryGetValue(toks[k - 1].Text, out v)) bse = v; isRow = true; }
                            }
                        }
                        if (bse != null && bse.Rank == 2)
                        {
                            if (isRow && outp.Count >= 2 && LastText() == "." && outp[outp.Count - 2].Text == "]")
                            {
                                var dot = outp[outp.Count - 1];
                                outp.RemoveAt(outp.Count - 1);
                                int opener = OpenerIndex(outp.Count - 1);
                                outp.RemoveRange(opener, outp.Count - opener);
                                outp.Add(dot);
                            }
                            EmitAt(i, "GetLength"); Emit("(", RK.Op); Emit(isRow ? "1" : "0", RK.Number); Emit(")", RK.Op);
                        }
                        else EmitAt(i, "Length");
                        i++;
                        continue;
                    }
                    if (text == "charAt" && Txt(i + 1) == "(")
                    {
                        int close = MatchClose(i + 1);
                        string dotLead = "";
                        if (LastText() == ".") { dotLead = outp[outp.Count - 1].Lead; outp.RemoveAt(outp.Count - 1); }
                        Emit("[", RK.Op, dotLead);
                        closeBracket[close] = "]";
                        Drop(i);
                        i += 2;
                        Drop(i - 1);
                        continue;
                    }
                    if (text == "isEmpty" && Txt(i + 1) == "(" && Txt(i + 2) == ")" && outp.Count >= 2)
                    {
                        var dot = outp[outp.Count - 1];
                        outp.RemoveAt(outp.Count - 1);
                        int start = ReceiverStart(outp.Count - 1);
                        outp.Insert(start, new RTok("(", RK.Op, outp[start].Lead));
                        outp[start + 1].Lead = "";
                        outp.Add(dot);
                        Emit("Length"); Emit("==", RK.Op, " "); Emit("0", RK.Number, " "); Emit(")", RK.Op);
                        i += 3;
                        continue;
                    }
                    if (text == "equalsIgnoreCase" || text == "compareTo" || text == "lastIndexOf" || text == "nextBoolean")
                        Warn(i, text + " אין לו מקבילה ישירה בסביבה הזאת");
                    if (text == "substring" && Txt(i + 1) == "(")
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
                            EmitAt(i, "Substring"); Emit("(", RK.Op);
                            outp.AddRange(a); Emit(",", RK.Op);
                            if (a.Count == 1 && a[0].Text == "0")
                            {
                                for (int q = 0; q < b.Count; q++) { var c2 = b[q].Clone(); if (q == 0) c2.Lead = " "; outp.Add(c2); }
                            }
                            else
                            {
                                bool wrapB = b.Count > 1, wrapA = a.Count > 1;
                                if (wrapB) Emit("(", RK.Op, " ");
                                for (int q = 0; q < b.Count; q++) { var c2 = b[q].Clone(); if (q == 0 && !wrapB) c2.Lead = " "; outp.Add(c2); }
                                if (wrapB) Emit(")", RK.Op);
                                Emit("-", RK.Op, " ");
                                if (wrapA) Emit("(", RK.Op, " ");
                                for (int q = 0; q < a.Count; q++) { var c2 = a[q].Clone(); if (q == 0 && !wrapA) c2.Lead = " "; outp.Add(c2); }
                                if (wrapA) Emit(")", RK.Op);
                            }
                            Emit(")", RK.Op);
                            i = close + 1;
                            continue;
                        }
                    }
                    string cm;
                    if (JavaMember.TryGetValue(text, out cm)) { EmitAt(i, cm); i++; continue; }
                    if (MethodNames.Contains(text) && !VarType.ContainsKey(text) && text != "main" && text != "toString")
                    { EmitAt(i, UpperFirst(text)); i++; continue; }
                }
                // method declarations / unqualified calls
                if (t.Kind == RK.Ident && Txt(i - 1) != "." && Txt(i + 1) == "(" && MethodNames.Contains(text) && !VarType.ContainsKey(text) && text != "main")
                {
                    if (text == "toString")
                    {
                        EmitAt(i, "ToString");
                        if (pendingOverride && outp.Count > 0)
                        {
                            int typeIdx = outp.Count - 2;
                            if (typeIdx >= 0)
                            {
                                string lead = outp[typeIdx].Lead;
                                outp.Insert(typeIdx, new RTok("override", RK.Ident, lead));
                                outp[typeIdx + 1].Lead = " ";
                            }
                            pendingOverride = false;
                        }
                        i++;
                        continue;
                    }
                    EmitAt(i, UpperFirst(text)); i++; continue;
                }

                // brackets
                if (text == "[")
                {
                    if (Txt(i + 1) == "]" && Txt(i + 2) == "[" && Txt(i + 3) == "]")
                    {
                        EmitAt(i, "[", RK.Op); Emit(",", RK.Op); Emit("]", RK.Op);
                        i += 4;
                        continue;
                    }
                    int close = MatchClose(i);
                    bool chain = false;
                    TInfo v;
                    if (i > 0 && IsIdent(i - 1) && VarType.TryGetValue(toks[i - 1].Text, out v) && v.Rank == 2 && Txt(i - 2) != "new") chain = true;
                    if (i > 1 && IsIdent(i - 1) && Txt(i - 2) == "new" && Txt(close + 1) == "[" && Txt(close + 2) != "]") chain = true;
                    if (chain) chainClose[close] = true;
                }
                bool cc;
                if (text == "]" && chainClose.TryGetValue(i, out cc) && cc && Txt(i + 1) == "[" && Txt(i + 2) != "]")
                {
                    EmitAt(i, ",", RK.Op);
                    forceSpace = true;
                    i += 2;
                    Drop(i - 1);
                    continue;
                }

                // constructor chain: first statement  this(...);
                if (text == "{" && Txt(i + 1) == "this" && Txt(i + 2) == "(" && Txt(i - 1) == ")")
                {
                    int close = MatchClose(i + 2);
                    if (Txt(close + 1) == ";")
                    {
                        Emit(":", RK.Op, " ");
                        Emit("this"); Emit("(", RK.Op);
                        for (int k = i + 3; k < close; k++) Emit(toks[k].Text, toks[k].Kind, toks[k].Lead.Contains("\n") ? " " : toks[k].Lead);
                        Emit(")", RK.Op);
                        Copy(i);
                        stack.Add(new JBrace { IsClass = false });
                        for (int k = i + 1; k <= close + 1; k++) Drop(k);
                        i = close + 2;
                        continue;
                    }
                }
                if (text == "{") stack.Add(new JBrace { IsClass = IsClassBrace(i), IsSwitch = IsSwitchBrace(i) });
                if (text == "}")
                {
                    JBrace b = null;
                    if (stack.Count > 0) { b = stack[stack.Count - 1]; stack.RemoveAt(stack.Count - 1); }
                    if (b != null && b.IsSwitch)
                    {
                        bool terminated = false;
                        if (outp.Count > 0)
                        {
                            var last = outp[outp.Count - 1];
                            if (last.Text == "}") terminated = true;
                            else if (last.Text == ";")
                            {
                                int k = outp.Count - 2;
                                while (k >= 0 && outp[k].Text != ";" && outp[k].Text != "{" && outp[k].Text != "}" && outp[k].Text != ":") k--;
                                string first = outp[Math.Min(k + 1, outp.Count - 1)].Text;
                                terminated = first == "break" || first == "return" || first == "continue" || first == "throw";
                            }
                        }
                        if (!terminated) { Emit("break", RK.Ident, " "); Emit(";", RK.Op); }
                    }
                }

                Copy(i);
                i++;
            }
            if (!ForExecution && outp.Count > 0 && !outp[0].Lead.Contains("/"))
                outp[0].Lead = outp[0].Lead.TrimStart('\n', '\r', ' ', '\t');
            return Finish();
        }
    }
}
