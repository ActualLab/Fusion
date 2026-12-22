using System.Runtime.Serialization;
using ActualLab.CommandR.Operations;
using ActualLab.Compliance;
using ActualLab.Fusion.EntityFramework.Operations;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Interception;
using ActualLab.Reflection;
using MessagePack;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ActualLab.Fusion.Tests;

// Pure serialization - no host, no DI. Every case uses its own serializer instance rather than
// DbLogEntrySerializer.Default, so nothing here perturbs the tests running beside it.
public class DbLogEntrySerializerTest
{
    private static readonly DbLogEntrySerializer Bytes =
        DbLogEntrySerializer.Default with { Format = DataFormat.Bytes };
    private static readonly DbLogEntrySerializer Text =
        DbLogEntrySerializer.Default with { Format = DataFormat.Text };

    [Fact]
    public void BinaryIsTheDefault()
        => DbLogEntrySerializer.Default.Format.Should().Be(DataFormat.Bytes);

    [Theory]
    [InlineData(DataFormat.Bytes)]
    [InlineData(DataFormat.Text)]
    public void OperationRoundTrips(DataFormat format)
    {
        // arrange
        var serializer = Get(format);

        // act
        var dbOperation = new DbOperation(NewOperation(), serializer);

        // assert
        // Only the column the format names is written
        if (format is DataFormat.Bytes) {
            dbOperation.CommandData.Should().NotBeNullOrEmpty();
            dbOperation.InvalidationCallsData.Should().NotBeNullOrEmpty();
            dbOperation.CommandJson.Should().BeNull();
            dbOperation.InvalidationCallsJson.Should().BeNull();
        }
        else {
            dbOperation.CommandJson.Should().NotBeNullOrEmpty();
            dbOperation.InvalidationCallsJson.Should().NotBeNullOrEmpty();
            dbOperation.CommandData.Should().BeNull();
            dbOperation.InvalidationCallsData.Should().BeNull();
        }

        AssertRoundTripped(dbOperation.ToModel(serializer));
    }

    [Theory]
    [InlineData(DataFormat.Bytes, DataFormat.Text)]
    [InlineData(DataFormat.Text, DataFormat.Bytes)]
    public void ARowSurvivesAFormatChange(DataFormat writeFormat, DataFormat readFormat)
    {
        // act
        // Changing the format must not strand the rows written before it: a read takes
        // whichever column carries the payload, not the one Format names
        var dbOperation = new DbOperation(NewOperation(), Get(writeFormat));

        // assert
        AssertRoundTripped(dbOperation.ToModel(Get(readFormat)));
    }

    [Theory]
    [InlineData(DataFormat.Bytes)]
    [InlineData(DataFormat.Text)]
    public void EventRoundTrips(DataFormat format)
    {
        // arrange
        var serializer = Get(format);
        var @event = new OperationEvent("e-1", new KeyValueService_Set<string>("k", "v"));

        // act
        var restored = new DbEvent(@event, serializer: serializer).ToModel(serializer);

        // assert
        restored.Uuid.Should().Be("e-1");
        restored.Value.Should().BeOfType<KeyValueService_Set<string>>()
            .Which.Key.Should().Be("k");
    }

    [Theory]
    [InlineData(DataFormat.Bytes)]
    [InlineData(DataFormat.Text)]
    public void AnEventWithNoValueRoundTrips(DataFormat format)
    {
        // arrange
        // The commit-verifier row writes neither column
        var serializer = Get(format);

        // act
        var dbEvent = new DbEvent(NewOperation());

        // assert
        dbEvent.ValueJson.Should().BeNull();
        dbEvent.ValueData.Should().BeNull();
        dbEvent.ToModel(serializer).Value.Should().BeNull();
    }

    // A 14.x row is text-only, and 15.0 has to keep reading it: a delayed event can sit in
    // _Events with DelayUntil far in the future, so "drain before upgrading" isn't something a
    // deployment can always do. These build the row the way 14.x's own code did - its
    // ITextSerializer was NewtonsoftJsonSerializer.Default and it always passed typeof(object) -
    // rather than by round-tripping 15.0's own writer, so the cross-version contract is pinned
    // even if 15.0's text path later changes.

