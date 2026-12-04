using ActualLab.Comparison;
using ActualLab.Rpc;

namespace ActualLab.Tests.Rpc;

public class LegacyNameTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void NewShouldParseVersionAndAppendSuffix()
    {
        // act
        var name = LegacyName.New(new LegacyNameAttribute("Old", "1.2"), ":2");
        var unbounded = LegacyName.New(new LegacyNameAttribute("Old"));
        var create = () => LegacyName.New(new LegacyNameAttribute(""));

        // assert
        name.Name.Should().Be("Old:2");
        name.MaxVersion.Should().Be(new Version(1, 2));
        unbounded.MaxVersion.Should().Be(VersionExt.MaxValue);
        create.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void EqualityShouldUseNameAndMaxVersion()
    {
        // arrange
        var name = new LegacyName("Old", new Version(1, 2));
        var same = new LegacyName("Old", new Version(1, 2));
        var otherName = new LegacyName("old", new Version(1, 2));
        var otherVersion = new LegacyName("Old", new Version(1, 3));

        // act
        var equalsSame = name.Equals(same);
        var equalsOtherName = name.Equals(otherName);
        var equalsOtherVersion = name.Equals(otherVersion);

        // assert
        equalsSame.Should().BeTrue();
        name.GetHashCode().Should().Be(same.GetHashCode());
        equalsOtherName.Should().BeFalse();
        equalsOtherVersion.Should().BeFalse();
        name.Equals(null).Should().BeFalse();
    }

    [Fact]
    public void ToStringShouldShowVersionAndName()
    {
        // act
        var text = new LegacyName("Old", new Version(1, 2)).ToString();
        var unboundedText = new LegacyName("Old", VersionExt.MaxValue).ToString();

        // assert
        text.Should().Be("(1.2: Old)");
        unboundedText.Should().Be("(<Inf>: Old)");
    }

    [Fact]
    public void LegacyNamesShouldResolveNextHigherMaxVersion()
    {
        // arrange
        var names = new LegacyNames([
            new LegacyName("V2", new Version(2, 0)),
            new LegacyName("V1", new Version(1, 0)),
        ]);

        // act
        var exact = names[new Version(1, 0)];
        var between = names[new Version(1, 5)];
        var above = names[new Version(3, 0)];

        // assert
        names.Count.Should().Be(2);
        names.Items.Select(x => x.Name).Should().Equal("V1", "V2");
        names.ToString().Should().Be("[ (1.0: V1), (2.0: V2) ]");
        exact!.Name.Should().Be("V1");
        between!.Name.Should().Be("V2");
        above.Should().BeNull();
        LegacyNames.Empty[new Version(1, 0)].Should().BeNull();
        LegacyNames.Empty.Count.Should().Be(0);
    }
}
