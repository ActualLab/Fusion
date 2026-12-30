using System.Diagnostics;
using ActualLab.CommandR.Diagnostics;
using ActualLab.Compliance;
using ActualLab.Diagnostics;
using ActualLab.Reflection;
using ActualLab.Rpc;

namespace ActualLab.Tests.CommandR;

[Collection(nameof(CommanderActivityTests))]
public sealed class CommandActivityPayloadTest
{
    [Fact]
    public async Task PayloadCaptureTest()
    {
        // act + assert: the payload isn't captured by default
        var defaultCommand = new PayloadCommand("default");
        var defaultActivity = await Run(defaultCommand, null, ActivitySamplingResult.AllDataAndRecorded);
        var commandName = typeof(PayloadCommand).GetName();
        defaultCommand.FormatCount.Should().Be(0);
        defaultActivity.OperationName.Should().Be($"cmd.{DiagnosticsExt.FixName(commandName)}");
        defaultActivity.GetTagItem("command.name").Should().Be(commandName);
        defaultActivity.GetTagItem("command.kind").Should().Be("command");
        defaultActivity.GetTagItem("command.scope").Should().Be("outermost");
        GetEventTag(defaultActivity, "command.payload").Should().BeNull();

        // act + assert: the payload isn't captured for a propagation-only activity
        var propagationCommand = new PayloadCommand("propagation");
        var propagationActivity = await Run(
            propagationCommand,
            new CommandTracer.Options() { CaptureCommandPayload = true },
            ActivitySamplingResult.PropagationData);
        propagationActivity.IsAllDataRequested.Should().BeFalse();
        propagationCommand.FormatCount.Should().Be(0);
        GetEventTag(propagationActivity, "command.payload").Should().BeNull();

        // act + assert: the payload is captured
        var capturedCommand = new PayloadCommand("captured");
        var capturedActivity = await Run(
            capturedCommand,
            new CommandTracer.Options() { CaptureCommandPayload = true },
            ActivitySamplingResult.AllDataAndRecorded);
        capturedCommand.FormatCount.Should().Be(1);
        GetEventTag(capturedActivity, "command.payload").Should().Be("captured");

        // act + assert: a failed payload formatting is reported as an event
        var throwingCommand = new PayloadCommand("unused") { MustThrow = true };
        var throwingActivity = await Run(
            throwingCommand,
            new CommandTracer.Options() { CaptureCommandPayload = true },
            ActivitySamplingResult.AllDataAndRecorded);
        throwingCommand.FormatCount.Should().Be(1);
        throwingActivity.Events.Should().Contain(x => x.Name == "command.payload.error");
    }

    [Fact]
    public async Task CapturedPayloadShouldBeSanitized()
    {
        // act
        var activity = await Run(
            new PayloadCommand("secret") { MustSanitize = true },
            new CommandTracer.Options() { CaptureCommandPayload = true },
            ActivitySamplingResult.AllDataAndRecorded);

        // assert
        GetEventTag(activity, "command.payload").Should().Be(Sanitizers.HiddenValue);
    }

    [Fact]
    public async Task ErrorLogLevelShouldBeUsedForFailedCommands()
    {
        // arrange
        using var listener = new ActivityListener {
            ShouldListenTo = source => source.Name == CommanderInstruments.ActivitySource.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        var loggerProvider = new LevelRecordingLoggerProvider();
        var services = NewServices();
        services.AddLogging(logging => logging
            .ClearProviders()
            .SetMinimumLevel(LogLevel.Trace)
            .AddProvider(loggerProvider));
        services.AddSingleton(c => new CommandTracer(new CommandTracer.Options(), c) {
            ErrorLogLevel = LogLevel.Critical,
        });
        await using var serviceProvider = services.BuildServiceProvider();

        // act
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => serviceProvider.Commander().Call(new PayloadCommand("") { MustFail = true }));

        // assert
        loggerProvider.Levels.Should().Contain(LogLevel.Critical).And.NotContain(LogLevel.Error);
    }

    [Fact]
    public async Task OverriddenStartActivityShouldBeCalledWithoutActivityListeners()
    {
        // arrange
        var services = NewServices();
        services.AddSingleton<CommandTracer>(c => new CustomTracer(c));
        await using var serviceProvider = services.BuildServiceProvider();
        var tracer = (CustomTracer)serviceProvider.GetRequiredService<CommandTracer>();

        // act
        await serviceProvider.Commander().Call(new PayloadCommand(""));

        // assert
        tracer.StartCount.Should().Be(1);
    }

    // Private methods

    private static ServiceCollection NewServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton<PayloadCommandHandler>();
        services.AddCommander().AddHandlers<PayloadCommandHandler>();
        return services;
    }

    private static async Task<Activity> Run(
        PayloadCommand command,
        CommandTracer.Options? settings,
        ActivitySamplingResult samplingResult)
    {
        Activity? completedActivity = null;
        var activitySourceName = CommanderInstruments.ActivitySource.Name;
        using var listener = new ActivityListener {
            ShouldListenTo = source => source.Name == activitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => samplingResult,
            ActivityStopped = activity => completedActivity = activity,
        };
        ActivitySource.AddActivityListener(listener);

        var serviceCollection = new ServiceCollection();
        serviceCollection.AddRpc();
        var commander = serviceCollection.AddCommander();
        serviceCollection.AddSingleton<PayloadCommandHandler>();
        commander.AddHandlers<PayloadCommandHandler>();
        if (settings is not null)
            serviceCollection.AddSingleton(settings);
        await using var services = serviceCollection.BuildServiceProvider();

        await services.Commander().Call(command);
        completedActivity.Should().NotBeNull();
        return completedActivity!;
    }

    private static object? GetEventTag(Activity activity, string name)
        => activity.Events
            .SelectMany(x => x.Tags)
            .FirstOrDefault(x => x.Key == name)
            .Value;

    // Nested types

    private sealed class PayloadCommand(string payload) : ICommand<Unit>
    {
        private int _formatCount;

        public int FormatCount => _formatCount;
        public bool MustThrow { get; init; }
        public bool MustFail { get; init; }
        public bool MustSanitize { get; init; }

        public override string ToString()
        {
            Interlocked.Increment(ref _formatCount);
            if (MustSanitize && Sanitization.IsActive)
                return Sanitizers.HiddenValue;

            return MustThrow ? throw new InvalidOperationException("Formatting failed.") : payload;
        }
    }

    private sealed class PayloadCommandHandler : ICommandHandler<PayloadCommand>
    {
        public Task OnCommand(
            PayloadCommand command,
            CommandContext context,
            CancellationToken cancellationToken)
            => command.MustFail
                ? throw new InvalidOperationException("Command failed.")
                : Task.CompletedTask;
    }

    private sealed class CustomTracer(IServiceProvider services)
        : CommandTracer(new Options(), services)
    {
        private int _startCount;

        public int StartCount => _startCount;

        protected override Activity? StartActivity(ICommand command, CommandContext context)
        {
            Interlocked.Increment(ref _startCount);
            return null;
        }
    }

    private sealed class LevelRecordingLoggerProvider : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<LogLevel> Levels { get; } = new();

        public void Dispose()
        { }

        public ILogger CreateLogger(string categoryName)
            => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel)
            => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Levels.Enqueue(logLevel);
    }
}
