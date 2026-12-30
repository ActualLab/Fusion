using ActualLab.Internal;

namespace ActualLab.Async;

#pragma warning disable CA2012

/// <summary>
/// Extension methods and helpers for <see cref="ValueTask"/> and <see cref="ValueTask{TResult}"/>.
/// </summary>
public static partial class ValueTaskExt
{
    public static readonly ValueTask CompletedTask = Task.CompletedTask.ToValueTask();
    public static readonly ValueTask<bool> TrueTask = FromResult(true);
    public static readonly ValueTask<bool> FalseTask = FromResult(false);

    public static ValueTask<T> FromResult<T>(T value) => new(value);
    public static ValueTask<T> FromException<T>(Exception error) => new(Task.FromException<T>(error));

    // GetResultKind

    public static TaskResultKind GetResultKind(this ValueTask task)
    {
        if (!task.IsCompleted)
            return TaskResultKind.Incomplete;
        if (task.IsCanceled)
            return TaskResultKind.Cancellation;

        return task.IsFaulted ? TaskResultKind.Error : TaskResultKind.Success;
    }

    public static TaskResultKind GetResultKind<T>(this ValueTask<T> task)
    {
        if (!task.IsCompleted)
            return TaskResultKind.Incomplete;
        if (task.IsCanceled)
            return TaskResultKind.Cancellation;

        return task.IsFaulted ? TaskResultKind.Error : TaskResultKind.Success;
    }

    // IsCanceledOrFaultedWithOce

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsCanceledOrFaultedWithOce(this ValueTask task)
        => task.IsCanceled || (task.IsFaulted && task.AsTask().Exception?.GetBaseException() is OperationCanceledException);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsCanceledOrFaultedWithOce<T>(this ValueTask<T> task)
        => task.IsCanceled || (task.IsFaulted && task.AsTask().Exception?.GetBaseException() is OperationCanceledException);

    // ToResultSynchronously

    public static Result<Unit> ToResultSynchronously(this ValueTask task)
    {
        if (!task.AssertCompleted().IsCompletedSuccessfully)
            return new Result<Unit>(default, task.AsTask().GetBaseException());

        // Consumes the ValueTask, so a pooled IValueTaskSource behind it gets released
        task.GetAwaiter().GetResult();
        return default;
    }

    public static Result<T> ToResultSynchronously<T>(this ValueTask<T> task)
        => task.AssertCompleted().IsCompletedSuccessfully
            ? task.Result
            : new Result<T>(default!, task.AsTask().GetBaseException());

    // ToResultAsync

    public static async ValueTask<Result<Unit>> ToResultAsync(this ValueTask task)
    {
        try {
            await task.ConfigureAwait(false);
            return default;
        }
        catch (Exception e) {
            return new Result<Unit>(default, e);
        }
    }

    public static async ValueTask<Result<T>> ToResultAsync<T>(this ValueTask<T> task)
    {
        try {
            return await task.ConfigureAwait(false);
        }
        catch (Exception e) {
            return new Result<T>(default!, e);
        }
    }

    // AsTaskSafely

    // A ValueTask can be consumed only once, and AsTask consumes it, so these methods also replace
    // the original one with a ValueTask wrapping the resulting Task, which can be used any number of times

    public static Task AsTaskSafely(this ref ValueTask task)
    {
        var result = task.AsTask();
        task = new ValueTask(result);
        return result;
    }

    public static Task<T> AsTaskSafely<T>(this ref ValueTask<T> task)
    {
        var result = task.AsTask();
        task = new ValueTask<T>(result);
        return result;
    }

    // ToUnitTask

    public static Task<Unit> ToUnitTask(this ValueTask source)
    {
        return source.IsCompletedSuccessfully ? TaskExt.UnitTask : ConvertAsync(source);

        static async Task<Unit> ConvertAsync(ValueTask source)
        {
            await source.ConfigureAwait(false);
            return default;
        }
    }

    // AssertXxx

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask AssertCompleted(this ValueTask task)
        => !task.IsCompleted ? throw Errors.TaskIsNotCompleted() : task;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTask<T> AssertCompleted<T>(this ValueTask<T> task)
        => !task.IsCompleted ? throw Errors.TaskIsNotCompleted() : task;
}
