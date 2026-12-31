using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace ActualLab.Fusion.Server.Internal;

/// <summary>
/// A <see cref="ControllerFeatureProvider"/> that applies a custom filter predicate
/// to determine which types qualify as controllers. It also removes the controllers
/// found by the providers registered before it, if they don't pass the filter.
/// </summary>
public sealed class ControllerFilter(Func<TypeInfo, bool> filter)
    : ControllerFeatureProvider, IApplicationFeatureProvider<ControllerFeature>
{
    private Func<TypeInfo, bool> Filter { get; } = filter;

    internal ControllerFilter With(Func<TypeInfo, bool> extraFilter)
        => new(typeInfo => Filter.Invoke(typeInfo) && extraFilter.Invoke(typeInfo));

    // The base method isn't virtual, so the interface is re-implemented
    public new void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        base.PopulateFeature(parts, feature);
        var controllers = feature.Controllers;
        for (var i = controllers.Count - 1; i >= 0; i--)
            if (!Filter.Invoke(controllers[i]))
                controllers.RemoveAt(i);
    }

    // Protected methods

    protected override bool IsController(TypeInfo typeInfo)
        => base.IsController(typeInfo) && Filter.Invoke(typeInfo);
}
