using System;
using System.Collections.Generic;
using System.Linq;

namespace TinyCodeLab.Interp
{
    public static class Api
    {
        public static Program ParseProgram(string source)
        {
            var toks = new Lexer(source).Tokenize();
            var names = new HashSet<string>();
            for (int i = 0; i < toks.Count - 1; i++)
                if (toks[i].IsKw("class") && toks[i + 1].K == TK.Ident) names.Add(toks[i + 1].S);
            return new Parser(toks, names).ParseProgram();
        }
    }

    sealed class Parser
    {
        List<Tok> toks;
        int p;
        readonly HashSet<string> classNames;

        static readonly HashSet<string> TypeKeywords = new HashSet<string> { "int", "double", "char", "string", "bool", "var", "void" };
        static readonly HashSet<string> CastTypes = new HashSet<string> { "int", "double", "char", "string", "bool" };
        static readonly HashSet<string> KnownTypes = new HashSet<string> { "int", "double", "char", "string", "bool", "var", "void", "Random" };

        public Parser(List<Tok> t, HashSet<string> classNames) { toks = t; this.classNames = classNames; }

        Tok Cur { get { return toks[p]; } }
        Tok PeekTok(int n = 1) { return toks[Math.Min(p + n, toks.Count - 1)]; }
        int PrevLine { get { return p > 0 ? toks[p - 1].Line : Cur.Line; } }
        Tok Advance() { var t = toks[p]; if (p < toks.Count - 1) p++; return t; }

        CSError Syntax(string m, int? line = null) { return new CSError(ErrKind.Syntax, m, line ?? Cur.Line); }
        bool IsOp(string s) { return Cur.IsOp(s); }
        bool IsKw(string s) { return Cur.IsKw(s); }
        bool Accept(string s) { if (IsOp(s)) { Advance(); return true; } return false; }
        bool AcceptKw(string s) { if (IsKw(s)) { Advance(); return true; } return false; }

        void ExpectOp(string s)
        {
            if (IsOp(s)) { Advance(); return; }
            if (s == ";") throw Syntax("חסר ';' בסוף השורה (נמצא במקומו " + Cur.Describe() + ")", PrevLine);
            throw Syntax("חסר '" + s + "' (נמצא במקומו " + Cur.Describe() + ")");
        }
        void ExpectKw(string s)
        {
            if (IsKw(s)) { Advance(); return; }
            throw Syntax("ציפיתי ל-'" + s + "' אבל מצאתי " + Cur.Describe());
        }
        string ExpectIdent(string what)
        {
            if (Cur.K == TK.Ident) { var n = Cur.S; Advance(); return n; }
            throw Syntax("ציפיתי ל" + what + " אבל מצאתי " + Cur.Describe());
        }

        // ---------- program ----------

        public Program ParseProgram()
        {
            var prog = new Program();
            while (IsKw("using"))
            {
                while (!IsOp(";") && Cur.K != TK.Eof) Advance();
                ExpectOp(";");
            }
            while (Cur.K != TK.Eof) ParseClass(prog);
            if (prog.Classes.Count == 0) throw Syntax("הקוד חייב להיות בתוך class, למשל: class Program { ... }", 1);
            bool hasMain = prog.Classes.Values.Any(c => c.Methods.ContainsKey("Main") && c.Methods["Main"].Any(m => m.IsStatic));
            if (!hasMain) throw Syntax("לא נמצאה הפונקציה  static void Main()  — כאן התוכנית מתחילה", 1);
            return prog;
        }

        static readonly Dictionary<string, string> UnsupportedModifiers = new Dictionary<string, string> {
            { "virtual", "ירושה (virtual)" }, { "abstract", "מחלקות מופשטות (abstract)" }, { "sealed", "sealed" },
            { "base", "ירושה (base)" }, { "interface", "ממשקים (interface)" }, { "struct", "struct" }, { "enum", "enum" },
        };
        static readonly HashSet<string> Modifiers = new HashSet<string> { "public", "private", "protected", "internal", "static", "const", "readonly", "override" };

        HashSet<string> SkipModifiers()
        {
            var mods = new HashSet<string>();
            while (Cur.K == TK.Kw)
            {
                string k = Cur.S;
                if (Modifiers.Contains(k)) { mods.Add(k); Advance(); }
                else if (UnsupportedModifiers.ContainsKey(k)) throw Syntax(UnsupportedModifiers[k] + " עדיין לא נתמך בסביבה הזאת");
                else break;
            }
            return mods;
        }

