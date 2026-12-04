using System.Reflection;
using ActualLab.Interception;

namespace ActualLab.Tests.Interception;

public class MethodDefAsyncInvokerTest
{
    private static readonly MethodInfo Method = typeof(MethodDefAsyncInvokerTest)
        .GetMethod(nameof(Get), BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly MethodInfo VoidMethod = typeof(MethodDefAsyncInvokerTest)
        .GetMethod(nameof(GetVoid), BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly ProxyMethodTable MethodTable = new(typeof(MethodDefAsyncInvokerTest), [Method, VoidMethod]);

    [Fact]
    public async Task CompletedTask()
    {
        // arrange
        var invoker = CreateInvoker(static _ => Task.FromResult(1));

        // act
        var result = invoker.Invoke(new object());

        // assert
        result.IsCompletedSuccessfully.Should().BeTrue();
        (await result.ConfigureAwait(false)).Should().Be(1);
    }

    [Fact]
    public async Task IncompleteTask()
    {
        // arrange
        var taskSource = TaskCompletionSourceExt.New<int>();
        var invoker = CreateInvoker(_ => taskSource.Task);

        // act
        var result = invoker.Invoke(new object());

        // assert
        result.IsCompleted.Should().BeFalse();

        // act: complete the task
        taskSource.SetResult(1);

        // assert
        (await result.ConfigureAwait(false)).Should().Be(1);
    }

    [Fact]
    public async Task FaultedTask()
    {
        // arrange
        var error = new InvalidOperationException();
        var invoker = CreateInvoker(_ => Task.FromException<int>(error));

        // act
        var result = invoker.Invoke(new object());
        Func<Task> awaitResult = async () => await result.ConfigureAwait(false);

        // assert
        var assertion = await awaitResult.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Should().BeSameAs(error);
    }

    [Fact]
    public async Task CanceledTask()
    {
        // arrange
        var cancellationToken = new CancellationToken(true);
        var invoker = CreateInvoker(_ => Task.FromCanceled<int>(cancellationToken));

        // act
        var result = invoker.Invoke(new object());
        Func<Task> awaitResult = async () => await result.ConfigureAwait(false);

        // assert
        var assertion = await awaitResult.Should().ThrowAsync<OperationCanceledException>();
        assertion.Which.CancellationToken.Should().Be(cancellationToken);
    }

    [Fact]
    public async Task CompletedVoidTask()
    {
        // arrange
        var invoker = CreateVoidInvoker(static _ => Task.CompletedTask);

        // act
        var result = invoker.Invoke(new object());

        // assert
        result.IsCompletedSuccessfully.Should().BeTrue();
        (await result.ConfigureAwait(false)).Should().BeNull();
    }

    [Fact]
    public async Task IncompleteVoidTask()
    {
        // arrange
        var taskSource = TaskCompletionSourceExt.New<Unit>();
        var invoker = CreateVoidInvoker(_ => taskSource.Task);

        // act
        var result = invoker.Invoke(new object());

        // assert
        result.IsCompleted.Should().BeFalse();

        // act: complete the task
        taskSource.SetResult(default);

        // assert
        (await result.ConfigureAwait(false)).Should().BeNull();
    }

    [Fact]
    public async Task FaultedVoidTask()
    {
        // arrange
        var error = new InvalidOperationException();
        var invoker = CreateVoidInvoker(_ => Task.FromException(error));

        // act
        var result = invoker.Invoke(new object());
        Func<Task> awaitResult = async () => await result.ConfigureAwait(false);

        // assert
        var assertion = await awaitResult.Should().ThrowAsync<InvalidOperationException>();
        assertion.Which.Should().BeSameAs(error);
    }

    [Fact]
    public async Task CanceledVoidTask()
    {
        // arrange
        var cancellationToken = new CancellationToken(true);
        var invoker = CreateVoidInvoker(_ => Task.FromCanceled(cancellationToken));

        // act
        var result = invoker.Invoke(new object());
        Func<Task> awaitResult = async () => await result.ConfigureAwait(false);

        // assert
        var assertion = await awaitResult.Should().ThrowAsync<OperationCanceledException>();
        assertion.Which.CancellationToken.Should().Be(cancellationToken);
    }

    private static Func<object, ValueTask<object?>> CreateInvoker(Func<ArgumentList, Task<int>> intercepted)
    {
        var invoker = new MethodDef(typeof(MethodDefAsyncInvokerTest), Method).InterceptedObjectAsyncInvoker;
        return proxy => invoker.Invoke(new Invocation(proxy, MethodTable, 0, ArgumentList.New(), intercepted));
    }

    private static Func<object, ValueTask<object?>> CreateVoidInvoker(Func<ArgumentList, Task> intercepted)
    {
        var invoker = new MethodDef(typeof(MethodDefAsyncInvokerTest), VoidMethod).InterceptedObjectAsyncInvoker;
        return proxy => invoker.Invoke(new Invocation(proxy, MethodTable, 1, ArgumentList.New(), intercepted));
    }

    private static Task<int> Get()
        => Task.FromResult(1);

    private static Task GetVoid()
        => Task.CompletedTask;
}
