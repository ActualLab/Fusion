using System.Data;
using ActualLab.Fusion.EntityFramework;

namespace ActualLab.Fusion.Tests;

public class EntityFrameworkFusionBuilderExtTest
{
    [Fact]
    public async Task AddGlobalIsolationLevelSelectorShouldRegisterBothForms()
    {
        // arrange
        var services = new ServiceCollection();
        var fusion = services.AddFusion();
        DbIsolationLevelSelector direct = _ => IsolationLevel.Serializable;
        IServiceProvider? capturedServices = null;

        // act
        var result1 = fusion.AddGlobalIsolationLevelSelector(_ => direct);
        var result2 = fusion.AddGlobalIsolationLevelSelector((c, _) => {
            capturedServices = c;
            return IsolationLevel.ReadCommitted;
        });
        await using var serviceProvider = services.BuildServiceProvider();
        var levels = serviceProvider.GetServices<DbIsolationLevelSelector>()
            .Select(x => x.Invoke(null!))
            .ToList();

        // assert
        result1.Services.Should().BeSameAs(services);
        result2.Services.Should().BeSameAs(services);
        levels.Should().Equal(IsolationLevel.Serializable, IsolationLevel.ReadCommitted);
        capturedServices.Should().NotBeNull();
    }
}