        void ParseClass(Program prog)
        {
            SkipModifiers();
            if (!IsKw("class")) throw Syntax("ציפיתי להגדרת class אבל מצאתי " + Cur.Describe() + ". כל הקוד צריך להיות בתוך class");
            Advance();
            int nameLine = Cur.Line;
            string cname = ExpectIdent("שם של מחלקה");
            if (prog.Classes.ContainsKey(cname)) throw Syntax("המחלקה '" + cname + "' הוגדרה פעמיים", nameLine);
            if (IsOp(":")) throw Syntax("ירושה (class " + cname + " : ...) עדיין לא נתמכת בסביבה הזאת");
            var cls = new ClassDecl(cname);
            prog.Classes[cname] = cls;
            prog.ClassOrder.Add(cname);
            ExpectOp("{");
            while (!IsOp("}"))
            {
                if (Cur.K == TK.Eof) throw Syntax("חסר '}' בסוף המחלקה '" + cname + "'");
                ParseMember(cls);
            }
            ExpectOp("}");
        }

        List<Param> ParseParams()
        {
            ExpectOp("(");
            var ps = new List<Param>();
            if (!IsOp(")"))
            {
                do
                {
                    var t = ParseType();
                    CheckType(t, Cur.Line, false);
                    string pn = ExpectIdent("שם של פרמטר");
                    ps.Add(new Param { Type = t, Name = pn });
                } while (Accept(","));
            }
            ExpectOp(")");
            return ps;
        }

        void ParseMember(ClassDecl cls)
        {
            int line = Cur.Line;
            var mods = SkipModifiers();
            bool isStatic = mods.Contains("static");
            bool isConst = mods.Contains("const");
            bool isPrivate = !(mods.Contains("public") || mods.Contains("internal"));

            if (Cur.K == TK.Ident && Cur.S == cls.Name && PeekTok().IsOp("("))
            {
                Advance();
                var ps = ParseParams();
                if (isStatic) throw Syntax("בנאי לא יכול להיות static", line);
                List<Expr> chain = null;
                if (Accept(":"))
                {
                    if (IsKw("base")) throw Syntax("ירושה (base) עדיין לא נתמכת בסביבה הזאת");
                    ExpectKw("this");
                    ExpectOp("(");
                    var args = new List<Expr>();
                    if (!IsOp(")")) { do { args.Add(ParseExpr()); } while (Accept(",")); }
                    ExpectOp(")");
                    chain = args;
                }
                if (!IsOp("{")) throw Syntax("חסר '{' בתחילת גוף הבנאי");
                var body = ParseBlockBody();
                int ctorEnd = PrevLine;
                cls.Ctors.Add(new MethodDecl {
                    Name = ".ctor", Params = ps, Ret = new TypeRef("void", 0), Body = body, Line = line,
                    IsStatic = false, IsPrivate = isPrivate, Owner = cls.Name, ChainArgs = chain, EndLine = ctorEnd });
                return;
            }

            var type = ParseType();
            int nameLine = Cur.Line;
            if (Cur.K != TK.Ident)
            {
                if (IsOp("("))
                    throw Syntax("לפונקציה חסר טיפוס מוחזר (למשל void). אם זה בנאי, השם שלו חייב להיות בדיוק כמו שם המחלקה '" + cls.Name + "'", line);
                throw Syntax("ציפיתי לשם אחרי הטיפוס אבל מצאתי " + Cur.Describe());
            }
            string name = Cur.S;
            Advance();

            if (IsOp("("))
            {
                var ps = ParseParams();
                CheckType(type, line, true);
                if (mods.Contains("override") && name != "ToString")
                    throw Syntax("override נתמך כרגע רק עבור ToString() (ירושה עדיין לא נתמכת)", nameLine);
                List<Stmt> body;
                int endLine;
                if (IsOp("=>"))
                {
                    Advance();
                    var e = ParseExpr();
                    ExpectOp(";");
                    bool isVoid = type.Name == "void" && type.Rank == 0;
                    var st = new Stmt(isVoid ? SK.Expr : SK.Return, e.Line) { E = e };
                    body = new List<Stmt> { st };
                    endLine = e.Line;
                }
                else
                {
                    if (!IsOp("{")) throw Syntax("חסר '{' בתחילת גוף הפונקציה '" + name + "'");
                    body = ParseBlockBody();
                    endLine = PrevLine;
                }
                if (name == "Main" && !isStatic) throw Syntax("הפונקציה Main חייבת להיות static", nameLine);
                var md = new MethodDecl {
                    Name = name, Params = ps, Ret = type, Body = body, Line = nameLine,
                    IsStatic = isStatic, IsPrivate = isPrivate, Owner = cls.Name, EndLine = endLine };
                List<MethodDecl> list;
                if (!cls.Methods.TryGetValue(name, out list)) { list = new List<MethodDecl>(); cls.Methods[name] = list; }
                list.Add(md);
                return;
            }

            if (IsOp("{") || IsOp("=>"))
            {
                CheckType(type, line, false);
                if (type.Name == "var") throw Syntax("var אפשרי רק בתוך פונקציה", nameLine);
                var prop = new PropertyDecl { Name = name, Type = type, Owner = cls.Name, IsStatic = isStatic, IsPrivate = isPrivate, Line = nameLine };
                if (Accept("=>"))
                {
                    var e = ParseExpr();
                    ExpectOp(";");
                    prop.HasGet = true; prop.IsAuto = false;
                    prop.Getter = new List<Stmt> { new Stmt(SK.Return, e.Line) { E = e } };
                }
                else
                {
                    ParsePropertyAccessors(prop);
                    if (Accept("="))
                    {
                        if (!prop.IsAuto) throw Syntax("ערך התחלתי אפשרי רק לתכונה אוטומטית { get; set; }", nameLine);
                        prop.Init = ParseExpr();
                        ExpectOp(";");
                    }
                }
                if (cls.Props.ContainsKey(name)) throw Syntax("התכונה '" + name + "' הוגדרה פעמיים", nameLine);
                cls.Props[name] = prop;
                cls.PropList.Add(prop);
                return;
            }

            CheckType(type, line, false);
            if (type.Name == "var") throw Syntax("var אפשרי רק בתוך פונקציה", nameLine);
            string curName = name;
            int curLine = nameLine;
            while (true)
            {
                Expr ini = null;
                if (Accept("=")) ini = ParseInitializer(type);
                else if (isConst) throw Syntax("לקבוע (const) חייב להיות ערך התחלתי", curLine);
                cls.Fields.Add(new FieldDecl { Type = type, Name = curName, Init = ini, IsConst = isConst,
                    IsStatic = isStatic || isConst, IsPrivate = isPrivate, Line = curLine });
                if (Accept(","))
                {
                    curLine = Cur.Line;
                    curName = ExpectIdent("שם של משתנה");
                    continue;
                }
                break;
            }
            ExpectOp(";");
        }

