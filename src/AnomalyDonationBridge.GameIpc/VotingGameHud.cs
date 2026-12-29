using System.Globalization;
using System.Text;
using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.GameIpc;

public static class VotingGameHud
{
    public const string Capability = "voting_hud_v1";
    public const string ColorCapability = "voting_text_color_v1";
    public const string SizeCapability = "voting_text_size_v1";

    // Match the native HUD. Blank rows separate command/name pairs.
    public static int RowHeight(string line) => RowHeight(line, VotingTextSize.Normal);
    public static int RowHeight(string line, VotingTextSize size) =>
        line.Length == 0 ? (int)size / 2 : Math.Min(36, ((int)size * 5 + 3) / 4);
    public static double Width(VotingTextSize size) => 450d * (int)size / 16;
    public static string Frame(VotingRound? source, VotingAutomation settings, DateTimeOffset now,
        bool supportsColor = true, bool supportsSize = true)
    {
        // Hidden progress still carries the roulette's text settings. For older
        // add-ons omit unsupported fields, including the empty colour placeholder.
        string FrameLine(string id, string position, string content)
        {
            var color = supportsColor && settings.GameTextRgb is int rgb and >= 0 and <= 0xFFFFFF
                ? rgb.ToString("X6", CultureInfo.InvariantCulture) : "";
            if (supportsSize && settings.GameTextSize != VotingTextSize.Normal)
                return VotingGameWire.Line("VOTING_HUD", id, position, content, color,
                    ((int)settings.GameTextSize).ToString(CultureInfo.InvariantCulture));
            return color.Length == 0 ? VotingGameWire.Line("VOTING_HUD", id, position, content)
                : VotingGameWire.Line("VOTING_HUD", id, position, content, color);
        }

        if (!settings.ShowGameHud || source is not { IsActive: true } || source.Phase is VotingPhase.Draft or VotingPhase.Paused ||
            source.Phase == VotingPhase.Drawn && (source.DeliveryAccepted || source.DeliveryCancelled))
            return FrameLine(new string('0', 32), "hidden", "");
        return FrameLine(VotingGameWire.Id(source.Id),
            "xy," + settings.GameHudX.ToString(CultureInfo.InvariantCulture) + "," + settings.GameHudY.ToString(CultureInfo.InvariantCulture),
            string.Join('\n', ContentLines(source, settings, now)));
    }

    public static IReadOnlyList<string> ContentLines(VotingRound source, VotingAutomation settings, DateTimeOffset now)
    {
        var round = source.ResultSnapshot();
        var percent = VotingProgressDisplay.Percent(round, now);
        var filled = Math.Clamp((int)(percent / 5), 0, 20);
        var value = VotingProgressDisplay.Value(round, settings.GameHudFormat, now);
        var lines = new List<string> { round.Title, "[" + new string('|', filled) + new string('.', 20 - filled) + "]" +
            (settings.GameHudFormat == VotingHudFormat.Percent ? "  " + value : "") };
        if (settings.GameHudFormat != VotingHudFormat.Percent) lines.Add(value);
        if (settings.GameHudFormat != VotingHudFormat.Timer && VotingProgressDisplay.Remaining(round, now) is { Length: > 0 } remaining)
        {
            lines.Add(remaining);
        }
        if (round.Phase is VotingPhase.Ready or VotingPhase.Failed or VotingPhase.Drawn) lines.Add("Голосование завершено");
        if (settings.ShowGameHudCommands)
        {
            var options = round.Options.Where(option => option.Enabled && option.Preset is not null).ToList();
            foreach (var option in options.Take(6))
            {
                if (settings.ShowGameHudTemplateNames && option != options[0]) lines.Add(string.Empty);
                lines.Add(option.Command + "  " + VotingProgressDisplay.OptionValue(round, option, settings.GameHudFormat));
                if (settings.ShowGameHudTemplateNames)
                {
                    var name = option.Preset!.DisplayName;
                    lines.Add(string.IsNullOrWhiteSpace(name) ? "Без названия" : name);
                }
            }
            if (options.Count > 6) lines.Add("Ещё команд: " + (options.Count - 6));
        }
        return lines.Select(Clip).ToArray();
    }
    private static string Clip(string value)
    {
        if (value.Length == 0) return string.Empty;
        var result = new StringBuilder(); var bytes = 0; var count = 0;
        foreach (var rune in VotingGameWire.Text(value).EnumerateRunes())
        { if (bytes + rune.Utf8SequenceLength > 117 || count >= 57) { result.Append("..."); break; } result.Append(rune); bytes += rune.Utf8SequenceLength; count++; }
        return result.ToString();
    }
}

public sealed partial class NamedPipeGameServer
{
    public async Task SendVotingHudAsync(string line, CancellationToken token = default)
    {
        if (!line.StartsWith("VOTING_HUD\t", StringComparison.Ordinal) || line.Contains('\n') || line.Contains('\r') ||
            Encoding.UTF8.GetByteCount(line) + 1 > PipeProtocol.MaximumLineBytes)
            throw new InvalidDataException("Некорректная строка игрового прогресса.");
        await _votingExchangeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            System.IO.Pipes.NamedPipeServerStream? pipe;
            lock (_stateGate) pipe = _activePipe is { IsConnected: true } connected ? connected : null;
            if (pipe is null || !Capabilities.SupportsCapability(VotingGameHud.Capability))
                throw new InvalidOperationException("Игровой прогресс недоступен в подключённом аддоне.");
            await WriteLineAsync(pipe, line, token).ConfigureAwait(false);
        }
        finally { _votingExchangeGate.Release(); }
    }
}
