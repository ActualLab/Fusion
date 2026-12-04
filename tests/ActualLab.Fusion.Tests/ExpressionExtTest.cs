using System.Linq.Expressions;
using ActualLab.Fusion.EntityFramework.Internal;

namespace ActualLab.Fusion.Tests;

public class ExpressionExtTest
{
    [Fact]
    public void ReplaceShouldSubstituteOneTwoOrThreeNodes()
    {
        // arrange
        Expression<Func<int, int, int, int>> source = (a, b, c) => a * 100 + b * 10 + c;
        var (a, b, c) = (source.Parameters[0], source.Parameters[1], source.Parameters[2]);
        Expression<Func<int, int>> one = x => x + 1;
        var x = one.Parameters[0];

        // act
        var replaced1 = one.Body.Replace(x, Expression.Constant(41));
        var replaced2 = source.Body.Replace(a, Expression.Constant(1), b, Expression.Constant(2));
        var replaced3 = source.Body.Replace(
            a, Expression.Constant(1),
            b, Expression.Constant(2),
            c, Expression.Constant(3));

        // assert
        Expression.Lambda<Func<int>>(replaced1).Compile().Invoke().Should().Be(42);
        Expression.Lambda<Func<int, int>>(replaced2, c).Compile().Invoke(7).Should().Be(127);
        Expression.Lambda<Func<int>>(replaced3).Compile().Invoke().Should().Be(123);
    }
}