        void ParsePropertyAccessors(PropertyDecl prop)
        {
            ExpectOp("{");
            bool sawCustom = false, sawAuto = false;
            while (!IsOp("}"))
            {
                bool accessorPrivate = false;
                if (Cur.K == TK.Kw && (Cur.S == "private" || Cur.S == "protected" || Cur.S == "public" || Cur.S == "internal"))
                {
                    accessorPrivate = Cur.S == "private" || Cur.S == "protected";
                    Advance();
                }
                if (!(Cur.K == TK.Ident && (Cur.S == "get" || Cur.S == "set")))
                    throw Syntax("בתוך { } של תכונה ציפיתי ל-get או set אבל מצאתי " + Cur.Describe());
                string acc = Cur.S;
                Advance();
                List<Stmt> body = null;
                if (Accept(";")) sawAuto = true;
                else if (IsOp("{")) { body = ParseBlockBody(); sawCustom = true; }
                else if (IsOp("=>"))
                {
                    Advance();
                    var e = ParseExpr();
                    ExpectOp(";");
                    body = new List<Stmt> { new Stmt(acc == "get" ? SK.Return : SK.Expr, e.Line) { E = e } };
                    sawCustom = true;
                }
                else throw Syntax("אחרי '" + acc + "' ציפיתי ל-';' או לגוף בתוך { }");
                if (acc == "get") { prop.HasGet = true; prop.GetPrivate = accessorPrivate; prop.Getter = body; }
                else { prop.HasSet = true; prop.SetPrivate = accessorPrivate; prop.Setter = body; }
            }
            ExpectOp("}");
            if (sawCustom && sawAuto) throw Syntax("אי אפשר לערבב get; אוטומטי עם set מותאם (או להפך) באותה תכונה", prop.Line);
            prop.IsAuto = !sawCustom;
            if (!prop.HasGet && !prop.HasSet) throw Syntax("לתכונה '" + prop.Name + "' חייב להיות get או set", prop.Line);
        }

