using System.Globalization;
using System.Text;
using ActualLab.IO.Internal;

namespace ActualLab.Tests.IO;

public class Utf8TextWriterTest
{
    [Fact]
    public void WriteShouldAppendText()
    {
        // arrange
        using var writer = new Utf8TextWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };

        // act
        writer.Write('a');
        writer.Write("bc");
        writer.Write((string?)null);
        writer.Write(['x', 'd', 'e', 'y'], 1, 2);
        writer.Write(true);
        writer.Write(1.5m);
        writer.WriteLine("!");
        writer.WriteLiteral((byte)'#');
        writer.WriteLiteral("$"u8);

        // assert
        writer.ToString().Should().Be("abcdeTrue1.5!\n#$");
        writer.Encoding.Should().BeSameAs(EncodingExt.Utf8NoBom);
        writer.FormatProvider.Should().BeSameAs(CultureInfo.InvariantCulture);
    }

    [Fact]
    public void WriteShouldValidateCharArrayArguments()
    {
        // arrange
        using var writer = new Utf8TextWriter();
        var buffer = new[] { 'a', 'b' };

        // act
        var nullBufferError = Record.Exception(() => writer.Write(null!, 0, 1));
        var negativeIndexError = Record.Exception(() => writer.Write(buffer, -1, 1));
        var tooLongError = Record.Exception(() => writer.Write(buffer, 1, 2));
        var negativeCountError = Record.Exception(() => writer.Write(buffer, 0, -1));

        // assert
        nullBufferError.Should().BeOfType<ArgumentNullException>();
        negativeIndexError.Should().BeOfType<ArgumentOutOfRangeException>();
        tooLongError.Should().BeOfType<ArgumentOutOfRangeException>();
        negativeCountError.Should().BeOfType<ArgumentOutOfRangeException>();
        writer.ToString().Should().BeEmpty();
    }

    [Fact]
    public async Task WriteAsyncShouldCompleteSynchronouslyAndAppendText()
    {
        // arrange
        using var writer = new Utf8TextWriter { NewLine = "\n" };

        // act
        var tasks = new List<Task> {
            writer.WriteAsync('a'),
            writer.WriteAsync("bc"),
            writer.WriteAsync(['d', 'e'], 0, 2),
            writer.WriteLineAsync('f'),
            writer.WriteLineAsync("gh"),
            writer.WriteLineAsync(['i', 'j'], 1, 1),
#if !NETFRAMEWORK
            writer.WriteAsync("kl".AsMemory()),
            writer.WriteLineAsync("mn".AsMemory()),
#endif
            writer.FlushAsync(),
        };
        var statuses = tasks.Select(x => x.Status).ToArray();
        await Task.WhenAll(tasks);

        // assert
        statuses.Should().OnlyContain(x => x == TaskStatus.RanToCompletion);
#if !NETFRAMEWORK
        writer.ToString().Should().Be("abcdef\ngh\nj\nklmn\n");
#else
        writer.ToString().Should().Be("abcdef\ngh\nj\n");
#endif
    }

#if !NETFRAMEWORK
    [Fact]
    public async Task WriteAsyncShouldReturnCanceledTaskForCanceledToken()
    {
        // arrange
        using var writer = new Utf8TextWriter();
        var cancellationToken = new CancellationToken(true);

        // act
        var writeTask = writer.WriteAsync("a".AsMemory(), cancellationToken);
        var writeLineTask = writer.WriteLineAsync("b".AsMemory(), cancellationToken);

        // assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writeTask);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writeLineTask);
        writer.ToString().Should().BeEmpty();
    }

    [Fact]
    public void WriteSpanShouldAppendText()
    {
        // arrange
        using var writer = new Utf8TextWriter { NewLine = "\n" };

        // act
        writer.Write("ab".AsSpan());
        writer.WriteLine("cd".AsSpan());

        // assert
        writer.ToString().Should().Be("abcd\n");
    }
#endif

    [Fact]
    public void ClearAndRenewShouldEmptyBuffer()
    {
        // arrange
        using var writer = new Utf8TextWriter();
        writer.Write("abc");

        // act
        writer.Clear();
        var afterClear = writer.ToString();
        writer.Write(new string('x', 100));
        writer.Renew(1000);
        var afterSmallRenew = writer.ToString();
        writer.Write(new string('y', 100));
        writer.Renew(10);
        var afterLargeRenew = writer.ToString();
        writer.Write("z");

        // assert
        afterClear.Should().BeEmpty();
        afterSmallRenew.Should().BeEmpty();
        afterLargeRenew.Should().BeEmpty();
        writer.ToString().Should().Be("z");
        writer.Buffer.Length.Should().Be(1);
    }

    [Fact]
    public void CloseShouldDisposeWriter()
    {
        // arrange
        var writer = new Utf8TextWriter();
        writer.Write("abc");

        // act
        writer.Close();

        // assert
        writer.Buffer.Length.Should().Be(0);
    }
}
