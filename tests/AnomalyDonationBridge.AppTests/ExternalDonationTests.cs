using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.AppTests;

internal static class ExternalDonationTests
{
    private const string DonattyToken = "dnt_pat_qa_donatty_only";
    private const string OdaToken = "header.payload.signature";
    private const string Recipient = "recipient-test";
    private static readonly DateTimeOffset Floor = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    public static async Task RunAsync()
    {
        VerifyPaymentShapes();
        await VerifyHistoryQueriesAsync();
        await VerifyDonattyProtectionAsync();
        await VerifyRuntimeAsync();
    }

    private static async Task VerifyDonattyProtectionAsync()
    {
        var settings = new AppSettings();
        var now = Floor;
        using var limiter = new RollingApiRequestLimiter(() => settings.LimitDonattyApiRequests,
            ExternalDonationProviders.DonattyRequestsPerMinute, ExternalDonationProviders.DonattyRequestWindow,
            ExternalDonationProviders.DonattyRequestSpacing, () => now, (delay, _) =>
            {
                now += delay;
                return Task.CompletedTask;
            });
        var times = new List<DateTimeOffset>();
        using var http = new HttpClient(new Stub(request =>
        {
            times.Add(now);
            return (request.RequestUri!.Host, request.RequestUri.AbsolutePath) switch
            {
                ("api.donatty.com", "/v1/streamer") => Json(new { id = "qa-account" }),
                ("api.donatty.com", "/v1/donations") => request.RequestUri.Query.Contains("since=", StringComparison.Ordinal) &&
                    !request.RequestUri.Query.Contains("cursor=", StringComparison.Ordinal)
                    ? Json(new { items = System.Array.Empty<object>(), nextCursor = "test-next-page" })
                    : Json(new { items = System.Array.Empty<object>() }),
                ("api.oda.digital", "/recipients/settings") => Json(new { recipientId = Recipient }),
                ("api.oda.digital", "/history") => Json(new { content = System.Array.Empty<object>() }),
                _ => throw new InvalidOperationException("The rate limiter test attempted an unexpected request.")
            };
        }));
        var client = new ExternalDonationClient(http, limiter.WaitAsync);
        await client.CheckAccountAsync(ExternalDonationProvider.Donatty, DonattyToken, default);
        await client.ReadAsync(ExternalDonationProvider.Donatty, DonattyToken, "qa-account", Floor, Floor,
            Floor.AddMinutes(1), default);
        Check(times.SequenceEqual([Floor, Floor.AddMilliseconds(100), Floor.AddMilliseconds(200), Floor.AddMilliseconds(300)]),
            "Enabled protection must space both Donatty connection requests and every history page.");
        await client.CheckAccountAsync(ExternalDonationProvider.Oda, OdaToken, default);
        Check(times.Count == 6 && times.TakeLast(2).All(time => time == Floor.AddMilliseconds(300)),
            "ODA must not consume Donatty's request budget.");
        settings.LimitDonattyApiRequests = false;
        await client.CheckAccountAsync(ExternalDonationProvider.Donatty, DonattyToken, default);
        Check(times.Count == 8 && times.TakeLast(2).All(time => time == Floor.AddMilliseconds(300)),
            "Disabling protection must bypass only the local limiter.");
        settings.LimitDonattyApiRequests = true;
        using var minuteLimiter = new RollingApiRequestLimiter(() => settings.LimitDonattyApiRequests,
            ExternalDonationProviders.DonattyRequestsPerMinute, ExternalDonationProviders.DonattyRequestWindow,
            TimeSpan.Zero, () => now, (delay, _) =>
            {
                now += delay;
                return Task.CompletedTask;
            });
        for (var index = 0; index < 600; index++) await minuteLimiter.WaitAsync();
        Check(now == Floor.AddMilliseconds(300), "A fresh window must provide the full 600-request budget.");
        await minuteLimiter.WaitAsync();
        Check(now == Floor.AddMinutes(1).AddMilliseconds(300), "Request 601 must wait for the next window.");
    }

