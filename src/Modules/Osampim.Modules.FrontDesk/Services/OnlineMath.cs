using System.Net.Mail;
using Osampim.Modules.FrontDesk.Domain;

namespace Osampim.Modules.FrontDesk.Services;

/// <summary>Rules for bookings that arrive without a clerk (booking site, channel managers). Pure functions, unit-tested.</summary>
public static class OnlineMath
{
    public const int MaxNights = 30;
    public const int MaxAdvanceDays = 500;
    public const int MaxRooms = 10;

    /// <summary>Checks a requested stay; returns the message to show, or null when it can be searched/booked.</summary>
    public static string? CheckStay(DateOnly arrival, DateOnly departure, DateOnly today, int adults, int children)
    {
        if (arrival < today) return "Arrival cannot be in the past.";
        if (departure <= arrival) return "Departure must be after arrival.";
        if (departure.DayNumber - arrival.DayNumber > MaxNights) return $"Online bookings are for at most {MaxNights} nights. Contact us for longer stays.";
        if (arrival.DayNumber - today.DayNumber > MaxAdvanceDays) return "That date is too far ahead to book online.";
        if (adults < 1 || adults > 10) return "Choose between 1 and 10 adults per room.";
        if (children < 0 || children > 10) return "Choose between 0 and 10 children per room.";
        return null;
    }

    /// <summary>Checks the guest's details: a name and at least one way to reach them.</summary>
    public static string? CheckGuest(string? fullName, string? phone, string? email)
    {
        var name = fullName?.Trim() ?? "";
        if (name.Length < 2) return "Enter the guest's full name.";
        if (name.Length > 128) return "The name is too long.";
        if (string.IsNullOrWhiteSpace(phone) && string.IsNullOrWhiteSpace(email)) return "Give a phone number or an e-mail address so we can confirm the booking.";
        if (!string.IsNullOrWhiteSpace(email) && !IsEmail(email.Trim())) return "The e-mail address does not look right.";
        if (!string.IsNullOrWhiteSpace(phone))
        {
            var digits = phone.Count(char.IsDigit);
            if (digits < 9 || digits > 15) return "The phone number does not look right.";
        }
        return null;
    }

    public static bool IsEmail(string s)
    {
        if (s.Length > 128 || s.Contains(' ')) return false;
        try { var a = new MailAddress(s); return a.Address == s && a.Host.Contains('.'); } catch { return false; }
    }

    /// <summary>
    /// The guest record a booking from outside may join: the same name and the same phone or e-mail. A name alone is not enough
    /// (two different people), and a phone alone is not enough either (shared family phones), so anything else creates a new guest.
    /// </summary>
    public static bool SameGuest(string nameA, string? emailA, string? phoneA, string nameB, string? emailB, string? phoneB)
    {
        if (!string.Equals(Squash(nameA), Squash(nameB), StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(emailA) && !string.IsNullOrWhiteSpace(emailB) && string.Equals(emailA.Trim(), emailB.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        var pa = GuestDirectory.NormalisePhone(phoneA);
        var pb = GuestDirectory.NormalisePhone(phoneB);
        return pa is not null && pa == pb;
    }

    private static string Squash(string s) => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Spreads what a channel sold the stay for over its nights (2 decimals; the last night takes the rounding).</summary>
    public static IReadOnlyList<decimal> SplitAmount(decimal amount, int nights)
    {
        if (nights <= 0) return Array.Empty<decimal>();
        var each = Math.Round(amount / nights, 2, MidpointRounding.AwayFromZero);
        var list = Enumerable.Repeat(each, nights).ToList();
        list[^1] = Math.Round(amount - each * (nights - 1), 2, MidpointRounding.AwayFromZero);
        return list;
    }

    /// <summary>A channel's source name as a booking source. Sources only a clerk can use are refused.</summary>
    public static BookingSource? ParseChannelSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source) || !Enum.TryParse<BookingSource>(source.Trim(), true, out var s) || !Enum.IsDefined(s)) return null;
        return s is BookingSource.WalkIn or BookingSource.Phone or BookingSource.Email or BookingSource.Corporate ? null : s;
    }

    /// <summary>Rooms of a type free on every night of a stay.</summary>
    public static int MinAvailable(IEnumerable<int> perNight)
    {
        var list = perNight.ToList();
        return list.Count == 0 ? 0 : Math.Max(0, list.Min());
    }
}