        static readonly HashSet<string> UnsupportedTypes = new HashSet<string> { "long", "float", "decimal", "short", "byte", "object", "List", "Dictionary", "uint", "ulong" };

        void CheckType(TypeRef t, int line, bool allowVoid)
        {
            if (t.Name == "void" && !allowVoid) throw Syntax("'void' אינו טיפוס של משתנה", line);
            if (t.Name == "void" && t.Rank > 0) throw Syntax("מערך של void לא קיים", line);
            if (!KnownTypes.Contains(t.Name) && !classNames.Contains(t.Name))
            {
                if (UnsupportedTypes.Contains(t.Name)) throw Syntax("הטיפוס '" + t.Name + "' עדיין לא נתמך בסביבה הזאת", line);
                throw Syntax("הטיפוס '" + t.Name + "' לא מוכר. טיפוסים נתמכים: int, double, char, string, bool, Random והמחלקות שהגדרת", line);
            }
        }

        TypeRef ParseType()
        {
            string name;
            if (Cur.K == TK.Kw && TypeKeywords.Contains(Cur.S)) name = Cur.S;
            else if (Cur.K == TK.Ident) name = Cur.S;
            else throw Syntax("ציפיתי לטיפוס (למשל int) אבל מצאתי " + Cur.Describe());
            Advance();
            int rank = 0;
            if (IsOp("[") && PeekTok().IsOp("]")) { Advance(); Advance(); rank = 1; }
            else if (IsOp("[") && PeekTok().IsOp(",") && PeekTok(2).IsOp("]")) { Advance(); Advance(); Advance(); rank = 2; }
            if (rank > 0 && IsOp("[") && PeekTok().IsOp("]"))
                throw Syntax("מערכים מקוננים ([][]) לא נתמכים. השתמש ב-type[,] למטריצה");
            return new TypeRef(name, rank);
        }

        // ---------- statements ----------

        List<Stmt> ParseBlockBody()
        {
            ExpectOp("{");
            var outp = new List<Stmt>();
            while (!IsOp("}"))
            {
                if (Cur.K == TK.Eof) throw Syntax("חסר '}' — יש '{' שלא נסגר");
                outp.Add(ParseStatement());
            }
            ExpectOp("}");
            return outp;
        }

        bool IsDeclStart()
        {
            int save = p;
            try
            {
                if (Cur.K == TK.Kw && TypeKeywords.Contains(Cur.S) && Cur.S != "void") { }
                else if (Cur.K == TK.Ident) { }
                else return false;
                try { ParseType(); } catch (CSError) { return false; }
                if (Cur.K != TK.Ident) return false;
                var nx = PeekTok();
                if (nx.IsOp("=") || nx.IsOp(";") || nx.IsOp(",")) return true;
                if (nx.IsKw("in")) return true;
                return false;
            }
            finally { p = save; }
        }

        Expr ParseInitializer(TypeRef type)
        {
            if (IsOp("{"))
            {
                if (type.Rank <= 0) throw Syntax("סוגריים מסולסלים {...} מותרים רק באתחול של מערך");
                return ParseArrayInit(type.Name, type.Rank);
            }
            return ParseExpr();
        }

        Stmt ParseDeclaration(bool requireSemicolon)
        {
            int line = Cur.Line;
            bool isConst = AcceptKw("const");
            var type = ParseType();
            CheckType(type, line, false);
            var decls = new List<Declarator>();
            do
            {
                int nline = Cur.Line;
                string name = ExpectIdent("שם של משתנה");
                Expr ini = null;
                if (Accept("=")) ini = ParseInitializer(type);
                if (ini == null)
                {
                    if (isConst) throw Syntax("לקבוע (const) חייב להיות ערך התחלתי", nline);
                    if (type.Name == "var") throw Syntax("למשתנה מסוג var חייב להיות ערך התחלתי, כדי שאדע מה הטיפוס", nline);
                }
                if (type.Name == "var" && ini != null && ini.K == EK.ArrayLit) throw Syntax("עם var צריך לכתוב new int[] {...}", nline);
                decls.Add(new Declarator { Name = name, Init = ini });
            } while (Accept(","));
            if (requireSemicolon) ExpectOp(";");
            return new Stmt(SK.VarDecl, line) { Type = type, IsConst = isConst, Decls = decls };
        }

