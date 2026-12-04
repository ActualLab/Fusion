using System.Reflection;
using ActualLab.Interception;

namespace ActualLab.Tests.Interception;

public class MethodDefTest
{
    [Fact]
    public void ToStringShouldIncludeFullNameAndValidity()
    {
        // arrange
        var methodDef = Create(nameof(Sample.SyncInt));
        var invalidMethodDef = new MethodDef(typeof(Sample), GetMethod(nameof(Sample.SyncInt))) { IsValid = false };

        // act
        var text = methodDef.ToString();
        var invalidText = invalidMethodDef.ToString();

        // assert
        text.Should().Be($"MethodDef({methodDef.FullName})");
        invalidText.Should().Be($"MethodDef({methodDef.FullName})-invalid");
        methodDef.FullName.Should().EndWith($".{nameof(Sample.SyncInt)}");
        methodDef.GetHashCode().Should().Be(methodDef.Id);
        invalidMethodDef.Id.Should().NotBe(methodDef.Id);
    }

    [Fact]
    public async Task WrapResultShouldMatchReturnType()
    {
        // arrange
        var syncInt = Create(nameof(Sample.SyncInt));
        var taskInt = Create(nameof(Sample.TaskInt));
        var valueTaskInt = Create(nameof(Sample.ValueTaskInt));
        var valueTask = Create(nameof(Sample.ValueTaskVoid));

        // act
        var syncResult = syncInt.WrapResult(1);
        var taskResult = taskInt.WrapResult(2);
        var valueTaskResult = valueTaskInt.WrapResult(3);
        var valueTaskVoidResult = valueTask.WrapResult(default(Unit));
        var taskResultOfAsync = taskInt.WrapResultOfAsyncMethod(4);
        var valueTaskResultOfAsync = valueTaskInt.WrapResultOfAsyncMethod(5);
        var valueTaskVoidResultOfAsync = valueTask.WrapResultOfAsyncMethod(default(Unit));

        // assert
        syncResult.Should().Be(1);
        (await (Task<int>)taskResult!).Should().Be(2);
        (await (ValueTask<int>)valueTaskResult!).Should().Be(3);
        ((ValueTask)valueTaskVoidResult!).IsCompletedSuccessfully.Should().BeTrue();
        (await (Task<int>)taskResultOfAsync).Should().Be(4);
        (await (ValueTask<int>)valueTaskResultOfAsync).Should().Be(5);
        ((ValueTask)valueTaskVoidResultOfAsync).IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact]
    public async Task WrapAsyncInvokerResultShouldMatchReturnType()
    {
        // arrange
        var syncInt = Create(nameof(Sample.SyncInt));
        var taskInt = Create(nameof(Sample.TaskInt));
        var valueTaskInt = Create(nameof(Sample.ValueTaskInt));
        var valueTask = Create(nameof(Sample.ValueTaskVoid));
        var pendingTask = TaskCompletionSourceExt.New<int>().Task;
        var completedTask = Task.FromResult(7);

        // act
        var syncResult = syncInt.WrapAsyncInvokerResult(completedTask);
        var syncPendingError = Record.Exception(() => syncInt.WrapAsyncInvokerResult(pendingTask));
        var taskResult = taskInt.WrapAsyncInvokerResult(completedTask);
        var valueTaskResult = valueTaskInt.WrapAsyncInvokerResult(completedTask);
        var valueTaskVoidResult = valueTask.WrapAsyncInvokerResult(Task.FromResult(default(Unit)));
        var taskResultOfAsync = taskInt.WrapAsyncInvokerResultOfAsyncMethod(completedTask);
        var valueTaskResultOfAsync = valueTaskInt.WrapAsyncInvokerResultOfAsyncMethod(completedTask);
        var valueTaskVoidResultOfAsync = valueTask.WrapAsyncInvokerResultOfAsyncMethod(Task.FromResult(default(Unit)));

        // assert
        syncResult.Should().Be(7);
        syncPendingError.Should().BeOfType<InvalidOperationException>();
        taskResult.Should().BeSameAs(completedTask);
        (await (ValueTask<int>)valueTaskResult!).Should().Be(7);
        await (ValueTask)valueTaskVoidResult!;
        taskResultOfAsync.Should().BeSameAs(completedTask);
        (await (ValueTask<int>)valueTaskResultOfAsync).Should().Be(7);
        await (ValueTask)valueTaskVoidResultOfAsync;
    }

    [Fact]
    public void DefaultResultsShouldMatchReturnType()
    {
        // arrange
        var syncInt = Create(nameof(Sample.SyncInt));
        var syncVoid = Create(nameof(Sample.SyncVoid));
        var taskString = Create(nameof(Sample.TaskString));
        var valueTaskInt = Create(nameof(Sample.ValueTaskInt));

        // act
        var syncIntDefault = syncInt.DefaultResult;
        var syncVoidUnwrappedDefault = syncVoid.DefaultUnwrappedResult;
        var taskStringDefault = taskString.DefaultResult;
        var taskStringUnwrappedDefault = taskString.DefaultUnwrappedResult;
        var valueTaskIntDefault = valueTaskInt.DefaultResult;

        // assert
        syncIntDefault.Should().Be(0);
        syncVoid.UnwrappedReturnType.Should().Be(typeof(Unit));
        syncVoidUnwrappedDefault.Should().Be(default(Unit));
        ((Task<string>)taskStringDefault!).Result.Should().BeNull();
        taskStringUnwrappedDefault.Should().BeNull();
        ((ValueTask<int>)valueTaskIntDefault!).Result.Should().Be(0);
        taskString.IsInstanceOfUnwrappedReturnType(null).Should().BeTrue();
        syncInt.IsInstanceOfUnwrappedReturnType(null).Should().BeFalse();
        syncInt.IsInstanceOfUnwrappedReturnType(1).Should().BeTrue();
        syncInt.IsInstanceOfUnwrappedReturnType("1").Should().BeFalse();
    }

    [Fact]
    public async Task TargetInvokersShouldCallTargetMethod()
    {
        // arrange
        var methodDef = Create(nameof(Sample.TaskInt));
        var target = new Sample();
        var arguments = ArgumentList.New(5);

        // act
        var objectResult = await methodDef.TargetObjectAsyncInvoker.Invoke(target, arguments);
        var typedInvoker = methodDef.SelectAsyncInvoker<int>(new object(), target)!;
        var untypedInvoker = methodDef.SelectAsyncInvokerUntyped(new object(), target)!;
        var methodTable = new ProxyMethodTable(typeof(Sample), [methodDef.MethodInfo]);
        var interceptedDelegate = (Func<ArgumentList, Task<int>>)(_ => null!);
        var invocation = new Invocation(new object(), methodTable, 0, arguments, interceptedDelegate);
        var typedResult = await typedInvoker.Invoke(invocation);
        var untypedTask = (Task<int>)untypedInvoker.Invoke(invocation);

        // assert
        objectResult.Should().Be(10);
        typedResult.Should().Be(10);
        (await untypedTask).Should().Be(10);
    }

    // Private methods

    private static MethodDef Create(string methodName)
        => new(typeof(Sample), GetMethod(methodName));

    private static MethodInfo GetMethod(string methodName)
        => typeof(Sample).GetMethod(methodName)!;

    // Nested types

    public class Sample
    {
        public int SyncInt(int x) => x;
        public void SyncVoid() { }
        public Task<int> TaskInt(int x) => Task.FromResult(x * 2);
        public Task<string> TaskString() => Task.FromResult("");
        public ValueTask<int> ValueTaskInt(int x) => new(x);
        public ValueTask ValueTaskVoid() => default;
    }
}
