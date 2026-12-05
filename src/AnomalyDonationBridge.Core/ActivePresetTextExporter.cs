using System.Globalization;

namespace AnomalyDonationBridge.Core;

public sealed record ActivePresetExportRow(ActionDefinition? Action, string? TagHeading = null);

public static class ActivePresetTextExporter
{
    public static string Build(IEnumerable<ActionDefinition> actions, bool amountFirst = false, bool numberRows = true)
    {
        ArgumentNullException.ThrowIfNull(actions);
        return BuildRows(actions.Select(action => new ActivePresetExportRow(action)), amountFirst, numberRows);
    }

    public static string BuildRows(IEnumerable<ActivePresetExportRow> rows, bool amountFirst = false, bool numberRows = true)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var lines = new List<string>();
        var index = 0;
        foreach (var row in rows)
        {
            if (row.TagHeading is { } heading)
            {
                lines.Add($"[{heading}]");
                continue;
            }
            if (row.Action is not { } action) continue;
            var prices = action.Triggers
                .Where(trigger => trigger.Enabled)
                .Select(trigger =>
                    (trigger.Comparator == TriggerComparator.Exact ? string.Empty : "от ") +
                    $"{trigger.Amount.ToString("0.##", CultureInfo.InvariantCulture)} {trigger.Currency}")
                .ToList();
            var name = action.DisplayName.TrimEnd(' ', '=');
            var amount = prices.Count == 0 ? "цена не назначена" : string.Join(", ", prices);
            var line = amountFirst ? $"{amount}: {name}" : $"{name}: {amount}";
            lines.Add(numberRows ? $"№{++index} {line}" : line);
        }
        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }
}
