using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App.Services;

internal static class DiplomacyReset
{
    internal const string HandlerId = "hardcoon.adb.shuffle_relations";
    internal const string Capability = "diplomacy_reset_v1";
    private const string DonationPrefix = "manual:diplomacy-reset:";
    private const string Parameter = "reset_diplomacy";

    internal static GameCommand CreateCommand() => new()
    {
        DonationId = DonationPrefix + Guid.NewGuid().ToString("N"),
        ActionId = HandlerId,
        ActionName = "Сбросить отношения",
        Parameters = new(StringComparer.OrdinalIgnoreCase) { [Parameter] = "true" },
        SaveBeforeBatch = false,
        SaveAfterBatch = false,
        ShowGameEffectLog = false,
        ShowPdaEffectMessage = false
    };

    internal static bool IsResetCommand(GameCommand command) =>
        command.ActionId == HandlerId &&
        command.DonationId.StartsWith(DonationPrefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(command.DonationId.AsSpan(DonationPrefix.Length), "N", out _) &&
        command.Parameters is { Count: 1 } &&
        command.Parameters.TryGetValue(Parameter, out var value) && value == "true";
}

public sealed partial class BridgeRuntime
{
    internal async Task<string> ResetDiplomacyAsync(CancellationToken cancellationToken = default)
    {
        if (!_gameServer.IsConnected || !_gameServer.IsGameReady)
            throw new InvalidOperationException("Загрузите сохранение, снимите паузу и закройте игровые окна перед сбросом отношений.");
        if (!_gameServer.Capabilities.SupportsCapability(DiplomacyReset.Capability))
            throw new InvalidOperationException("Установите аддон и эффекты из этой сборки и полностью перезапустите игру.");

        var command = DiplomacyReset.CreateCommand();
        GameExecutionResult result;
        try
        {
            result = await SendManualGameCommandAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("Игра не подтвердила сброс отношений. Проверьте дипломатию в КПК.");
        }

        return (result.Status, result.Reason) switch
        {
            (GameResultStatus.Executed, "diplomacy_reset") => "Исходные отношения восстановлены. Контракты отменены.",
            (_, "diplomacy_no_snapshot") => "В этом сохранении нет исходного снимка отношений. Изменений нет.",
            (GameResultStatus.Deferred, _) => "Дождитесь загрузки игры и повторите сброс.",
            _ => "Сброс не подтверждён. " + result.Reason
        };
    }
}
