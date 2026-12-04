using ActualLab.Testing.Collections;
using Xunit.Sdk;

namespace ActualLab.Tests.Async;

#pragma warning disable CS1998 // This async method lacks 'await' operators and will run synchronously.

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ExecutionContextExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task TaskTest()
    {
        // arrange
        var l = new AsyncLocal<string?>();
        l.Value.Should().BeNull();

        // act + assert: flow
        await Task1();
        l.Value.Should().BeNull();
        _ = Task1();
        l.Value.Should().BeNull();
        l.Value = "2";
        l.Value.Should().Be("2");

        // act + assert: suppressed flow
        using (ExecutionContextExt.TrySuppressFlow()) {
            await Assert.ThrowsAsync<XunitException>(Task1);
            await Assert.ThrowsAsync<XunitException>(() => _ = Task1());
            await Assert.ThrowsAsync<XunitException>(Wrapper);
            await Assert.ThrowsAsync<XunitException>(() => _ = Wrapper());
        }

        // act + assert: default execution context
        await ExecutionContextExt.Start(ExecutionContextExt.Default, Task1).ConfigureAwait(false);
        await ExecutionContextExt.Start(ExecutionContextExt.Default, Wrapper).ConfigureAwait(false);

        async Task Wrapper() {
            await Task1().ConfigureAwait(false);
        }

        async Task Task1() {
            l.Value.Should().BeNull();
            l.Value = "1";
            l.Value.Should().Be("1");
        }
    }

    [Fact]
    public async Task ValueTaskTest()
    {
        // arrange
        var l = new AsyncLocal<string?>();
        l.Value.Should().BeNull();

        // act + assert: flow
        await Task1();
        l.Value.Should().BeNull();
        _ = Task1();
        l.Value.Should().BeNull();
        l.Value = "2";
        l.Value.Should().Be("2");

        // act + assert: suppressed flow
        using (ExecutionContextExt.TrySuppressFlow()) {
            await Assert.ThrowsAsync<XunitException>(() => Task1().AsTask());
            await Assert.ThrowsAsync<XunitException>(() => Wrapper().AsTask());
        }

        // act + assert: default execution context
        await ExecutionContextExt.Start(ExecutionContextExt.Default, () => Task1().AsTask()).ConfigureAwait(false);
        await ExecutionContextExt.Start(ExecutionContextExt.Default, () => Wrapper().AsTask()).ConfigureAwait(false);

        async ValueTask Wrapper() {
            await Task1().ConfigureAwait(false);
        }

        async ValueTask Task1() {
            l.Value.Should().BeNull();
            l.Value = "1";
            l.Value.Should().Be("1");
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void StartShouldNotKeepTaskFactoryTargetAlive(int overload)
    {
        // arrange
        var weakTarget = StartWithOverload(overload);

        // act
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // assert
        weakTarget.IsAlive.Should().BeFalse(
            "ExecutionContextExt.Start must not keep its task factory in a [ThreadStatic] field");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartShouldRunItsFactoryWhenStartReentersFromContextSwitch(bool useState)
    {
        // arrange
        var isReentered = false;
        var isInnerFactoryInvoked = false;
        var isOuterFactoryInvoked = false;
        // Switching to the default context changes this AsyncLocal's value, so ExecutionContext.Run
        // calls the handler - and the nested Start - before it invokes the outer factory
        var local = new AsyncLocal<int>(args => {
            if (!args.ThreadContextChanged || isReentered)
                return;

            isReentered = true;
            Start(() => isInnerFactoryInvoked = true);
        });
        local.Value = 1;

        // act
        Start(() => isOuterFactoryInvoked = true);

        // assert
        isReentered.Should().BeTrue();
        isInnerFactoryInvoked.Should().BeTrue();
        isOuterFactoryInvoked.Should().BeTrue();
        return;

        void Start(Action action) {
            var task = useState
                ? ExecutionContextExt.Start(ExecutionContextExt.Default, _ => { action(); return Task.CompletedTask; }, null)
                : ExecutionContextExt.Start(ExecutionContextExt.Default, () => { action(); return Task.CompletedTask; });
            task.Wait();
        }
    }

    [Fact]
    public async Task TrySuppressFlowTest()
    {
        using var _1 = ExecutionContextExt.TrySuppressFlow();
        using var _2 = ExecutionContextExt.TrySuppressFlow();
    }

    // Private methods

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference StartWithOverload(int overload)
    {
        var target = new StartTarget();
        var task = overload switch {
            0 => ExecutionContextExt.Start(ExecutionContextExt.Default, target.Run),
            1 => ExecutionContextExt.Start(ExecutionContextExt.Default, target.RunWithState, "state"),
            2 => ExecutionContextExt.Start(ExecutionContextExt.Default, target.RunTyped),
            _ => ExecutionContextExt.Start(ExecutionContextExt.Default, target.RunTypedWithState, "state"),
        };
        task.Wait();
        return new WeakReference(target);
    }

    // Nested types

    private sealed class StartTarget
    {
        public Task Run() => Task.CompletedTask;
        public Task RunWithState(object? state) => Task.CompletedTask;
        public Task<int> RunTyped() => Task.FromResult(1);
        public Task<int> RunTypedWithState(object? state) => Task.FromResult(1);
    }
}
