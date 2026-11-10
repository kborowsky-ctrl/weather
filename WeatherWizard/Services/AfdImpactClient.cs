using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using WeatherWizard.Models;

namespace WeatherWizard.Services;

/// <summary>Fetches the local NWS Area Forecast Discussion and returns impactful KEY MESSAGES only.</summary>
public sealed class AfdImpactClient(HttpClientFactory http)
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, (DateTimeOffset At, AfdImpactReport? Report)> _cache = new();

    public async Task<AfdImpactReport?> TryGetAsync(string? office, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(office))
            return null;

        var key = office.Trim().ToUpperInvariant();
        if (_cache.TryGetValue(key, out var hit) && DateTimeOffset.UtcNow - hit.At < CacheLifetime)
            return hit.Report;

        try
        {
            using var listReq = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://api.weather.gov/products/types/AFD/locations/{key}");
            listReq.Headers.TryAddWithoutValidation("Accept", "application/ld+json, application/json;q=0.9");
            using var listResp = await http.Client.SendAsync(listReq, ct).ConfigureAwait(false);
            if (!listResp.IsSuccessStatusCode)
            {
                _cache[key] = (DateTimeOffset.UtcNow, null);
                return null;
            }

            string? productId = null;
            DateTimeOffset? issued = null;
            await using (var s = await listResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            using (var doc = await JsonDocument.ParseAsync(s, cancellationToken: ct).ConfigureAwait(false))
            {
                if (!doc.RootElement.TryGetProperty("@graph", out var graph)
                    || graph.ValueKind != JsonValueKind.Array
                    || graph.GetArrayLength() == 0)
                {
                    _cache[key] = (DateTimeOffset.UtcNow, null);
                    return null;
                }

                var first = graph[0];
                productId = GetString(first, "id");
                if (GetString(first, "issuanceTime") is { } t
                    && DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
                    issued = dto;
            }

            if (string.IsNullOrWhiteSpace(productId))
            {
                _cache[key] = (DateTimeOffset.UtcNow, null);
                return null;
            }

            using var prodReq = new HttpRequestMessage(HttpMethod.Get, $"https://api.weather.gov/products/{productId}");
            prodReq.Headers.TryAddWithoutValidation("Accept", "application/ld+json, application/json;q=0.9");
            using var prodResp = await http.Client.SendAsync(prodReq, ct).ConfigureAwait(false);
            if (!prodResp.IsSuccessStatusCode)
            {
                _cache[key] = (DateTimeOffset.UtcNow, null);
                return null;
            }

            await using var ps = await prodResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var pdoc = await JsonDocument.ParseAsync(ps, cancellationToken: ct).ConfigureAwait(false);
            var text = GetString(pdoc.RootElement, "productText");
            if (string.IsNullOrWhiteSpace(text))
            {
                _cache[key] = (DateTimeOffset.UtcNow, null);
                return null;
            }

            var messages = AfdImpactParser.FilterImpactful(AfdImpactParser.ExtractKeyMessages(text));
            AfdImpactReport? report = messages.Count == 0
                ? null
                : new AfdImpactReport(key, issued, messages, AfdImpactParser.Classify(messages));

            _cache[key] = (DateTimeOffset.UtcNow, report);
            return report;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}
