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
    public void Child_lookups_do_not_share_mutable_results_or_reuse_stale_keys()
    {
        var provider = new RealtimeConfigurationProvider();
        provider.Set("Items:2:Name", "two");
        provider.Set("Items:10", "ten");
        provider.GetChildKeys([], "Items").Should().Equal("2", "10");
        provider.GetChildKeys([], "Items").Should().Equal("2", "10");
        var children = (System.Collections.Generic.IList<string>)provider.GetChildKeys([], "Items");
        children[0] = "changed";
        provider.Set("ITEMS:10", "updated");
        provider.GetChildKeys([], "items").Should().Equal("2", "10");
        provider.GetChildKeys(["1"], "items").Should().Equal("1", "2", "10");
        provider.Remove("Items:10");
        provider.GetChildKeys([], "Items").Should().Equal("2");
        provider.Set("Items:3", "three");
        provider.GetChildKeys([], "Items").Should().Equal("2", "3");
    }

    [Test]
    public void Single_child_preserves_earlier_keys_and_handles_multiple_descendants()
    {
        var provider = new RealtimeConfigurationProvider();
        provider.Set("Items:5:Name", "first");
        provider.Set("items:5:Value", "second");
        provider.GetChildKeys([], "ITEMS").Should().Equal("5");
        provider.GetChildKeys(["10", "5"], "Items").Should().Equal("5", "5", "10");
        provider.Set("items:2", "other");
        provider.GetChildKeys([], "Items").Should().Equal("2", "5");
        provider.Remove("items:2");
        provider.GetChildKeys([], "Items").Should().Equal("5");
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
