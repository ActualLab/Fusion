using ActualLab.Tests;
using ActualLab.Tests.Rpc;

namespace ActualLab.Fusion.Tests;

/// <summary>
/// An <see cref="RpcLocalTestBase"/> whose containers are InMemory <see cref="FusionTestHost"/>s (no DB).
/// </summary>
public abstract class SimpleFusionTestBase(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    protected IServiceProvider CreateServicesWithComputeService<TService>()
        where TService : class, IComputeService
        => CreateServices(
            services => services.AddFusion().AddService<TService>());

    protected IServiceProvider CreateServicesWithComputeService<TService, TImpl>()
        where TService : class, IComputeService
        where TImpl : class, TService
        => CreateServices(
            services => services.AddFusion().AddService<TService, TImpl>());

    protected override RpcTestHost CreateHost(RpcTestHostOptions options)
        => new FusionTestHost(Out, new FusionTestHostOptions { Rpc = options });
}
