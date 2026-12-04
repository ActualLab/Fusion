using ActualLab.Fusion.UI;

namespace ActualLab.Fusion.Tests.UI;

public abstract class UITestBase(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddSingleton<UIDivideCommandHandler>();
        services.AddCommander().AddHandlers<UIDivideCommandHandler>();
        services.AddScoped(c => new UICommander(c));
        services.AddScoped(_ => new UIActionFailureTracker.Options());
        services.AddScoped(c => new UIActionFailureTracker(
            c.GetRequiredService<UIActionFailureTracker.Options>(), c));
    }
}

public sealed record UIDivideCommand(int Dividend, int Divisor) : ICommand<int>;

public sealed class UIDivideCommandHandler : ICommandHandler<UIDivideCommand>
{
    public Task OnCommand(UIDivideCommand command, CommandContext context, CancellationToken cancellationToken)
    {
        if (command.Divisor == 0)
            throw new DivideByZeroException($"Can't divide {command.Dividend} by zero.");

        context.SetResult(command.Dividend / command.Divisor);
        return Task.CompletedTask;
    }
}
