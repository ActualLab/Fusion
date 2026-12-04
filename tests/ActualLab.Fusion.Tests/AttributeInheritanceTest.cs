using ActualLab.Fusion.Tests.Services;

namespace ActualLab.Fusion.Tests;

public class AttributeInheritanceTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task BasicTest()
    {
        // arrange
        var services = CreateServicesWithComputeService<AttributeTestService, AttributeTestServiceImpl>();
        var s = services.GetRequiredService<AttributeTestService>();

        // act
        var c = await Computed.Capture(() => s.PublicMethod());

        // assert
        c.Value.Should().BeTrue();
    }
}
