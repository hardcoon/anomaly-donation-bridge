using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App.Services;

internal enum ExternalDonationProvider { Donatty, Oda }

internal static class ExternalDonationProviders
{
    public const string DonattyCabinet = "https://streamer.donatty.com/";
    public const string DonattyDocumentation = "https://developers.donatty.com/tokens/";
    public const int DonattyRequestsPerMinute = 600;
    public static readonly TimeSpan DonattyRequestWindow = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan DonattyRequestSpacing = DonattyRequestWindow / DonattyRequestsPerMinute;
    public const string OdaCabinet = "https://widgets.oda.digital/";
    public const string OdaDocumentation = "https://github.com/OpenDonationAssistant/docs";

    public static string Label(this ExternalDonationProvider provider) =>
        provider == ExternalDonationProvider.Donatty ? "Donatty" : "ODA";

    public static string ValidateToken(this ExternalDonationProvider provider, string value)
    {
        var token = value.Trim();
        if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = token[7..].Trim();
        if (provider == ExternalDonationProvider.Donatty)
        {
            if (token.Length is > 12 and <= 1024 && token.StartsWith("dnt_pat_", StringComparison.Ordinal) &&
                token.All(IsBase64UrlCharacter))
                return token;
            throw new InvalidOperationException("Вставьте секретный ключ Donatty из раздела «Разработчикам» (dnt_pat_…).");
        }

        var segments = token.Split('.');
        if (token.Length <= 16_384 && segments.Length == 3 &&
            segments.All(part => part.Length != 0 && part.All(IsBase64UrlCharacter)))
            return token;
        throw new InvalidOperationException("Вставьте токен ODA из кабинета: Интеграции → Игры → DonationListener.");
    }

    private static bool IsBase64UrlCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '-' or '_';
}

internal sealed record ExternalDonationAccount(string Id, string Name);
internal sealed record ExternalDonationBatch(IReadOnlyList<DonationEvent> Donations, DateTimeOffset? OldestPendingAt);

internal sealed class ExternalDonationApiException(
    ExternalDonationProvider provider, HttpStatusCode status, TimeSpan? retryAfter = null)
    : IOException(Describe(provider, status))
{
    public bool RequiresNewToken => status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
    public TimeSpan? RetryAfter { get; } = retryAfter;

    private static string Describe(ExternalDonationProvider provider, HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => $"Токен {provider.Label()} не принят или истёк. Скопируйте новый токен из кабинета.",
        HttpStatusCode.Forbidden when provider == ExternalDonationProvider.Donatty =>
            "Ключу Donatty нужны права на профиль и донаты (profile:read и donations:read).",
        HttpStatusCode.Forbidden => $"Токен {provider.Label()} не даёт доступ к истории донатов.",
        HttpStatusCode.TooManyRequests => $"{provider.Label()}: сервис ограничил запросы. Чтение возобновится после паузы.",
        _ => $"{provider.Label()}: API вернул HTTP {(int)status}."
    };
}

// Both providers expose authenticated donation history. Their native-payment filters intentionally
// exclude donations imported from other providers, even when those connections are turned off in ADB.
internal sealed class ExternalDonationClient(HttpClient http, Func<CancellationToken, ValueTask>? waitForDonattyRequest = null)
{
    private const int PageSize = 100;
    private const string DonattyApi = "https://api.donatty.com";
    private const string OdaApi = "https://api.oda.digital";

    public async Task<ExternalDonationAccount> CheckAccountAsync(
        ExternalDonationProvider provider, string token, CancellationToken cancellationToken)
    {
        var profile = await GetAsync(provider, token,
            provider == ExternalDonationProvider.Donatty ? "/v1/streamer" : "/recipients/settings",
            cancellationToken).ConfigureAwait(false);
        var id = String(profile, provider == ExternalDonationProvider.Donatty ? "id" : "recipientId");
        if (id is null || !ValidId(id)) throw BadResponse(provider);
        var name = String(profile, "displayName") ?? String(profile, "slug");
        if (string.IsNullOrWhiteSpace(name)) name = "аккаунт " + id[..Math.Min(id.Length, 8)];
        var path = provider == ExternalDonationProvider.Donatty
            ? "/v1/donations?source=DONATTY&limit=1"
            : "/history?systems=ODA&events=payment&page=0&size=1";
        var history = await GetAsync(provider, token, path, cancellationToken).ConfigureAwait(false);
        _ = Array(history, provider == ExternalDonationProvider.Donatty ? "items" : "content", provider);
        return new(id, name);
    }

