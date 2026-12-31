namespace ActualLab.Rpc.Infrastructure;

/// <summary>
/// Extension methods for working with arrays of <see cref="RpcHeader"/>.
/// </summary>
public static class RpcHeadersExt
{
    public static readonly RpcHeader[] Empty = [];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RpcHeader[] OrEmpty(this RpcHeader[]? headers)
        => headers ?? Empty;

    public static int IndexOf(this RpcHeader[]? headers, in RpcHeaderKey key)
    {
        if (headers is null || headers.Length == 0)
            return -1;

        for (var index = 0; index < headers.Length; index++) {
            var h = headers[index];
            if (h.Key == key)
                return index;
        }

        return -1;
    }

    public static int IndexOf(this RpcHeader[]? headers, in RpcHeader header)
    {
        if (headers is null || headers.Length == 0)
            return -1;

        for (var index = 0; index < headers.Length; index++) {
            var h = headers[index];
            if (h.Key == header.Key)
                return index;
        }

        return -1;
    }

    public static string? TryGet(this RpcHeader[]? headers, in RpcHeaderKey key)
    {
        if (headers is null || headers.Length == 0)
            return null;

        foreach (var h in headers)
            if (h.Key == key)
                return h.AsText();

        return null;
    }

    public static bool TryGet(this RpcHeader[]? headers, in RpcHeaderKey key, out RpcHeader header)
    {
        var index = headers.IndexOf(key);
        if (index < 0) {
            header = default;
            return false;
        }

        header = headers![index];
        return true;
    }

    public static RpcHeader[] With(this RpcHeader[]? headers, in RpcHeader newHeader)
    {
        if (headers is null || headers.Length == 0)
            return [newHeader];

        var result = new RpcHeader[headers.Length + 1];
        headers.CopyTo(result, 0);
        result[^1] = newHeader;
        return result;
    }

    public static RpcHeader[] With(this RpcHeader[]? headers, in RpcHeader newHeader1, in RpcHeader newHeader2)
    {
        if (headers is null || headers.Length == 0)
            return [newHeader1, newHeader2];

        var result = new RpcHeader[headers.Length + 2];
        headers.CopyTo(result, 0);
        result[^2] = newHeader1;
        result[^1] = newHeader2;
        return result;
    }

    public static RpcHeader[]? WithMany(this RpcHeader[]? headers, params ReadOnlySpan<RpcHeader> newHeaders)
    {
        var newHeaderCount = newHeaders.Length;
        if (newHeaderCount == 0)
            return headers;

        if (headers is null || (headers.Length is var headersLength && headersLength == 0))
            return newHeaders.ToArray();

        var result = new RpcHeader[headersLength + newHeaderCount];
        headers.CopyTo(result, 0);
        for (var i = 0; i < newHeaderCount; i++)
            result[headersLength + i] = newHeaders[i];
        return result;
    }

    public static RpcHeader[] WithOrSkip(this RpcHeader[]? headers, in RpcHeader header)
    {
        if (headers is null || headers.Length == 0)
            return [header];

        if (headers.IndexOf(header.Key) >= 0)
            return headers;

        var newHeaders = new RpcHeader[headers.Length + 1];
        headers.CopyTo(newHeaders, 0);
        newHeaders[^1] = header;
        return newHeaders;
    }

    public static RpcHeader[] WithOrReplace(this RpcHeader[]? headers, in RpcHeader header)
    {
        if (headers is null || headers.Length == 0)
            return [header];

        if (headers.IndexOf(header.Key) is var index && index >= 0) {
            headers[index] = header;
            return headers;
        }

        var newHeaders = new RpcHeader[headers.Length + 1];
        headers.CopyTo(newHeaders, 0);
        newHeaders[^1] = header;
        return newHeaders;
    }

    public static RpcHeader[] WithReplaced(this RpcHeader[]? headers, in RpcHeader header)
    {
        if (headers is null || headers.Length == 0)
            return [header];

        var matchingCount = 0;
        foreach (var existingHeader in headers)
            if (existingHeader.Key == header.Key)
                matchingCount++;

        if (matchingCount == 0)
            return headers.With(header);

        var newHeaders = new RpcHeader[headers.Length - matchingCount + 1];
        var index = 0;
        foreach (var existingHeader in headers)
            if (existingHeader.Key != header.Key)
                newHeaders[index++] = existingHeader;
        newHeaders[index] = header;
        return newHeaders;
    }

    public static RpcHeader[] WithReplaced(
        this RpcHeader[]? headers,
        in RpcHeader header1,
        in RpcHeader header2)
    {
        if (headers is null || headers.Length == 0)
            return [header1, header2];

        var matchingCount = 0;
        foreach (var existingHeader in headers)
            if (existingHeader.Key == header1.Key || existingHeader.Key == header2.Key)
                matchingCount++;

        if (matchingCount == 0)
            return headers.With(header1, header2);

        var newHeaders = new RpcHeader[headers.Length - matchingCount + 2];
        var index = 0;
        foreach (var existingHeader in headers)
            if (existingHeader.Key != header1.Key && existingHeader.Key != header2.Key)
                newHeaders[index++] = existingHeader;
        newHeaders[index] = header1;
        newHeaders[index + 1] = header2;
        return newHeaders;
    }
}
