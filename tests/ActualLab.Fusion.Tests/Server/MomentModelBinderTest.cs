#if !NETFRAMEWORK
using ActualLab.Fusion.Server.Internal;

namespace ActualLab.Fusion.Tests.Server;

public class MomentModelBinderTest
{
    [Fact]
    public async Task BindModelAsyncShouldParseRoundtripValue()
    {
        // arrange
        var moment = new Moment(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        var query = "?at=" + Uri.EscapeDataString(moment.ToString());

        // act
        var result = await new MomentModelBinder().Bind<Moment>("at", query);

        // assert
        result.IsModelSet.Should().BeTrue();
        result.Model.Should().Be(moment);
    }

    [Theory]
    [InlineData("?at=not-a-moment")]
    [InlineData("")]
    public async Task BindModelAsyncShouldFailOnInvalidOrMissingValue(string query)
    {
        // act
        var result = await new MomentModelBinder().Bind<Moment>("at", query);

        // assert
        result.IsModelSet.Should().BeFalse();
    }

    [Fact]
    public async Task BindModelAsyncShouldRejectNullContext()
    {
        // act
        var bind = () => new MomentModelBinder().BindModelAsync(null!);

        // assert
        await bind.Should().ThrowAsync<ArgumentNullException>();
    }
}
#endif
