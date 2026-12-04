using ActualLab.Fusion.Extensions;
using ActualLab.Fusion.Testing;
using Xunit.Sdk;

namespace ActualLab.Fusion.Tests.Testing;

public class ComputedTestTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    [Fact]
    public async Task Test1()
    {
        // arrange
        var time = Services.GetRequiredService<IFusionTime>();
        var t0 = await time.Now();

        // act + assert
        var d1 = await ComputedTest.When(async _ => {
            var delta = await time.Now(TimeSpan.FromSeconds(0.1)) - t0;
            WriteLine($"* {delta.ToShortString()}");
            delta.Should().BeGreaterThan(TimeSpan.FromSeconds(1));
            return delta;
        });
        WriteLine(d1.ToShortString());
    }

    [Fact]
    public async Task Test2()
    {
        // arrange
        var time = Services.GetRequiredService<IFusionTime>();
        var t0 = await time.Now();

        // act + assert
        await ComputedTest.When(async _ => {
            var delta = await time.Now(TimeSpan.FromSeconds(0.1)) - t0;
            WriteLine($"* {delta.ToShortString()}");
            delta.Should().BeGreaterThan(TimeSpan.FromSeconds(1));
        });
    }

    [Fact]
    public async Task FailTest1()
    {
        // arrange
        var time = Services.GetRequiredService<IFusionTime>();
        var t0 = await time.Now();

        // act + assert
        try {
            await ComputedTest.When(async _ => {
                var delta = await time.Now(TimeSpan.FromSeconds(0.1)) - t0;
                WriteLine($"* {delta.ToShortString()}");
                Assert.Fail("Ok");
                return delta;
            }, TimeSpan.FromSeconds(1));
            throw new InvalidCastException("Not ok.");
        }
        catch (FailException e) {
            WriteLine($"Expected error: {e}");
        }
    }

    [Fact]
    public async Task FailTest2()
    {
        // arrange
        var time = Services.GetRequiredService<IFusionTime>();
        var t0 = await time.Now();

        // act + assert
        try {
            await ComputedTest.When(async _ => {
                var delta = await time.Now(TimeSpan.FromSeconds(0.1)) - t0;
                WriteLine($"* {delta.ToShortString()}");
                Assert.Fail("Ok");
            }, TimeSpan.FromSeconds(1));
            throw new InvalidCastException("Not ok.");
        }
        catch (FailException e) {
            WriteLine($"Expected error: {e}");
        }
    }

    [Fact]
    public async Task TimeoutTest1()
    {
        // act + assert
        try {
            await ComputedTest.When(async ct => {
                await Task.Delay(2000, ct);
                return 1;
            }, TimeSpan.FromSeconds(1));
            throw new InvalidCastException("Not ok.");
        }
        catch (TimeoutException e) {
            WriteLine($"Expected error: {e}");
        }
    }

    [Fact]
    public async Task TimeoutTest2()
    {
        // act + assert
        try {
            await ComputedTest.When(async ct => {
                await Task.Delay(2000, ct);
            }, TimeSpan.FromSeconds(1));
            throw new InvalidCastException("Not ok.");
        }
        catch (TimeoutException e) {
            WriteLine($"Expected error: {e}");
        }
    }
}
