using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace TinyCodeLab.Interp
{
    public enum ErrKind { Syntax, Runtime, Stopped }

    public sealed class CSError : Exception
    {
        public readonly ErrKind Kind;
        public readonly string Msg;
        public readonly int Line;
        public CSError(ErrKind kind, string msg, int line) : base(msg) { Kind = kind; Msg = msg; Line = line; }
    }

    public sealed class TypeRef
    {
        public readonly string Name;
        public readonly int Rank;   // 0 = scalar, 1 = T[], 2 = T[,]
        public TypeRef(string name, int rank) { Name = name; Rank = rank; }
        public bool IsArray { get { return Rank > 0; } }
        public override string ToString() { return Name + (Rank == 0 ? "" : Rank == 1 ? "[]" : "[,]"); }
    }

    public sealed class ArrayObj
    {
        public Value[] Elems;
        public readonly string Base;
        public readonly int[] Dims;
        public ArrayObj(string b, int[] dims, Value[] elems) { Base = b; Dims = dims; Elems = elems; }
        public int Rank { get { return Dims.Length; } }
    }

    /// <summary>System.Random replacement (splitmix64) so results are the same on every machine.</summary>
    public sealed class RandomObj
    {
        ulong state;
        static readonly Random seeder = new Random();
        public RandomObj(int? seed)
        {
            if (seed.HasValue) state = unchecked((ulong)(long)seed.Value * 0x9E3779B97F4A7C15UL + 0x12345678UL);
            else { var b = new byte[8]; lock (seeder) seeder.NextBytes(b); state = BitConverter.ToUInt64(b, 0); }
        }
        public ulong Next64()
        {
            unchecked
            {
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }
        public int Next(int lo, int hi)
        {
            ulong range = (ulong)((long)hi - (long)lo);
            if (range == 0) return lo;
            return (int)((long)lo + (long)(Next64() % range));
        }
        public double NextDouble() { return (double)(Next64() >> 11) / 9007199254740992.0; }
    }

    public enum VK { Int, Double, Bool, Char, String, Array, Random, Object, Null, Unassigned, Void }

    public sealed class Value
    {
        public readonly VK K;
        public readonly int I;          // int, char
        public readonly double D;
        public readonly bool B;
        public readonly string S;
        public readonly ArrayObj A;
        public readonly RandomObj R;
        public readonly ObjectRef O;

        Value(VK k, int i = 0, double d = 0, bool b = false, string s = null, ArrayObj a = null, RandomObj r = null, ObjectRef o = null)
        { K = k; I = i; D = d; B = b; S = s; A = a; R = r; O = o; }

        public static readonly Value Null = new Value(VK.Null);
        public static readonly Value Unassigned = new Value(VK.Unassigned);
        public static readonly Value Void = new Value(VK.Void);
        static readonly Value True = new Value(VK.Bool, b: true);
        static readonly Value False = new Value(VK.Bool, b: false);

        public static Value Int(int n) { return new Value(VK.Int, i: n); }
        public static Value Dbl(double d) { return new Value(VK.Double, d: d); }
        public static Value Bool(bool b) { return b ? True : False; }
        public static Value Char(int c) { return new Value(VK.Char, i: c & 0xFFFF); }
        public static Value Str(string s) { return new Value(VK.String, s: s); }
        public static Value Arr(ArrayObj a) { return new Value(VK.Array, a: a); }
        public static Value Rnd(RandomObj r) { return new Value(VK.Random, r: r); }
        public static Value Obj(ObjectRef o) { return new Value(VK.Object, o: o); }

        public string TypeName
        {
            get
            {
                switch (K)
                {
                    case VK.Int: return "int";
                    case VK.Double: return "double";
                    case VK.Bool: return "bool";
                    case VK.Char: return "char";
                    case VK.String: return "string";
                    case VK.Array: return new TypeRef(A.Base, A.Rank).ToString();
                    case VK.Random: return "Random";
                    case VK.Object: return O.Cls.Name;
                    case VK.Null: return "null";
                    case VK.Unassigned: return "unassigned";
                    default: return "void";
                }
            }
        }
    }

    // ---------------- AST ----------------

    public sealed class InterpPiece
    {
        public string Text;        // text piece when Expr == null
        public Expr Expr;
        public string Format;
        public int? Align;
    }

    public enum EK { Lit, Interp, Name, Unary, Binary, Ternary, Assign, IncDec, Call, Member, Index, NewArray, ArrayLit, Cast, NewObject, This }

    public sealed class Expr
    {
        public readonly EK K;
        public readonly int Line;
        public Value Lit;
        public List<InterpPiece> Pieces;
        public string S;               // name, operator, member name, base type
        public Expr A, B, C;
        public List<Expr> Args;        // call args, index list, sizes, items, ctor args
        public TypeRef Type;
        public int Delta;
        public bool Prefix;
        public int Rank;
        public Expr(EK k, int line) { K = k; Line = line; }
    }

    public sealed class Declarator { public string Name; public Expr Init; }

    public sealed class SwitchSection
    {
        public List<Expr> Labels;      // null entry = default
        public List<Stmt> Body;
    }

    public enum SK { VarDecl, Expr, Block, If, While, DoWhile, For, Foreach, Switch, Break, Continue, Return, Empty }

    public sealed class Stmt
    {
        public readonly SK K;
        public readonly int Line;
        public TypeRef Type;
        public bool IsConst;
        public List<Declarator> Decls;
        public Expr E;                 // expression / condition / subject / return value / collection
        public List<Stmt> Body;        // block
        public Stmt S1, S2;            // then/else, loop body
        public List<Stmt> Inits;
        public List<Expr> Updates;
        public string Name;
        public List<SwitchSection> Sections;
        public Stmt(SK k, int line) { K = k; Line = line; }
    }

    public sealed class Param { public TypeRef Type; public string Name; }

    public sealed class MethodDecl
    {
        public string Name;
        public List<Param> Params;
        public TypeRef Ret;
        public List<Stmt> Body;
        public int Line;
        public bool IsStatic, IsPrivate;
        public string Owner;
        public List<Expr> ChainArgs;
        public int EndLine;
    }

    public sealed class FieldDecl
    {
        public TypeRef Type; public string Name; public Expr Init;
        public bool IsConst, IsStatic, IsPrivate; public int Line;
    }

    public sealed class PropertyDecl
    {
        public string Name; public TypeRef Type; public string Owner;
        public bool IsStatic, IsPrivate;
        public bool HasGet, HasSet, GetPrivate, SetPrivate;
        public bool IsAuto = true;
        public List<Stmt> Getter, Setter;
        public Expr Init;
        public int Line;
    }

    public sealed class ClassDecl
    {
        public readonly string Name;
        public List<FieldDecl> Fields = new List<FieldDecl>();
        public Dictionary<string, List<MethodDecl>> Methods = new Dictionary<string, List<MethodDecl>>();
        public List<MethodDecl> Ctors = new List<MethodDecl>();
        public Dictionary<string, PropertyDecl> Props = new Dictionary<string, PropertyDecl>();
        public List<PropertyDecl> PropList = new List<PropertyDecl>();
        public ClassDecl(string name) { Name = name; }
    }

    public sealed class ObjectRef
    {
        public readonly ClassDecl Cls;
        public Dictionary<string, VarBox> Fields = new Dictionary<string, VarBox>();
        public ObjectRef(ClassDecl c) { Cls = c; }
    }

    public sealed class Program
    {
        public Dictionary<string, ClassDecl> Classes = new Dictionary<string, ClassDecl>();
        public List<string> ClassOrder = new List<string>();
    }

    public sealed class VarBox
    {
        public TypeRef Type; public Value Value; public readonly bool IsConst; public bool IsPrivate;
        public VarBox(TypeRef t, Value v, bool isConst) { Type = t; Value = v; IsConst = isConst; }
    }

    public interface IConsoleIO
    {
        void Write(string s);
        string ReadLine();     // null = no more input
        void Clear();
    }

    sealed class RefComparer : IEqualityComparer<object>
    {
        public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
        public int GetHashCode(object o) { return RuntimeHelpers.GetHashCode(o); }
    }
}
