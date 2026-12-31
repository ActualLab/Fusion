using ActualLab.Concurrency;
using ActualLab.Interception;
using ActualLab.Interception.Interceptors;

namespace ActualLab.Tests.Interception;

public class SchedulingTestService : IRequiresAsyncProxy, IHasTaskFactory
{
    private ConcurrentExclusiveSchedulerPair Schedulers { get; } = new();

    TaskFactory IHasTaskFactory.TaskFactory => field ??= new(Schedulers.ConcurrentScheduler);

    public virtual Task TaskMethod()
    {
        var scheduler = TaskScheduler.Current;
        scheduler.Should().Be(Schedulers.ConcurrentScheduler);
        return Task.CompletedTask;
    }

    public virtual Task<int> TaskIntMethod()
    {
        var scheduler = TaskScheduler.Current;
        scheduler.Should().Be(Schedulers.ConcurrentScheduler);
        return Task.FromResult(1);
    }

    public virtual ValueTask ValueTaskMethod()
    {
        var scheduler = TaskScheduler.Current;
        scheduler.Should().Be(Schedulers.ConcurrentScheduler);
        return default;
    }

    public virtual ValueTask<int> ValueTaskIntMethod()
    {
        var scheduler = TaskScheduler.Current;
        scheduler.Should().Be(Schedulers.ConcurrentScheduler);
        return new(1);
    }

    public virtual Task NonScheduledTaskMethod()
    {
        var scheduler = TaskScheduler.Current;
        scheduler.Should().NotBe(Schedulers.ConcurrentScheduler);
        return Task.CompletedTask;
    }
}

public class SchedulingInterceptorTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task BasicTest()
    {
        // arrange
        var services = new ServiceCollection().BuildServiceProvider();
        var interceptorOptions = SchedulingInterceptor.Options.Default;
        var interceptor = new SchedulingInterceptor(interceptorOptions, services) {
            TaskFactoryResolver = static invocation => invocation.Method.Name.StartsWith("NonScheduled")
                ? null
                : (invocation.Proxy as IHasTaskFactory)?.TaskFactory,
        };
        // ReSharper disable once SuspiciousTypeConversion.Global
        var proxy = (SchedulingTestService)Proxies.New(typeof(SchedulingTestService), interceptor);

        // act + assert
        await proxy.TaskMethod();
        (await proxy.TaskIntMethod()).Should().Be(1);
        await proxy.ValueTaskMethod();
        (await proxy.ValueTaskIntMethod()).Should().Be(1);
        await proxy.NonScheduledTaskMethod();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NextInterceptorShouldHandleAllCalls(bool mustSchedule)
    {
        // arrange
        var services = new ServiceCollection().BuildServiceProvider();
        var nextInterceptor = new CountingInterceptor(services);
        var interceptor = new SchedulingInterceptor(SchedulingInterceptor.Options.Default, services) {
            MustInterceptSyncCalls = true,
            NextInterceptor = nextInterceptor,
            TaskFactoryResolver = mustSchedule ? static _ => Task.Factory : static _ => null,
        };
        var proxy = (NextInterceptorTestService)Proxies.New(typeof(NextInterceptorTestService), interceptor);

        // act
        await proxy.TaskMethod();
        (await proxy.TaskIntMethod()).Should().Be(1);
        await proxy.ValueTaskMethod();
        (await proxy.ValueTaskIntMethod()).Should().Be(2);
        proxy.IntMethod().Should().Be(3);

        // assert
        nextInterceptor.CallCount.Should().Be(5);
    }

    // Nested types

    private sealed class CountingInterceptor : Interceptor
    {
        private int _callCount;

        public int CallCount => _callCount;

        public CountingInterceptor(IServiceProvider services)
            : base(Options.Default, services)
            => MustInterceptSyncCalls = true;

        protected override Func<Invocation, object?>? CreateTypedHandler<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TUnwrapped>(
            Invocation initialInvocation, MethodDef methodDef)
            => invocation => {
                Interlocked.Increment(ref _callCount);
                return invocation.InvokeInterceptedUntyped();
            };

        public new sealed record Options : Interceptor.Options
        {
            public static Options Default { get; } = new();
        }
    }
}

public class NextInterceptorTestService : IRequiresFullProxy
{
    public virtual Task TaskMethod() => Task.CompletedTask;
    public virtual Task<int> TaskIntMethod() => Task.FromResult(1);
    public virtual ValueTask ValueTaskMethod() => default;
    public virtual ValueTask<int> ValueTaskIntMethod() => new(2);
    public virtual int IntMethod() => 3;
}
