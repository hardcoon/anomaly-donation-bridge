using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.DonationAlerts;

public interface IDonationAlertsApiRateLimiter
{
    ValueTask WaitAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Limits only outbound DonationAlerts HTTP API calls. The Centrifugo
/// WebSocket receive loop does not use this limiter.
/// </summary>
public sealed class DonationAlertsApiRateLimiter : IDonationAlertsApiRateLimiter, IDisposable
{
    public const int DefaultMaximumRequests = 60;
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan DefaultMinimumInterval = TimeSpan.FromSeconds(1);

    private readonly RollingApiRequestLimiter _limiter;

    public DonationAlertsApiRateLimiter(Func<bool> isEnabled)
    {
        _limiter = new(isEnabled, DefaultMaximumRequests, DefaultWindow, DefaultMinimumInterval);
    }

    public DonationAlertsApiRateLimiter(
        Func<bool> isEnabled,
        int maximumRequests,
        TimeSpan window,
        TimeSpan minimumInterval,
        Func<DateTimeOffset> utcNow,
        Func<TimeSpan, CancellationToken, Task> delay)
    {
        _limiter = new(isEnabled, maximumRequests, window, minimumInterval, utcNow, delay);
    }

    public ValueTask WaitAsync(CancellationToken cancellationToken = default) =>
        _limiter.WaitAsync(cancellationToken);

    public void Dispose() => _limiter.Dispose();
}
