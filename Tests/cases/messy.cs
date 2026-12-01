using System;
class Program {
static void Main()
{
int x = 3;
  if (x > 2)
Console.WriteLine("a { not a brace");
else
        Console.WriteLine("b");
for (int i=0;i<3;i++) {
Console.WriteLine(i);   
if (i == 1)
{
Console.WriteLine("one"); // } comment
}
}



switch (x)
{
case 1:
case 3:
Console.WriteLine("three");
break;
default:
{
Console.WriteLine("d");
break;
}
}
}
}
