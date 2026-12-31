namespace ActualLab.Tests;

public class ExceptionExtTest
{
    [Fact]
    public void FlattenShouldReturnEachExceptionOnce()
    {
        // arrange
        var leaf = new InvalidOperationException("leaf");
        var wrapper = new InvalidOperationException("wrapper", leaf);
        var other = new InvalidOperationException("other");
        Exception aggregate = new AggregateException(new AggregateException(wrapper), other);

        // act
        var errors = aggregate.Flatten();

        // assert
        errors.Should().OnlyHaveUniqueItems();
        errors.Should().Contain([leaf, wrapper, other, aggregate]).And.HaveCount(5);
    }

    [Fact]
    public void AnyShouldCheckEachExceptionOnce()
    {
        // arrange
        Exception error = new InvalidOperationException("leaf");
        for (var i = 0; i < 10; i++)
            error = new AggregateException(error);
        var callCount = 0;

        // act
        var isFound = error.Any(_ => {
            callCount++;
            return false;
        });

        // assert
        isFound.Should().BeFalse();
        callCount.Should().Be(11);
        error.Any(e => e is InvalidOperationException).Should().BeTrue();
    }

    [Fact]
    public void LogXxxShouldAcceptThrownException()
    {
        // arrange
        var error = Assert.Throws<InvalidOperationException>(
            new Action(() => throw new InvalidOperationException("{Oops")));
        var log = NullLoggerFactory.Instance.CreateLogger("Test");

        // act + assert
        error.LogError(log).Should().BeSameAs(error);
        error.LogWarning(log).Should().BeSameAs(error);
    }
}