    public async Task<ExternalDonationBatch> ReadAsync(ExternalDonationProvider provider, string token,
        string accountId, DateTimeOffset enabledFrom, DateTimeOffset since, DateTimeOffset through,
        CancellationToken cancellationToken)
    {
        var donations = new List<DonationEvent>();
        DateTimeOffset? oldestPending = null;
        if (provider == ExternalDonationProvider.Donatty)
        {
            var path = $"/v1/donations?source=DONATTY&limit={PageSize}&since={QueryTime(since)}";
            var seenCursors = new HashSet<string>(StringComparer.Ordinal);
            string? cursor = null;
            do
            {
                var response = await GetAsync(provider, token,
                    cursor is null ? path : path + "&cursor=" + Uri.EscapeDataString(cursor),
                    cancellationToken).ConfigureAwait(false);
                foreach (var item in Array(response, "items", provider).EnumerateArray())
                {
                    if (ParseDonatty(item, enabledFrom, out var pendingAt) is { } donation)
                        donations.Add(donation);
                    if (pendingAt is { } pending && (oldestPending is null || pending < oldestPending))
                        oldestPending = pending;
                }
                cursor = String(response, "nextCursor");
                if (!string.IsNullOrEmpty(cursor) && !seenCursors.Add(cursor)) throw BadResponse(provider);
            } while (!string.IsNullOrEmpty(cursor));
        }
        else
        {
            // Hold the upper bound fixed across pages so newly inserted events don't move the page offsets.
            var inclusiveStart = enabledFrom == DateTimeOffset.MinValue ? enabledFrom : enabledFrom.AddTicks(-1);
            var inclusiveSince = since == DateTimeOffset.MinValue ? since : since.AddTicks(-1);
            var path = $"/history?systems=ODA&events=payment&size={PageSize}&sort=lastModified%2Casc&sort=id%2Casc" +
                $"&after={QueryTime(inclusiveStart)}&lastModifiedAfter={QueryTime(inclusiveSince)}" +
                $"&lastModifiedBefore={QueryTime(through)}";
            var seenFirstIds = new HashSet<string>(StringComparer.Ordinal);
            for (var page = 0; ; page++)
            {
                var response = await GetAsync(provider, token, path + $"&page={page}",
                    cancellationToken).ConfigureAwait(false);
                var items = Array(response, "content", provider);
                if (items.GetArrayLength() != 0 && String(items[0], "id") is { } firstId && !seenFirstIds.Add(firstId))
                    throw BadResponse(provider);
                foreach (var item in items.EnumerateArray())
                    if (ParseOda(item, accountId, enabledFrom) is { } donation) donations.Add(donation);
                var pages = Property(response, "totalPages");
                if (items.GetArrayLength() == 0 ||
                    (pages.ValueKind == JsonValueKind.Number && pages.TryGetInt32(out var count)
                        ? page + 1 >= count : items.GetArrayLength() < PageSize)) break;
            }
        }
        return new(donations.DistinctBy(donation => donation.Id, StringComparer.Ordinal)
            .OrderBy(donation => donation.CreatedAt).ThenBy(donation => donation.Id, StringComparer.Ordinal).ToArray(),
            oldestPending);
    }

    internal static DonationEvent? ParseDonatty(JsonElement item, DateTimeOffset enabledFrom,
        out DateTimeOffset? pendingAt)
    {
        pendingAt = null;
        if (String(item, "source") != "DONATTY" || IsTest(item) ||
            !ReadTime(item, "createdAt", enabledFrom, out var createdAt)) return null;
        var id = String(item, "id");
        if (!ValidId(id)) return null;
        var status = String(Property(item, "moderation"), "status");
        if (status == "PENDING")
        {
            pendingAt = createdAt;
            return null;
        }
        if (status is not ("NONE" or "PASSED")) return null;
        var amount = Property(item, "amount");
        if (!Money.TryNormalizeCurrency(String(amount, "currency"), out var currency) ||
            !decimal.TryParse(String(amount, "value"), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var value)) return null;
        return Donation("donatty:" + id, item, "donorName", createdAt, value, currency);
    }

