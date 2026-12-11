using FluentAssertions;
using Osampim.Shared;

namespace Osampim.Tests;

/// <summary>Codes, SKUs and numbers the system makes up so set-up needs only names.</summary>
public class CodesTests
{
    [Fact]
    public void A_code_is_made_from_the_name()
    {
        Codes.FromName("Deluxe").Should().Be("DELUXE");
        Codes.FromName("Deluxe King Suite").Should().Be("DELUKS");
        Codes.FromName("Standard Double").Should().Be("STAND");
        Codes.FromName("Coca-Cola 330ml", 10).Should().Be("COCAC330ML");
        Codes.FromName("Café Crème").Should().Be("CAFEC");
        Codes.FromName("Housekeeping Store").Should().Be("HOUSS");
        Codes.FromName("Conference").Should().Be("CONFEREN");
        Codes.FromName("  ").Should().Be("ITEM");
        Codes.FromName("自助餐").Should().Be("ITEM");
    }

    [Fact]
    public async Task A_typed_code_is_kept_and_a_blank_one_is_made_unique()
    {
        var used = new HashSet<string> { "DELUXE", "DELUXE2" };
        Task<bool> Taken(string c) => Task.FromResult(used.Contains(c));
        (await Codes.PickAsync(" dlx ", "Deluxe", Taken)).Should().Be("DLX");
        (await Codes.PickAsync(null, "Deluxe", Taken)).Should().Be("DELUXE3");
        (await Codes.PickAsync("", "Suite", Taken)).Should().Be("SUITE");
        var many = new HashSet<string> { "ABCDEFGH" }; for (var i = 2; i < 100; i++) many.Add("ABCDEFGH" + i);
        var next = await Codes.PickAsync(null, "Abcdefghijk", c => Task.FromResult(many.Contains(c)));
        next.Should().Be("ABCDEFG100");
        (next.Length <= 10).Should().BeTrue();
    }

    [Fact]
    public void Room_numbers_follow_the_floor()
    {
        Codes.NextRoom(new[] { "101", "102", "201" }, 1).Should().Be("103");
        Codes.NextRoom(new[] { "101", "103" }, 1).Should().Be("102");
        Codes.NextRoom(new[] { "101" }, 2).Should().Be("201");
        Codes.NextRoom(Array.Empty<string>(), 0).Should().Be("G01");
        Codes.NextRoom(new[] { "g01", "G02" }, 0).Should().Be("G03");
        Codes.NextNumber(new[] { "6000", "6010" }, 6020).Should().Be("6020");
        Codes.NextNumber(new[] { "6020" }, 6020).Should().Be("6021");
    }
}
