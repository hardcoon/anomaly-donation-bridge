using System.Net.Http;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.DonationAlerts;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.App.Services;

public sealed partial class BridgeRuntime
{
    private static readonly TimeSpan DonationPollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DonationHistoryOverlap = TimeSpan.FromMinutes(1);
    private readonly SemaphoreSlim _externalDonationGate = new(1, 1);
    private readonly HttpClient _externalDonationHttp;
    private readonly RollingApiRequestLimiter _donattyRateLimiter;
    private readonly ExternalDonationClient _externalDonations;
    private FeedWorker? _donattyWorker, _odaWorker;
    private DonationConnectionState _donattyConnection = new(false, "Donatty не подключён");
    private DonationConnectionState _odaConnection = new(false, "ODA не подключён");

    internal bool DonattyAccountConfigured => ExternalDonationConfigured(ExternalDonationProvider.Donatty);
    internal bool OdaAccountConfigured => ExternalDonationConfigured(ExternalDonationProvider.Oda);
    internal DonationConnectionState DonattyConnection => _donattyConnection;
    internal DonationConnectionState OdaConnection => _odaConnection;

    private sealed record FeedWorker(CancellationTokenSource Cancellation, Task Loop);

    internal string ExternalDonationToken(ExternalDonationProvider provider) =>
        provider == ExternalDonationProvider.Donatty ? Secrets.DonattyToken : Secrets.OdaToken;

    private DonationFeedSettings ExternalDonationSettings(ExternalDonationProvider provider) =>
        provider == ExternalDonationProvider.Donatty ? Settings.DonattyFeed : Settings.OdaFeed;

    private void SetExternalDonationSettings(ExternalDonationProvider provider, DonationFeedSettings feed)
    {
        if (provider == ExternalDonationProvider.Donatty) Settings.DonattyFeed = feed;
        else Settings.OdaFeed = feed;
    }

    private void SetExternalDonationToken(ExternalDonationProvider provider, string token)
    {
        if (provider == ExternalDonationProvider.Donatty) Secrets.DonattyToken = token;
        else Secrets.OdaToken = token;
    }

    private bool ExternalDonationConfigured(ExternalDonationProvider provider)
    {
        var feed = ExternalDonationSettings(provider);
        return !string.IsNullOrWhiteSpace(ExternalDonationToken(provider)) &&
            !string.IsNullOrWhiteSpace(feed.AccountId) && feed.EnabledFrom.HasValue;
    }

