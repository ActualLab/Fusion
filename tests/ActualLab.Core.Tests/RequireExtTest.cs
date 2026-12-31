namespace ActualLab.Tests;

public class RequireExtTest
{
    [Fact]
    public async Task RequireShouldUseMustExistOfRequirementTarget()
    {
        // arrange
        var valid = new RequireTestTarget(true);
        var invalid = new RequireTestTarget(false);

        // act + assert
        valid.Require().Should().BeSameAs(valid);
        Assert.ThrowsAny<Exception>(() => invalid.Require());
        Assert.ThrowsAny<Exception>(() => ((RequireTestTarget?)null).Require());
        await Assert.ThrowsAnyAsync<Exception>(() => Task.FromResult<RequireTestTarget?>(invalid).Require());
    }

    [Fact]
    public void RequireShouldCheckOnlyExistenceOfOtherTypes()
    {
        // act + assert
        "".Require().Should().Be("");
        1.Require().Should().Be(1);
        Assert.ThrowsAny<Exception>(() => ((string?)null).Require());
        Assert.ThrowsAny<Exception>(() => 0.Require());
    }

    // Nested types

    private sealed record RequireTestTarget(bool IsValid) : IRequirementTarget
    {
        public static readonly Requirement<RequireTestTarget> MustExist
            = Requirement.New((RequireTestTarget? x) => x is { IsValid: true });
    }
}