    private static void VerifyPaymentShapes()
    {
        var named = ExternalDonationClient.ParseDonatty(Donatty("ready", Floor, "NONE"), Floor, out _);
        Check(named is { Id: "donatty:ready", Username: "Донатер", Message: "!помочь", Amount: 35.25m, Currency: "EUR" },
            "Donatty must preserve the amount before fee compensation, donor, message, currency and payment ID.");
        Check(ExternalDonationClient.ParseDonatty(Donatty("pending", Floor, "PENDING"), Floor, out var pending) is null && pending == Floor,
            "A pending Donatty payment must only move the deferred moderation boundary.");
        Check(ExternalDonationClient.ParseDonatty(Donatty("approved", Floor, "PASSED"), Floor, out _) is not null &&
            ExternalDonationClient.ParseDonatty(Donatty("blocked", Floor, "BLOCKED"), Floor, out _) is null &&
            ExternalDonationClient.ParseDonatty(Donatty("echo", Floor, "NONE", "DONATION_ALERTS"), Floor, out _) is null &&
            ExternalDonationClient.ParseDonatty(Donatty("test", Floor, "NONE", isTest: true), Floor, out _) is null &&
            ExternalDonationClient.ParseDonatty(Donatty("old", Floor.AddMinutes(-1), "NONE"), Floor, out _) is null,
            "Donatty included historical, test, imported or blocked donations.");
        Check(ExternalDonationClient.ParseDonatty(Donatty("invalid", Floor, "NONE", currency: "not-currency"), Floor, out _) is null &&
            ExternalDonationClient.ParseDonatty(Donatty("decimal", Floor, "NONE", value: "35,25"), Floor, out _) is null,
            "Donatty should never invent or reinterpret money when the provider payload is invalid.");

        var oda = ExternalDonationClient.ParseOda(Oda("event", Floor, origin: "paid-id"), Recipient, Floor);
        Check(oda is { Id: "oda:paid-id", Username: "Донатер ODA", Message: "!помешать", Amount: 25.40m, Currency: "RUB" },
            "ODA did not use its native payment ID or original major/minor currency amounts.");
        Check(ExternalDonationClient.ParseOda(Oda("echo", Floor, source: "DonateX"), Recipient, Floor) is null &&
            ExternalDonationClient.ParseOda(Oda("subscription", Floor, type: "subscription"), Recipient, Floor) is null &&
            ExternalDonationClient.ParseOda(Oda("recipient", Floor, recipient: "other-account"), Recipient, Floor) is null &&
            ExternalDonationClient.ParseOda(Oda("test", Floor, isTest: true), Recipient, Floor) is null &&
            ExternalDonationClient.ParseOda(Oda("old", Floor.AddTicks(-1)), Recipient, Floor) is null &&
            ExternalDonationClient.ParseOda(Oda("wrongminor", Floor, minor: 140), Recipient, Floor) is null,
            "ODA accepted a non-native payment, test, different account or invalid amount.");

        var state = new DonationFeedSettings { EnabledFrom = Floor, ScannedThrough = Floor.AddHours(2),
            OldestPendingAt = Floor.AddMinutes(4) };
        var now = Floor.AddHours(3);
        Check(BridgeRuntime.ExternalDonationScanSince(state, now) == Floor.AddMinutes(4) &&
            BridgeRuntime.ExternalDonationScanSince(state with { OldestPendingAt = null }, now) == Floor.AddHours(2).AddMinutes(-1) &&
            BridgeRuntime.ExternalDonationScanSince(state with { ScannedThrough = null }, now) == Floor,
            "Recovery lost unresolved moderation, the overlap, or the original first-connection boundary.");

        Check(!SensitiveDataSanitizer.Redact("error " + DonattyToken).Contains(DonattyToken, StringComparison.Ordinal),
            "A Donatty token leaked into diagnostics.");
        Check(ExternalDonationProvider.Donatty.ValidateToken(DonattyToken) == DonattyToken &&
              ExternalDonationProvider.Oda.ValidateToken("Bearer " + OdaToken) == OdaToken,
            "The supported token formats were not recognized.");
        try
        {
            ExternalDonationProvider.Donatty.ValidateToken("dnt_pk_qa_public");
            throw new Exception("A public key cannot read donations.");
        }
        catch (InvalidOperationException) { }
    }

