using ActualLab.Internal;
using ActualLab.OS;

namespace ActualLab.Fusion.Blazor;

/// <summary>
/// Resolves <see cref="ParameterComparer"/> instances for Blazor component parameters
/// based on attributes and known immutable types.
/// </summary>
public class ParameterComparerProvider
{
    private static readonly ConcurrentDictionary<Type, LazySlim<Type, ParameterComparer>> Cache
        = new(HardwareInfo.ProcessorCountPo2, 131);

    public static ParameterComparerProvider Instance { get; set; } = new();

    public bool UseByValueParameterComparerForEnumProperties { get; init; } = true;
    public Dictionary<Type, Type> KnownComparerTypes { get; init; } = new() {
        { typeof(Symbol), typeof(ByValueParameterComparer) },
        { typeof(TimeSpan), typeof(ByValueParameterComparer) },
        { typeof(Moment), typeof(ByValueParameterComparer) },
        { typeof(DateTimeOffset), typeof(ByValueParameterComparer) },
#if NET6_0_OR_GREATER
        { typeof(DateOnly), typeof(ByValueParameterComparer) },
        { typeof(TimeOnly), typeof(ByValueParameterComparer) },
#endif
    };

    [UnconditionalSuppressMessage("Trimming", "IL2067",
        Justification = "Annotations don't flow into the GetOrAdd lambda. Constructors are rooted "
            + "by ParameterComparerAttribute's annotation and FusionBlazorModuleInitializer.")]
    public static ParameterComparer Get(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type? comparerType)
    {
        if (comparerType is null)
            return DefaultParameterComparer.Instance;

        // Validated before GetOrAdd: a throwing factory would leave its entry in the static cache
        if (!typeof(ParameterComparer).IsAssignableFrom(comparerType))
            throw Errors.MustBeAssignableTo<ParameterComparer>(comparerType, nameof(comparerType));

        return Cache.GetOrAdd(comparerType, static comparerType1 => (ParameterComparer)comparerType1.CreateInstance());
    }

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public virtual ParameterComparer Get(PropertyInfo property)
    {
        var comparerType = GetComparerType(property);
        return Get(comparerType);
    }

    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    public virtual Type? GetComparerType(PropertyInfo property)
    {
        var type = property.GetCustomAttribute<ParameterComparerAttribute>(inherit: true)?.ComparerType;
        if (type is not null)
            return type;

        type = GetKnownComparerType(property);
        if (type is not null)
            return type;

        type = property.PropertyType.GetCustomAttribute<ParameterComparerAttribute>(inherit: true)?.ComparerType;
        if (type is not null)
            return type;

        type = property.DeclaringType?.GetCustomAttribute<ParameterComparerAttribute>(inherit: true)?.ComparerType;
        if (type is not null)
            return type;

        return null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2073",
        Justification = "KnownComparerTypes maps to ByValueParameterComparer, which "
            + "FusionBlazorModuleInitializer roots. Custom entries must root their own constructors.")]
    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
    protected virtual Type? GetKnownComparerType(PropertyInfo property)
    {
        var propertyType = property.PropertyType;
        if (UseByValueParameterComparerForEnumProperties && propertyType.IsEnum)
            return typeof(ByValueParameterComparer);

        return KnownComparerTypes.GetValueOrDefault(propertyType);
    }
}