        Stmt ParseStatement()
        {
            int line = Cur.Line;
            if (IsOp("{")) return new Stmt(SK.Block, line) { Body = ParseBlockBody() };
            if (Accept(";")) return new Stmt(SK.Empty, line);
            if (Cur.K == TK.Kw)
            {
                string k = Cur.S;
                switch (k)
                {
                    case "if":
                    {
                        Advance();
                        ExpectOp("(");
                        var c = ParseExpr();
                        ExpectOp(")");
                        var th = ParseStatement();
                        Stmt el = null;
                        if (AcceptKw("else")) el = ParseStatement();
                        return new Stmt(SK.If, line) { E = c, S1 = th, S2 = el };
                    }
                    case "while":
                    {
                        Advance();
                        ExpectOp("(");
                        var c = ParseExpr();
                        ExpectOp(")");
                        return new Stmt(SK.While, line) { E = c, S1 = ParseStatement() };
                    }
                    case "do":
                    {
                        Advance();
                        var body = ParseStatement();
                        ExpectKw("while");
                        ExpectOp("(");
                        var c = ParseExpr();
                        ExpectOp(")");
                        ExpectOp(";");
                        return new Stmt(SK.DoWhile, line) { S1 = body, E = c };
                    }
                    case "for": return ParseFor();
                    case "foreach":
                    {
                        Advance();
                        ExpectOp("(");
                        var t = ParseType();
                        CheckType(t, line, false);
                        string name = ExpectIdent("שם של משתנה");
                        ExpectKw("in");
                        var coll = ParseExpr();
                        ExpectOp(")");
                        return new Stmt(SK.Foreach, line) { Type = t, Name = name, E = coll, S1 = ParseStatement() };
                    }
                    case "switch": return ParseSwitch();
                    case "break": Advance(); ExpectOp(";"); return new Stmt(SK.Break, line);
                    case "continue": Advance(); ExpectOp(";"); return new Stmt(SK.Continue, line);
                    case "return":
                    {
                        Advance();
                        if (Accept(";")) return new Stmt(SK.Return, line);
                        var e = ParseExpr();
                        ExpectOp(";");
                        return new Stmt(SK.Return, line) { E = e };
                    }
                    case "const": return ParseDeclaration(true);
                    case "else": throw Syntax("'else' בלי 'if' לפניו");
                    case "case":
                    case "default": throw Syntax("'" + k + "' מותר רק בתוך switch");
                }
            }
            if (IsDeclStart()) return ParseDeclaration(true);
            var ex = ParseExpr();
            CheckExprStatement(ex);
            ExpectOp(";");
            return new Stmt(SK.Expr, line) { E = ex };
        }

        void CheckExprStatement(Expr e)
        {
            if (e.K == EK.Assign || e.K == EK.IncDec || e.K == EK.Call) return;
            throw Syntax("זו לא פקודה תקינה. ביטוי כמו זה לא עושה כלום (אולי חסר '=' או קריאה לפונקציה?)", e.Line);
        }

        Stmt ParseFor()
        {
            int line = Cur.Line;
            Advance();
            ExpectOp("(");
            var inits = new List<Stmt>();
            if (!IsOp(";"))
            {
                if (IsDeclStart()) inits.Add(ParseDeclaration(false));
                else
                {
                    do
                    {
                        var e = ParseExpr();
                        CheckExprStatement(e);
                        inits.Add(new Stmt(SK.Expr, e.Line) { E = e });
                    } while (Accept(","));
                }
            }
            ExpectOp(";");
            Expr cond = null;
            if (!IsOp(";")) cond = ParseExpr();
            ExpectOp(";");
            var updates = new List<Expr>();
            if (!IsOp(")"))
            {
                do
                {
                    var e = ParseExpr();
                    CheckExprStatement(e);
                    updates.Add(e);
                } while (Accept(","));
            }
            ExpectOp(")");
            var body = ParseStatement();
            return new Stmt(SK.For, line) { Inits = inits, E = cond, Updates = updates, S1 = body };
        }

        bool Terminates(Stmt s)
        {
            switch (s.K)
            {
                case SK.Break: case SK.Return: case SK.Continue: return true;
                case SK.Block: return s.Body.Count > 0 && Terminates(s.Body[s.Body.Count - 1]);
                default: return false;
            }
        }

