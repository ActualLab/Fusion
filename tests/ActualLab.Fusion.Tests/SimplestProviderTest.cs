using ActualLab.Fusion.Tests.Services;
using ActualLab.Resilience;

namespace ActualLab.Fusion.Tests;

public class SimplestProviderTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        var fusion = services.AddFusion();
        fusion.AddService<ISimplestProvider, SimplestProvider>(ServiceLifetime.Scoped, hasCommandHandlers: false);
    }

    [Fact]
    public async Task BasicTest()
    {
        // arrange
        var p = Services.GetRequiredService<ISimplestProvider>();
        var pImpl = (ISimpleProviderImpl)p;
        pImpl.SetValue("");
        var (gv, gcc) = (pImpl.GetValueCallCount, pImpl.GetCharCountCallCount);

        // act + assert: the first calls
        (await p.GetValue()).Should().Be("");
        (await p.GetCharCount()).Should().Be(0);
        pImpl.GetValueCallCount.Should().Be(++gv);
        pImpl.GetCharCountCallCount.Should().Be(++gcc);

        // act + assert: a new value
        pImpl.SetValue("1");
        (await p.GetValue()).Should().Be("1");
        (await p.GetCharCount()).Should().Be(1);
        pImpl.GetValueCallCount.Should().Be(++gv);
        pImpl.GetCharCountCallCount.Should().Be(++gcc);

        // act + assert: the same calls don't change the call counts
        (await p.GetValue()).Should().Be("1");
        (await p.GetCharCount()).Should().Be(1);
        pImpl.GetValueCallCount.Should().Be(gv);
        pImpl.GetCharCountCallCount.Should().Be(gcc);
    }

    [Fact]
    public async Task ScopedTest()
    {
        // arrange
        var p = Services.GetRequiredService<ISimplestProvider>();
        var pImpl = (ISimpleProviderImpl)p;
        pImpl.SetValue("");
        var (gv, gcc) = (pImpl.GetValueCallCount, pImpl.GetCharCountCallCount);

        // act + assert: the root scope
        (await p.GetValue()).Should().Be("");
        (await p.GetCharCount()).Should().Be(0);
        pImpl.GetValueCallCount.Should().Be(++gv);
        pImpl.GetCharCountCallCount.Should().Be(++gcc);

        // act + assert: the first scope
        using (var s1 = Services.CreateScope()) {
            p = s1.ServiceProvider.GetRequiredService<ISimplestProvider>();
            pImpl = (ISimpleProviderImpl)p;
            (gv, gcc) = (pImpl.GetValueCallCount, pImpl.GetCharCountCallCount);
            (await p.GetValue()).Should().Be("");
            (await p.GetCharCount()).Should().Be(0);
            pImpl.GetValueCallCount.Should().Be(++gv);
            pImpl.GetCharCountCallCount.Should().Be(++gcc);
        }

        // act + assert: the second scope
        using (var s2 = Services.CreateScope()) {
            p = s2.ServiceProvider.GetRequiredService<ISimplestProvider>();
            pImpl = (ISimpleProviderImpl)p;
            (gv, gcc) = (pImpl.GetValueCallCount, pImpl.GetCharCountCallCount);
            (await p.GetValue()).Should().Be("");
            (await p.GetCharCount()).Should().Be(0);
            pImpl.GetValueCallCount.Should().Be(++gv);
            pImpl.GetCharCountCallCount.Should().Be(++gcc);
        }
    }

    [Fact]
    public async Task ExceptionCachingTest()
    {
        // arrange
        var p = Services.GetRequiredService<ISimplestProvider>();
        var pImpl = (ISimpleProviderImpl)p;
        pImpl.SetValue("");
        var (gv, gcc) = (pImpl.GetValueCallCount, pImpl.GetCharCountCallCount);

        // act + assert: an error in GetCharCount
        pImpl.SetValue(null!); // Will cause an exception in GetCharCount
        (await p.GetValue()).Should().Be(null);
        pImpl.GetValueCallCount.Should().Be(++gv);
        pImpl.GetCharCountCallCount.Should().Be(gcc);

        // act + assert: the error is computed
        await Assert.ThrowsAsync<TransientException>(() => p.GetCharCount());
        pImpl.GetValueCallCount.Should().Be(gv);
        pImpl.GetCharCountCallCount.Should().Be(++gcc);

        // act + assert: errors are cached, so the call counts don't change
        await Assert.ThrowsAsync<TransientException>(() => p.GetCharCount());
        pImpl.GetValueCallCount.Should().Be(gv);
        pImpl.GetCharCountCallCount.Should().Be(gcc);

        // act + assert: after 0.3s+, it recomputes
        await Task.Delay(1100);
        await Assert.ThrowsAsync<TransientException>(() => p.GetCharCount());
        pImpl.GetValueCallCount.Should().Be(gv);
        pImpl.GetCharCountCallCount.Should().Be(++gcc);
    }

    [Fact]
    public async Task ExceptionCaptureTest()
    {
        // arrange
        var p = Services.GetRequiredService<ISimplestProvider>();
        var pImpl = (ISimpleProviderImpl)p;
        pImpl.SetValue(null!); // Will cause an exception in GetCharCount

        // act
        var c1 = await Computed.TryCapture(() => p.GetCharCount());
        var c2 = await Computed.Capture(() => p.GetCharCount());

        // assert
        c1!.Error!.GetType().Should().Be(typeof(TransientException));
        c2.Should().BeSameAs(c1);
    }

    [Fact]
    public async Task OptionsTest()
    {
        // arrange
        var d = ComputedOptions.Default;
        var p = Services.GetRequiredService<ISimplestProvider>();
        var pImpl = (ISimpleProviderImpl)p;
        pImpl.SetValue("");

        // act + assert: GetValue options
        var c1 = await Computed.Capture(() => p.GetValue());
        c1.Options.MinCacheDuration.Should().Be(TimeSpan.FromSeconds(10));
        c1.Options.TransientErrorInvalidationDelay.Should().Be(d.TransientErrorInvalidationDelay);
        c1.Options.AutoInvalidationDelay.Should().Be(d.AutoInvalidationDelay);

        // act + assert: GetCharCount options
        var c2 = await Computed.Capture(() => p.GetCharCount());
        c2.Options.MinCacheDuration.Should().Be(TimeSpan.FromSeconds(0.5));
        c2.Options.TransientErrorInvalidationDelay.Should().Be(TimeSpan.FromSeconds(0.5));
        c2.Options.AutoInvalidationDelay.Should().Be(d.AutoInvalidationDelay);
    }

    [Fact]
    public async Task FailTest()
    {
        // arrange
        var d = ComputedOptions.Default;
        var p = Services.GetRequiredService<ISimplestProvider>();
        var pImpl = (ISimpleProviderImpl)p;
        pImpl.SetValue("");

        // act + assert: a transient error
        var c1 = await Computed.Capture(() => p.Fail(typeof(TransientException)));
        c1.Error.Should().BeOfType<TransientException>();
        await c1.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(1));

        // act + assert: a non-transient error
        c1 = await Computed.Capture(() => p.Fail(typeof(ServiceException)));
        c1.Error.Should().BeOfType<ServiceException>();
        await Delay(1);
        var c2 = await c1.UpdateUntyped();
        c2.Should().BeSameAs(c1);
    }

    [Fact]
    public void ScopedRegistrationWithCommandHandlersIsRejected()
    {
        // arrange
        // ISimplestProvider declares a [CommandHandler], so its non-singleton registration
        // must fail unless command handlers are explicitly turned off (see ConfigureTestServices)
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddService<ISimplestProvider, SimplestProvider>(ServiceLifetime.Scoped);

        // assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*must be registered as a singleton*");
    }
}
