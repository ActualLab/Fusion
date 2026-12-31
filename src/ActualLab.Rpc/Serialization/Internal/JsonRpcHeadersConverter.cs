using ActualLab.Internal;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Rpc.Serialization.Internal;

/// <summary>
/// Writes RPC headers as <c>["name1", "base64", "name2", ["text"]]</c>:
/// most of the headers are binary, so their values take the shorter form.
/// </summary>
public sealed class JsonRpcHeadersConverter : JsonConverter<JsonRpcHeaders>
{
    public override JsonRpcHeaders Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return default;
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException();

        var headers = new List<RpcHeader>();
        while (true) {
            reader.Read();
            if (reader.TokenType == JsonTokenType.EndArray)
                return new JsonRpcHeaders(headers.ToArray());
            if (reader.TokenType != JsonTokenType.String)
                throw new JsonException();
            if (headers.Count >= RpcTextMessageSerializerV3.MaxHeaderCount)
                throw Errors.SizeLimitExceeded();

            var key = RpcHeaderKey.NewOrWellKnown(reader.GetString()!);
            reader.Read();
            headers.Add(ReadValue(ref reader, key));
        }
    }

    public override void Write(Utf8JsonWriter writer, JsonRpcHeaders value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var header in value.Items ?? []) {
            writer.WriteStringValue(header.Name);
            if (header.Format == DataFormat.Bytes)
                writer.WriteBase64StringValue(header.Bytes);
            else {
                writer.WriteStartArray();
                writer.WriteStringValue(header.Text);
                writer.WriteEndArray();
            }
        }
        writer.WriteEndArray();
    }

    // Private methods

    private static RpcHeader ReadValue(ref Utf8JsonReader reader, RpcHeaderKey key)
    {
        if (reader.TokenType == JsonTokenType.String)
            return new RpcHeader(key, reader.GetBytesFromBase64());
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException();

        reader.Read();
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException();

        var text = reader.GetString();
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray)
            throw new JsonException();

        return new RpcHeader(key, text);
    }
}
