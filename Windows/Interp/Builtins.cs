using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

namespace TinyCodeLab.Interp
{
    static class Fmt
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string CharString(int c) { return ((char)c).ToString(); }

        /// <summary>Shortest digits that round-trip, plus the decimal exponent of the first digit.</summary>
        static void Shortest(double a, out string digits, out int exp)
        {
            digits = "0"; exp = 0;
            for (int p = 1; p <= 17; p++)
            {
                string s = a.ToString("E" + (p - 1), Inv);
                if (double.Parse(s, Inv) == a)
                {
                    int e = s.IndexOf('E');
                    digits = s.Substring(0, e).Replace(".", "");
                    exp = int.Parse(s.Substring(e + 1), Inv);
                    break;
                }
            }
            digits = digits.TrimEnd('0');
            if (digits.Length == 0) digits = "0";
        }

        public static string CsDouble(double d)
        {
            if (double.IsNaN(d)) return "NaN";
            if (double.IsInfinity(d)) return d < 0 ? "-Infinity" : "Infinity";
            if (d == 0) return (1 / d < 0) ? "-0" : "0";
            string digits; int exp;
            Shortest(Math.Abs(d), out digits, out exp);
            string outp;
            if (exp >= 15 || exp < -5)
            {
                string first = digits.Substring(0, 1), rest = digits.Substring(1);
                string m = rest.Length == 0 ? first : first + "." + rest;
                int ea = Math.Abs(exp);
                outp = m + "E" + (exp < 0 ? "-" : "+") + (ea < 10 ? "0" : "") + ea;
            }
            else if (exp >= 0)
            {
                if (digits.Length <= exp + 1) outp = digits + new string('0', exp + 1 - digits.Length);
                else outp = digits.Substring(0, exp + 1) + "." + digits.Substring(exp + 1);
            }
            else outp = "0." + new string('0', -exp - 1) + digits;
            return d < 0 ? "-" + outp : outp;
        }