    internal static DonationEvent? ParseOda(JsonElement item, string accountId, DateTimeOffset enabledFrom)
    {
        if (String(item, "type") != "payment" || String(item, "system") != "ODA" ||
            !string.Equals(String(item, "recipientId"), accountId, StringComparison.Ordinal) ||
            IsTest(item) || !ReadTime(item, "timestamp", enabledFrom, out var createdAt)) return null;
        var origin = String(item, "originId");
        var id = ValidId(origin) ? origin : String(item, "id");
        if (!ValidId(id)) return null;
        var amount = Property(item, "amount");
        var major = Property(amount, "major");
        var minor = Property(amount, "minor");
        if (!Money.TryNormalizeCurrency(String(amount, "currency"), out var currency) ||
            major.ValueKind != JsonValueKind.Number || !major.TryGetInt32(out var units) || units < 0 ||
            minor.ValueKind != JsonValueKind.Number || !minor.TryGetInt32(out var fraction) || fraction < 0)
            return null;
        var fractionalAmount = Money.FromMinor(fraction, currency);
        if (fractionalAmount >= 1m) return null;
        return Donation("oda:" + id, item, "nickname", createdAt, units + fractionalAmount, currency);
    }

    private async Task<JsonElement> GetAsync(ExternalDonationProvider provider, string token, string path,
        CancellationToken cancellationToken)
    {
        if (provider == ExternalDonationProvider.Donatty && waitForDonattyRequest is not null)
            await waitForDonattyRequest(cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            (provider == ExternalDonationProvider.Donatty ? DonattyApi : OdaApi) + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var retry = response.Headers.RetryAfter;
                throw new ExternalDonationApiException(provider, response.StatusCode,
                    retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow);
            }
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
            return json.RootElement.Clone();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException($"{provider.Label()}: истекло время ожидания API.");
        }
        catch (HttpRequestException)
        {
            throw new IOException($"{provider.Label()}: не удалось связаться с API.");
        }
        catch (JsonException)
        {
            throw BadResponse(provider);
        }
    }

    private static DonationEvent? Donation(string id, JsonElement item, string name, DateTimeOffset time,
        decimal value, string currency)
    {
        if (value <= 0m) return null;
        try
        {
            var minor = Money.ToMinor(value, currency);
            if (minor <= 0 || Money.FromMinor(minor, currency) != value) return null;
        }
        catch (OverflowException) { return null; }
        return new DonationEvent
        {
            Id = id, Username = String(item, name) ?? string.Empty, Message = String(item, "message") ?? string.Empty,
            Amount = value, Currency = currency, CreatedAt = time
        };
    }

    private static bool IsTest(JsonElement item) =>
        Property(item, "isTest").ValueKind == JsonValueKind.True ||
        Property(item, "test").ValueKind == JsonValueKind.True;

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 240 } &&
        !id.Any(character => char.IsControl(character) || char.IsWhiteSpace(character));

    private static bool ReadTime(JsonElement item, string field, DateTimeOffset floor, out DateTimeOffset time) =>
        DateTimeOffset.TryParse(String(item, field), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out time) && time != default && time >= floor;

    private static string QueryTime(DateTimeOffset value) =>
        Uri.EscapeDataString(value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));

    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) ? property : default;

    private static string? String(JsonElement value, string name) =>
        Property(value, name) is { ValueKind: JsonValueKind.String } property ? property.GetString() : null;

    private static JsonElement Array(JsonElement value, string name, ExternalDonationProvider provider) =>
        Property(value, name) is { ValueKind: JsonValueKind.Array } array ? array : throw BadResponse(provider);

    private static IOException BadResponse(ExternalDonationProvider provider) =>
        new($"{provider.Label()}: API вернул ответ в неизвестном формате.");
}