        Stmt ParseSwitch()
        {
            int line = Cur.Line;
            Advance();
            ExpectOp("(");
            var subject = ParseExpr();
            ExpectOp(")");
            ExpectOp("{");
            var sections = new List<SwitchSection>();
            while (!IsOp("}"))
            {
                var labels = new List<Expr>();
                while (true)
                {
                    if (AcceptKw("case")) { labels.Add(ParseTernary()); ExpectOp(":"); }
                    else if (AcceptKw("default")) { labels.Add(null); ExpectOp(":"); }
                    else break;
                }
                if (labels.Count == 0) throw Syntax("בתוך switch צריך לכתוב case או default, ולא " + Cur.Describe());
                var body = new List<Stmt>();
                while (!IsOp("}") && !IsKw("case") && !IsKw("default"))
                {
                    if (Cur.K == TK.Eof) throw Syntax("חסר '}' בסוף ה-switch");
                    body.Add(ParseStatement());
                }
                if (body.Count > 0 && !Terminates(body[body.Count - 1]))
                    throw Syntax("חסר break בסוף ה-case. ב-C# אי אפשר 'ליפול' ל-case הבא", body[body.Count - 1].Line);
                if (body.Count == 0 && IsOp("}"))
                    throw Syntax("חסר break (או return) בסוף ה-case האחרון", PrevLine);
                sections.Add(new SwitchSection { Labels = labels, Body = body });
            }
            ExpectOp("}");
            return new Stmt(SK.Switch, line) { E = subject, Sections = sections };
        }

        // ---------- expressions ----------

        Expr ParseExpr() { return ParseAssignment(); }

        static readonly HashSet<string> AssignOps = new HashSet<string> { "=", "+=", "-=", "*=", "/=", "%=" };

        Expr ParseAssignment()
        {
            var lhs = ParseTernary();
            if (Cur.K == TK.Op && AssignOps.Contains(Cur.S))
            {
                string o = Cur.S;
                int line = Cur.Line;
                if (lhs.K != EK.Name && lhs.K != EK.Index && lhs.K != EK.Member)
                    throw Syntax("אפשר לתת ערך (=) רק למשתנה או לאיבר של מערך", line);
                Advance();
                var rhs = ParseAssignment();
                return new Expr(EK.Assign, line) { S = o, A = lhs, B = rhs };
            }
            return lhs;
        }

        Expr ParseTernary()
        {
            var c = ParseBinary(0);
            if (IsOp("?"))
            {
                int line = Cur.Line;
                Advance();
                var a = ParseExpr();
                ExpectOp(":");
                var b = ParseExpr();
                return new Expr(EK.Ternary, line) { A = c, B = a, C = b };
            }
            return c;
        }

        static readonly string[][] Levels = {
            new[] { "||" }, new[] { "&&" }, new[] { "==", "!=" }, new[] { "<", ">", "<=", ">=" }, new[] { "+", "-" }, new[] { "*", "/", "%" } };

        Expr ParseBinary(int level)
        {
            if (level == Levels.Length) return ParseUnary();
            var l = ParseBinary(level + 1);
            while (Cur.K == TK.Op && Array.IndexOf(Levels[level], Cur.S) >= 0)
            {
                string o = Cur.S;
                int line = Cur.Line;
                Advance();
                var r = ParseBinary(level + 1);
                l = new Expr(EK.Binary, line) { S = o, A = l, B = r };
            }
            return l;
        }

        void CheckTarget(Expr e)
        {
            if (e.K == EK.Name || e.K == EK.Index || e.K == EK.Member) return;
            throw Syntax("++ ו-- אפשר להפעיל רק על משתנה, תכונה או איבר של מערך", e.Line);
        }

        Expr ParseUnary()
        {
            int line = Cur.Line;
            if (Cur.K == TK.Op)
            {
                string o = Cur.S;
                if (o == "-" || o == "+" || o == "!")
                {
                    Advance();
                    if (o == "-" && Cur.K == TK.Int && Cur.N == 2147483648L)
                    {
                        Advance();
                        return new Expr(EK.Lit, line) { Lit = Value.Int(int.MinValue) };
                    }
                    return new Expr(EK.Unary, line) { S = o, A = ParseUnary() };
                }
                if (o == "++" || o == "--")
                {
                    Advance();
                    var t = ParseUnary();
                    CheckTarget(t);
                    return new Expr(EK.IncDec, line) { A = t, Delta = o == "++" ? 1 : -1, Prefix = true };
                }
                if (o == "(" && PeekTok(1).K == TK.Kw && CastTypes.Contains(PeekTok(1).S) && PeekTok(2).IsOp(")"))
                {
                    string k = PeekTok(1).S;
                    Advance(); Advance(); Advance();
                    var operand = ParseUnary();
                    return new Expr(EK.Cast, line) { Type = new TypeRef(k, 0), A = operand };
                }
            }
            return ParsePostfix();
        }