    internal async Task ConnectExternalDonationAsync(ExternalDonationProvider provider, string input,
        CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var token = linked.Token;
        await _externalDonationGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var oldToken = ExternalDonationToken(provider);
            var proposed = provider.ValidateToken(string.IsNullOrWhiteSpace(input) ? oldToken : input);
            // A bad replacement key must not interrupt a working connection.
            var account = await _externalDonations.CheckAccountAsync(provider, proposed, token).ConfigureAwait(false);
            await StopExternalDonationWorkerAsync(provider).ConfigureAwait(false);
            var oldFeed = ExternalDonationSettings(provider);
            var feed = account.Id == oldFeed.AccountId && oldFeed.EnabledFrom.HasValue
                ? oldFeed with { AccountName = account.Name }
                : new DonationFeedSettings
                {
                    AccountId = account.Id, AccountName = account.Name, EnabledFrom = DateTimeOffset.UtcNow
                };
            SetExternalDonationToken(provider, proposed);
            SetExternalDonationSettings(provider, feed);
            try
            {
                await _secretStore.SaveAsync(Secrets, token).ConfigureAwait(false);
                await _settingsStore.SaveAsync(Settings, token).ConfigureAwait(false);
            }
            catch
            {
                SetExternalDonationToken(provider, oldToken);
                SetExternalDonationSettings(provider, oldFeed);
                if (!_lifetime.IsCancellationRequested && ExternalDonationConfigured(provider))
                    StartExternalDonationWorker(provider, validated: false);
                throw;
            }
            StartExternalDonationWorker(provider, validated: true);
            SettingsChanged?.Invoke();
        }
        finally { _externalDonationGate.Release(); }
    }

    internal async Task DisconnectExternalDonationAsync(ExternalDonationProvider provider,
        CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var token = linked.Token;
        await _externalDonationGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await StopExternalDonationWorkerAsync(provider).ConfigureAwait(false);
            SetExternalDonationToken(provider, string.Empty);
            SetExternalDonationSettings(provider, new DonationFeedSettings());
            if (!CanArmDonationProcessing) Settings.Armed = false;
            await _secretStore.SaveAsync(Secrets, token).ConfigureAwait(false);
            await _settingsStore.SaveAsync(Settings, token).ConfigureAwait(false);
            SetExternalDonationConnection(provider, new(false, provider.Label() + " не подключён"));
            SettingsChanged?.Invoke();
        }
        finally { _externalDonationGate.Release(); }
    }

    private void StartExternalDonationWorkers()
    {
        foreach (var provider in Enum.GetValues<ExternalDonationProvider>())
            if (ExternalDonationConfigured(provider)) StartExternalDonationWorker(provider, validated: false);
    }

    private void StartExternalDonationWorker(ExternalDonationProvider provider, bool validated)
    {
        var token = ExternalDonationToken(provider);
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        SetExternalDonationConnection(provider, validated
            ? new(true, IntegrationAccountStatus(provider.Label(), ExternalDonationSettings(provider).AccountName))
            : new(false, provider.Label() + ": проверяем сохранённое подключение…"));
        var worker = new FeedWorker(cancellation,
            Task.Run(() => ReadExternalDonationsAsync(provider, token, validated, cancellation.Token)));
        if (provider == ExternalDonationProvider.Donatty) _donattyWorker = worker;
        else _odaWorker = worker;
    }

    private async Task StopExternalDonationWorkerAsync(ExternalDonationProvider provider)
    {
        var worker = provider == ExternalDonationProvider.Donatty ? _donattyWorker : _odaWorker;
        if (worker is null) return;
        if (provider == ExternalDonationProvider.Donatty) _donattyWorker = null;
        else _odaWorker = null;
        worker.Cancellation.Cancel();
        try { await worker.Loop.ConfigureAwait(false); }
        catch (OperationCanceledException) when (worker.Cancellation.IsCancellationRequested) { }
        finally { worker.Cancellation.Dispose(); }
    }

    private async Task DisposeExternalDonationWorkersAsync()
    {
        await _externalDonationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(StopExternalDonationWorkerAsync(ExternalDonationProvider.Donatty),
                StopExternalDonationWorkerAsync(ExternalDonationProvider.Oda)).ConfigureAwait(false);
        }
        finally { _externalDonationGate.Release(); }
    }

    private async Task ReadExternalDonationsAsync(ExternalDonationProvider provider, string token,
        bool validated, CancellationToken cancellationToken)
    {
        var failed = 0;
        var savedThrough = ExternalDonationSettings(provider).ScannedThrough;
        while (!cancellationToken.IsCancellationRequested)
        {
            var delay = DonationPollInterval;
            try
            {
                var feed = ExternalDonationSettings(provider);
                if (feed.EnabledFrom is not { } enabledFrom) return;
                if (!validated)
                {
                    var account = await _externalDonations.CheckAccountAsync(provider, token, cancellationToken)
                        .ConfigureAwait(false);
                    if (account.Id != feed.AccountId)
                    {
                        SetExternalDonationConnection(provider,
                            new(false, provider.Label() + ": токен принадлежит другому аккаунту. Подключите его в настройках."));
                        return;
                    }
                    validated = true;
                }

                var through = DateTimeOffset.UtcNow;
                var since = ExternalDonationScanSince(feed, through);
                var batch = await _externalDonations.ReadAsync(provider, token, feed.AccountId,
                    enabledFrom, since, through, cancellationToken).ConfigureAwait(false);
                foreach (var donation in batch.Donations)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // The recovery scan intentionally overlaps older results. Do not feed already
                    // accepted IDs back through the vote or the idle timer on every scan.
                    if (await _processedStore.FindAsync(donation.Id, cancellationToken).ConfigureAwait(false) is null)
                        await ProcessDonationAsync(donation).ConfigureAwait(false);
                }

                // Advance only after every page was read and every eligible event entered the
                // normal persisted dispatcher. DB overlap is safe after an interrupted save.
                var next = feed with { ScannedThrough = through, OldestPendingAt = batch.OldestPendingAt };
                if (savedThrough is null || through - savedThrough.Value >= DonationHistoryOverlap ||
                    next.OldestPendingAt != feed.OldestPendingAt)
                {
                    SetExternalDonationSettings(provider, next);
                    await _settingsStore.SaveAsync(Settings, cancellationToken).ConfigureAwait(false);
                    savedThrough = through;
                }
                else SetExternalDonationSettings(provider, next);

                failed = 0;
                SetExternalDonationConnection(provider, new(true, IntegrationAccountStatus(provider.Label(), next.AccountName)));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
            catch (ExternalDonationApiException error) when (error.RequiresNewToken)
            {
                SetExternalDonationConnection(provider, new(false, error.Message));
                return;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                failed = Math.Min(5, failed + 1);
                delay = TimeSpan.FromSeconds(Math.Min(60, 5 << (failed - 1)));
                if (error is ExternalDonationApiException { RetryAfter: { } retry } && retry > delay)
                    delay = retry;
                SetExternalDonationConnection(provider, new(false, error is ExternalDonationApiException apiError
                    ? apiError.Message : provider.Label() + ": не удалось обновить историю, повторим."));
            }
            // Retry-After can exceed the platform's per-delay limit. Never retry ahead of it.
            while (delay > TimeSpan.Zero)
            {
                var step = delay > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : delay;
                await Task.Delay(step, cancellationToken).ConfigureAwait(false);
                delay -= step;
            }
        }
    }

    internal static DateTimeOffset ExternalDonationScanSince(DonationFeedSettings feed, DateTimeOffset through)
    {
        var floor = feed.EnabledFrom ?? through;
        if (feed.ScannedThrough is not { } saved) return floor;
        var scanned = saved < through ? saved : through;
        var since = scanned <= DateTimeOffset.MinValue + DonationHistoryOverlap
            ? scanned : scanned - DonationHistoryOverlap;
        if (feed.OldestPendingAt is { } pending && pending < since) since = pending;
        return since > floor ? since : floor;
    }

    private void SetExternalDonationConnection(ExternalDonationProvider provider, DonationConnectionState state)
    {
        ref var current = ref (provider == ExternalDonationProvider.Donatty ? ref _donattyConnection : ref _odaConnection);
        if (current == state) return;
        current = state;
        PublishIntegrationConnection();
    }
}
