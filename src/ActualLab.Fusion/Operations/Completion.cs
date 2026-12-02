using ActualLab.Caching;
using ActualLab.CommandR.Operations;
using ActualLab.Fusion.Operations.Internal;

namespace ActualLab.Fusion.Operations;

/// <summary>
/// A system command representing the completion phase of an operation.
/// </summary>
public interface ICompletion : ISystemCommand, IBackendCommand
{
    public Operation Operation { get; }
}

/// <summary>
/// A strongly-typed <see cref="ICompletion"/> associated with a specific command type.
/// </summary>
public interface ICompletion<TCommand> : ICompletion
    where TCommand : class, ICommand;

/// <summary>
/// Default implementation of <see cref="ICompletion{TCommand}"/> carrying the completed operation.
/// </summary>
public record Completion<TCommand>(Operation Operation) : ICompletion<TCommand>
    where TCommand : class, ICommand;

/// <summary>
/// Factory for creating <see cref="ICompletion"/> instances from an <see cref="Operation"/>.
/// </summary>
public static class Completion
{
    public static ICompletion New(Operation operation)
    {
        var command = (ICommand?)operation.Command
            ?? throw Errors.OperationHasNoCommand(nameof(operation));
        return GenericInstanceCache
            .GetUnsafe<Func<Operation, ICompletion>>(typeof(NewFactory<>), command.GetType())
            .Invoke(operation);
    }

    // Nested types

    /// <summary>
    /// Factory that creates <see cref="Completion{TCommand}"/> constructor delegates.
    /// </summary>
    public sealed class NewFactory<TCommand> : GenericInstanceFactory, IGenericInstanceFactory<TCommand>
        where TCommand : class, ICommand
    {
        public override object Generate()
            => (Func<Operation, ICompletion>)(static operation => new Completion<TCommand>(operation));
    }
}
