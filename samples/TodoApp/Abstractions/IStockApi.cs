using System.Runtime.Serialization;
using MessagePack;

namespace Samples.TodoApp.Abstractions;

public interface IStockApi : IComputeService
{
    [ComputeMethod]
    public Task<string[]> ListSymbols(CancellationToken cancellationToken = default);
    [ComputeMethod]
    public Task<StockPrice?> Get(string symbol, CancellationToken cancellationToken = default);
}

[DataContract, MessagePackObject]
public sealed partial record StockPrice(
    [property: DataMember(Order = 0), Key(0)] string Symbol,
    [property: DataMember(Order = 1), Key(1)] string Name,
    [property: DataMember(Order = 2), Key(2)] decimal Price,
    [property: DataMember(Order = 3), Key(3)] decimal OpenPrice,
    [property: DataMember(Order = 4), Key(4)] decimal Change,
    [property: DataMember(Order = 5), Key(5)] decimal ChangePercent,
    [property: DataMember(Order = 6), Key(6)] DateTime UpdatedAt
);
