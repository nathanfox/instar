namespace EdgeCases.Core;

/// <summary>Category 9: classes, interfaces, inheritance, properties, indexers, events, structs, custom equality.</summary>
public interface IShape
{
    double Area { get; }
}

public sealed class Rect(double width, double height) : IShape
{
    public double Area => width * height; //@ *=killed

    // Planted gap: the test calls ToString but doesn't check its text.
    public override string ToString() => $"Rect {width}x{height}"; //@ string=survived; *=killed
}

public abstract class Animal
{
    public abstract string Sound { get; }
    public virtual string Speak() => Sound + "!"; //@ arith=dropped|none; *=killed
}

public sealed class Dog : Animal
{
    public override string Sound => "Woof"; //@ *=killed
}

public sealed class Counter
{
    private int _value;

    public event EventHandler? Changed;

    // Boundary mutant is equivalent: `value <= 0 ? 0 : value` gives 0 for value 0 either way.
    public int Value
    {
        get => _value;
        set => _value = value < 0 ? 0 : value; //@ boundary=equiv; *=killed
    }

    public int this[int factor] => _value * factor; //@ *=killed

    public void Increment()
    {
        _value++; //@ *=killed
        Changed?.Invoke(this, EventArgs.Empty); //@ *=killed
    }
}

public readonly struct Point(int x, int y)
{
    public int ManhattanLength => Math.Abs(x) + Math.Abs(y); //@ *=killed
}

public sealed class Temperature(double celsius) : IEquatable<Temperature>
{
    public double Celsius { get; } = celsius;

    // Planted gap: no test compares temperatures exactly 0.01 apart, so `<` -> `<=` survives.
    public bool Equals(Temperature? other) => other is not null && Math.Abs(Celsius - other.Celsius) < 0.01; //@ boundary=survived; *=killed

    public override bool Equals(object? obj) => Equals(obj as Temperature);
    public override int GetHashCode() => Math.Round(Celsius, 1).GetHashCode();

    public static Temperature FromFahrenheit(double f) => new((f - 32) * 5 / 9); //@ *=killed
}
