using System.Globalization;

namespace Osampim.Shared.Domain;

/// <summary>
/// Exact monetary amount. Stored as decimal(18,4); rounded to 2 dp (pesewas) only for display/receipts.
/// Arithmetic between different currencies throws.
/// </summary>
public readonly record struct Money(decimal Amount, string Currency = Money.DefaultCurrency) : IComparable<Money>
{
    public const string DefaultCurrency = "GHS";

    public static Money Zero(string currency = DefaultCurrency) => new(0m, currency);
    public static Money Of(decimal amount, string currency = DefaultCurrency) => new(amount, currency);

    public Money Rounded() => this with { Amount = Math.Round(Amount, 2, MidpointRounding.AwayFromZero) };

    public static Money operator +(Money a, Money b) { Guard(a, b); return a with { Amount = a.Amount + b.Amount }; }
    public static Money operator -(Money a, Money b) { Guard(a, b); return a with { Amount = a.Amount - b.Amount }; }
    public static Money operator *(Money a, decimal factor) => a with { Amount = a.Amount * factor };
    public static Money operator *(decimal factor, Money a) => a * factor;
    public static Money operator /(Money a, decimal divisor) => a with { Amount = a.Amount / divisor };
    public static Money operator -(Money a) => a with { Amount = -a.Amount };
    public static bool operator >(Money a, Money b) { Guard(a, b); return a.Amount > b.Amount; }
    public static bool operator <(Money a, Money b) { Guard(a, b); return a.Amount < b.Amount; }
    public static bool operator >=(Money a, Money b) { Guard(a, b); return a.Amount >= b.Amount; }
    public static bool operator <=(Money a, Money b) { Guard(a, b); return a.Amount <= b.Amount; }

    public bool IsZero => Amount == 0m;
    public bool IsNegative => Amount < 0m;

    public int CompareTo(Money other) { Guard(this, other); return Amount.CompareTo(other.Amount); }

    /// <summary>Splits an amount into n parts whose rounded values sum exactly to the rounded total (remainder pesewas go to the first parts).</summary>
    public Money[] Allocate(int parts)
    {
        if (parts <= 0) throw new ArgumentOutOfRangeException(nameof(parts));
        var total = Rounded().Amount;
        var cents = (long)(total * 100m);
        var baseShare = cents / parts;
        var remainder = cents % parts;
        var result = new Money[parts];
        for (var i = 0; i < parts; i++)
        {
            var share = baseShare + (i < remainder ? 1 : 0);
            result[i] = new Money(share / 100m, Currency);
        }
        return result;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Currency} {Rounded().Amount:N2}");

    private static void Guard(Money a, Money b)
    {
        if (!string.Equals(a.Currency, b.Currency, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Currency mismatch: {a.Currency} vs {b.Currency}");
    }
}
