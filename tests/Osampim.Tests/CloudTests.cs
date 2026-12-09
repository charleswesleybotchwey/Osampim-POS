using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Osampim.Infrastructure.Backups;
using Osampim.Modules.Cloud.Domain;
using Osampim.Modules.Cloud.Dtos;
using Osampim.Modules.Cloud.Services;
using Osampim.Modules.FrontDesk.Services;

namespace Osampim.Tests;

/// <summary>Sprint 4.5 — cloud hub, property links and encrypted off-site backups.</summary>
public class CloudTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Site_keys_carry_the_site_and_only_their_hash_is_needed()
    {
        var id = Guid.NewGuid();
        var key = CloudMath.NewKey(id);
        key.StartsWith("osk_").Should().BeTrue();
        key.Length.Should().Be(80);
        (CloudMath.SiteIdOf(key) == id).Should().BeTrue();
        CloudMath.Matches(key, CloudMath.Hash(key)).Should().BeTrue();
        CloudMath.Matches(key[..^1] + (key[^1] == 'A' ? 'B' : 'A'), CloudMath.Hash(key)).Should().BeFalse();
        CloudMath.SiteIdOf("osk_nothex").Should().BeNull();
        CloudMath.SiteIdOf(null).Should().BeNull();
        (CloudMath.NewKey(id) == key).Should().BeFalse();
        CloudMath.Prefix(key).Length.Should().Be(16);
    }

    [Fact]
    public void The_hub_is_reached_over_https_except_on_this_machine()
    {
        CloudMath.NormaliseHubUrl("hub.example.com").Url.Should().Be("https://hub.example.com");
        CloudMath.NormaliseHubUrl("https://hub.example.com/").Url.Should().Be("https://hub.example.com");
        CloudMath.NormaliseHubUrl("http://hub.example.com").Error.Should().Contain("https");
        CloudMath.NormaliseHubUrl("http://localhost:5000").Url.Should().Be("http://localhost:5000");
        CloudMath.NormaliseHubUrl("https://hub.example.com/?x=1").Error.Should().NotBeNull();
        CloudMath.NormaliseHubUrl(" ").Error.Should().NotBeNull();
    }

    [Fact]
    public void Each_run_sends_today_yesterday_and_works_back_through_older_days()
    {
        var today = new DateOnly(2026, 12, 13);
        CloudMath.DaysToSend(today, null).Should().HaveCount(2);
        var days = CloudMath.DaysToSend(today, today.AddDays(-30));
        days.Should().HaveCount(9);
        (days.Min() == today.AddDays(-30)).Should().BeTrue();
        var next = CloudMath.NextBackfill(today, today.AddDays(-30), days);
        (next == today.AddDays(-23)).Should().BeTrue();
        CloudMath.NextBackfill(today, today.AddDays(-3), CloudMath.DaysToSend(today, today.AddDays(-3))).Should().BeNull();
        CloudMath.NextBackfill(today, null, new[] { today }).Should().BeNull();
    }

    [Fact]
    public void Occupancy_adr_and_revpar_are_worked_out_from_the_sums()
    {
        var a = new Dictionary<string, decimal> { ["rooms.available"] = 20, ["rooms.occupied"] = 15, ["rooms.revenue"] = 9000, ["sales.total"] = 3000, ["sales.bills"] = 30 };
        var b = new Dictionary<string, decimal> { ["rooms.available"] = 10, ["rooms.occupied"] = 3, ["rooms.revenue"] = 1200, ["rooms.revenue_estimated"] = 1, ["rooms.occupancy"] = 30 };
        var one = CloudMath.WithDerived(a);
        one["rooms.occupancy"].Should().Be(75m);
        one["rooms.adr"].Should().Be(600m);
        one["rooms.revpar"].Should().Be(450m);
        one["sales.average_bill"].Should().Be(100m);
        one["revenue.total"].Should().Be(12000m);
        var both = CloudMath.Sum(new IReadOnlyDictionary<string, decimal>[] { a, b });
        both["rooms.available"].Should().Be(30m);
        both["rooms.occupancy"].Should().Be(60m);       // 18 of 30, not the average of 75 % and 30 %
        both["rooms.adr"].Should().Be(566.67m);
        both["rooms.revenue_estimated"].Should().Be(1m);
    }

    private static SiteHealth Health(DateTimeOffset? backup = null, string? backupError = null, string? offsite = "bucket at s3", string? offsiteError = null,
        DateTimeOffset? offsiteAt = null, decimal failed = 0) =>
        new(Now, "0.19.0", new Dictionary<string, decimal> { ["now.offline_failed"] = failed },
            new BackupHealth(backup ?? Now.AddHours(-8), null, backupError, offsite, offsite is not null, offsiteAt ?? Now.AddHours(-8), offsiteError));

    private static IReadOnlyList<string> Kinds(SiteStatus status, DateTimeOffset? seen, SiteHealth? h, Dictionary<string, decimal>? today = null) =>
        CloudMath.Evaluate(status, seen, h, today, Now, new CloudMath.AlertSettings()).Select(f => f.Kind).ToList();

    [Fact]
    public void Owners_are_told_when_a_property_goes_quiet_or_its_backups_are_at_risk()
    {
        Kinds(SiteStatus.Active, Now.AddMinutes(-3), Health()).Should().BeEmpty();
        Kinds(SiteStatus.Revoked, null, null).Should().BeEmpty();
        Kinds(SiteStatus.Active, null, null).Should().Equal("NotLinked");
        Kinds(SiteStatus.Active, Now.AddHours(-2), Health()).Should().Equal("Offline");
        Kinds(SiteStatus.Active, Now, Health(backupError: "pg_dump exited 1")).Should().Equal("BackupFailed");
        Kinds(SiteStatus.Active, Now, Health(backup: Now.AddDays(-2))).Should().Equal("BackupStale");
        Kinds(SiteStatus.Active, Now, Health(offsite: null)).Should().Equal("NoOffsite");
        Kinds(SiteStatus.Active, Now, Health(offsiteError: "Storage refused PUT (403)")).Should().Equal("OffsiteFailed");
        Kinds(SiteStatus.Active, Now, Health(offsiteAt: Now.AddDays(-3))).Should().Equal("OffsiteStale");
        Kinds(SiteStatus.Active, Now, Health(failed: 2)).Should().Equal("SyncFailed");
    }

    [Fact]
    public void Short_tills_and_heavy_voids_are_flagged()
    {
        Kinds(SiteStatus.Active, Now, Health(), new() { ["cash.variance"] = -20 }).Should().BeEmpty();
        Kinds(SiteStatus.Active, Now, Health(), new() { ["cash.variance"] = -75 }).Should().Equal("CashShort");
        Kinds(SiteStatus.Active, Now, Health(), new() { ["sales.total"] = 10000, ["sales.void_total"] = 300 }).Should().BeEmpty();
        Kinds(SiteStatus.Active, Now, Health(), new() { ["sales.total"] = 2000, ["sales.void_total"] = 400, ["sales.voids"] = 3 }).Should().Equal("HighVoids");
    }

    [Fact]
    public void A_room_counts_as_sold_for_a_night_unless_the_guest_left_before_it()
    {
        var night = new DateOnly(2026, 12, 10);
        var nextDay = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);
        FrontDeskSiteMetrics.Occupies(night, night.AddDays(2), null, nextDay, night).Should().BeTrue();
        FrontDeskSiteMetrics.Occupies(night.AddDays(-1), night, null, nextDay, night).Should().BeFalse();       // departs that morning
        FrontDeskSiteMetrics.Occupies(night, night.AddDays(2), nextDay.AddHours(-10), nextDay, night).Should().BeFalse();   // left early the same day
        FrontDeskSiteMetrics.Occupies(night, night.AddDays(2), nextDay.AddHours(10), nextDay, night).Should().BeTrue();
    }

    private static byte[] Encrypt(byte[] plain, string pass)
    {
        using var o = new MemoryStream();
        BackupCrypto.EncryptAsync(new MemoryStream(plain), o, pass, CancellationToken.None, iterations: 10_000).GetAwaiter().GetResult();
        return o.ToArray();
    }

    private static byte[] Decrypt(byte[] enc, string pass)
    {
        using var o = new MemoryStream();
        BackupCrypto.DecryptAsync(new MemoryStream(enc), o, pass, CancellationToken.None).GetAwaiter().GetResult();
        return o.ToArray();
    }

    private static string? Fails(Action a) { try { a(); return null; } catch (InvalidDataException e) { return e.Message; } }

    [Fact]
    public void Backups_round_trip_through_encryption_of_any_size()
    {
        foreach (var size in new[] { 0, 1, BackupCrypto.ChunkSize, BackupCrypto.ChunkSize + 7, 3 * BackupCrypto.ChunkSize - 1 })
        {
            var plain = RandomNumberGenerator.GetBytes(size);
            var enc = Encrypt(plain, "a long backup passphrase");
            Decrypt(enc, "a long backup passphrase").SequenceEqual(plain).Should().BeTrue();
            if (size >= 64) enc.AsSpan().IndexOf(plain.AsSpan(0, 64)).Should().Be(-1);   // nothing readable leaks
        }
        (Encrypt(new byte[100], "same passphrase here").SequenceEqual(Encrypt(new byte[100], "same passphrase here"))).Should().BeFalse();
    }

    [Fact]
    public void A_wrong_passphrase_a_change_or_a_cut_off_copy_is_refused()
    {
        var plain = RandomNumberGenerator.GetBytes(BackupCrypto.ChunkSize + 500);
        var enc = Encrypt(plain, "the right passphrase!");
        Fails(() => Decrypt(enc, "the wrong passphrase")).Should().Contain("Wrong passphrase");
        var changed = (byte[])enc.Clone(); changed[^40] ^= 1;
        Fails(() => Decrypt(changed, "the right passphrase!")).Should().Contain("changed");
        Fails(() => Decrypt(enc[..(BackupCrypto.ChunkSize + 60)], "the right passphrase!")).Should().Contain("cut short");
        Fails(() => Decrypt(enc.Concat(new byte[] { 1, 2, 3 }).ToArray(), "the right passphrase!")).Should().Contain("after its end");
        Fails(() => Decrypt(Encoding.ASCII.GetBytes("PGDMP not encrypted at all"), "x")).Should().Contain("not an Osampim");
        BackupCrypto.CheckPassphrase(null).Should().Contain("never sent off-site unencrypted");
        BackupCrypto.CheckPassphrase("short").Should().Contain("16");
        BackupCrypto.CheckPassphrase("sixteen chars ok").Should().BeNull();
    }

    [Fact]
    public void S3_requests_are_signed_as_in_the_aws_example()
    {
        // AWS Signature V4 documentation, "GET Object" example (examplebucket, Range: bytes=0-9).
        var headers = new Dictionary<string, string>
        {
            ["host"] = "examplebucket.s3.amazonaws.com", ["range"] = "bytes=0-9", ["x-amz-content-sha256"] = S3Signer.EmptyHash, ["x-amz-date"] = "20130524T000000Z"
        };
        var auth = S3Signer.Authorization("GET", "/test.txt", new Dictionary<string, string>(), headers, S3Signer.EmptyHash,
            new DateTimeOffset(2013, 5, 24, 0, 0, 0, TimeSpan.Zero), "us-east-1", "AKIAIOSFODNN7EXAMPLE", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY");
        auth.Should().Be("AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20130524/us-east-1/s3/aws4_request, SignedHeaders=host;range;x-amz-content-sha256;x-amz-date, "
            + "Signature=f0e8bdb87c964420e857bd35b5d6ed310bd44f0170aba48dd91039c6036bdb41");
        S3Signer.Encode("osampim/a b+c.osenc", true).Should().Be("osampim/a%20b%2Bc.osenc");
        S3Signer.Encode("a/b", false).Should().Be("a%2Fb");
    }

    [Fact]
    public void Old_off_site_copies_are_pruned_but_the_newest_are_always_kept()
    {
        var xml = """
            <ListBucketResult xmlns="http://s3.amazonaws.com/doc/2006-03-01/"><IsTruncated>true</IsTruncated><NextContinuationToken>tok2</NextContinuationToken>
            <Contents><Key>osampim/osampim_20260101_023000.dump.osenc</Key><LastModified>2026-01-01T02:31:00.000Z</LastModified><Size>1200</Size></Contents>
            <Contents><Key>osampim/osampim_20261210_023000.dump.osenc</Key><LastModified>2026-12-10T02:31:00.000Z</LastModified><Size>1300</Size></Contents>
            </ListBucketResult>
            """;
        var (items, next) = S3Store.ParseList(xml, "osampim/");
        items.Should().HaveCount(2);
        items[0].Name.Should().Be("osampim_20260101_023000.dump.osenc");
        items[1].Size.Should().Be(1300L);
        next.Should().Be("tok2");

        var all = Enumerable.Range(0, 6).Select(i => new OffsiteObject($"b{i}.dump.osenc", Now.AddDays(-100 - i), 10)).Append(new OffsiteObject("notes.txt", Now.AddDays(-400), 1)).ToList();
        OffsiteStores.ToPrune(all, Now, 90).Select(x => x.Name).Should().Equal("b3.dump.osenc", "b4.dump.osenc", "b5.dump.osenc");
        OffsiteStores.ToPrune(all.Take(2), Now, 90).Should().BeEmpty();
    }

    [Fact]
    public void Off_site_settings_say_what_is_missing()
    {
        new OffsiteOptions().Problem().Should().BeNull();
        new OffsiteOptions { Provider = "Folder" }.Problem().Should().Contain("Path");
        new OffsiteOptions { Provider = "S3", Endpoint = "http://s3.example.com", Bucket = "b", AccessKey = "a", SecretKey = "s" }.Problem().Should().Contain("https");
        new OffsiteOptions { Provider = "S3", Endpoint = "https://s3.example.com", Bucket = "b", AccessKey = "a", SecretKey = "s" }.Problem().Should().BeNull();
        new OffsiteOptions { Provider = "Dropbox" }.Problem().Should().Contain("Unknown");
        new OffsiteOptions { Provider = "S3", Endpoint = "https://s3.eu-central-003.backblazeb2.com", Bucket = "hotel" }.Describe().Should().Be("hotel at s3.eu-central-003.backblazeb2.com");
    }
}
