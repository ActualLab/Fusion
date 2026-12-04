using ActualLab.IO;

namespace ActualLab.Tests.IO;

[CollectionDefinition(nameof(ConsoleExtCollection), DisableParallelization = true)]
public class ConsoleExtCollection;

// Console.SetIn is process-global, so no other test may run in parallel with this class
[Collection(nameof(ConsoleExtCollection))]
public class ConsoleExtTest
{
    [Fact]
    public void SchedulerShouldBeSingleton()
    {
        // act
        var scheduler1 = ConsoleExt.Scheduler;
        var scheduler2 = ConsoleExt.Scheduler;

        // assert
        scheduler1.Should().BeSameAs(scheduler2);
    }

    [Fact]
    public async Task ReadLineAsyncShouldReadFromConsoleIn()
    {
        // arrange
        var oldIn = Console.In;
        Console.SetIn(new StringReader("first\nsecond\n"));
        try {
            // act
            var line1 = await ConsoleExt.ReadLineAsync();
            var line2 = await ConsoleExt.ReadLineAsync();
            var line3 = await ConsoleExt.ReadLineAsync();

            // assert
            line1.Should().Be("first");
            line2.Should().Be("second");
            line3.Should().BeNull();
        }
        finally {
            Console.SetIn(oldIn);
        }
    }
}