        /// <summary>Fixed-point text like .NET "F2": exact value, exact ties round away from zero.</summary>
        public static string FixedNet(double d, int places)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return CsDouble(d);
            if (places < 0 || places > 15 || Math.Abs(d) >= 1e15) return d.ToString("F" + Math.Max(0, Math.Min(places, 99)), Inv);
            long bits = BitConverter.DoubleToInt64Bits(Math.Abs(d));
            int ex = (int)((bits >> 52) & 0x7FF);
            long frac = bits & 0xFFFFFFFFFFFFFL;
            BigInteger m; int e;
            if (ex == 0) { m = frac; e = -1074; } else { m = frac | (1L << 52); e = ex - 1075; }
            BigInteger pow10 = BigInteger.Pow(10, places);
            BigInteger n;
            if (e >= 0) n = m * BigInteger.Pow(2, e) * pow10;
            else
            {
                BigInteger num = m * pow10, den = BigInteger.Pow(2, -e);
                n = (2 * num + den) / (2 * den);
            }
            string s = n.ToString();
            if (s.Length < places + 1) s = new string('0', places + 1 - s.Length) + s;
            string res = places > 0 ? s.Substring(0, s.Length - places) + "." + s.Substring(s.Length - places) : s;
            bool neg = d < 0 || (d == 0 && 1 / d < 0);
            return neg ? "-" + res : res;
        }

        public static string Display(Value v)
        {
            switch (v.K)
            {
                case VK.Int: return v.I.ToString(Inv);
                case VK.Double: return CsDouble(v.D);
                case VK.Bool: return v.B ? "True" : "False";
                case VK.Char: return CharString(v.I);
                case VK.String: return v.S;
                case VK.Array:
                {
                    string nm;
                    switch (v.A.Base)
                    {
                        case "int": nm = "System.Int32"; break;
                        case "double": nm = "System.Double"; break;
                        case "string": nm = "System.String"; break;
                        case "char": nm = "System.Char"; break;
                        case "bool": nm = "System.Boolean"; break;
                        default: nm = v.A.Base; break;
                    }
                    return nm + "[" + (v.A.Rank == 2 ? "," : "") + "]";
                }
                case VK.Random: return "System.Random";
                case VK.Object: return v.O.Cls.Name;
                default: return "";
            }
        }
    }

    public sealed partial class Interpreter
    {
        string FormatValue(Value v, string fmt, int line)
        {
            if (v.K == VK.Object) return Str(v, line);
            if (string.IsNullOrEmpty(fmt)) return Fmt.Display(v);
            string kind = fmt.Substring(0, 1).ToUpperInvariant();
            string nStr = fmt.Substring(1);
            int? n = null;
            int nn;
            if (nStr.Length > 0 && int.TryParse(nStr, NumberStyles.None, CultureInfo.InvariantCulture, out nn)) n = nn;
            switch (kind)
            {
                case "F":
                    if (!IsNum(v)) return Fmt.Display(v);
                    return Fmt.FixedNet(Dbl(v), n ?? 2);
                case "N":
                {
                    if (!IsNum(v)) return Fmt.Display(v);
                    string s = Fmt.FixedNet(Dbl(v), n ?? 2);
                    bool neg = s.StartsWith("-");
                    if (neg) s = s.Substring(1);
                    int dot = s.IndexOf('.');
                    string ip = dot >= 0 ? s.Substring(0, dot) : s, fp = dot >= 0 ? s.Substring(dot) : "";
                    var sb = new StringBuilder();
                    for (int i = 0; i < ip.Length; i++)
                    {
                        if (i > 0 && (ip.Length - i) % 3 == 0) sb.Append(',');
                        sb.Append(ip[i]);
                    }
                    return (neg ? "-" : "") + sb + fp;
                }
                case "D":
                {
                    if (v.K != VK.Int) return Fmt.Display(v);
                    string body = Math.Abs((long)v.I).ToString(CultureInfo.InvariantCulture);
                    string padded = new string('0', Math.Max(0, (n ?? 0) - body.Length)) + body;
                    return v.I < 0 ? "-" + padded : padded;
                }
                default:
                    if (fmt == "0.00" || fmt == "0.0" || fmt == "0.000" || fmt == "0.#" || fmt == "#.##")
                    {
                        if (!IsNum(v)) return Fmt.Display(v);
                        int places = fmt.Split('.').Last().Length;
                        return Fmt.FixedNet(Dbl(v), places);
                    }
                    return Fmt.Display(v);
            }
        }

        string Composite(string fmt, Value[] args, int line)
        {
            var outp = new StringBuilder();
            int i = 0;
            while (i < fmt.Length)
            {
                char c = fmt[i];
                if (c == '{')
                {
                    if (i + 1 < fmt.Length && fmt[i + 1] == '{') { outp.Append('{'); i += 2; continue; }
                    int close = fmt.IndexOf('}', i);
                    if (close < 0) throw Rt("בטקסט העיצוב חסר '}' (FormatException)", line);
                    string inner = fmt.Substring(i + 1, close - i - 1);
                    string spec = null;
                    int ci = inner.IndexOf(':');
                    if (ci >= 0) { spec = inner.Substring(ci + 1); inner = inner.Substring(0, ci); }
                    int? align = null;
                    ci = inner.IndexOf(',');
                    if (ci >= 0)
                    {
                        int a;
                        if (int.TryParse(inner.Substring(ci + 1).Trim(), out a)) align = a;
                        inner = inner.Substring(0, ci);
                    }
                    int idx;
                    if (!int.TryParse(inner.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out idx))
                        throw Rt("בטקסט העיצוב '{" + inner + "}' אינו אינדקס תקין. צריך לכתוב {0}, {1} ...", line);
                    if (idx >= args.Length)
                        throw Rt("בטקסט העיצוב יש {" + idx + "} אבל נשלחו רק " + args.Length + " ערכים אחרי הטקסט", line);
                    string s = FormatValue(args[idx], spec, line);
                    if (align.HasValue)
                    {
                        int a = align.Value, w = Math.Abs(a);
                        if (s.Length < w)
                        {
                            string pad = new string(' ', w - s.Length);
                            s = a > 0 ? pad + s : s + pad;
                        }
                    }
                    outp.Append(s);
                    i = close + 1;
                }
                else if (c == '}')
                {
                    if (i + 1 < fmt.Length && fmt[i + 1] == '}') { outp.Append('}'); i += 2; continue; }
                    throw Rt("בטקסט העיצוב יש '}' בודד (FormatException)", line);
                }
                else { outp.Append(c); i++; }
            }
            return outp.ToString();
        }

        string ConsoleText(Value[] args, int line)
        {
            if (args.Length == 0) return "";
            if (args.Length == 1) return Str(args[0], line);
            if (args[0].K != VK.String)
                throw Rt("כשמדפיסים כמה ערכים, הראשון חייב להיות טקסט עיצוב כמו \"{0} {1}\"", line);
            return Composite(args[0].S, args.Skip(1).ToArray(), line);
        }

        void NeedArgs(string cn, string m, Value[] args, int n, int line)
        {
            if (args.Length != n) throw Rt(cn + "." + m + " מצפה ל-" + n + " פרמטרים, אבל נשלחו " + args.Length, line);
        }

        Value CallStatic(string cn, string m, Value[] args, int line)
        {
            switch (cn)
            {
                case "Console":
                    switch (m)
                    {
                        case "WriteLine": Emit(ConsoleText(args, line) + "\n"); return Value.Void;
                        case "Write":
                            if (args.Length == 0) throw Rt("Console.Write צריך לקבל ערך להדפסה", line);
                            Emit(ConsoleText(args, line)); return Value.Void;
                        case "ReadLine":
                        {
                            Tick();
                            string s = io.ReadLine();
                            Tick();
                            return s != null ? Value.Str(s) : Value.Null;
                        }
                        case "Clear": io.Clear(); return Value.Void;
                        default: throw Rt("הפקודה Console." + m + " לא נתמכת", line);
                    }
                case "Convert" when m == "ToString":
                    NeedArgs(cn, m, args, 1, line);
                    return Value.Str(Str(args[0], line));
                case "int" when m == "Parse":
                case "Convert" when m == "ToInt32":
                {
                    NeedArgs(cn, m, args, 1, line);
                    if (args[0].K == VK.Int) return args[0];
                    if (args[0].K == VK.Double && cn == "Convert")
                        return Cast(Value.Dbl(Math.Round(args[0].D, MidpointRounding.ToEven)), new TypeRef("int", 0), line);
                    if (args[0].K != VK.String)
                    {
                        if (args[0].K == VK.Null) throw Rt("אי אפשר להמיר null למספר (אולי ReadLine החזיר null?)", line);
                        throw Rt(cn + "." + m + " מצפה לטקסט", line);
                    }
                    string t = args[0].S.Trim(' ', '\t');
                    long n;
                    if (!long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n))
                    {
                        // a huge integer is an overflow, anything else is a format error
                        bool digitsOnly = t.Length > 0 && t.TrimStart('+', '-').All(ch => ch >= '0' && ch <= '9') && t.TrimStart('+', '-').Length > 0;
                        if (digitsOnly && t.TrimStart('+', '-').Length > 18)
                            throw Rt("המספר " + t + " גדול מדי עבור int (OverflowException)", line);
                        throw Rt("הטקסט \"" + args[0].S + "\" אינו מספר שלם תקין (FormatException)", line);
                    }
                    if (n < int.MinValue || n > int.MaxValue) throw Rt("המספר " + n + " גדול מדי עבור int (OverflowException)", line);
                    return Value.Int((int)n);
                }
                case "double" when m == "Parse":
                case "Convert" when m == "ToDouble":
                {
                    NeedArgs(cn, m, args, 1, line);
                    if (IsNum(args[0])) return Value.Dbl(Dbl(args[0]));
                    if (args[0].K != VK.String)
                    {
                        if (args[0].K == VK.Null) throw Rt("אי אפשר להמיר null למספר (אולי ReadLine החזיר null?)", line);
                        throw Rt(cn + "." + m + " מצפה לטקסט", line);
                    }
                    string t = args[0].S.Trim(' ', '\t');
                    double d;
                    bool okChars = t.All(ch => "0123456789+-.eE".IndexOf(ch) >= 0);
                    if (!okChars || t.Length == 0 || !double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                        throw Rt("הטקסט \"" + args[0].S + "\" אינו מספר תקין (FormatException)", line);
                    return Value.Dbl(d);
                }
                case "char":
                {
                    NeedArgs(cn, m, args, 1, line);
                    if (args[0].K != VK.Char) throw Rt("char." + m + " מצפה לתו", line);
                    char c = (char)args[0].I;
                    switch (m)
                    {
                        case "IsDigit": return Value.Bool(char.IsDigit(c));
                        case "IsLetter": return Value.Bool(char.IsLetter(c));
                        case "IsUpper": return Value.Bool(char.IsUpper(c));
                        case "IsLower": return Value.Bool(char.IsLower(c));
                        case "IsWhiteSpace": return Value.Bool(char.IsWhiteSpace(c));
                        case "ToUpper": return Value.Char(char.ToUpperInvariant(c));
                        case "ToLower": return Value.Char(char.ToLowerInvariant(c));
                        default: throw Rt("הפקודה char." + m + " לא נתמכת", line);
                    }
                }
                case "string":
                    if (m == "IsNullOrEmpty")
                    {
                        NeedArgs(cn, m, args, 1, line);
                        if (args[0].K == VK.Null) return Value.Bool(true);
                        if (args[0].K == VK.String) return Value.Bool(args[0].S.Length == 0);
                        throw Rt("string.IsNullOrEmpty מצפה למחרוזת", line);
                    }
                    if (m == "Format")
                    {
                        if (args.Length == 0 || args[0].K != VK.String)
                            throw Rt("string.Format מצפה לטקסט עיצוב כמו \"{0} {1}\" כפרמטר ראשון", line);
                        return Value.Str(Composite(args[0].S, args.Skip(1).ToArray(), line));
                    }
                    throw Rt("הפקודה string." + m + " לא נתמכת", line);
                case "Math": return CallMath(m, args, line);
                default: throw Rt("הפקודה " + cn + "." + m + " לא נתמכת", line);
            }
        }

        static double Log2(double x)
        {
            double r = Math.Log(x) / Math.Log(2);
            double ri = Math.Round(r);
            if (!double.IsNaN(ri) && !double.IsInfinity(ri) && Math.Abs(ri) < 1024 && Math.Pow(2, ri) == x) return ri;
            return r;
        }

        Value CallMath(string m, Value[] args, int line)
        {
            Func<int, double> d = i =>
            {
                if (i >= args.Length || !IsNum(args[i])) throw Rt("Math." + m + " מצפה למספרים", line);
                return Dbl(args[i]);
            };
            bool allInt = args.All(a => a.K == VK.Int);
            switch (m)
            {
                case "Abs":
                    NeedArgs("Math", m, args, 1, line);
                    if (args[0].K == VK.Int) return Value.Int(args[0].I == int.MinValue ? args[0].I : Math.Abs(args[0].I));
                    return Value.Dbl(Math.Abs(d(0)));
                case "Max":
                case "Min":
                {
                    NeedArgs("Math", m, args, 2, line);
                    if (allInt) return Value.Int(m == "Max" ? Math.Max(args[0].I, args[1].I) : Math.Min(args[0].I, args[1].I));
                    double a = d(0), b = d(1);
                    return Value.Dbl(m == "Max" ? Math.Max(a, b) : Math.Min(a, b));
                }
                case "Pow": NeedArgs("Math", m, args, 2, line); return Value.Dbl(Math.Pow(d(0), d(1)));
                case "Sqrt": NeedArgs("Math", m, args, 1, line); return Value.Dbl(Math.Sqrt(d(0)));
                case "Floor": NeedArgs("Math", m, args, 1, line); return Value.Dbl(Math.Floor(d(0)));
                case "Ceiling": NeedArgs("Math", m, args, 1, line); return Value.Dbl(Math.Ceiling(d(0)));
                case "Truncate": NeedArgs("Math", m, args, 1, line); return Value.Dbl(Math.Truncate(d(0)));
                case "Round":
                    if (args.Length == 2 && args[1].K == VK.Int)
                    {
                        double p = Math.Pow(10.0, args[1].I);
                        return Value.Dbl(Math.Round(d(0) * p, MidpointRounding.ToEven) / p);
                    }
                    NeedArgs("Math", m, args, 1, line);
                    return Value.Dbl(Math.Round(d(0), MidpointRounding.ToEven));
                case "Exp": return Value.Dbl(Math.Exp(d(0)));
                case "Cbrt": { double x = d(0); return Value.Dbl(Math.Sign(x) * Math.Pow(Math.Abs(x), 1.0 / 3.0)); }
                case "Asin": return Value.Dbl(Math.Asin(d(0)));
                case "Acos": return Value.Dbl(Math.Acos(d(0)));
                case "Atan": return Value.Dbl(Math.Atan(d(0)));
                case "Atan2": NeedArgs("Math", m, args, 2, line); return Value.Dbl(Math.Atan2(d(0), d(1)));
                case "Log2": return Value.Dbl(Log2(d(0)));
                case "Clamp":
                {
                    NeedArgs("Math", m, args, 3, line);
                    if (allInt)
                    {
                        int v = args[0].I, lo = args[1].I, hi = args[2].I;
                        if (lo > hi) throw Rt("Math.Clamp: הגבול התחתון גדול מהעליון", line);
                        return Value.Int(Math.Min(Math.Max(v, lo), hi));
                    }
                    double lod = d(1), hid = d(2);
                    if (lod > hid) throw Rt("Math.Clamp: הגבול התחתון גדול מהעליון", line);
                    return Value.Dbl(Math.Min(Math.Max(d(0), lod), hid));
                }
                case "Sin": return Value.Dbl(Math.Sin(d(0)));
                case "Cos": return Value.Dbl(Math.Cos(d(0)));
                case "Tan": return Value.Dbl(Math.Tan(d(0)));
                case "Log":
                    if (args.Length == 2) return Value.Dbl(Math.Log(d(0)) / Math.Log(d(1)));
                    return Value.Dbl(Math.Log(d(0)));
                case "Log10": return Value.Dbl(Math.Log10(d(0)));
                case "Sign": { double x = d(0); return Value.Int(x > 0 ? 1 : x < 0 ? -1 : 0); }
                default: throw Rt("הפקודה Math." + m + " לא נתמכת", line);
            }
        }

        Value CallInstance(Value target, string m, Value[] args, int line)
        {
            if (m == "ToString")
            {
                if (args.Length == 0) return Value.Str(Str(target, line));
                if (args.Length == 1 && args[0].K == VK.String) return Value.Str(FormatValue(target, args[0].S, line));
            }
            switch (target.K)
            {
                case VK.Null:
                    throw Rt("אי אפשר להפעיל את '" + m + "' על null (המשתנה עוד לא קיבל ערך, או ש-ReadLine החזיר null)", line);
                case VK.Random:
                {
                    var r = target.R;
                    if (m == "Next" && args.Length == 0) return Value.Int(r.Next(0, int.MaxValue));
                    if (m == "Next" && args.Length == 1)
                    {
                        if (!IntLike(args[0])) throw Rt("Random.Next מצפה למספר שלם", line);
                        if (args[0].I < 0) throw Rt("Random.Next: הערך המקסימלי לא יכול להיות שלילי", line);
                        return Value.Int(r.Next(0, args[0].I));
                    }
                    if (m == "Next" && args.Length == 2)
                    {
                        if (!IntLike(args[0]) || !IntLike(args[1])) throw Rt("Random.Next מצפה למספרים שלמים", line);
                        if (args[0].I > args[1].I) throw Rt("Random.Next(min, max): min גדול מ-max", line);
                        return Value.Int(r.Next(args[0].I, args[1].I));
                    }
                    if (m == "NextDouble" && args.Length == 0) return Value.Dbl(r.NextDouble());
                    throw Rt("ל-Random אין פעולה בשם '" + m + "' עם " + args.Length + " פרמטרים. יש Next() / Next(max) / Next(min, max) / NextDouble()", line);
                }
                case VK.Array:
                {
                    var a = target.A;
                    if (m == "GetLength")
                    {
                        if (args.Length != 1 || !IntLike(args[0]) || args[0].I < 0 || args[0].I >= a.Rank)
                            throw Rt("GetLength מצפה לממד תקין: 0" + (a.Rank == 2 ? " או 1" : ""), line);
                        return Value.Int(a.Dims[args[0].I]);
                    }
                    throw Rt("למערך אין פעולה בשם '" + m + "'", line);
                }
                case VK.String:
                {
                    string s = target.S;
                    Func<int, string> str = i =>
                    {
                        if (i >= args.Length) throw Rt(m + " חסר פרמטר", line);
                        if (args[i].K == VK.String) return args[i].S;
                        if (args[i].K == VK.Char) return Fmt.CharString(args[i].I);
                        throw Rt(m + " מצפה לטקסט או לתו", line);
                    };
                    switch (m)
                    {
                        case "ToUpper": return Value.Str(s.ToUpperInvariant());
                        case "ToLower": return Value.Str(s.ToLowerInvariant());
                        case "Trim": return Value.Str(s.Trim());
                        case "Contains": { string nd = str(0); return Value.Bool(nd.Length == 0 || s.IndexOf(nd, StringComparison.Ordinal) >= 0); }
                        case "StartsWith": return Value.Bool(s.StartsWith(str(0), StringComparison.Ordinal));
                        case "EndsWith": return Value.Bool(s.EndsWith(str(0), StringComparison.Ordinal));
                        case "Replace": { string a = str(0), b = str(1); return Value.Str(a.Length == 0 ? s : s.Replace(a, b)); }
                        case "Equals": return Value.Bool(s == str(0));
                        case "IndexOf":
                        {
                            string nd = str(0);
                            if (nd.Length == 0) return Value.Int(0);
                            return Value.Int(s.IndexOf(nd, StringComparison.Ordinal));
                        }
                        case "Substring":
                        {
                            if (args.Length == 0 || !IntLike(args[0])) throw Rt("Substring מצפה למספר שלם", line);
                            int st = args[0].I;
                            int len = s.Length - st;
                            if (args.Length == 2)
                            {
                                if (!IntLike(args[1])) throw Rt("Substring מצפה למספר שלם", line);
                                len = args[1].I;
                            }
                            if (st < 0 || st > s.Length || len < 0 || (long)st + len > s.Length)
                                throw Rt("Substring יצא מגבולות המחרוזת (אורך המחרוזת " + s.Length + ", התחלה " + st + ", אורך " + len + ")", line);
                            return Value.Str(s.Substring(st, len));
                        }
                        case "Split":
                        {
                            string sep = str(0);
                            var parts = sep.Length == 0 ? new[] { s } : s.Split(new[] { sep }, StringSplitOptions.None);
                            return Value.Arr(new ArrayObj("string", new[] { parts.Length }, parts.Select(Value.Str).ToArray()));
                        }
                        default: throw Rt("למחרוזת אין פעולה בשם '" + m + "' (או שהיא עדיין לא נתמכת)", line);
                    }
                }
                default:
                    throw Rt("ל-" + target.TypeName + " אין פעולה בשם '" + m + "'", line);
            }
        }
    }
}
