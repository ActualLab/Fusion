using ActualLab.Fusion.Internal;

namespace ActualLab.Fusion.Tests.Internal;

public class SkipComputedRegistrationTest
{
    [Fact]
    public void AllInstancesShouldBeEqual()
    {
        var option = SkipComputedRegistration.Option;
        var other = new SkipComputedRegistration();

        // act
        var results = new[] {
            option.Equals(other), option.Equals((object)other), option == other, option != other,
            option.Equals((object)1), option.Equals(null),
        };

        // assert
        results.Should().Equal(true, true, true, false, false, false);
        option.GetHashCode().Should().Be(other.GetHashCode());
    }
}
