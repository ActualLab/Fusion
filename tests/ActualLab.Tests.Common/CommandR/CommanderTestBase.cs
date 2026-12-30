using Microsoft.EntityFrameworkCore;
using ActualLab.DependencyInjection;
using ActualLab.Fusion.EntityFramework;
using ActualLab.Tests.CommandR.Services;

namespace ActualLab.Tests.CommandR;

public class CommanderTestBase(ITestOutputHelper @out) : TestBase(@out)
{
    protected bool UseLogging { get; set; } = true;
    protected bool UseDebugLog { get; set; } = true;
    protected bool UseDbContext { get; set; }
    protected Func<CommandHandler, Type, bool>? CommandHandlerFilter { get; set; }

    protected virtual IServiceProvider CreateServices()
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddSingleton<TestServiceProviderTag>();
        ConfigureServices(serviceCollection);
        var services = serviceCollection.BuildServiceProvider();

        if (UseDbContext) {
            var dbContextFactory = services.GetRequiredService<IDbContextFactory<TestDbContext>>();
            using var dbContext = dbContextFactory.CreateDbContext();
            dbContext.Database.EnsureDeleted();
            dbContext.Database.EnsureCreated();
        }
        return services;
    }

    private void ConfigureServices(ServiceCollection services)
    {
        services.AddTestLogging(Out, new TestLogOptions {
            IsEnabled = UseLogging,
            UseDebugLog = UseDebugLog,
            Categories = TestLog.CommanderCategories,
        });

        var commander = services.AddCommander();
        if (CommandHandlerFilter is not null)
            commander.AddHandlerFilter(CommandHandlerFilter);

        services.AddFusion();
        if (UseDbContext) {
            services.AddTransientDbContextFactory<TestDbContext>(db => {
                db.UseSqlite($"Data Source={GetTestSqliteFilePath()}", sqlite => { });
            });
            services.AddDbContextServices<TestDbContext>(db => {
                db.AddOperations();
                db.AddEntityResolver<string, User>();
            });
        }

        services.AddSingleton<LogCommandHandler>();
        commander.AddHandlers<LogCommandHandler>();

        services.AddSingleton<LogEnterExitService>();
        commander.AddHandlers<LogEnterExitService>();

        services.AddSingleton<UserService>();
        commander.AddHandlers<UserService>();

        commander.AddService<IMathService, MathService>();
    }
}
