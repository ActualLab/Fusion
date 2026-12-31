using System.Globalization;
using ActualLab.Conversion;
using RestEase;

namespace ActualLab.RestEase.Internal;

/// <summary>
/// Serializes object parameters in a format compatible with ASP.NET Core MVC
/// model binding for complex types.
/// https://docs.microsoft.com/en-us/aspnet/core/mvc/models/model-binding?view=aspnetcore-3.1#complex-types
/// </summary>
public class RestEaseRequestQueryParamSerializer : RequestQueryParamSerializer
{
    public override IEnumerable<KeyValuePair<string, string?>> SerializeQueryParam<T>(
        string name, T value, RequestQueryParamSerializerInfo info)
        => Serialize(name, value, info);

    public override IEnumerable<KeyValuePair<string, string?>> SerializeQueryCollectionParam<T>(
        string name, IEnumerable<T> values, RequestQueryParamSerializerInfo info)
        => Serialize(name, values, info);

    protected IEnumerable<KeyValuePair<string, string?>> Serialize<T>(
        string name, T value,
        RequestQueryParamSerializerInfo info)
    {
        if (ReferenceEquals(value, null))
            yield break;
        var sValue = SerializeSimpleType(value, info);
        if (sValue is not null) {
            yield return new KeyValuePair<string, string?>(name, sValue);
            yield break;
        }
        foreach (var (key, sValue1) in SerializeComplexType(name, value, info))
            yield return new KeyValuePair<string, string?>(key, sValue1);
    }

    protected virtual string? SerializeSimpleType(
        object source,
        RequestQueryParamSerializerInfo info)
    {
        // IConvertibleTo<string> goes first: types like Session render a redacted ToString(),
        // so only Convert() produces the value the other side can parse back.
        if (source is IConvertibleTo<string> convertible)
            return convertible.Convert() ?? "";
        if (source is string or IHasToStringProducingJson)
            return source.ToString() ?? "";
        if (source.GetType().IsValueType)
            return source is DateTime dateTime
                ? dateTime.ToString(info.Format ?? "o", CultureInfo.InvariantCulture)
                : source is IFormattable formattable
                    ? formattable.ToString(info.Format, info.FormatProvider)
                    : source.ToString() ?? "";
        return null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "We assume RPC-related code is fully preserved")]
    protected virtual Dictionary<string, string> SerializeComplexType(
        string name, object? value,
        RequestQueryParamSerializerInfo info,
        Dictionary<string, string>? map = null)
    {
        map ??= new Dictionary<string, string>(StringComparer.Ordinal);

        // Null
        if (ReferenceEquals(value, null)) {
            map.Add(name, "");
            return map;
        }

        // Simple type
        var serialized = SerializeSimpleType(value, info);
        if (serialized is not null) {
            map.Add(name, serialized);
            return map;
        }

        // Collection
        if (value is IEnumerable collection) {
            var index = 0;
            foreach (var item in collection)
                SerializeComplexType($"{name}[{index++}]", item, info, map);
            return map;
        }

        // Complex type
        var prefix = name.IsNullOrEmpty() ? "" : $"{name}.";
        var properties = value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance);
        foreach (var property in properties) {
            if (!property.CanRead || property.GetIndexParameters().Length != 0)
                continue;

            var pValue = property.GetValue(value, null);
            SerializeComplexType($"{prefix}{property.Name}", pValue, info, map);
        }
        return map;
    }
}
