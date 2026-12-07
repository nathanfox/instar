using EdgeCases.Core;

namespace EdgeCases.Tests.TUnit;

public class LinqTests
{
    static string S(IEnumerable<int> xs) => string.Join(",", xs);

    [Test] public async Task Positives() => await Assert.That(S(Linq.Positives([-1, 0, 2, 3]))).IsEqualTo("2,3");

    [Test]
    public async Task AnyNegative()
    {
        await Assert.That(Linq.AnyNegative([1, -1])).IsTrue();
        await Assert.That(Linq.AnyNegative([0, 1])).IsFalse();
    }

    [Test]
    public async Task AllEven()
    {
        await Assert.That(Linq.AllEven([2, 4])).IsTrue();
        await Assert.That(Linq.AllEven([2, 3])).IsFalse();
    }

    [Test] public async Task Smallest() => await Assert.That(Linq.Smallest([3, 1, 2])).IsEqualTo(1);
    [Test] public async Task Largest() => await Assert.That(Linq.Largest([3, 1, 2])).IsEqualTo(3);

    // Planted gap: never an empty array.
    [Test] public async Task FirstItem() => await Assert.That(Linq.FirstItem([4, 5])).IsEqualTo(4);

    [Test] public async Task TopThree() => await Assert.That(S(Linq.TopThree([5, 1, 4, 2, 3]))).IsEqualTo("5,4,3");
    [Test] public async Task SumOfDistinctSorted() => await Assert.That(Linq.SumOfDistinctSorted([3, 1, 3, 2])).IsEqualTo(6);
    // Three words longer than 3 and two not, so every comparison mutant (<, >=, <=) changes the count.
    [Test] public async Task CountLong() => await Assert.That(Linq.CountLong(["a", "abc", "abcd", "hello", "world"])).IsEqualTo(3);
    [Test] public async Task Page() => await Assert.That(S(Linq.Page([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], 1, 3))).IsEqualTo("4,5,6");
    [Test] public async Task LastWord() => await Assert.That(Linq.LastWord(["a", "b", "c"])).IsEqualTo("c");
}
