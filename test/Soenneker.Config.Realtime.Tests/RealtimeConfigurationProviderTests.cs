using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Soenneker.Config.Realtime.Abstract;
using Soenneker.Tests.HostedUnit;

namespace Soenneker.Config.Realtime.Tests;

[ClassDataSource<Host>(Shared = SharedType.PerTestSession)]
public class RealtimeConfigurationProviderTests : HostedUnitTest
{
    private readonly IRealtimeConfigurationProvider _provider;
    private readonly IConfiguration _config;

    public RealtimeConfigurationProviderTests(Host host) : base(host)
    {
        _provider = Resolve<IRealtimeConfigurationProvider>(true);
        _config = Resolve<IConfiguration>();
    }

    [Test]
    public void Children_are_unique_per_provider_and_sorted_by_numeric_index()
    {
        var provider = new RealtimeConfigurationProvider();
        provider.Set("Items:10:Name", "foo");
        provider.Set("Items:2:Name", "bar");
        provider.Set("Items:2:Value", "baz");
        provider.GetChildKeys([], null).Should().Equal("Items");
        provider.GetChildKeys(["1"], "items").Should().Equal("1", "2", "10");
    }

    [Test]
    public void Set_should_set_on_configuration()
    {
        string? oldValue = _config["key"];

        oldValue.Should().Be("old");
        _provider.Set("key", "new");

        string? newValue = _config["key"];

        newValue.Should().Be("new");
    }
}
