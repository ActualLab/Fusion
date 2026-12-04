#if !NETFRAMEWORK
using System.Reflection;
using ActualLab.Fusion.Server.Controllers;
using ActualLab.Fusion.Server.Internal;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace ActualLab.Fusion.Tests.Server;

public class ControllerFilterTest
{
    [Fact]
    public void PopulateFeatureShouldKeepOnlyControllersAcceptedByFilter()
    {
        // arrange
        var parts = new ApplicationPart[] { new AssemblyPart(typeof(RenderModeController).Assembly) };
        var acceptAll = new ControllerFilter(_ => true);
        var rejectRenderMode = new ControllerFilter(t => t.AsType() != typeof(RenderModeController));
        var acceptedFeature = new ControllerFeature();
        var filteredFeature = new ControllerFeature();

        // act
        acceptAll.PopulateFeature(parts, acceptedFeature);
        rejectRenderMode.PopulateFeature(parts, filteredFeature);

        // assert
        acceptedFeature.Controllers.Should().Contain(typeof(RenderModeController).GetTypeInfo());
        filteredFeature.Controllers.Should().NotContain(typeof(RenderModeController).GetTypeInfo());
    }

    [Fact]
    public void PopulateFeatureShouldNotAddNonControllersEvenIfFilterAcceptsThem()
    {
        // arrange
        var parts = new ApplicationPart[] { new AssemblyPart(typeof(ControllerFilter).Assembly) };
        var filter = new ControllerFilter(_ => true);
        var feature = new ControllerFeature();

        // act
        filter.PopulateFeature(parts, feature);

        // assert
        feature.Controllers.Should().NotContain(typeof(ControllerFilter).GetTypeInfo());
        feature.Controllers.Should()
            .OnlyContain(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t));
    }
}
#endif
