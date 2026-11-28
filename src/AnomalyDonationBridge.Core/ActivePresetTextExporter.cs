using System.Globalization;

namespace AnomalyDonationBridge.Core;

public static class ActivePresetTextExporter
{
    public static string Build(IEnumerable<ActionDefinition> actions, bool amountFirst = false, bool numberRows = true)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var lines = actions.Select((action, index) =>
        {
            var prices = action.Triggers
                .Where(trigger => trigger.Enabled)
                .Select(trigger =>
                    (trigger.Comparator == TriggerComparator.Exact ? string.Empty : "от ") +
                    $"{trigger.Amount.ToString("0.##", CultureInfo.InvariantCulture)} {trigger.Currency}")
                .ToList();
            var name = action.DisplayName.TrimEnd(' ', '=');
            var amount = prices.Count == 0 ? "цена не назначена" : string.Join(", ", prices);
            var line = amountFirst ? $"{amount}: {name}" : $"{name}: {amount}";
            return numberRows ? $"№{index + 1} {line}" : line;
        });
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }
}
