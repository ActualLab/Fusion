using ActualLab.Caching;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Caching;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class RefHolderTest
{
    [Fact]
    public void BasicTest()
    {
        // arrange
        var holder = new RefHolder();
        var count = TestRunnerInfo.IsBuildAgent() ? 100 : 1000;
        var objects = Enumerable.Range(0, count).Select(i => i.ToString()).ToArray();

        // act: hold
        var holds = new HashSet<IDisposable>();
        foreach (var o in objects)
            holds.Add(holder.Hold(o));

        // assert
        holder.IsEmpty.Should().BeFalse();

        // act: release
        // HashSet randomizes the order of disposal
        foreach (var hold in holds)
            hold.Dispose();

        // assert
        holder.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void DoubleDisposeShouldBeNoOp()
    {
        // arrange
        var holder = new RefHolder(1);
        var hold = holder.Hold("a");
        var otherHold = holder.Hold("b");

        // act
        hold.Dispose();
        hold.Dispose();

        // assert
        holder.IsEmpty.Should().BeFalse();
        otherHold.Dispose();
        holder.IsEmpty.Should().BeTrue();
    }
}