    [Fact]
    public void ALegacyTextOnlyEventIsReadable()
    {
        // arrange
        var value = new KeyValueService_Set<string>("k", "v");
        var dbEvent = new DbEvent {
            Uuid = "e-1",
            ValueJson = NewtonsoftJsonSerializer.Default.Write(value, typeof(object)),
            ValueData = null, // 14.x had no such column
        };

        // act
        // Read with the default serializer, i.e. what an upgraded app has: Format = Bytes
        var restored = dbEvent.ToModel(Bytes);

        // assert
        restored.Value.Should().BeOfType<KeyValueService_Set<string>>()
            .Which.Key.Should().Be("k");
    }

    [Fact]
    public void ALegacyTextOnlyOperationIsReadable()
    {
        // arrange
        var command = new KeyValueService_Set<string>("k", "v");
        var dbOperation = new DbOperation {
            Uuid = "op-1",
            HostId = "host-1",
            CommandJson = NewtonsoftJsonSerializer.Default.Write(command, typeof(ICommand)),
            CommandData = null,
        };

        // act
        var restored = dbOperation.ToModel(Bytes);

        // assert
        restored.Command.Should().BeOfType<KeyValueService_Set<string>>()
            .Which.Key.Should().Be("k");
        // 14.x kept its invalidations in ItemsJson, which 15.0 neither reads nor has. The row is
        // inert rather than broken - it applies nothing, which is right: every host restarts
        // during the upgrade, so there is no warm cache for it to invalidate.
        restored.InvalidationCalls.Should().BeEmpty();
    }

    [Theory]
    [InlineData(DataFormat.Bytes, "CommandData", "CommandJson")]
    [InlineData(DataFormat.Text, "CommandJson", "CommandData")]
    public void IgnoreUnusedColumnsLeavesOneColumnPerOperationPayload(
        DataFormat format, string mapped, string ignored)
    {
        // act
        // An operation row is history the trimmer removes on age, so one column per payload is
        // safe for it in either format - unlike an event, see below
        using var dbContext = new LogEntryDbContext(format);
        var operationType = dbContext.Model.FindEntityType(typeof(DbOperation))!;

        // assert
        operationType.FindProperty(mapped).Should().NotBeNull();
        operationType.FindProperty(ignored).Should().BeNull();
        operationType.FindProperty(mapped.Replace("Command", "InvalidationCalls")).Should().NotBeNull();
        operationType.FindProperty(ignored.Replace("Command", "InvalidationCalls")).Should().BeNull();
    }

    [Fact]
    public void ValueJsonSurvivesIgnoreUnusedColumnsByDefault()
    {
        // act
        // The point of MustDeserializeLegacyEvents: a delayed event can outlive any upgrade
        // window, so dropping the column its payload lives in would strand it
        using var dbContext = new LogEntryDbContext(DataFormat.Bytes);
        var eventType = dbContext.Model.FindEntityType(typeof(DbEvent))!;

        // assert
        eventType.FindProperty("ValueData").Should().NotBeNull();
        eventType.FindProperty("ValueJson").Should().NotBeNull();
    }

