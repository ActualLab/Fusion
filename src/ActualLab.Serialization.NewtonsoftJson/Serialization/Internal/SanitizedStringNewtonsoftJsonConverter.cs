using ActualLab.Compliance;
using Newtonsoft.Json;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// Newtonsoft.Json converter for <see cref="SanitizedString{TSanitizer}"/> - reads and writes
/// it as a plain JSON string, masked while <see cref="Sanitization"/> is active.
/// </summary>
public class SanitizedStringNewtonsoftJsonConverter : Newtonsoft.Json.JsonConverter
{
    public override bool CanConvert(Type objectType)
        => objectType.IsGenericType && objectType.GetGenericTypeDefinition() == typeof(SanitizedString<>);

    public override void WriteJson(JsonWriter writer, object? value, Newtonsoft.Json.JsonSerializer serializer)
        => writer.WriteValue(((ISanitizedString?)value)?.ToString());

    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "We assume JSON converter code is preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "We assume JSON converter code is preserved")]
    public override object ReadJson(
        JsonReader reader, Type objectType, object? existingValue, Newtonsoft.Json.JsonSerializer serializer)
        => objectType.CreateInstance((string?)reader.Value);
}
