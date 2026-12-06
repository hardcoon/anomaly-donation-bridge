using System.Globalization;
using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App.ViewModels;

internal readonly record struct TemplatePriceQuery(decimal Amount, string? Currency)
{
    public static TemplatePriceQuery? Parse(string text)
    {
        var query = text.AsSpan().Trim();
        if (query.IsEmpty || !char.IsAsciiDigit(query[0])) return null;

        var end = 0;
        while (end < query.Length && (char.IsAsciiDigit(query[end]) || query[end] is '.' or ','))
            end++;
        if (!char.IsAsciiDigit(query[end - 1])) return null;

        var digits = query[..end].ToString().Replace(',', '.');
        if (!decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            return null;

        var suffix = query[end..].Trim();
        if (suffix.IsEmpty) return new(amount, null);
        var code = suffix.ToString().ToLowerInvariant() switch
        {
            "руб" or "руб." or "рубль" or "рубля" or "рублей" or "₽" => "RUB",
            "евро" or "€" => "EUR",
            _ => suffix.ToString()
        };
        return Money.TryNormalizeCurrency(code, out var currency) ? new(amount, currency) : null;
    }

    public bool Matches(decimal amount, string currency) =>
        Amount == amount && (Currency is null || string.Equals(Currency, currency, StringComparison.OrdinalIgnoreCase));
}
