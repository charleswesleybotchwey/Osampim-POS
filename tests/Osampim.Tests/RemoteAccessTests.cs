using FluentAssertions;
using Osampim.Shared;
using Xunit;

namespace Osampim.Tests;

public class RemoteAccessTests
{
    private const string Status = """{"BackendState":"Running","Self":{"DNSName":"hotel-server.tail1234.ts.net."},"CurrentTailnet":{"Name":"owner@example.com"}}""";
    private const string Serve = """{"TCP":{"443":{"HTTPS":true}},"Web":{"hotel-server.tail1234.ts.net:443":{"Handlers":{"/":{"Proxy":"http://localhost:5000"}}}}}""";

    [Fact]
    public void Not_installed_says_nothing_else()
    {
        var s = RemoteAccess.Parse(false, Status, Serve, 5000);
        s.Installed.Should().BeFalse(); s.On.Should().BeFalse(); (s.Address is null).Should().BeTrue();
    }

    [Fact]
    public void Signed_in_and_serving_this_port_is_on()
    {
        var s = RemoteAccess.Parse(true, Status, Serve, 5000);
        s.SignedIn.Should().BeTrue(); s.On.Should().BeTrue();
        s.Address.Should().Be("https://hotel-server.tail1234.ts.net");
        s.Network.Should().Be("owner@example.com");
    }

    [Fact]
    public void Serving_another_port_or_nothing_is_off()
    {
        RemoteAccess.Parse(true, Status, Serve, 5001).On.Should().BeFalse();
        RemoteAccess.Parse(true, Status, "{}", 5000).On.Should().BeFalse();
        RemoteAccess.Parse(true, Status, null, 5000).On.Should().BeFalse();
        RemoteAccess.Parse(true, Status, """{"Web":{"x:443":{"Handlers":{"/":{"Proxy":"http://10.0.0.9:5000"}}}}}""", 5000).On.Should().BeFalse();
    }

    [Fact]
    public void Signed_out_or_unreadable_is_installed_but_not_signed_in()
    {
        var s = RemoteAccess.Parse(true, """{"BackendState":"NeedsLogin","Self":{"DNSName":""}}""", Serve, 5000);
        s.Installed.Should().BeTrue(); s.SignedIn.Should().BeFalse(); s.On.Should().BeFalse(); (s.Address is null).Should().BeTrue();
        RemoteAccess.Parse(true, "not json", "also not", 5000).SignedIn.Should().BeFalse();
        RemoteAccess.Parse(true, null, null, 5000).Installed.Should().BeTrue();
    }
}
