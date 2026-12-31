using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcHeadersExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly RpcHeader A1 = new("a", "1");
    private static readonly RpcHeader A2 = new("a", "2");
    private static readonly RpcHeader B1 = new("b", "1");
    private static readonly RpcHeader C1 = new("c", "1");

    [Fact]
    public void IndexOfAndTryGetShouldFindHeaderByKey()
    {
        // arrange
        RpcHeader[] headers = [A1, B1];
        RpcHeader[]? noHeaders = null;

        // act
        var keyIndex = headers.IndexOf(B1.Key);
        var headerIndex = headers.IndexOf(A2);
        var missingIndex = headers.IndexOf(C1);
        var value = headers.TryGet(B1.Key);

        // assert
        keyIndex.Should().Be(1);
        headerIndex.Should().Be(0, because: "header lookup matches the key, not the value");
        missingIndex.Should().Be(-1);
        value.Should().Be("1");
        headers.TryGet(C1.Key).Should().BeNull();
        noHeaders.IndexOf(A1.Key).Should().Be(-1);
        noHeaders.IndexOf(A1).Should().Be(-1);
        noHeaders.TryGet(A1.Key).Should().BeNull();
        noHeaders.OrEmpty().Should().BeSameAs(RpcHeadersExt.Empty);
    }

    [Fact]
    public void WithShouldAppendHeaders()
    {
        // arrange
        RpcHeader[] headers = [A1];
        RpcHeader[]? noHeaders = null;

        // act
        var withOne = headers.With(B1);
        var withTwo = headers.With(B1, C1);
        var withOneToNull = noHeaders.With(B1);
        var withTwoToNull = noHeaders.With(B1, C1);

        // assert
        Format(withOne).Should().Equal("a=1", "b=1");
        Format(withTwo).Should().Equal("a=1", "b=1", "c=1");
        Format(withOneToNull).Should().Equal("b=1");
        Format(withTwoToNull).Should().Equal("b=1", "c=1");
        Format(headers).Should().Equal("a=1");
    }

    [Fact]
    public void WithManyShouldAppendAllHeaders()
    {
        // arrange
        RpcHeader[] headers = [A1];
        RpcHeader[]? noHeaders = null;

        // act
        var appended = headers.WithMany(B1, C1);
        var appendedToNull = noHeaders.WithMany(B1, C1);
        var appendedNothing = headers.WithMany();

        // assert
        Format(appended!).Should().Equal("a=1", "b=1", "c=1");
        Format(appendedToNull!).Should().Equal("b=1", "c=1");
        appendedNothing.Should().BeSameAs(headers);
    }

    [Fact]
    public void WithOrSkipShouldKeepExistingHeader()
    {
        // arrange
        RpcHeader[] headers = [A1];
        RpcHeader[]? noHeaders = null;

        // act
        var skipped = headers.WithOrSkip(A2);
        var added = headers.WithOrSkip(B1);
        var addedToNull = noHeaders.WithOrSkip(B1);

        // assert
        skipped.Should().BeSameAs(headers);
        Format(skipped).Should().Equal("a=1");
        Format(added).Should().Equal("a=1", "b=1");
        Format(addedToNull).Should().Equal("b=1");
    }

    [Fact]
    public void WithOrReplaceShouldReplaceExistingHeaderInPlace()
    {
        // arrange
        RpcHeader[] headers = [A1, B1];
        RpcHeader[]? noHeaders = null;

        // act
        var replaced = headers.WithOrReplace(A2);
        var added = headers.WithOrReplace(C1);
        var addedToNull = noHeaders.WithOrReplace(C1);

        // assert
        replaced.Should().BeSameAs(headers, because: "WithOrReplace mutates the source array");
        Format(replaced).Should().Equal("a=2", "b=1");
        Format(added).Should().Equal("a=2", "b=1", "c=1");
        Format(addedToNull).Should().Equal("c=1");
    }

    [Fact]
    public void WithReplacedShouldRemoveEveryMatchAndAppend()
    {
        // arrange
        RpcHeader[] headers = [A1, B1, A2];
        RpcHeader[]? noHeaders = null;

        // act
        var replacedOne = headers.WithReplaced(new RpcHeader("a", "3"));
        var appendedOne = headers.WithReplaced(C1);
        var replacedTwo = headers.WithReplaced(new RpcHeader("a", "3"), new RpcHeader("b", "3"));
        var appendedTwo = new[] { A1 }.WithReplaced(B1, C1);
        var replacedInNull = noHeaders.WithReplaced(A1);
        var replacedTwoInNull = noHeaders.WithReplaced(A1, B1);

        // assert
        Format(replacedOne).Should().Equal("b=1", "a=3");
        Format(appendedOne).Should().Equal("a=1", "b=1", "a=2", "c=1");
        Format(replacedTwo).Should().Equal("a=3", "b=3");
        Format(appendedTwo).Should().Equal("a=1", "b=1", "c=1");
        Format(replacedInNull).Should().Equal("a=1");
        Format(replacedTwoInNull).Should().Equal("a=1", "b=1");
        Format(headers).Should().Equal("a=1", "b=1", "a=2");
    }

    // Private methods

    // RpcHeader equality ignores the value, so the assertions compare formatted pairs
    private static string[] Format(RpcHeader[] headers)
        => headers.Select(h => $"{h.Name}={h.AsText()}").ToArray();
}
