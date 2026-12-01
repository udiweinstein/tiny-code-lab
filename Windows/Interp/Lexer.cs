using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TinyCodeLab.Interp
{
    public enum TK { Ident, Kw, Int, Double, String, Char, Interp, Op, Eof }

    public sealed class InterpRaw { public bool IsCode; public string Text; }

    public sealed class Tok
    {
        public TK K;
        public string S;
        public long N;
        public double D;
        public ushort C;
        public List<InterpRaw> Raw;
        public int Line;
        public bool IsOp(string s) { return K == TK.Op && S == s; }
        public bool IsKw(string s) { return K == TK.Kw && S == s; }
        public string Describe()
        {
            switch (K)
            {
                case TK.Ident: case TK.Kw: return "'" + S + "'";
                case TK.Int: return "'" + N + "'";
                case TK.Double: return "'" + D.ToString(CultureInfo.InvariantCulture) + "'";
                case TK.String: case TK.Interp: return "מחרוזת";
                case TK.Char: return "תו";
                case TK.Op: return "'" + S + "'";
                default: return "סוף הקובץ";
            }
        }
    }

    public sealed class Lexer
    {
        public static readonly HashSet<string> Keywords = new HashSet<string> {
            "using", "namespace", "class", "static", "void", "int", "double", "char", "string", "bool",
            "const", "var", "if", "else", "switch", "case", "break", "default", "for", "while", "do",
            "foreach", "in", "continue", "return", "new", "true", "false", "null",
            "public", "private", "protected", "internal", "readonly", "this", "override",
            "virtual", "abstract", "sealed", "base", "interface", "struct", "enum",
        };
        static readonly HashSet<string> TwoCharOps = new HashSet<string> { "=>", "++", "--", "+=", "-=", "*=", "/=", "%=", "==", "!=", "<=", ">=", "&&", "||" };
        const string OneCharOps = "+-*/%=<>!?:;,.()[]{}&|^";

        readonly string s;
        int i;
        int line;

        public Lexer(string src, int line = 1) { s = src; this.line = line; }

        CSError Err(string m) { return new CSError(ErrKind.Syntax, m, line); }
        int Peek(int o = 0) { return i + o < s.Length ? s[i + o] : -1; }
        static bool IsIdStart(int c) { return c == '_' || (c >= 0 && char.IsLetter((char)c)); }
        static bool IsDigit(int c) { return c >= '0' && c <= '9'; }

        public List<Tok> Tokenize()
        {
            var outp = new List<Tok>();
            while (Peek() >= 0)
            {
                int c = Peek();
                if (c == '\n') { line++; i++; continue; }
                if (char.IsWhiteSpace((char)c)) { i++; continue; }
                if (c == '/' && Peek(1) == '/') { while (Peek() >= 0 && Peek() != '\n') i++; continue; }
                if (c == '/' && Peek(1) == '*')
                {
                    i += 2;
                    bool closed = false;
                    while (Peek() >= 0)
                    {
                        if (Peek() == '*' && Peek(1) == '/') { i += 2; closed = true; break; }
                        if (Peek() == '\n') line++;
                        i++;
                    }
                    if (!closed) throw Err("הערה שנפתחה ב-/* לא נסגרה עם */");
                    continue;
                }
                int startLine = line;
                if (c == '$' && Peek(1) == '"')
                {
                    i += 2;
                    outp.Add(new Tok { K = TK.Interp, Raw = ReadInterp(), Line = startLine });
                    continue;
                }
                if (c == '@' && Peek(1) == '"')
                {
                    i += 2;
                    var sb = new StringBuilder();
                    while (true)
                    {
                        int d = Peek();
                        if (d < 0) throw Err("מחרוזת לא נסגרה (חסר \")");
                        if (d == '"')
                        {
                            if (Peek(1) == '"') { sb.Append('"'); i += 2; continue; }
                            i++; break;
                        }
                        if (d == '\n') line++;
                        sb.Append((char)d); i++;
                    }
                    outp.Add(new Tok { K = TK.String, S = sb.ToString(), Line = startLine });
                    continue;
                }
                if (c == '"')
                {
                    i++;
                    var sb = new StringBuilder();
                    while (true)
                    {
                        int d = Peek();
                        if (d < 0 || d == '\n') throw Err("מחרוזת לא נסגרה (חסר \" בסוף המחרוזת)");
                        if (d == '"') { i++; break; }
                        if (d == '\\') { i++; sb.Append(ReadEscape()); continue; }
                        sb.Append((char)d); i++;
                    }
                    outp.Add(new Tok { K = TK.String, S = sb.ToString(), Line = startLine });
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    int d = Peek();
                    if (d < 0 || d == '\n') throw Err("תו לא תקין");
                    char ch;
                    if (d == '\\') { i++; ch = ReadEscape(); } else { ch = (char)d; i++; }
                    if (Peek() != '\'') throw Err("ליטרל של תו חייב להכיל תו אחד בלבד, בין גרשיים בודדים, למשל 'a'");
                    i++;
                    outp.Add(new Tok { K = TK.Char, C = ch, Line = startLine });
                    continue;
                }
                if (IsDigit(c))
                {
                    int j = i;
                    Func<int, bool> dig = k => k < s.Length && IsDigit(s[k]);
                    while (dig(j)) j++;
                    bool isD = false;
                    if (j < s.Length && s[j] == '.' && dig(j + 1))
                    {
                        isD = true; j++;
                        while (dig(j)) j++;
                    }
                    if (j < s.Length && (s[j] == 'e' || s[j] == 'E'))
                    {
                        if (dig(j + 1)) { isD = true; j++; while (dig(j)) j++; }
                        else if (j + 2 < s.Length && (s[j + 1] == '+' || s[j + 1] == '-') && dig(j + 2))
                        {
                            isD = true; j += 2; while (dig(j)) j++;
                        }
                    }
                    string text = s.Substring(i, j - i);
                    if (j < s.Length && (s[j] == 'd' || s[j] == 'D')) { isD = true; j++; }
                    i = j;
                    if (isD)
                    {
                        double dv;
                        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out dv);
                        outp.Add(new Tok { K = TK.Double, D = dv, Line = startLine });
                    }
                    else
                    {
                        long n;
                        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n > 2147483648L)
                            throw Err("המספר " + text + " גדול מדי עבור int");
                        outp.Add(new Tok { K = TK.Int, N = n, Line = startLine });
                    }
                    continue;
                }
                if (IsIdStart(c))
                {
                    int st = i;
                    while (Peek() >= 0 && (IsIdStart(Peek()) || IsDigit(Peek()))) i++;
                    string name = s.Substring(st, i - st);
                    outp.Add(new Tok { K = Keywords.Contains(name) ? TK.Kw : TK.Ident, S = name, Line = startLine });
                    continue;
                }
                if (Peek(1) >= 0)
                {
                    string two = new string(new[] { (char)c, (char)Peek(1) });
                    if (TwoCharOps.Contains(two))
                    {
                        i += 2;
                        outp.Add(new Tok { K = TK.Op, S = two, Line = startLine });
                        continue;
                    }
                }
                if (OneCharOps.IndexOf((char)c) >= 0)
                {
                    i++;
                    outp.Add(new Tok { K = TK.Op, S = ((char)c).ToString(), Line = startLine });
                    continue;
                }
                throw Err("התו '" + (char)c + "' לא מוכר בשפה");
            }
            outp.Add(new Tok { K = TK.Eof, Line = line });
            return outp;
        }

        char ReadEscape()
        {
            int e = Peek();
            if (e < 0) throw Err("רצף בריחה לא שלם");
            i++;
            switch (e)
            {
                case 'n': return '\n';
                case 't': return '\t';
                case 'r': return '\r';
                case '0': return '\0';
                case '\\': return '\\';
                case '\'': return '\'';
                case '"': return '"';
                case 'u':
                    var hex = new StringBuilder();
                    for (int k = 0; k < 4; k++)
                    {
                        int h = Peek();
                        if (h < 0 || Uri.IsHexDigit((char)h) == false) throw Err("רצף \\u חייב להיות ארבע ספרות הקסדצימליות");
                        hex.Append((char)h); i++;
                    }
                    return (char)Convert.ToInt32(hex.ToString(), 16);
                default: throw Err("רצף בריחה לא מוכר: \\" + (char)e);
            }
        }

        List<InterpRaw> ReadInterp()
        {
            var pieces = new List<InterpRaw>();
            var text = new StringBuilder();
            while (true)
            {
                int c = Peek();
                if (c < 0 || c == '\n') throw Err("מחרוזת לא נסגרה (חסר \" בסוף המחרוזת)");
                if (c == '"') { i++; break; }
                if (c == '\\') { i++; text.Append(ReadEscape()); continue; }
                if (c == '{')
                {
                    if (Peek(1) == '{') { text.Append('{'); i += 2; continue; }
                    i++;
                    if (text.Length > 0) { pieces.Add(new InterpRaw { Text = text.ToString() }); text.Clear(); }
                    var code = new StringBuilder();
                    while (true)
                    {
                        int d = Peek();
                        if (d < 0 || d == '\n') throw Err("חסר '}' בתוך המחרוזת");
                        if (d == '}') { i++; break; }
                        if (d == '"')
                        {
                            code.Append((char)d); i++;
                            while (Peek() >= 0 && Peek() != '"' && Peek() != '\n')
                            {
                                code.Append((char)Peek());
                                if (Peek() == '\\') { i++; if (Peek() >= 0) code.Append((char)Peek()); }
                                i++;
                            }
                            if (Peek() == '"') { code.Append('"'); i++; }
                            continue;
                        }
                        code.Append((char)d); i++;
                    }
                    pieces.Add(new InterpRaw { IsCode = true, Text = code.ToString() });
                    continue;
                }
                if (c == '}')
                {
                    if (Peek(1) == '}') { text.Append('}'); i += 2; continue; }
                    throw Err("'}' בודד בתוך מחרוזת. כדי להדפיס אותו כתוב '}}'");
                }
                text.Append((char)c); i++;
            }
            if (text.Length > 0) pieces.Add(new InterpRaw { Text = text.ToString() });
            return pieces;
        }
    }
}
