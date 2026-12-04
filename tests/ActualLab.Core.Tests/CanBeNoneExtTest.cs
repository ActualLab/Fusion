namespace ActualLab.Tests;

public class CanBeNoneExtTest
{
    [Fact]
    public void RequireNoneShouldPassNoneAndThrowOtherwise()
    {
        // arrange
        var none = Option<int>.None;
        var some = Option.Some(1);

        // act
        var result = none.RequireNone();
        Action requireSome = () => some.RequireNone("Value");

        // assert
        result.Should().Be(none);
        Assert.Throws<InvalidOperationException>(requireSome).Message.Should().Contain("Value must be None");
    }

    [Fact]
    public void OrShouldReplaceOnlyNone()
    {
        // arrange
        var none = Option<int>.None;
        var some = Option.Some(1);
        var replacement = Option.Some(2);

        // act
        var results = new[] {
            none.Or(replacement),
            none.Or(() => replacement),
            none.Or(2, x => Option.Some(x)),
            some.Or(replacement),
            some.Or(() => replacement),
            some.Or(2, x => Option.Some(x)),
        };

        // assert
        results.Should().Equal(replacement, replacement, replacement, some, some, some);
    }
}
