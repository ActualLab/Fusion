using System.Runtime.Serialization;
using MessagePack;
using Samples.TodoApp.Abstractions;

namespace Samples.TodoApp.Services;

public interface ITodoBackend : IComputeService
{
    // Commands
    [CommandHandler]
    public Task<TodoItem> AddOrUpdate(TodoBackend_AddOrUpdate command, CancellationToken cancellationToken = default);
    [CommandHandler]
    public Task Remove(TodoBackend_Remove command, CancellationToken cancellationToken = default);

    // Queries
    [ComputeMethod]
    public Task<TodoItem?> Get(string folder, string id, CancellationToken cancellationToken = default);
    [ComputeMethod]
    public Task<string[]> ListIds(string folder, int count, CancellationToken cancellationToken = default);
    [ComputeMethod(InvalidationDelay = 0.5)]
    public Task<TodoSummary> GetSummary(string folder, CancellationToken cancellationToken = default);
}

[DataContract, MessagePackObject]
// ReSharper disable once InconsistentNaming
public sealed partial record TodoBackend_AddOrUpdate(
    [property: DataMember(Order = 0), Key(0)] string Folder,
    [property: DataMember(Order = 1), Key(1)] TodoItem Item
) : IBackendCommand<TodoItem>;

[DataContract, MessagePackObject]
// ReSharper disable once InconsistentNaming
public sealed partial record TodoBackend_Remove(
    [property: DataMember(Order = 0), Key(0)] string Folder,
    [property: DataMember(Order = 1), Key(1)] string Id
) : IBackendCommand<Unit>;
