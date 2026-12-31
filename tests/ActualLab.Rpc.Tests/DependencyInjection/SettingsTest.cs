#if !NETFRAMEWORK // These extensions live in ActualLab.Rpc.Server
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;

namespace ActualLab.Tests.DependencyInjection;

public class SettingsTest
{
    public interface ITestSettings
    {
        public string Value { get; set; }
    }

    public class XSettings : ITestSettings
    {
        public string Value { get; set; } = "";
    }

    public class YSettings : ITestSettings
    {
        public string Value { get; set; } = "";
    }

    public class ZCfg : ITestSettings
    {
        public string Value { get; set; } = "";
    }

    public class FSettings : ITestSettings
    {
        [Required] public string Value { get; set; } = "Hello!";
    }

    public class NoSettings : ITestSettings
    {
        [Required] public string Value { get; set; } = "";
    }

    public class RangeSettings
    {
        [Range(1, 10)] public int Value { get; set; }
    }

    [Fact]
    public void BasicTest()
    {
        // arrange
        var services = CreateServices();

        // act + assert: settings with an explicit section name and an alias
        var x = services.GetRequiredService<XSettings>();
        x.Value.Should().Be("1");
        services.GetRequiredService<ITestSettings>().Should().BeSameAs(x);

        // act + assert: section names derived from the type name
        var y = services.GetRequiredService<YSettings>();
        y.Value.Should().Be("2");

        var z = services.GetRequiredService<ZCfg>();
        z.Value.Should().Be("3");

        // act + assert: validation
        Assert.Throws<ValidationException>(() => services.GetRequiredService<FSettings>());
        Assert.Throws<ValidationException>(() => services.GetRequiredService<NoSettings>());
    }

    [Fact]
    public void GetSettingsShouldValidateAllProperties()
    {
        // arrange
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection([new("Range:Value", "11")])
            .Build();

        // act + assert
        Assert.Throws<ValidationException>(() => cfg.GetSettings<RangeSettings>());
        cfg.GetSettings<RangeSettings>(mustValidate: false).Value.Should().Be(11);
    }

    private static IServiceProvider CreateServices()
    {
        static KeyValuePair<string, string> NewPair(string key, string value)
            => new(key, value);

        var cfg = new ConfigurationBuilder()
            .Add(new MemoryConfigurationSource {
                InitialData = new[] {
                    NewPair("XSettings_Manual:Value", "1"),
                    NewPair("YSettings:Value", "2"),
                    NewPair("Z:Value", "3"),
                    NewPair("F:Value", ""),
                }!
            })
            .Build();

        var services = new ServiceCollection()
            .AddSingleton(cfg)
            .AddSingleton<IConfiguration>(cfg);

        services.AddSettings<XSettings>("XSettings_Manual");
        services.AddAlias<ITestSettings, XSettings>();
        services.AddSettings<YSettings>();
        services.AddSettings<ZCfg>();
        services.AddSettings<FSettings>();
        services.AddSettings<NoSettings>();

        return services.BuildServiceProvider();
    }
}

#endif
