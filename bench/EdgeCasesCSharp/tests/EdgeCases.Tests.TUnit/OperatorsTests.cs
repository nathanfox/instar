using EdgeCases.Core;

namespace EdgeCases.Tests.TUnit;

public class OperatorsTests
{
    [Test] public async Task AddLong() => await Assert.That(Operators.AddLong(2, 3)).IsEqualTo(5L);
    [Test] public async Task Scale() => await Assert.That(Operators.Scale(2.5, 4)).IsEqualTo(10.0);
    [Test] public async Task Discount() => await Assert.That(Operators.Discount(200m, 10m)).IsEqualTo(180m);
    [Test] public async Task Mask() => await Assert.That(Operators.Mask(0b110, 0b010)).IsEqualTo(2);
    [Test] public async Task Combine() => await Assert.That(Operators.Combine(4, 1)).IsEqualTo(5);
    [Test] public async Task Toggle() => await Assert.That(Operators.Toggle(6, 3)).IsEqualTo(5);
    [Test] public async Task ShiftLeft() => await Assert.That(Operators.ShiftLeft(1, 3)).IsEqualTo(8);
    [Test] public async Task Negate() => await Assert.That(Operators.Negate(5)).IsEqualTo(-5);
    [Test] public async Task Complement() => await Assert.That(Operators.Complement(5)).IsEqualTo(-6);

    // Planted gap: nothing overflows.
    [Test] public async Task CheckedAdd() => await Assert.That(Operators.CheckedAdd(2, 3)).IsEqualTo(5);

    [Test] public async Task Greet() => await Assert.That(Operators.Greet("Bo")).IsEqualTo("Hello, Bo");

    [Test]
    public async Task Increment()
    {
        var counter = 1;
        await Assert.That(Operators.Increment(ref counter)).IsEqualTo(2);
    }

    [Test] public async Task SumAll() => await Assert.That(Operators.SumAll([1, 2, 3])).IsEqualTo(6);
    [Test] public async Task MoneyAdds() => await Assert.That((new Money(2m) + new Money(3m)).Amount).IsEqualTo(5m);
}
