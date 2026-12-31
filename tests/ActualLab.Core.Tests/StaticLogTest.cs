using ActualLab.Testing.Logging;

namespace ActualLab.Tests;

[CollectionDefinition(nameof(StaticLogCollection), DisableParallelization = true)]
public class StaticLogCollection;

[Collection(nameof(StaticLogCollection))]
public class StaticLogTest
{
    [Fact]
    public void FactoryChangeShouldResetCachedLoggers()
    {
        // arrange
        var oldFactory = StaticLog.Factory;
        var loggerProvider = new CapturingLoggerProvider();
        using var loggerFactory = new LoggerFactory([loggerProvider]);
        var category = $"{nameof(StaticLogTest)}-{Guid.NewGuid():N}";
        ILogger categoryLogger;

        try {
            // act
            StaticLog.Factory = loggerFactory;
            var typedLogger = StaticLog.For<StaticLogTest>();
            var typeLogger = StaticLog.For(typeof(StaticLogTest));
            categoryLogger = StaticLog.For(category);
            categoryLogger.LogWarning("Message 1");
            typedLogger.LogWarning("Message 2");
            typeLogger.LogWarning("Message 3");

            // assert
            StaticLog.Factory.Should().BeSameAs(loggerFactory);
            StaticLog.For(category).Should().BeSameAs(categoryLogger);
            StaticLog.For<StaticLogTest>().Should().BeSameAs(typedLogger);
            loggerProvider.Content.Should()
                .Contain($"{category}: Message 1")
                .And.Contain($"{typeof(StaticLogTest).FullName}: Message 2")
                .And.Contain($"{typeof(StaticLogTest).FullName}: Message 3");
        }
        finally {
            StaticLog.Factory = oldFactory;
        }
        StaticLog.For(category).Should().NotBeSameAs(categoryLogger, "the cache is cleared on every factory change");
    }

    [Fact]
    public void TypedLoggerShouldBeAvailableAfterUntypedOne()
    {
        // act
        var untyped = StaticLog.For(typeof(TypedLoggerTestCategory));
        var untypedInterface = StaticLog.For(typeof(ILogger<TypedLoggerTestCategory>));
        var typed = StaticLog.For<TypedLoggerTestCategory>();

        // assert
        untyped.Should().NotBeNull();
        untypedInterface.Should().NotBeNull();
        typed.Should().BeSameAs(StaticLog.For<TypedLoggerTestCategory>());
        StaticLog.For(typeof(TypedLoggerTestCategory)).Should().BeSameAs(untyped);
    }

    // Nested types

    private sealed class TypedLoggerTestCategory;
}
