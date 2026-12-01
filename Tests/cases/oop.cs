using System;

class Student
{
    private string name;
    private int age;
    public static int Count = 0;
    public const int MaxAge = 120;
    public double[] Grades = new double[3];

    public string Nickname { get; set; } = "none";
    public int Id { get; private set; }
    public bool IsAdult => age >= 18;
    public string Name
    {
        get { return name; }
        set { name = value.ToUpper(); }
    }

    public Student(string name, int age)
    {
        this.name = name;
        this.age = age;
        Count++;
        Id = Count;
    }

    public Student(string name) : this(name, 16)
    {
    }

    public void Birthday() { age++; }
    public int GetAge() { return age; }
    public static string Describe() => "Students: " + Count;
    public override string ToString() { return name + " (" + age + ")"; }
}

class Counter
{
    public int Value;
    public void Inc() { Value += 2; }
}

class Program
{
    static void Reset(Counter c) { c.Value = 0; }

    static void Main()
    {
        Student a = new Student("dana", 17);
        var b = new Student("omer", 20);
        a.Birthday();
        a.Nickname = "D";
        Console.WriteLine(a);
        Console.WriteLine(a.Name + " " + a.IsAdult + " " + a.Id + " " + a.Nickname);
        b.Name = "yoni";
        Console.WriteLine($"{b} id={b.Id} adult={b.IsAdult}");
        Console.WriteLine(Student.Count + " " + Student.MaxAge + " " + Student.Describe());

        Student[] arr = new Student[2];
        Console.WriteLine(arr[0] == null);
        arr[0] = a; arr[1] = b;
        foreach (Student s in arr) Console.WriteLine(s.GetAge());

        Counter c = new Counter();
        c.Inc(); c.Inc();
        Counter d = c;
        d.Inc();
        Console.WriteLine(c.Value + " " + (c == d) + " " + (c == new Counter()));
        Reset(c);
        Console.WriteLine(d.Value);
        c.Value += 5; c.Value++;
        Console.WriteLine(c.Value);
    }
}