    [Fact]
    public void ValueJsonIsDroppedOnlyWhenTheAppSaysSo()
    {
        // act
        using var dbContext = new LogEntryDbContext(DataFormat.Bytes, mustDeserializeLegacyEvents: false);
        var eventType = dbContext.Model.FindEntityType(typeof(DbEvent))!;

        // assert
        eventType.FindProperty("ValueData").Should().NotBeNull();
        eventType.FindProperty("ValueJson").Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheFlagDoesNothingUnderText(bool mustDeserializeLegacyEvents)
    {
        // act
        // Text writes ValueJson, so it's mapped either way and the flag has nothing to decide
        using var dbContext = new LogEntryDbContext(DataFormat.Text, mustDeserializeLegacyEvents);
        var eventType = dbContext.Model.FindEntityType(typeof(DbEvent))!;

        // assert
        eventType.FindProperty("ValueJson").Should().NotBeNull();
        eventType.FindProperty("ValueData").Should().BeNull();
    }

    [Fact]
    public void ALegacyEventIsStillReadableAfterIgnoreUnusedColumns()
    {
        // arrange
        // The two halves together: the column stays mapped, and a Bytes-format read still falls
        // back to it. This is the case the property exists for.
        var value = new KeyValueService_Set<string>("k", "v");
        var dbEvent = new DbEvent {
            Uuid = "e-1",
            ValueJson = NewtonsoftJsonSerializer.Default.Write(value, typeof(object)),
            ValueData = null,
        };

        // act + assert
        using var dbContext = new LogEntryDbContext(DataFormat.Bytes);
        dbContext.Model.FindEntityType(typeof(DbEvent))!.FindProperty("ValueJson").Should().NotBeNull();
        dbEvent.ToModel(Bytes).Value.Should().BeOfType<KeyValueService_Set<string>>()
            .Which.Key.Should().Be("k");
    }

    [Fact]
    public void BothColumnsAreMappedByDefault()
    {
        // act
        // Not calling the helper is what keeps a format change migration-free
        using var dbContext = new LogEntryDbContext(format: null);
        var operationType = dbContext.Model.FindEntityType(typeof(DbOperation))!;

        // assert
        operationType.FindProperty("CommandJson").Should().NotBeNull();
        operationType.FindProperty("CommandData").Should().NotBeNull();
    }

    [Theory]
    [InlineData(DataFormat.Bytes)]
    [InlineData(DataFormat.Text)]
    public void OperationCommandIsMaskedAndItsInvalidationCallsAreNot(DataFormat format)
    {
        // arrange
        var serializer = Get(format);

        // act
        var restored = new DbOperation(NewSecretOperation(), serializer).ToModel(serializer);

        // assert
        AssertMasked(restored.Command);
        AssertRaw(restored.InvalidationCalls.Single());
    }

    [Theory]
    [InlineData(DataFormat.Bytes)]
    [InlineData(DataFormat.Text)]
    public void OperationCompletionCommandIsMaskedAndItsInvalidationCallsAreNot(DataFormat format)
    {
        // arrange
        var serializer = Get(format);
        var operation = NewSecretOperation();

        // act
        var dbEvent = new DbEvent(operation, OperationCompletion.New(operation), Moment.EpochStart, serializer: serializer);
        var restored = (OperationCompletion)dbEvent.ToModel(serializer).Value!;

        // assert
        AssertMasked(restored.Command);
        AssertRaw(restored.InvalidationCalls.Single());
    }

    [Theory]
    [InlineData(DataFormat.Bytes)]
    [InlineData(DataFormat.Text)]
    public void CommandEventStaysRawEvenInsideASanitizationScope(DataFormat format)
    {
        // arrange
        // DbEventProcessor executes such a command later, so masking it would be data loss
        var serializer = Get(format);
        var @event = new OperationEvent("e-1", new SecretCommand("k", "pin-1") { Note = "note-1" });

        // act
        DbEvent dbEvent;
        using (Sanitization.Begin())
            dbEvent = new DbEvent(@event, serializer: serializer);

        // assert
        AssertRaw(dbEvent.ToModel(serializer).Value);
    }

    [Fact]
    public void UseSanitizationCanBeTurnedOff()
    {
        // arrange
        var serializer = Bytes with { UseSanitization = false };

        // act
        var restored = new DbOperation(NewSecretOperation(), serializer).ToModel(serializer);

        // assert
        AssertRaw(restored.Command);
    }

    // Nested types

    [DataContract, MessagePackObject]
    public sealed partial record SecretCommand(
        [property: DataMember(Order = 0), Key(0)] string Key,
        [property: DataMember(Order = 1), Key(1)] SanitizedString<Sanitizers.Hidden> Pin
    ) : ICommand<Unit>
    {
        [DataMember(Order = 2), Key(2)]
        public string Note {
            get => Sanitizer.MaybeSanitize<Sanitizers.Hidden>(field);
            init;
        } = "";
    }

    public class SecretService
    {
        public virtual string Get(
            SanitizedString<Sanitizers.Hidden> pin, CancellationToken cancellationToken = default)
            => pin.Value;
    }

    private sealed class LogEntryDbContext(DataFormat? format, bool mustDeserializeLegacyEvents = true)
        : DbContext
    {
        public DataFormat? Format { get; } = format;
        public bool MustDeserializeLegacyEvents { get; } = mustDeserializeLegacyEvents;

        public DbSet<DbOperation> Operations { get; set; } = null!;
        public DbSet<DbEvent> Events { get; set; } = null!;

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder
                .UseSqlite("DataSource=:memory:")
                // EF caches one model per context type, and the format changes the model -
                // so it has to be part of the cache key
                .ReplaceService<IModelCacheKeyFactory, LogEntryModelCacheKeyFactory>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            if (Format is { } format)
                modelBuilder.IgnoreUnusedOperationsFrameworkColumns(format, MustDeserializeLegacyEvents);
        }
    }

