using System.Runtime.Serialization;
using ActualLab.Fusion.Blazor;
using MessagePack;

namespace Samples.TodoApp.Abstractions;

public interface ITodoApi : IComputeService
{
    // Commands
    [CommandHandler]
    public Task<TodoItem> AddOrUpdate(Todos_AddOrUpdate command, CancellationToken cancellationToken = default);
    [CommandHandler]
    public Task Remove(Todos_Remove command, CancellationToken cancellationToken = default);

    // Queries
    [ComputeMethod]
    public Task<TodoItem?> Get(Session session, string id, CancellationToken cancellationToken = default);
    [ComputeMethod]
    public Task<string[]> ListIds(Session session, int count, CancellationToken cancellationToken = default);
    [ComputeMethod(ConsolidationDelay = 0.5)]
    public Task<TodoSummary> GetSummary(Session session, CancellationToken cancellationToken = default);
}

// Data

[DataContract, MessagePackObject]
[ParameterComparer(typeof(ByValueParameterComparer))]
public sealed partial record TodoItem(
    [property: DataMember(Order = 0), Key(0)] string Id,
    [property: DataMember(Order = 1), Key(1)] string Title,
    [property: DataMember(Order = 2), Key(2)] bool IsDone = false
);

[DataContract, MessagePackObject]
public sealed partial record TodoSummary(
    [property: DataMember(Order = 0), Key(0)] int Count,
    [property: DataMember(Order = 1), Key(1)] int DoneCount)
{
    public static readonly TodoSummary None = new(0, 0);
}

// Commands

[DataContract, MessagePackObject]
// ReSharper disable once InconsistentNaming
public sealed partial record Todos_AddOrUpdate(
    [property: DataMember(Order = 0), Key(0)] Session Session,
    [property: DataMember(Order = 1), Key(1)] TodoItem Item
) : ISessionCommand<TodoItem>, IDelegatingCommand;

[DataContract, MessagePackObject]
// ReSharper disable once InconsistentNaming
public sealed partial record Todos_Remove(
    [property: DataMember(Order = 0), Key(0)] Session Session,
    [property: DataMember(Order = 1), Key(1)] string Id
) : ISessionCommand<Unit>, IDelegatingCommand;
