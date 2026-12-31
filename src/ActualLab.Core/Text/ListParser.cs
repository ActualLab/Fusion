using System.Text;
using ActualLab.Internal;

namespace ActualLab.Text;

/// <summary>
/// A ref struct that parses a delimited string into individual items
/// using <see cref="ListFormat"/>.
/// </summary>
[StructLayout(LayoutKind.Auto)]
public ref struct ListParser
{
    public ListFormat Format => new(Delimiter, Escape);
    public readonly char Delimiter;
    public readonly char Escape;
    public ReadOnlySpan<char> Source;
    public StringBuilder ItemBuilder;
    public int ItemIndex;
    private bool _isAfterDelimiter;
    public string Item => ItemBuilder.ToString();

#pragma warning disable RCS1242
    internal ListParser(
        ListFormat format,
        ReadOnlySpan<char> source,
        int itemIndex)
#pragma warning restore RCS1242
    {
        Delimiter = format.Delimiter;
        Escape = format.Escape;
        Source = source;
        ItemBuilder = StringBuilderExt.Acquire();
        ItemIndex = itemIndex;
    }

    public void Dispose()
        => ItemBuilder.Release();

    public bool TryParseNext(bool clearItemBuilder = true)
    {
        if (clearItemBuilder)
            ItemBuilder.Clear();
        ItemIndex++;
        var isAfterDelimiter = _isAfterDelimiter;
        _isAfterDelimiter = false;
        for (var index = 0; index < Source.Length; index++) {
            var c = Source[index];
            if (c == Escape) {
                if (++index >= Source.Length) {
                    if (ItemIndex == 1 && ItemBuilder.Length == 0) {
                        // Special case: single Escape = an empty list
                        Source = Source[..0];
                        return false;
                    }
                    ItemBuilder.Append(Escape);
                    break;
                }
            }
            else if (c == Delimiter) {
                Source = Source[(index + 1)..];
                _isAfterDelimiter = true;
                return true;
            }
            ItemBuilder.Append(Source[index]);
        }

        Source = Source[..0];
        return ItemIndex == 1 || isAfterDelimiter || ItemBuilder.Length > 0;
    }

    public void ParseNext(bool clearItemBuilder = true)
    {
        if (!TryParseNext(clearItemBuilder))
            throw Errors.InvalidListFormat();
    }

    public List<string> ParseAll()
    {
        var result = new List<string>();
        while (TryParseNext())
            result.Add(Item);
        return result;
    }

    public void ParseAll(ref RefArrayPoolBuffer<string> buffer)
    {
        while (TryParseNext())
            buffer.Add(Item);
    }
}
