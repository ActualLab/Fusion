namespace ActualLab.Tests.CommandR.Services;

public record LogCommand : ICommand<object?>
{
    public string Message { get; init; } = "";
}

public record LogEvent : IEventCommand
{
    public string ChainId { get; init; } = "";
    public string Message { get; init; } = "";
}

public record DivCommand : ICommand<double>
{
    public double Divisible { get; init; }
    public double Divisor { get; init; }
}

public record RecSumCommand : ICommand<double>
{
    public static readonly AsyncLocal<object> Tag = new();

    public double[] Arguments { get; init; } = [];
}

public record RecAddUsersCommand : ICommand<Unit>
{
    public User[] Users { get; init; } = [];
}

public record IncSetFailCommand : IEventCommand
{
    public string ChainId { get; init; } = "";
    public int IncrementDelay { get; init; }
    public int SetDelay { get; init; }
    public int FailDelay { get; init; }
    public long IncrementBy { get; init; }
    public long? SetValue { get; init; }
    public bool MustFail { get; init; }
    public Task WhenSetAllowed { get; init; } = Task.CompletedTask;
    public Task WhenIncAllowed { get; init; } = Task.CompletedTask;
    public Task WhenFailAllowed { get; init; } = Task.CompletedTask;
    public TaskCompletionSource<Unit>? SetCompletion { get; init; }
    public TaskCompletionSource<Unit>? IncCompletion { get; init; }
    public TaskCompletionSource<Unit>? FailCompletion { get; init; }
}