        Expr ParsePostfix()
        {
            var e = ParsePrimary();
            while (true)
            {
                int line = Cur.Line;
                if (IsOp("."))
                {
                    Advance();
                    if (Cur.K != TK.Ident) throw Syntax("אחרי '.' ציפיתי לשם אבל מצאתי " + Cur.Describe());
                    string n = Cur.S;
                    Advance();
                    e = new Expr(EK.Member, line) { A = e, S = n };
                }
                else if (IsOp("("))
                {
                    Advance();
                    var args = new List<Expr>();
                    if (!IsOp(")")) { do { args.Add(ParseExpr()); } while (Accept(",")); }
                    ExpectOp(")");
                    e = new Expr(EK.Call, line) { A = e, Args = args };
                }
                else if (IsOp("["))
                {
                    Advance();
                    var idx = new List<Expr>();
                    do { idx.Add(ParseExpr()); } while (Accept(","));
                    ExpectOp("]");
                    e = new Expr(EK.Index, line) { A = e, Args = idx };
                }
                else if (IsOp("++") || IsOp("--"))
                {
                    CheckTarget(e);
                    int d = IsOp("++") ? 1 : -1;
                    Advance();
                    e = new Expr(EK.IncDec, line) { A = e, Delta = d, Prefix = false };
                }
                else break;
            }
            return e;
        }

        Expr ParsePrimary()
        {
            int line = Cur.Line;
            switch (Cur.K)
            {
                case TK.Int:
                {
                    long n = Cur.N;
                    if (n > int.MaxValue) throw Syntax("המספר " + n + " גדול מדי עבור int");
                    Advance();
                    return new Expr(EK.Lit, line) { Lit = Value.Int((int)n) };
                }
                case TK.Double: { double d = Cur.D; Advance(); return new Expr(EK.Lit, line) { Lit = Value.Dbl(d) }; }
                case TK.String: { string s = Cur.S; Advance(); return new Expr(EK.Lit, line) { Lit = Value.Str(s) }; }
                case TK.Char: { int c = Cur.C; Advance(); return new Expr(EK.Lit, line) { Lit = Value.Char(c) }; }
                case TK.Interp:
                {
                    var raw = Cur.Raw;
                    Advance();
                    return new Expr(EK.Interp, line) { Pieces = BuildInterp(raw, line) };
                }
                case TK.Kw:
                {
                    string k = Cur.S;
                    switch (k)
                    {
                        case "true": Advance(); return new Expr(EK.Lit, line) { Lit = Value.Bool(true) };
                        case "false": Advance(); return new Expr(EK.Lit, line) { Lit = Value.Bool(false) };
                        case "null": Advance(); return new Expr(EK.Lit, line) { Lit = Value.Null };
                        case "new": return ParseNew();
                        case "this": Advance(); return new Expr(EK.This, line);
                        case "int": case "double": case "string": case "char": case "bool":
                            if (PeekTok().IsOp(".")) { Advance(); return new Expr(EK.Name, line) { S = k }; }
                            throw Syntax("כאן ציפיתי לערך או משתנה, אבל מצאתי את הטיפוס '" + k + "'");
                        default:
                            throw Syntax("כאן ציפיתי לביטוי אבל מצאתי " + Cur.Describe());
                    }
                }
                case TK.Ident:
                {
                    string n = Cur.S;
                    Advance();
                    if (n == "System" && IsOp(".") && PeekTok().K == TK.Ident)
                    {
                        string next = PeekTok().S;
                        Advance(); Advance();
                        return new Expr(EK.Name, line) { S = next };
                    }
                    return new Expr(EK.Name, line) { S = n };
                }
                case TK.Op when Cur.S == "(":
                {
                    Advance();
                    var e = ParseExpr();
                    ExpectOp(")");
                    return e;
                }
                default:
                    throw Syntax("כאן ציפיתי לביטוי (ערך, משתנה או חישוב) אבל מצאתי " + Cur.Describe());
            }
        }

