using ActualLab.Versioning;

namespace ActualLab.Tests.Versioning;

public class KeyConflictResolverTest
{
    [Fact]
    public void SkipShouldKeepExistingEntity()
    {
        // arrange
        var resolver = KeyConflictResolver.For<string>(KeyConflictStrategy.Skip);

        // act
        var result = resolver.Invoke("new", "existing");

        // assert
        result.Should().Be("existing");
    }

    [Fact]
    public void UpdateShouldReplaceExistingEntity()
    {
        // arrange
        var resolver = KeyConflictResolver.For<string>(KeyConflictStrategy.Update);

        // act
        var result = resolver.Invoke("new", "existing");

        // assert
        result.Should().Be("new");
    }

    [Fact]
    public void FailShouldThrowKeyAlreadyExistsError()
    {
        // arrange
        var resolver = KeyConflictResolver.For<string>(KeyConflictStrategy.Fail);

        // act
        var resolve = () => resolver.Invoke("new", "existing");

        // assert
        var error = Assert.Throws<InvalidOperationException>(resolve);
        error.Message.Should().Be(KeyConflictResolver.Error<string>().Message);
        error.Message.Should().Contain("already exists");
    }

    [Fact]
    public void UnknownStrategyShouldThrow()
    {
        // act
        var create = () => KeyConflictResolver.For<string>((KeyConflictStrategy)100);

        // assert
        Assert.Throws<ArgumentOutOfRangeException>(create);
    }
}