    private sealed class LogEntryModelCacheKeyFactory : IModelCacheKeyFactory
    {
#if NET6_0_OR_GREATER
        public object Create(DbContext context, bool designTime)
            => (context.GetType(), ((LogEntryDbContext)context).Format,
                ((LogEntryDbContext)context).MustDeserializeLegacyEvents, designTime);
#else
        // IModelCacheKeyFactory gained its designTime parameter in EF Core 6
        public object Create(DbContext context)
            => (context.GetType(), ((LogEntryDbContext)context).Format,
                ((LogEntryDbContext)context).MustDeserializeLegacyEvents);
#endif
    }

    // Private methods

    private static DbLogEntrySerializer Get(DataFormat format)
        => format is DataFormat.Bytes ? Bytes : Text;

    private static Operation NewOperation()
        => new Operation("op-1", "host-1", Moment.EpochStart, new KeyValueService_Set<string>("k", "v"))
            .AddInvalidationCalls(
                NewInvocation("Get", ArgumentList.New("ab", default(CancellationToken))),
                NewInvocation("CountOfLength", ArgumentList.New(2, default(CancellationToken))));

    private static Operation NewSecretOperation()
        => new Operation("op-1", "host-1", Moment.EpochStart, new SecretCommand("k", "pin-1") { Note = "note-1" })
            .AddInvalidationCalls(ServiceCall.New(
                typeof(SecretService),
                typeof(SecretService).GetMethod(nameof(SecretService.Get))!,
                ArgumentList.New(new SanitizedString<Sanitizers.Hidden>("pin-1"), default(CancellationToken))));

    private static ServiceCall NewInvocation(string methodName, ArgumentList arguments)
        => new() {
            ServiceType = new TypeRef(typeof(LocalDeferredDeferredInvalidationModeService))
                .WithoutAssemblyVersions(),
            MethodName = $"{methodName}:{arguments.Length}",
            Arguments = arguments,
        };

    private static void AssertMasked(ICommand? command)
    {
        var secretCommand = command.Should().BeOfType<SecretCommand>().Subject;
        secretCommand.Key.Should().Be("k");
        secretCommand.Pin.Value.Should().Be(Sanitizers.HiddenValue);
        secretCommand.Note.Should().Be(Sanitizers.HiddenValue);
    }

    private static void AssertRaw(object? command)
    {
        var secretCommand = command.Should().BeOfType<SecretCommand>().Subject;
        secretCommand.Pin.Value.Should().Be("pin-1");
        secretCommand.Note.Should().Be("note-1");
    }

    private static void AssertRaw(ServiceCall call)
        => call.Arguments.Get<SanitizedString<Sanitizers.Hidden>>(0).Value.Should().Be("pin-1");

    private static void AssertRoundTripped(Operation operation)
    {
        operation.Uuid.Should().Be("op-1");
        operation.HostId.Should().Be("host-1");
        operation.Command.Should().BeOfType<KeyValueService_Set<string>>()
            .Which.Key.Should().Be("k");

        var calls = operation.InvalidationCalls;
        calls.Select(x => x.MethodName).Should().Equal("Get:2", "CountOfLength:2");
        calls[0].Arguments.Get<string>(0).Should().Be("ab");
        calls[1].Arguments.Get<int>(0).Should().Be(2);
    }
}