    private static async Task VerifyHistoryQueriesAsync()
    {
        var calls = 0;
        using var http = new HttpClient(new Stub(request =>
        {
            var uri = request.RequestUri!;
            var query = Uri.UnescapeDataString(uri.Query);
            Check(request.Method == HttpMethod.Get && !query.Contains("token", StringComparison.OrdinalIgnoreCase),
                "Provider credentials must travel only as an authorization header.");
            if (uri.Host == "api.donatty.com")
            {
                Check(uri.AbsolutePath == "/v1/donations" && request.Headers.Authorization?.Parameter == DonattyToken &&
                    query.Contains("source=DONATTY") && query.Contains("since="), "Wrong Donatty history request.");
                calls++;
                return query.Contains("cursor=")
                    ? Json(new { items = new[] { Donatty("earlier", Floor, "PASSED") }, nextCursor = (string?)null })
                    : Json(new { items = new[] { Donatty("later", Floor.AddMinutes(3), "NONE"),
                        Donatty("review", Floor.AddMinutes(1), "PENDING") }, nextCursor = "opaque+/=" });
            }
            Check(uri.Host == "api.oda.digital" && uri.AbsolutePath == "/history" &&
                request.Headers.Authorization?.Parameter == OdaToken && query.Contains("events=payment") &&
                query.Contains("systems=ODA") && query.Contains("lastModifiedAfter=") &&
                query.Contains("lastModifiedBefore="), "Wrong ODA history request.");
            calls++;
            return query.EndsWith("page=0", StringComparison.Ordinal)
                ? Json(new { content = new[] { Oda("one", Floor.AddMinutes(1), origin: "shared") }, totalPages = 2 })
                : Json(new { content = new[] { Oda("two", Floor.AddMinutes(1), origin: "shared"),
                    Oda("three", Floor.AddMinutes(2)) }, totalPages = 2 });
        }));
        var client = new ExternalDonationClient(http);
        var donatty = await client.ReadAsync(ExternalDonationProvider.Donatty, DonattyToken, "str-qa", Floor, Floor,
            Floor.AddMinutes(5), default);
        var oda = await client.ReadAsync(ExternalDonationProvider.Oda, OdaToken, Recipient, Floor, Floor,
            Floor.AddMinutes(5), default);
        Check(calls == 4 && donatty.OldestPendingAt == Floor.AddMinutes(1) &&
            donatty.Donations.Select(item => item.Id).SequenceEqual(["donatty:earlier", "donatty:later"]) &&
            oda.Donations.Select(item => item.Id).SequenceEqual(["oda:shared", "oda:three"]),
            "History polling skipped a page, duplicated a payment or did not order the events by time.");

        using var throttled = new HttpClient(new Stub(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(42)) }
        }));
        try
        {
            await new ExternalDonationClient(throttled).CheckAccountAsync(ExternalDonationProvider.Donatty, DonattyToken, default);
            throw new Exception("429 did not propagate the service's retry advice.");
        }
        catch (ExternalDonationApiException error)
        {
            Check(error.RetryAfter == TimeSpan.FromSeconds(42) && !error.RequiresNewToken,
                "Throttling should preserve Retry-After, not invalidate the token.");
        }
    }

    private static async Task VerifyRuntimeAsync()
    {
        using var directory = new Program.TemporaryDirectory();
        var paths = new AppPaths(directory.Path);
        var checkpoints = new[] { Floor, Floor.AddMinutes(1) };
        var donattyPolls = 0;
        var odaPolls = 0;
        var handler = new Stub(request =>
        {
            var uri = request.RequestUri!;
            if (request.Headers.Authorization?.Parameter == "dnt_pat_bad_qa_value")
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            var time = DateTimeOffset.UtcNow;
            return (uri.Host, uri.AbsolutePath) switch
            {
                ("api.donatty.com", "/v1/streamer") => Json(new { id = "str-qa", displayName = "Проверка Donatty" }),
                ("api.oda.digital", "/recipients/settings") => Json(new { recipientId = Recipient }),
                ("api.donatty.com", "/v1/donations") when uri.Query.Contains("limit=1&", StringComparison.Ordinal) ||
                    uri.Query.EndsWith("limit=1", StringComparison.Ordinal) => Json(new { items = System.Array.Empty<object>() }),
                ("api.oda.digital", "/history") when uri.Query.EndsWith("size=1", StringComparison.Ordinal) =>
                    Json(new { content = System.Array.Empty<object>() }),
                ("api.donatty.com", "/v1/donations") => DonattyBatch(time),
                ("api.oda.digital", "/history") => OdaBatch(time),
                _ => throw new InvalidOperationException("The test attempted an unexpected network call.")
            };
        });

        HttpResponseMessage DonattyBatch(DateTimeOffset now)
        {
            Interlocked.Increment(ref donattyPolls);
            return Json(new { items = new[] { Donatty("native", now, "NONE"), Donatty("old", Floor, "NONE"),
                Donatty("duplicate-da", now, "NONE", "DONATION_ALERTS"), Donatty("test", now, "NONE", isTest: true) } });
        }

        HttpResponseMessage OdaBatch(DateTimeOffset now)
        {
            Interlocked.Increment(ref odaPolls);
            return Json(new { content = new[] { Oda("native", now), Oda("other", now, recipient: "other"),
                Oda("duplicate-dx", now, source: "DonateX") }, totalPages = 1 });
        }

        await using var runtime = new BridgeRuntime(paths, handler);
        runtime.Settings.LastDonationId = "old-da";
        runtime.Settings.LastDonationCreatedAt = checkpoints[0];
        runtime.Settings.LastDonateXDonationId = "donatex:old";
        runtime.Settings.LastDonateXDonationCreatedAt = checkpoints[1];
        var added = new System.Collections.Concurrent.ConcurrentQueue<EventHistoryEntry>();
        runtime.HistoryAdded += added.Enqueue;
        await runtime.ConnectExternalDonationAsync(ExternalDonationProvider.Donatty, DonattyToken);
        await runtime.ConnectExternalDonationAsync(ExternalDonationProvider.Oda, OdaToken);
        await WaitAsync(() => added.Count >= 2 && runtime.Settings.DonattyFeed.ScannedThrough.HasValue &&
            runtime.Settings.OdaFeed.ScannedThrough.HasValue);

        Check(added.Select(item => item.DonationId).Order().SequenceEqual(["donatty:native", "oda:native"]) &&
            added.All(item => item.State == DispatchState.Skipped && DonationHistory.IsPaid(item)) &&
            runtime.CanArmDonationProcessing && !runtime.Settings.Armed,
            "The providers must use one event history and must not enable effects on connection.");
        Check(runtime.Settings.LastDonationId == "old-da" && runtime.Settings.LastDonationCreatedAt == checkpoints[0] &&
              runtime.Settings.LastDonateXDonationId == "donatex:old" && runtime.Settings.LastDonateXDonationCreatedAt == checkpoints[1],
            "An additional provider advanced a different provider's history checkpoint.");

        var oldBoundary = runtime.Settings.DonattyFeed.EnabledFrom;
        try
        {
            await runtime.ConnectExternalDonationAsync(ExternalDonationProvider.Donatty, "dnt_pat_bad_qa_value");
            throw new Exception("An invalid replacement token was accepted.");
        }
        catch (ExternalDonationApiException error)
        {
            Check(error.RequiresNewToken && runtime.DonattyAccountConfigured &&
                runtime.ExternalDonationToken(ExternalDonationProvider.Donatty) == DonattyToken,
                "A failed replacement interrupted or erased the saved connection.");
        }
        var before = Volatile.Read(ref donattyPolls);
        var settingsViewModel = new SettingsViewModel(runtime) { LimitDonattyApiRequests = false };
        Check(runtime.Settings.LimitDonattyApiRequests, "Editing the toggle alone must not apply the draft.");
        await settingsViewModel.ConnectExternalDonationAsync(ExternalDonationProvider.Donatty, string.Empty);
        var savedSettings = await new JsonSettingsStore(paths).LoadAsync();
        Check(!savedSettings.LimitDonattyApiRequests && !runtime.Settings.LimitDonattyApiRequests,
            "Changing API protection must save and take effect on connection, without a game path.");
        Check(oldBoundary.HasValue && runtime.Settings.DonattyFeed.EnabledFrom == oldBoundary,
            "Revalidating the same account changed the first-connection cutoff.");
        await WaitAsync(() => Volatile.Read(ref donattyPolls) > before);
        await runtime.DisconnectExternalDonationAsync(ExternalDonationProvider.Donatty);
        Check(added.Count == 2 && runtime.OdaAccountConfigured && runtime.CanArmDonationProcessing,
            "Reconnect duplicated a donation or disconnect interrupted the other source.");

        var settings = await File.ReadAllTextAsync(paths.SettingsFile);
        var secret = await new DpapiSecretStore(paths).LoadAsync();
        var savedPayments = new JsonLineProcessedDonationStore(paths);
        Check(await savedPayments.FindAsync("donatty:native") is { State: DispatchState.Skipped } &&
            await savedPayments.FindAsync("oda:native") is { State: DispatchState.Skipped },
            "A new process must be able to recover the existing deduplication records.");
        Check(!settings.Contains(OdaToken, StringComparison.Ordinal) && !settings.Contains(DonattyToken, StringComparison.Ordinal) &&
            secret.OdaToken == OdaToken && string.IsNullOrEmpty(secret.DonattyToken),
            "Tokens must be saved only in DPAPI and disconnected tokens must be erased.");
        await runtime.DisconnectExternalDonationAsync(ExternalDonationProvider.Oda);
        Check(!runtime.DonationAccountConfigured && !runtime.CanArmDonationProcessing && !runtime.Settings.Armed &&
            Volatile.Read(ref odaPolls) > 0, "Disconnecting the last provider did not return to the unconfigured state.");
    }

    private static JsonElement Donatty(string id, DateTimeOffset at, string status, string source = "DONATTY",
        bool isTest = false, string currency = "EUR", string value = "35.25") =>
        JsonSerializer.SerializeToElement(new { id, source, createdAt = Time(at), isTest, donorName = "Донатер",
            message = "!помочь", moderation = new { status }, amount = new { value, currency },
            feeCompensation = new { value = "3.00", currency } });

    private static JsonElement Oda(string id, DateTimeOffset at, string? origin = null,
        string source = "ODA", string type = "payment", string recipient = Recipient, bool isTest = false, int minor = 40) =>
        JsonSerializer.SerializeToElement(new { id, originId = origin, system = source, type, recipientId = recipient, isTest,
            timestamp = Time(at), nickname = "Донатер ODA", message = "!помешать", amount = new { major = 25, minor, currency = "RUB" } });

    private static string Time(DateTimeOffset date) => date.ToString("O", CultureInfo.InvariantCulture);

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
    { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static async Task WaitAsync(Func<bool> done)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!done()) await Task.Delay(20, timeout.Token);
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }
}
