using ActualLab.Fusion.Tests.Services;

namespace ActualLab.Fusion.Tests;

public class MutableStateTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task BasicTest()
    {
        // arrange
        var factory = CreateServices().StateFactory();

        // act + assert: mutable states
        var ms1 = factory.NewMutable<string>("A");
        ms1.Updated += (s, _) => WriteLine($"ms1 = {((IState<string>)s).ValueOrDefault}");
        ms1.Value.Should().Be("A");

        var ms2 = factory.NewMutable<string>("B");
        ms2.Updated += (s, _)  => WriteLine($"ms2 = {((IState<string>)s).ValueOrDefault}");
        ms2.Value.Should().Be("B");

        // act + assert: a computed state that uses them
        var cs = factory.NewComputed<string>(
            FixedDelayer.NextTick,
            async ct => {
                var value1 = await ms1.Computed.Use(ct);
                var value2 = await ms2.Computed.Use(ct);
                return $"{value1}{value2}";
            });
        var c = cs.Computed;
        c = await c.Update();
        c.Value.Should().Be("AB");

        // act + assert: set ms1
        ms1.Set("X");
        ms1.Value.Should().Be("X");
        c = await c.Update();
        c.Value.Should().Be("XB");

        // act + assert: set ms2
        ms2.Set("Y");
        ms2.Value.Should().Be("Y");
        c = await c.Update();
        c.Value.Should().Be("XY");

        // act + assert: set an error
        ms1.SetError(new NullReferenceException());
        ms1.HasError.Should().BeTrue();
        ms1.HasValue.Should().BeFalse();
        ms1.Error.Should().BeOfType<NullReferenceException>();
        c = await c.Update();
        c.HasError.Should().BeTrue();
        c.HasValue.Should().BeFalse();
        c.Error.Should().BeOfType<NullReferenceException>();
    }

    [Fact]
    public async Task SkipUpdateWhenEqualTest()
    {
        // arrange
        var factory = CreateServices().StateFactory();
        var o1 = new object();
        var o2 = new object();

        // act + assert: the initial value
        var s = factory.NewMutable<object?>();
        s.Value.Should().Be(null);
        await s.Update();
        var c0 = s.Computed;
        WriteLine($"Computed: {c0}");
        c0.Value.Should().Be(null);

        // act + assert: set o1
        s.Set(o1);
        s.Value.Should().Be(o1);
        await s.Update();
        var c1 = s.Computed;
        WriteLine($"Computed: {c1}");
        c1.Value.Should().Be(o1);
        c1.Should().NotBe(c0);

        // act + assert: set o2
        s.Set(o2);
        s.Value.Should().Be(o2);
        await s.Update();
        var c2 = s.Computed;
        WriteLine($"Computed: {c2}");
        c2.Value.Should().Be(o2);
        c2.Should().NotBe(c1);
    }

    [Fact]
    public async Task CounterServiceTest()
    {
        // arrange
        using var stopCts = new CancellationTokenSource();
        var cancellationToken = stopCts.Token;

        async Task Watch<T>(string name, Computed<T> computed)
        {
            while (true) {
                WriteLine($"{name}: {computed.Value}, {computed}");
                await computed.WhenInvalidated(cancellationToken);
                WriteLine($"{name}: {computed.Value}, {computed}");
                computed = await computed.Update(cancellationToken);
            }
        }

        var services = CreateServicesWithComputeService<CounterService>();
        var counters = services.GetRequiredService<CounterService>();
        var aComputed = await Computed.Capture(() => counters.Get("a"));
        _ = Task.Run(() => Watch(nameof(aComputed), aComputed));
        var bComputed = await Computed.Capture(() => counters.Get("b"));
        _ = Task.Run(() => Watch(nameof(bComputed), bComputed));

        // act
        await counters.Increment("a");
        await counters.SetOffset(10);

        // assert
        aComputed = await aComputed.Update();
        aComputed.Value.Should().Be(11);
        aComputed.IsConsistent().Should().BeTrue();

        bComputed = await bComputed.Update();
        bComputed.Value.Should().Be(10);
        bComputed.IsConsistent().Should().BeTrue();

        stopCts.Cancel();
    }

    [Fact]
    public async Task InitialOutputTest()
    {
        // arrange
        var services = CreateServices();
        var stateFactory = services.StateFactory();

        // act + assert: MutableState<int>
        var s0 = new MutableState<int>(new MutableState<int>.Options(), services);
        s0.Value.Should().Be(0);
        (await s0.Use()).Should().Be(0);

        // act + assert: MutableState<string>
        var s1 = new MutableState<string>(new MutableState<string>.Options(), services);
        s1.Value.Should().Be(null);
        (await s1.Use()).Should().Be(null);

        // act + assert: ComputedState<int>
        using var s2 = stateFactory.NewComputed(async ct => {
            await Task.Delay(100, ct);
            return 1;
        });
        s2.Value.Should().Be(0);
        (await s2.Use()).Should().Be(1);

        // act + assert: MutableState<bool?>
        var s3 = stateFactory.NewMutable((bool?)null);
        s3.Value.Should().Be(null);
        (await s3.Use()).Should().Be(null);
    }
}
