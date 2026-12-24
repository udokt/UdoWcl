using System.Text.Json;
using System.Text.Json.Serialization;
using System.Web;
using Microsoft.Extensions.Options;
using UdoWcl.ServiceDefaults;

namespace UdoWcl.ApiService.Services;

public class EasySmsOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string From   { get; set; } = "udo";
}

public class EasySmsService(HttpClient http, IOptions<EasySmsOptions> options, ILogger<EasySmsService> logger)
    : ISmsSender, ISmsBalanceChecker
{
    private const string BaseUrl = "https://easysms.gr/api/sms/send";
    private const string BulkUrl = "https://easysms.gr/api/sms/bulk";
    private const string StatusGetUrl = "https://easysms.gr/api/status/get";
    private const string BalanceUrl = "https://easysms.gr/api/me/balance";
    private const int ChunkSize = 500;

    /// <inheritdoc />
    public async Task<SmsBalanceResult> GetBalanceAsync()
    {
        var opts = options.Value;
        var formData = new Dictionary<string, string>
        {
            { "key", opts.ApiKey },
            { "type", "json" }
        };

        try
        {
            var content = new FormUrlEncodedContent(formData);
            var response = await http.PostAsync(BalanceUrl, content);
            var body = await response.Content.ReadAsStringAsync();

            logger.LogDebug("EasySMS me/balance raw response HTTP {Status}: {Body}", (int)response.StatusCode, body);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("EasySMS me/balance returned HTTP {Status}: {Body}", (int)response.StatusCode, body);
                return new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError,
                    $"SMS provider HTTP {(int)response.StatusCode}");
            }

            EasySmsBalanceResponse? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<EasySmsBalanceResponse>(body,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (JsonException jex)
            {
                logger.LogWarning(jex, "EasySMS me/balance: JSON parse failed. Body: {Body}", body);
                return new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError,
                    "SMS provider balance response could not be parsed");
            }

            if (parsed is null)
                return new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError,
                    "SMS provider returned an empty balance response");

            if (parsed.Status != "1")
            {
                // Error 101 = credentials / IP not whitelisted.
                var isCredentials = parsed.Error == "101";
                var message = string.IsNullOrWhiteSpace(parsed.Remarks)
                    ? (isCredentials
                        ? "SMS provider credentials error (check API key and IP whitelist)"
                        : $"SMS provider error {parsed.Error}")
                    : parsed.Remarks;
                logger.LogWarning("EasySMS me/balance error {Error}: {Remarks}", parsed.Error, parsed.Remarks);
                return new SmsBalanceResult(false, 0m,
                    isCredentials ? SmsPreflightError.CredentialsOrIp : SmsPreflightError.ProviderError,
                    message);
            }

            var balance = decimal.TryParse(parsed.Balance,
                System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture,
                out var b) ? b : (decimal?)null;

            if (balance is null)
            {
                logger.LogWarning("EasySMS me/balance: status OK but balance '{Balance}' could not be parsed", parsed.Balance);
                return new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError,
                    "SMS provider returned an unparseable balance value");
            }

            return new SmsBalanceResult(true, balance.Value);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "EasySMS me/balance call failed");
            return new SmsBalanceResult(false, 0m, SmsPreflightError.ProviderError, "SMS provider balance check failed");
        }
    }

    public async Task<bool> SendAsync(string toMobileNumber, string message)
    {
        message = SmsTextHelper.ToGsm7Safe(message);
        var opts = options.Value;

        var url = $"{BaseUrl}?key={HttpUtility.UrlEncode(opts.ApiKey)}" +
                  $"&text={HttpUtility.UrlEncode(message)}" +
                  $"&from={HttpUtility.UrlEncode(opts.From)}" +
                  $"&to={HttpUtility.UrlEncode(toMobileNumber)}" +
                  $"&type=json";

        try
        {
            var response = await http.GetAsync(url);
            var body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("EasySMS returned {Status}: {Body}", (int)response.StatusCode, body);
                return false;
            }

            logger.LogInformation("SMS sent to {To}", toMobileNumber);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send SMS to {To}", toMobileNumber);
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<(bool success, string? smsId)> SendTrackedAsync(string toMobileNumber, string message)
    {
        // Reuse the bulk endpoint (which already parses per-number smsId) for a single
        // recipient so we get provider correlation for delivery-report polling.
        var results = await SendBulkAsync([toMobileNumber], message);
        var result = results.FirstOrDefault();
        return result is { Outcome: SmsBulkOutcome.Accepted } ? (true, result.SmsId) : (false, null);
    }

    /// <summary>
    /// Send the same message to multiple recipients using the easysms.gr bulk endpoint.
    /// Automatically splits into chunks of <see cref="ChunkSize"/> to stay well within any
    /// undocumented server limits. Returns one <see cref="SmsBulkResult"/> per requested number.
    /// </summary>
    public async Task<IReadOnlyList<SmsBulkResult>> SendBulkAsync(IEnumerable<string> toMobileNumbers, string message)
    {
        message = SmsTextHelper.ToGsm7Safe(message);
        var opts = options.Value;

        var numbers = toMobileNumbers.ToList();
        var results = new List<SmsBulkResult>(numbers.Count);

        var chunks = numbers
            .Select((n, i) => (n, i))
            .GroupBy(x => x.i / ChunkSize)
            .Select(g => g.Select(x => x.n).ToList())
            .ToList();

        logger.LogInformation("Bulk SMS: {Total} recipients split into {Chunks} chunk(s)", numbers.Count, chunks.Count);

        foreach (var chunk in chunks)
        {
            var chunkResults = await SendChunkAsync(chunk, message, opts);
            results.AddRange(chunkResults);
        }

        var accepted = results.Count(r => r.Outcome == SmsBulkOutcome.Accepted);
        var rejected = results.Count(r => r.Outcome == SmsBulkOutcome.Rejected);
        var failed   = results.Count(r => r.Outcome == SmsBulkOutcome.SendFailed);
        var unknown  = results.Count(r => r.Outcome == SmsBulkOutcome.Unknown);
        logger.LogInformation(
            "Bulk SMS complete: {Accepted} accepted, {Rejected} rejected, {Failed} send-failed, {Unknown} unknown out of {Total}",
            accepted, rejected, failed, unknown, numbers.Count);
        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SmsDeliveryReport>> GetChangedDeliveryReportsAsync()
    {
        var opts = options.Value;
        var formData = new Dictionary<string, string>
        {
            { "key", opts.ApiKey },
            { "type", "json" }
        };

        var content = new FormUrlEncodedContent(formData);
        var response = await http.PostAsync(StatusGetUrl, content);
        var body = await response.Content.ReadAsStringAsync();

        logger.LogDebug("EasySMS status/get raw response HTTP {Status}: {Body}", (int)response.StatusCode, body);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("EasySMS status/get returned HTTP {Status}: {Body}",
                (int)response.StatusCode, body);
            throw new HttpRequestException($"SMS provider HTTP {(int)response.StatusCode}");
        }

        EasySmsStatusGetResponse? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<EasySmsStatusGetResponse>(body,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException jex)
        {
            logger.LogWarning(jex, "EasySMS status/get: JSON parse failed. Body: {Body}", body);
            throw new InvalidOperationException("SMS provider status response could not be parsed", jex);
        }

        if (parsed is null)
            throw new InvalidOperationException("SMS provider returned an empty status response");

        if (parsed.Status != "1")
        {
            var apiError = string.IsNullOrWhiteSpace(parsed.Remarks)
                ? $"SMS provider error {parsed.Error}"
                : parsed.Remarks;
            logger.LogWarning("EasySMS status/get error {Error}: {Remarks}", parsed.Error, parsed.Remarks);
            throw new InvalidOperationException(apiError);
        }

        var reports = ParseDeliveryReports(body);

        // status/get advances the provider cursor even if we fail to read the items, so a
        // count mismatch means reports were lost — make that visible instead of silent.
        if (int.TryParse(parsed.Total, out var total) && total != reports.Count)
            logger.LogWarning(
                "EasySMS status/get: provider reported total={Total} but {Count} item(s) were parsed. Body: {Body}",
                total, reports.Count, body);

        logger.LogInformation("EasySMS status/get: {Count} changed status(es)", reports.Count);
        return reports;
    }

    /// <summary>
    /// Extracts delivery reports from a status/get body. The live API returns each report as a
    /// top-level numbered property (<c>{"0":{"smsId":"..","status":"s"},"status":"1",...}</c>);
    /// the documented <c>sms</c> array is also accepted.
    /// </summary>
    private static List<SmsDeliveryReport> ParseDeliveryReports(string body)
    {
        var reports = new List<SmsDeliveryReport>();
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return reports;

        foreach (var property in doc.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Object)
                AddReport(reports, property.Value);
            else if (property.Value.ValueKind == JsonValueKind.Array
                     && property.Name.Equals("sms", StringComparison.OrdinalIgnoreCase))
                foreach (var item in property.Value.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.Object)
                        AddReport(reports, item);
        }

        return reports;

        static void AddReport(List<SmsDeliveryReport> target, JsonElement item)
        {
            var smsId = ReadString(item, "smsId") ?? ReadString(item, "id");
            if (!string.IsNullOrWhiteSpace(smsId))
                target.Add(new SmsDeliveryReport(smsId, ReadString(item, "status") ?? string.Empty));
        }

        static string? ReadString(JsonElement item, string name)
        {
            foreach (var p in item.EnumerateObject())
            {
                if (!p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    continue;
                return p.Value.ValueKind switch
                {
                    JsonValueKind.String => p.Value.GetString(),
                    JsonValueKind.Number => p.Value.GetRawText(),
                    _ => null
                };
            }
            return null;
        }
    }

    /// <summary>Map easysms.gr DLR codes (<c>d</c>/<c>f</c>/<c>s</c>) to stored delivery status.</summary>
    public static string? MapDeliveryStatus(string? providerStatus) =>
        providerStatus?.Trim().ToLowerInvariant() switch
        {
            "d" or "delivered" => "Delivered",
            "f" or "failed" or "undelivered" => "Failed",
            "s" or "sent" or "pending" => "Pending",
            _ => string.IsNullOrWhiteSpace(providerStatus) ? null : providerStatus.Trim()
        };

    private async Task<List<SmsBulkResult>> SendChunkAsync(List<string> numbers, string message, EasySmsOptions opts)
    {
        var formData = new Dictionary<string, string>
        {
            { "key",  opts.ApiKey },
            { "text", message },
            { "from", opts.From },
            { "to",   string.Join(",", numbers) },
            { "type", "json" }
        };

        try
        {
            var content = new FormUrlEncodedContent(formData);
            var response = await http.PostAsync(BulkUrl, content);
            var body = await response.Content.ReadAsStringAsync();

            // Always log raw body so we can diagnose response structure issues
            logger.LogDebug("EasySMS bulk raw response HTTP {Status}: {Body}", (int)response.StatusCode, body);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("EasySMS bulk returned HTTP {Status} for {Count} numbers: {Body}",
                    (int)response.StatusCode, numbers.Count, body);
                return FailChunk(numbers, $"SMS provider HTTP {(int)response.StatusCode}");
            }

            EasySmssBulkResponse? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<EasySmssBulkResponse>(body,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (JsonException jex)
            {
                // A 2xx means the provider received the batch; we just cannot read its answer.
                // It may well have queued (and charged) the messages, so this is NOT retryable.
                logger.LogWarning(jex, "EasySMS bulk: JSON parse failed for {Count} numbers. Body: {Body}",
                    numbers.Count, body);
                return UnknownChunk(numbers, "SMS provider response could not be parsed — messages may have been sent");
            }

            if (parsed is null)
            {
                logger.LogWarning("EasySMS bulk: deserialized null for {Count} numbers. Body: {Body}",
                    numbers.Count, body);
                return UnknownChunk(numbers, "SMS provider returned an empty response — messages may have been sent");
            }

            // Log every field so we can see exactly what the API returned
            logger.LogInformation(
                "EasySMS bulk parsed: status={Status} error={Error} remarks={Remarks} accepted={Accepted} rejected={Rejected} smsCount={SmsCount}",
                parsed.Status, parsed.Error, parsed.Remarks, parsed.Accepted, parsed.Rejected,
                parsed.Sms?.Count ?? -1);

            if (parsed.Status != "1")
            {
                logger.LogWarning("EasySMS bulk error {Error}: {Remarks} for {Count} numbers",
                    parsed.Error, parsed.Remarks, numbers.Count);
                var apiError = string.IsNullOrWhiteSpace(parsed.Remarks)
                    ? $"SMS provider error {parsed.Error}"
                    : parsed.Remarks;
                return FailChunk(numbers, apiError);
            }

            logger.LogInformation("EasySMS chunk: accepted={Accepted} rejected={Rejected} balance={Balance}",
                parsed.Accepted, parsed.Rejected, parsed.Balance);

            var acceptedItems = parsed.Sms ?? [];
            var results = new List<SmsBulkResult>(numbers.Count);

            foreach (var number in numbers)
            {
                var match = acceptedItems.FirstOrDefault(s => MobilesMatch(number, s.Msisdn));
                if (match is not null)
                {
                    results.Add(new SmsBulkResult(number, match.SmsId, SmsBulkOutcome.Accepted));
                    logger.LogDebug("EasySMS sms item: smsId={SmsId} requested={Requested} msisdn={Msisdn}",
                        match.SmsId, number, match.Msisdn);
                }
                else
                {
                    results.Add(new SmsBulkResult(number, null, SmsBulkOutcome.Rejected, "Rejected by provider"));
                }
            }

            return results;
        }
        catch (Exception ex) when (IsDefinitelyNotSent(ex))
        {
            // The request never reached the provider (DNS / TCP connect / TLS handshake failed),
            // so nothing was queued and a retry cannot double-send.
            logger.LogError(ex, "Failed to reach SMS provider for bulk chunk of {Count} numbers", numbers.Count);
            return FailChunk(numbers, "SMS send failed");
        }
        catch (Exception ex)
        {
            // Timeout, dropped connection mid-response, etc.: the provider may have accepted the
            // batch. Report Unknown so callers never auto-retry a possibly-delivered message.
            logger.LogError(ex, "Bulk SMS chunk of {Count} numbers ended with an unknown outcome", numbers.Count);
            return UnknownChunk(numbers, "SMS provider outcome unknown — messages may have been sent");
        }
    }

    private static bool IsDefinitelyNotSent(Exception ex) =>
        ex is HttpRequestException
        {
            HttpRequestError: HttpRequestError.ConnectionError
                           or HttpRequestError.NameResolutionError
                           or HttpRequestError.SecureConnectionError
        };

    private static List<SmsBulkResult> UnknownChunk(IEnumerable<string> numbers, string error) =>
        numbers.Select(n => new SmsBulkResult(n, null, SmsBulkOutcome.Unknown, error)).ToList();

    private static List<SmsBulkResult> FailChunk(IEnumerable<string> numbers, string error) =>
        numbers.Select(n => new SmsBulkResult(n, null, SmsBulkOutcome.SendFailed, error)).ToList();

    /// <summary>Match a nationally stored mobile (69…) to a provider MSISDN (3069…).</summary>
    private static bool MobilesMatch(string requested, string? provider)
    {
        if (string.IsNullOrEmpty(provider))
            return false;
        return StripCountryCode(requested) == StripCountryCode(provider) || requested == provider;
    }

    private static string StripCountryCode(string msisdn) =>
        msisdn.StartsWith("30", StringComparison.Ordinal) && msisdn.Length == 12
            ? msisdn[2..]
            : msisdn;

    // ── Response model ────────────────────────────────────────────────────────

    private sealed class EasySmssBulkResponse
    {
        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("remarks")]
        public string? Remarks { get; set; }

        [JsonPropertyName("accepted")]
        public string? Accepted { get; set; }

        [JsonPropertyName("rejected")]
        public string? Rejected { get; set; }

        [JsonPropertyName("balance")]
        public string? Balance { get; set; }

        [JsonPropertyName("sms")]
        public List<EasySmsSmsItem>? Sms { get; set; }
    }

    private sealed class EasySmsSmsItem
    {
        [JsonPropertyName("smsId")]
        public string SmsId { get; set; } = string.Empty;

        [JsonPropertyName("msisdn")]
        public string Msisdn { get; set; } = string.Empty;
    }

    private sealed class EasySmsStatusGetResponse
    {
        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("remarks")]
        public string? Remarks { get; set; }

        [JsonPropertyName("total")]
        public string? Total { get; set; }
    }

    private sealed class EasySmsBalanceResponse
    {
        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("remarks")]
        public string? Remarks { get; set; }

        [JsonPropertyName("balance")]
        public string? Balance { get; set; }
    }
}

