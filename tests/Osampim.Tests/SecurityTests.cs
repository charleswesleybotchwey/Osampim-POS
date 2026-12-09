using System.Net;
using System.Text;
using FluentAssertions;
using Osampim.Infrastructure.Onboarding;
using Osampim.Shared;
using Osampim.Shared.Security;

namespace Osampim.Tests;

/// <summary>Security audit (Dec 2026): checks that keep browsers, strangers and old tokens from getting in.</summary>
public class SecurityTests
{
    [Fact]
    public void Setup_refuses_posts_from_other_websites()
    {
        SetupRules.SameSite(null, null, "192.168.1.10:5000").Should().BeTrue();                          // curl, the installer
        SetupRules.SameSite("http://192.168.1.10:5000", "same-origin", "192.168.1.10:5000").Should().BeTrue();
        SetupRules.SameSite("http://localhost:5173", "same-site", "localhost:5000").Should().BeTrue();   // the dev server
        SetupRules.SameSite("tauri://localhost", "cross-site", "192.168.1.10:5000").Should().BeTrue();   // the desktop app (macOS/Linux)
        SetupRules.SameSite("http://tauri.localhost", null, "127.0.0.1:5000").Should().BeTrue();          // the desktop app on Windows
        SetupRules.SameSite("https://evil.example", null, "localhost:5000").Should().BeFalse();
        SetupRules.SameSite("https://evil.example", "cross-site", "localhost:5000").Should().BeFalse();
        SetupRules.SameSite("null", null, "localhost:5000").Should().BeFalse();
        SetupRules.SameSite(null, "cross-site", "localhost:5000").Should().BeFalse();
    }

    [Fact]
    public void Only_guest_pages_may_be_framed_by_other_sites()
    {
        SetupRules.IsGuestPage("/book").Should().BeTrue();
        SetupRules.IsGuestPage("/book/rooms").Should().BeTrue();
        SetupRules.IsGuestPage("/m/abc").Should().BeTrue();
        SetupRules.IsGuestPage("/stay/xyz").Should().BeTrue();
        SetupRules.IsGuestPage("/api/public/site").Should().BeTrue();
        SetupRules.IsGuestPage("/").Should().BeFalse();
        SetupRules.IsGuestPage("/bookings").Should().BeFalse();
        SetupRules.IsGuestPage("/settings").Should().BeFalse();
        SetupRules.IsGuestPage(null).Should().BeFalse();
    }

    [Fact]
    public void Discovery_answers_only_the_local_network()
    {
        Discovery.FromLocalNetwork(IPAddress.Parse("192.168.0.5")).Should().BeTrue();
        Discovery.FromLocalNetwork(IPAddress.Parse("10.1.2.3")).Should().BeTrue();
        Discovery.FromLocalNetwork(IPAddress.Parse("172.20.0.1")).Should().BeTrue();
        Discovery.FromLocalNetwork(IPAddress.Parse("169.254.10.10")).Should().BeTrue();
        Discovery.FromLocalNetwork(IPAddress.Parse("::ffff:192.168.1.4")).Should().BeTrue();
        Discovery.FromLocalNetwork(IPAddress.Parse("fe80::1")).Should().BeTrue();
        Discovery.FromLocalNetwork(IPAddress.Loopback).Should().BeTrue();
        Discovery.FromLocalNetwork(IPAddress.Parse("8.8.8.8")).Should().BeFalse();
        Discovery.FromLocalNetwork(IPAddress.Parse("172.32.0.1")).Should().BeFalse();
        Discovery.FromLocalNetwork(IPAddress.Parse("2001:4860::8888")).Should().BeFalse();
        Discovery.FromLocalNetwork(null).Should().BeFalse();
    }

    [Fact]
    public void A_refresh_token_used_twice_is_a_replay_after_the_grace_period()
    {
        var now = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        var grace = TimeSpan.FromSeconds(60);
        AuthRules.IsReplay(null, null, now, grace).Should().BeFalse();                              // still live
        AuthRules.IsReplay(now.AddMinutes(-5), null, now, grace).Should().BeFalse();                // signed out, not swapped
        AuthRules.IsReplay(now.AddSeconds(-10), "abc", now, grace).Should().BeFalse();              // another tab, a moment later
        AuthRules.IsReplay(now.AddMinutes(-2), "abc", now, grace).Should().BeTrue();
    }

    [Fact]
    public void Uploaded_files_get_their_type_from_their_contents()
    {
        FileKinds.Image(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0 }).Should().Be("image/jpeg");
        FileKinds.Image(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 }).Should().Be("image/png");
        FileKinds.Image(Encoding.ASCII.GetBytes("GIF89a....")).Should().Be("image/gif");
        FileKinds.Image(Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 ")).Should().Be("image/webp");
        FileKinds.Image(Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>")).Should().BeNull();
        FileKinds.Image(Encoding.UTF8.GetBytes("<html><script>x</script>")).Should().BeNull();
        FileKinds.Document(Encoding.ASCII.GetBytes("%PDF-1.7\n")).Should().Be("application/pdf");
        FileKinds.Document(Encoding.UTF8.GetBytes("<html>")).Should().Be("application/octet-stream");
        FileKinds.Document(Array.Empty<byte>()).Should().Be("application/octet-stream");
    }
}
