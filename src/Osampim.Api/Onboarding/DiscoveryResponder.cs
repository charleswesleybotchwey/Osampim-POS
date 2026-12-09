using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Osampim.Infrastructure.Onboarding;
using Osampim.Modules.Organisation.Persistence;

namespace Osampim.Api.Onboarding;

/// <summary>
/// Sprint 5.4 — answers the desktop app's "is there an Osampim server here?" broadcast on the hotel network, so a till finds the server
/// without anyone typing an address (and finds it again if the server PC gets a new address). Off for cloud deployments.
/// </summary>
public sealed class DiscoveryResponder(IServiceProvider services, IConfiguration config, ILogger<DiscoveryResponder> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cloud = string.Equals(config["Deployment:Mode"], "Cloud", StringComparison.OrdinalIgnoreCase);
        if (!config.GetValue("Discovery:Enabled", !cloud)) return;
        var port = config.GetValue("Discovery:Port", Discovery.DefaultPort);
        var webPort = Discovery.PortFrom(config["Kestrel:Endpoints:Http:Url"] ?? config["urls"]);
        UdpClient udp;
        try { udp = new UdpClient(new IPEndPoint(IPAddress.Any, port)); }
        catch (SocketException e) { log.LogWarning("Devices cannot find this server by themselves: UDP port {Port} is busy ({Error}).", port, e.Message); return; }

        using (udp)
        {
            (string Name, Guid Id)? who = null;
            var whoAt = DateTimeOffset.MinValue;
            log.LogInformation("Answering device discovery on UDP port {Port}.", port);
            while (!stoppingToken.IsCancellationRequested)
            {
                UdpReceiveResult got;
                try { got = await udp.ReceiveAsync(stoppingToken); }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { continue; }
                if (!Discovery.IsProbe(got.Buffer) || !Discovery.FromLocalNetwork(got.RemoteEndPoint.Address)) continue;
                try
                {
                    if (who is null || DateTimeOffset.UtcNow - whoAt > TimeSpan.FromMinutes(5))
                    {
                        using var scope = services.CreateScope();
                        var db = scope.ServiceProvider.GetRequiredService<OrganisationDbContext>();
                        var c = await db.Companies.AsNoTracking().OrderBy(x => x.Id).Select(x => new { x.Id, x.Name }).FirstOrDefaultAsync(stoppingToken);
                        var b = await db.Branches.AsNoTracking().OrderByDescending(x => x.IsDefault).Select(x => x.Name).FirstOrDefaultAsync(stoppingToken);
                        if (c is null) continue;
                        who = (string.IsNullOrWhiteSpace(b) ? c.Name : $"{c.Name} · {b}", c.Id);
                        whoAt = DateTimeOffset.UtcNow;
                    }
                    await udp.SendAsync(Discovery.Reply(who.Value.Name, who.Value.Id, webPort, ServerVersion.Current), got.RemoteEndPoint, stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogDebug(e, "Discovery reply failed"); }
            }
        }
    }
}

public static class ServerVersion
{
    public static string Current { get; } =
        typeof(ServerVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(ServerVersion).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Set at build time (CI passes -p:UpdateFeed=…); empty for builds made elsewhere.</summary>
    public static string? BuiltInFeed { get; } =
        typeof(ServerVersion).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateFeed")?.Value is { Length: > 0 } f ? f : null;

    /// <summary>This PC's addresses on the local network (for the "connect a device" QR code).</summary>
    public static IReadOnlyList<string> LanAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .OrderBy(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 ? 0 : 1)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254."))
            .Select(a => a.ToString()).Distinct().ToList();
}