        Expr ParseNew()
        {
            int line = Cur.Line;
            Advance();
            string bse;
            if (Cur.K == TK.Kw && CastTypes.Contains(Cur.S)) bse = Cur.S;
            else if (Cur.K == TK.Ident) bse = Cur.S;
            else throw Syntax("אחרי new ציפיתי לשם של טיפוס");
            Advance();
            if ((bse == "Random" || classNames.Contains(bse)) && IsOp("("))
            {
                Advance();
                var args = new List<Expr>();
                if (!IsOp(")")) { do { args.Add(ParseExpr()); } while (Accept(",")); }
                ExpectOp(")");
                return new Expr(EK.NewObject, line) { S = bse, Args = args };
            }
            if ((!KnownTypes.Contains(bse) && !classNames.Contains(bse)) || bse == "var")
                throw Syntax("יצירת אובייקטים מהטיפוס '" + bse + "' עדיין לא נתמכת", line);
            if (!IsOp("["))
            {
                if (bse == "Random" || classNames.Contains(bse))
                    throw Syntax("אחרי new " + bse + " חסרים סוגריים (). כדי ליצור אובייקט כתוב: new " + bse + "()", line);
                throw Syntax("אחרי new " + bse + " ציפיתי ל-[ (יצירת מערך), למשל new " + bse + "[5]");
            }
            Advance();
            if (IsOp("]") || IsOp(","))
            {
                int rank = 1;
                if (Accept(",")) rank = 2;
                ExpectOp("]");
                if (!IsOp("{")) throw Syntax("אחרי new " + bse + "[] חייב להופיע {ערכים}, או שצריך לכתוב את גודל המערך בתוך [ ]");
                return ParseArrayInit(bse, rank);
            }
            var sizes = new List<Expr>();
            do { sizes.Add(ParseExpr()); } while (Accept(","));
            ExpectOp("]");
            if (sizes.Count > 2) throw Syntax("מערכים עד שני ממדים נתמכים", line);
            if (IsOp("[")) throw Syntax("מערכים מקוננים ([][]) לא נתמכים", line);
            if (IsOp("{")) return ParseArrayInit(bse, sizes.Count);
            return new Expr(EK.NewArray, line) { S = bse, Args = sizes };
        }

        Expr ParseArrayInit(string bse, int rank)
        {
            int line = Cur.Line;
            ExpectOp("{");
            var items = new List<Expr>();
            while (!IsOp("}"))
            {
                if (rank == 2)
                {
                    if (!IsOp("{")) throw Syntax("במערך דו-מימדי כל שורה צריכה להיות בתוך { }");
                    items.Add(ParseArrayInit(bse, 1));
                }
                else items.Add(ParseExpr());
                if (!Accept(",")) break;
            }
            ExpectOp("}");
            return new Expr(EK.ArrayLit, line) { S = bse, Rank = rank, Args = items };
        }

        // ---------- interpolated strings ----------

        List<InterpPiece> BuildInterp(List<InterpRaw> raw, int line)
        {
            var outp = new List<InterpPiece>();
            foreach (var r in raw)
            {
                if (!r.IsCode) { outp.Add(new InterpPiece { Text = r.Text }); continue; }
                string code, fmt; int? align;
                SplitInterp(r.Text, out code, out align, out fmt);
                var ts = new Lexer(code, line).Tokenize();
                var sub = new Parser(ts, classNames);
                if (sub.Cur.K == TK.Eof) throw Syntax("יש {} ריק בתוך מחרוזת", line);
                var e = sub.ParseExpr();
                if (sub.Cur.K != TK.Eof) throw Syntax("ביטוי לא תקין בתוך {" + r.Text + "}", line);
                outp.Add(new InterpPiece { Expr = e, Format = fmt, Align = align });
            }
            return outp;
        }

        static void SplitInterp(string code, out string exprOut, out int? align, out string fmt)
        {
            int depth = 0; bool inStr = false; int colon = -1;
            for (int k = 0; k < code.Length; k++)
            {
                char ch = code[k];
                if (ch == '"') inStr = !inStr;
                if (inStr) continue;
                if ("([{".IndexOf(ch) >= 0) depth++;
                if (")]}".IndexOf(ch) >= 0) depth--;
                if (ch == ':' && depth == 0) { colon = k; break; }
            }
            string exprPart = code;
            fmt = null;
            if (colon >= 0) { exprPart = code.Substring(0, colon); fmt = code.Substring(colon + 1); }
            align = null;
            depth = 0; inStr = false;
            for (int k = 0; k < exprPart.Length; k++)
            {
                char ch = exprPart[k];
                if (ch == '"') inStr = !inStr;
                if (inStr) continue;
                if ("([{".IndexOf(ch) >= 0) depth++;
                if (")]}".IndexOf(ch) >= 0) depth--;
                if (ch == ',' && depth == 0)
                {
                    int a;
                    if (int.TryParse(exprPart.Substring(k + 1).Trim(), out a)) align = a;
                    exprPart = exprPart.Substring(0, k);
                    break;
                }
            }
            exprOut = exprPart;
        }
    }
}
