using EdgeCases.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EdgeCases.Tests.MSTest;

[TestClass]
public class ObjectsTests
{
    [TestMethod] public void RectArea() => Assert.AreEqual(6.0, new Rect(2, 3).Area);

    // Planted gap: runs ToString but doesn't check the text.
    [TestMethod] public void RectToString() => Assert.IsNotNull(new Rect(2, 3).ToString());

    [TestMethod]
    public void DogSpeaks()
    {
        var dog = new Dog();
        Assert.AreEqual("Woof", dog.Sound);
        Assert.AreEqual("Woof!", dog.Speak());
    }

    [TestMethod]
    public void CounterValueIsNeverNegative()
    {
        var c = new Counter { Value = -5 };
        Assert.AreEqual(0, c.Value);
        c.Value = 7;
        Assert.AreEqual(7, c.Value);
    }

    [TestMethod]
    public void CounterIndexer()
    {
        var c = new Counter { Value = 3 };
        Assert.AreEqual(12, c[4]);
    }

    [TestMethod]
    public void CounterIncrementRaisesChanged()
    {
        var c = new Counter();
        var raised = 0;
        c.Changed += (_, _) => raised++;
        c.Increment();
        Assert.AreEqual(1, c.Value);
        Assert.AreEqual(1, raised);
    }

    // One negative coordinate per point, each on a different side, so removing either Math.Abs is caught.
    [TestMethod] public void Manhattan()
    {
        Assert.AreEqual(7, new Point(3, -4).ManhattanLength);
        Assert.AreEqual(7, new Point(-3, 4).ManhattanLength);
    }

    // Planted gap: no pair exactly 0.01 apart.
    [TestMethod]
    public void TemperatureEquality()
    {
        Assert.IsTrue(new Temperature(20).Equals(new Temperature(20.005)));
        Assert.IsFalse(new Temperature(20).Equals(new Temperature(21)));
        Assert.IsFalse(new Temperature(20).Equals((Temperature?)null));
    }

    [TestMethod] public void FromFahrenheit() => Assert.AreEqual(100.0, Temperature.FromFahrenheit(212).Celsius, 1e-9);
}
