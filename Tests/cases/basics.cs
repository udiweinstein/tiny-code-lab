using System;

class Program
{
    const int N = 3;
    static int counter = 10;

    static int Square(int x) { return x * x; }
    static void Hello(string name) { Console.WriteLine("Hello " + name); }
    static int Fact(int n) { if (n <= 1) return 1; return n * Fact(n - 1); }

    static void Main()
    {
        int a = 7, b = 2;
        double d = 7 / 2;
        double e = 7 / 2.0;
        var s = "hi";
        char c = 'x';
        bool ok = a > b && !(b > a);
        Console.WriteLine(a / b);
        Console.WriteLine(a % b);
        Console.WriteLine(d);
        Console.WriteLine(e);
        Console.WriteLine(0.1 + 0.2);
        Console.WriteLine(s + c + 1);
        Console.WriteLine(ok);
        Console.WriteLine("{0} + {1} = {2}", a, b, a + b);
        Console.WriteLine($"a={a}, e={e:F2}, sq={Square(a)}");
        Console.Write("no newline");
        Console.WriteLine();
        Console.WriteLine((int)3.99);
        Console.WriteLine((char)('a' + 1));
        Console.WriteLine('a' + 1);
        Hello("Udi");
        Console.WriteLine(Fact(10));
        Console.WriteLine(counter + N);
        if (a > 10) Console.WriteLine("big"); else if (a > 5) Console.WriteLine("mid"); else Console.WriteLine("small");
        for (int i = 0; i < 5; i++) { if (i == 1) continue; if (i == 4) break; Console.Write(i + " "); }
        Console.WriteLine();
        int k = 0;
        while (k < 3) { k++; }
        do { k--; } while (k > 0);
        Console.WriteLine(k);
        switch (a)
        {
            case 1:
            case 7:
                Console.WriteLine("seven");
                break;
            default:
                Console.WriteLine("other");
                break;
        }
        int[] arr = new int[4];
        for (int i = 0; i < arr.Length; i++) arr[i] = i * i;
        foreach (int x in arr) Console.Write(x + ",");
        Console.WriteLine();
        int[] lit = { 5, 6, 7 };
        Console.WriteLine(lit.Length + " " + lit[2]);
        int[,] mat = new int[2, 3];
        for (int i = 0; i < mat.GetLength(0); i++)
            for (int j = 0; j < mat.GetLength(1); j++)
                mat[i, j] = i * 10 + j;
        Console.WriteLine(mat[1, 2] + " " + mat.GetLength(1));
        int[,] m2 = { { 1, 2 }, { 3, 4 } };
        Console.WriteLine(m2[1, 0]);
        string t = a > 5 ? "yes" : "no";
        Console.WriteLine(t.ToUpper() + t.Length);
        Console.WriteLine(int.Parse("42") + 1);
        Console.WriteLine(double.Parse("2.5") * 2);
        Console.WriteLine(1e20);
        Console.WriteLine(100000.0 / 3);
        Console.WriteLine(int.MaxValue + 1);
    }
}
