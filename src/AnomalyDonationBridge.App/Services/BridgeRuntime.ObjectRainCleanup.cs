using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App.Services;

internal static class ObjectRainCleanup
{
    internal const string HandlerId = "hardcoon.adb.object_rain";
    internal const string Capability = "object_rain_cleanup_v1";
    private const string DonationPrefix = "manual:object-rain-cleanup:";
    private const string Parameter = "cleanup_created_objects";

    internal static GameCommand CreateCommand() => new()
    {
        DonationId = DonationPrefix + Guid.NewGuid().ToString("N"),
        ActionId = HandlerId,
        ActionName = "Удалить созданные объекты",
        Parameters = new(StringComparer.OrdinalIgnoreCase) { [Parameter] = "true" },
        SaveBeforeBatch = false,
        SaveAfterBatch = false,
        ShowGameEffectLog = false,
        ShowPdaEffectMessage = false
    };

    internal static bool IsCleanupCommand(GameCommand command) =>
        command.ActionId == HandlerId &&
        command.DonationId.StartsWith(DonationPrefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(command.DonationId.AsSpan(DonationPrefix.Length), "N", out _) &&
        command.Parameters is { Count: 1 } &&
        command.Parameters.TryGetValue(Parameter, out var value) && value == "true";
}

public sealed partial class BridgeRuntime
{
    internal async Task<string> CleanupObjectRainAsync(CancellationToken cancellationToken = default)
    {
        if (!_gameServer.IsConnected || !_gameServer.IsGameReady)
            throw new InvalidOperationException("Загрузите сохранение, снимите паузу и закройте игровые окна перед удалением объектов.");
        if (!_gameServer.Capabilities.SupportsCapability(ObjectRainCleanup.Capability))
            throw new InvalidOperationException("Установите аддон и эффекты из этой сборки и полностью перезапустите игру.");

        var command = ObjectRainCleanup.CreateCommand();
        GameExecutionResult result;
        try
        {
            result = await SendManualGameCommandAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("Игра не подтвердила команду удаления. Проверьте состояние объектов в игре.");
        }

        return (result.Status, result.Reason) switch
        {
            (GameResultStatus.Executed, "object_rain_cleanup_started") => "Игра приняла команду удаления объектов.",
            (GameResultStatus.Executed, "object_rain_cleanup_empty") => "В этом сохранении нет объектов для удаления.",
            (GameResultStatus.Deferred, _) => "Игра пока не готова очистить объекты. Повторите после загрузки и выхода из меню.",
            _ => throw new InvalidOperationException("Игра отклонила удаление объектов: " + result.Reason)
        };
    }
}
