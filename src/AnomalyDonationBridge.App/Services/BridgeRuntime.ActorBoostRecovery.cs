using System.Collections.Concurrent;
using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App.Services;

public sealed partial class BridgeRuntime
{
    private readonly SemaphoreSlim _actorBoostResetGate = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<GameExecutionResult>> _manualGameRequests = new(StringComparer.Ordinal);
    internal Func<GameCommand, CancellationToken, Task<GameExecutionResult>>? ActorBoostResetTransportForTests { get; set; }

    public async Task<string> ResetActorBoostAsync(CancellationToken cancellationToken = default)
    {
        var isolatedTransport = ActorBoostResetTransportForTests;
        if (isolatedTransport is null && (!_gameServer.IsConnected || !_gameServer.IsGameReady))
            throw new InvalidOperationException("Загрузите сохранение, снимите паузу и закройте игровые окна перед сбросом.");
        if (isolatedTransport is null && !_gameServer.Capabilities.SupportsCapability(ActorBoostRecovery.Capability))
            throw new InvalidOperationException("Обновите аддон и шаблоны, затем полностью перезапустите игру: установленный аддон ещё не поддерживает сброс параметров.");
        if (!await _actorBoostResetGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("Сброс параметров уже выполняется.");
        var command = ActorBoostRecovery.CreateCommand();
        try
        {
            GameExecutionResult result;
            try
            {
                result = await SendManualGameCommandAsync(command, cancellationToken, isolatedTransport).ConfigureAwait(false);
            }
            catch (TimeoutException)
            { throw new InvalidOperationException("Игра не подтвердила сброс параметров. Проверьте состояние героя перед повтором."); }
            if (result.Status != GameResultStatus.Executed)
                throw new InvalidOperationException(result.Reason switch
                {
                    "actor_boost_reset_defaults_unavailable" => "Не удалось прочитать базовые параметры из конфигурации этой сборки. Сброс не выполнен.",
                    "actor_boost_reset_journal_clear_failed" => "Не удалось полностью очистить старые записи параметров ADB. Повторите сброс после проверки игры.",
                    "actor_boost_reset_session_clear_failed" => "Не удалось остановить временный эффект в памяти игры. Сброс не выполнен.",
                    "actor_boost_reset_apply_failed" => "Движок не подтвердил восстановление всех параметров. Проверьте героя перед повтором.",
                    _ => "Игра не выполнила сброс параметров: " + result.Reason
                });
            return "Параметры сброшены к базовым. Сохраните игру, чтобы закрепить очистку старых записей ADB.";
        }
        finally
        {
            _actorBoostResetGate.Release();
        }
    }

    private async Task<GameExecutionResult> SendManualGameCommandAsync(GameCommand command, CancellationToken cancellationToken,
        Func<GameCommand, CancellationToken, Task<GameExecutionResult>>? isolatedTransport = null)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var completion = new TaskCompletionSource<GameExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _manualGameRequests[command.CommandId] = completion;
        try
        {
            // Manual recovery bypasses donation matching and arming while
            // keeping game-loop confirmation in the regular transport.
            if (isolatedTransport is null) await _gameServer.SendAsync(command, linked.Token).ConfigureAwait(false);
            var reply = isolatedTransport is null ? completion.Task : isolatedTransport(command, linked.Token);
            return await reply.WaitAsync(TimeSpan.FromSeconds(15), linked.Token).ConfigureAwait(false);
        }
        finally
        {
            _manualGameRequests.TryRemove(command.CommandId, out _);
        }
    }

    private bool TryCompleteManualGameCommand(GameExecutionResult result)
    {
        if (!_manualGameRequests.TryGetValue(result.CommandId, out var completion)) return false;
        completion.TrySetResult(result);
        return true;
    }
}
