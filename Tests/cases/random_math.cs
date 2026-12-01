using System;

class Program
{
    static void Main()
    {
        Random rnd = new Random();
        var seeded1 = new Random(42);
        Random seeded2 = new Random(42);
        bool same = true;
        bool inRange = true;
        bool dbl = true;
        for (int i = 0; i < 2000; i++)
        {
            int a = seeded1.Next(1, 7);
            int b = seeded2.Next(1, 7);
            if (a != b) same = false;
            int x = rnd.Next(1, 7);
            if (x < 1 || x > 6) inRange = false;
            int y = rnd.Next(5);
            if (y < 0 || y > 4) inRange = false;
            double d = rnd.NextDouble();
            if (d < 0 || d >= 1) dbl = false;
        }
        Console.WriteLine(same + " " + inRange + " " + dbl);
        Console.WriteLine(Random.Shared.Next(10, 11));
        Console.WriteLine(Math.Clamp(15, 0, 10) + " " + Math.Clamp(-2.5, 0, 1));
        Console.WriteLine(Math.Round(Math.Atan2(1, 1) * 4, 5));
        Console.WriteLine(Math.Exp(0) + " " + Math.Cbrt(27) + " " + Math.Log(8, 2));
        Console.WriteLine(Math.Sqrt(16) + Math.Pow(2, 10) + Math.Abs(-3));
    }
}
