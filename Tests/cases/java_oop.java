import java.util.Scanner;

class Dog {
    private String name;
    private int age;
    static int count = 0;
    final static int MAX = 20;

    public Dog(String name, int age) {
        this.name = name;
        this.age = age;
        count++;
    }

    public Dog(String name) {
        this(name, 1);
    }

    public String getName() { return name; }
    public int getAge() { return age; }
    public void birthday() { age++; }

    @Override
    public String toString() {
        return name + " (" + age + ")";
    }
}

public class Main {
    static int sum(int[] a) {
        int s = 0;
        for (int v : a) s += v;
        return s;
    }

    static boolean isEven(int n) {
        return n % 2 == 0;
    }

    public static void main(String[] args) {
        Scanner sc = new Scanner(System.in);
        String who = sc.nextLine();
        int n = sc.nextInt();
        Dog d = new Dog(who, n);
        Dog e = new Dog("Rex");
        d.birthday();
        System.out.println(d + " " + e + " " + Dog.count + " " + Dog.MAX);
        System.out.println(d.getName().toUpperCase() + d.getAge());

        int[] a = {1, 2, 3, 4};
        System.out.println(sum(a) + " " + a.length);

        String text = "hello world";
        System.out.println(text.length() + " " + text.indexOf("world") + " " + text.charAt(4) + " " + text.substring(6, 9));
        if (!text.isEmpty() && isEven(n)) {
            System.out.println("even");
        }

        int[][] grid = new int[2][3];
        for (int i = 0; i < grid.length; i++) {
            for (int j = 0; j < grid[i].length; j++) {
                grid[i][j] = i * 10 + j;
            }
        }
        System.out.println(grid[1][2] + " " + grid.length + " " + grid[0].length);

        switch (n) {
            case 1:
                System.out.println("one");
                break;
            case 2:
                System.out.println("two");
                break;
            default:
                System.out.println("many");
        }

        System.out.printf("%d dogs, avg %.1f, %s%n", Dog.count, 2.25, "done");
        System.out.println(String.format("[%5d]", 42) + " " + Math.max(3, 8) + " " + Integer.parseInt("12"));
        char c = 'a';
        c++;
        System.out.println(c);
        for (char ch : "abc".toCharArray()) {
            System.out.print(ch);
        }
        System.out.println();
    }
}
