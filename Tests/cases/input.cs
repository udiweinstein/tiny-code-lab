using System;
class Program
{
    static void Main()
    {
        Console.Write("name? ");
        string name = Console.ReadLine();
        Console.Write("age? ");
        int age = int.Parse(Console.ReadLine());
        Console.WriteLine(name + " " + (age + 1));
    }
}
