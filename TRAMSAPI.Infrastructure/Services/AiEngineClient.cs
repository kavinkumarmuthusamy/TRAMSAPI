using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TRAMSAPI.Application.Common.Exceptions;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Infrastructure.Services;

public class AiEngineClient : IAiEngineClient
{
    private static readonly HttpClient SharedClient = new() { Timeout = TimeSpan.FromSeconds(100) };
    private readonly string _baseUrl;
    private readonly string _internalKey;

    public AiEngineClient(IConfiguration configuration)
    {
        var configuredUrl = FirstNonEmpty(
            Environment.GetEnvironmentVariable("TRAMSAI_URL"),
            configuration["AiSettings:ServiceUrl"],
            "http://127.0.0.1:8000");
        _baseUrl = configuredUrl.TrimEnd('/');
        _internalKey = FirstNonEmpty(
            Environment.GetEnvironmentVariable("TRAMSAI_INTERNAL_KEY"),
            configuration["AiSettings:InternalApiKey"]);
    }

    private static string FirstNonEmpty(params string?[] candidates) =>
        candidates.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))?.Trim() ?? string.Empty;

    public async Task<IReadOnlyList<AiProviderInfoDto>> GetProvidersAsync(CancellationToken ct = default)
    {
        using var resp = await SendWithWakeRetryAsync(() => CreateRequest(HttpMethod.Get, "/api/v1/providers"), ct);
        if (!resp.IsSuccessStatusCode)
        {
            var errDetail = await ExtractFastApiDetailAsync(resp, ct);
            if ((int)resp.StatusCode == 401 || (int)resp.StatusCode == 403)
                throw new BadGatewayException("TRAMSAI auth failed (HTTP 401): AiSettings:InternalApiKey does not match TRAMSAI_INTERNAL_KEY.");
            throw new BadGatewayException(errDetail ?? $"TRAMSAI providers endpoint failed with status {(int)resp.StatusCode}.");
        }

        var items = await resp.Content.ReadFromJsonAsync<List<AiProviderInfoDto>>(cancellationToken: ct);
        return items ?? new List<AiProviderInfoDto>();
    }

    public async Task<AiEngineChatTurnResponseDto> RunChatTurnAsync(
        AiEngineChatTurnRequestDto request,
        CancellationToken ct = default)
    {
        using var resp = await SendWithWakeRetryAsync(() =>
        {
            var req = CreateRequest(HttpMethod.Post, "/api/v1/chat/turn");
            req.Content = JsonContent.Create(request);
            return req;
        }, ct);

        if (!resp.IsSuccessStatusCode)
        {
            var errDetail = await ExtractFastApiDetailAsync(resp, ct);
            if ((int)resp.StatusCode == 401 || (int)resp.StatusCode == 403)
                throw new BadGatewayException("TRAMSAI auth failed (HTTP 401): verify AiSettings:InternalApiKey matches TRAMSAI_INTERNAL_KEY.");
            if ((int)resp.StatusCode == 503)
                throw new ServiceUnavailableException(errDetail ?? "Configured AI provider is disabled or unavailable.");
            throw new BadGatewayException(errDetail ?? $"AI engine request failed with status {(int)resp.StatusCode}.");
        }

        var body = await resp.Content.ReadFromJsonAsync<AiEngineChatTurnResponseDto>(cancellationToken: ct);
        return body ?? throw new BadGatewayException("Empty response from TRAMSAI engine.");
    }

    public async Task<AiEngineMeterResponseDto> ExtractMeterAsync(
        AiEngineMeterRequestDto request,
        CancellationToken ct = default)
    {
        using var resp = await SendWithWakeRetryAsync(() =>
        {
            var req = CreateRequest(HttpMethod.Post, "/api/v1/ocr/meter");
            req.Content = JsonContent.Create(request);
            return req;
        }, ct);

        if (!resp.IsSuccessStatusCode)
        {
            var errDetail = await ExtractFastApiDetailAsync(resp, ct);
            if ((int)resp.StatusCode == 401 || (int)resp.StatusCode == 403)
                throw new BadGatewayException("TRAMSAI auth failed (HTTP 401): verify AiSettings:InternalApiKey matches TRAMSAI_INTERNAL_KEY.");
            if ((int)resp.StatusCode == 400)
                throw new BadRequestException(errDetail ?? "Invalid image payload for meter analysis.");
            if ((int)resp.StatusCode == 503)
                throw new ServiceUnavailableException(errDetail ?? "Configured Vision AI provider is unavailable.");
            throw new BadGatewayException(errDetail ?? $"AI vision extraction failed with status {(int)resp.StatusCode}.");
        }

        var body = await resp.Content.ReadFromJsonAsync<AiEngineMeterResponseDto>(cancellationToken: ct);
        return body ?? throw new BadGatewayException("Empty meter extraction response from TRAMSAI.");
    }

    public async Task<AiEngineAssetEnrichResponseDto> EnrichAssetAsync(
        AiEngineAssetEnrichRequestDto request,
        CancellationToken ct = default)
    {
        using var resp = await SendWithWakeRetryAsync(() =>
        {
            var req = CreateRequest(HttpMethod.Post, "/api/v1/assets/enrich");
            req.Content = JsonContent.Create(request);
            return req;
        }, ct);

        if (!resp.IsSuccessStatusCode)
        {
            var errDetail = await ExtractFastApiDetailAsync(resp, ct);
            if ((int)resp.StatusCode == 401 || (int)resp.StatusCode == 403)
                throw new BadGatewayException("TRAMSAI auth failed (HTTP 401): verify AiSettings:InternalApiKey matches TRAMSAI_INTERNAL_KEY.");
            throw new BadGatewayException(errDetail ?? $"AI asset enrichment failed with status {(int)resp.StatusCode}.");
        }

        var body = await resp.Content.ReadFromJsonAsync<AiEngineAssetEnrichResponseDto>(cancellationToken: ct);
        return body ?? throw new BadGatewayException("Empty asset enrichment response from TRAMSAI.");
    }

    public async Task<AiExcelAnalyzeResponseDto> AnalyzeExcelAsync(
        AiEngineExcelAnalyzeRequestDto request,
        CancellationToken ct = default)
    {
        using var resp = await SendWithWakeRetryAsync(() =>
        {
            var req = CreateRequest(HttpMethod.Post, "/api/v1/excel/analyze");
            req.Content = JsonContent.Create(request);
            return req;
        }, ct);

        if (!resp.IsSuccessStatusCode)
        {
            var errDetail = await ExtractFastApiDetailAsync(resp, ct);
            if ((int)resp.StatusCode == 401 || (int)resp.StatusCode == 403)
                throw new BadGatewayException("TRAMSAI auth failed (HTTP 401): verify AiSettings:InternalApiKey matches TRAMSAI_INTERNAL_KEY.");
            if ((int)resp.StatusCode == 400)
                throw new BadRequestException(errDetail ?? "Invalid spreadsheet file.");
            throw new BadGatewayException(errDetail ?? $"Excel analysis failed with status {(int)resp.StatusCode}.");
        }

        var body = await resp.Content.ReadFromJsonAsync<AiExcelAnalyzeResponseDto>(cancellationToken: ct);
        return body ?? throw new BadGatewayException("Empty Excel analysis response from TRAMSAI.");
    }

    public async Task<IReadOnlyList<AiOpenDataSourceItemDto>> GetOpenDataCatalogAsync(CancellationToken ct = default)
    {
        using var resp = await SendWithWakeRetryAsync(() => CreateRequest(HttpMethod.Get, "/api/v1/open-data/catalog"), ct);
        if (!resp.IsSuccessStatusCode)
        {
            var errDetail = await ExtractFastApiDetailAsync(resp, ct);
            throw new BadGatewayException(errDetail ?? $"TRAMSAI open-data catalog failed with status {(int)resp.StatusCode}.");
        }

        var items = await resp.Content.ReadFromJsonAsync<List<AiOpenDataSourceItemDto>>(cancellationToken: ct);
        return items ?? new List<AiOpenDataSourceItemDto>();
    }

    public async Task<AiOpenDataLookupResponseDto> LookupOpenDataAsync(
        AiOpenDataLookupRequestDto request,
        CancellationToken ct = default)
    {
        using var resp = await SendWithWakeRetryAsync(() =>
        {
            var req = CreateRequest(HttpMethod.Post, "/api/v1/open-data/lookup");
            req.Content = JsonContent.Create(request);
            return req;
        }, ct);

        if (!resp.IsSuccessStatusCode)
        {
            var errDetail = await ExtractFastApiDetailAsync(resp, ct);
            throw new BadGatewayException(errDetail ?? $"TRAMSAI open-data lookup failed with status {(int)resp.StatusCode}.");
        }

        var body = await resp.Content.ReadFromJsonAsync<AiOpenDataLookupResponseDto>(cancellationToken: ct);
        return body ?? throw new BadGatewayException("Empty open-data lookup response from TRAMSAI.");
    }

    private async Task<HttpResponseMessage> SendWithWakeRetryAsync(
        Func<HttpRequestMessage> buildRequest,
        CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var req = buildRequest();
            try
            {
                var resp = await SharedClient.SendAsync(req, ct);
                var code = (int)resp.StatusCode;
                if (attempt == 0 && (code == 502 || code == 503 || code == 504))
                {
                    var detail = await ExtractFastApiDetailAsync(resp, ct);
                    // Only retry proxy-level gateway errors (sleeping host), not FastAPI JSON error details.
                    if (string.IsNullOrWhiteSpace(detail))
                    {
                        resp.Dispose();
                        await TryWarmUpHealthAsync(ct);
                        continue;
                    }
                }
                return resp;
            }
            catch (Exception ex) when (attempt == 0 && !ct.IsCancellationRequested && (ex is HttpRequestException || ex is TaskCanceledException))
            {
                await TryWarmUpHealthAsync(ct);
            }
        }

        throw new BadGatewayException("TRAMSAI Python engine did not respond after wake-up retry.");
    }

    private async Task TryWarmUpHealthAsync(CancellationToken ct)
    {
        try
        {
            using var wakeReq = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/health");
            using var wakeResp = await SharedClient.SendAsync(wakeReq, ct);
            _ = wakeResp.StatusCode;
        }
        catch
        {
            // Best-effort cold-start wake
        }
    }

    public async Task<AiKeepAliveStatusDto> CheckHealthAndWakeAsync(bool probeProvider = false, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var checkedAt = DateTime.UtcNow;
        var result = new AiKeepAliveStatusDto
        {
            ServiceUrl = GetSanitizedBaseUrl(),
            CheckedAtUtc = checkedAt
        };

        try
        {
            using var healthReq = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/health");
            using var healthResp = await SharedClient.SendAsync(healthReq, ct);
            if (!healthResp.IsSuccessStatusCode)
            {
                sw.Stop();
                result.IsReachable = false;
                result.Status = $"HTTP {(int)healthResp.StatusCode}";
                result.LatencyMs = (int)sw.ElapsedMilliseconds;
                result.Message = $"TRAMSAI /health returned status {(int)healthResp.StatusCode}.";
                return result;
            }

            var healthRaw = await healthResp.Content.ReadAsStringAsync(ct);
            using (var doc = JsonDocument.Parse(healthRaw))
            {
                var root = doc.RootElement;
                result.Status = root.TryGetProperty("status", out var st) ? (st.GetString() ?? "Healthy") : "Healthy";
                if (root.TryGetProperty("ragChunksLoaded", out var chunks) && chunks.TryGetInt32(out var chunkCount))
                    result.RagChunksLoaded = chunkCount;
                if (root.TryGetProperty("failoverEnabled", out var fo) && (fo.ValueKind == JsonValueKind.True || fo.ValueKind == JsonValueKind.False))
                    result.FailoverEnabled = fo.GetBoolean();
                if (root.TryGetProperty("providers", out var provs) && provs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in provs.EnumerateArray())
                    {
                        var enabled = p.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True;
                        var key = p.TryGetProperty("provider_key", out var pk) ? pk.GetString() : null;
                        if (enabled && !string.IsNullOrWhiteSpace(key))
                            result.EnabledProviders.Add(key);
                    }
                }
            }

            result.IsReachable = true;

            if (!string.IsNullOrWhiteSpace(_internalKey) || probeProvider)
            {
                var probeFlag = probeProvider ? "true" : "false";
                using var warmReq = CreateRequest(HttpMethod.Get, $"/api/v1/warmup?probe_provider={probeFlag}");
                using var warmResp = await SharedClient.SendAsync(warmReq, ct);
                if (warmResp.IsSuccessStatusCode)
                {
                    var warmRaw = await warmResp.Content.ReadAsStringAsync(ct);
                    using var wDoc = JsonDocument.Parse(warmRaw);
                    var wr = wDoc.RootElement;
                    if (wr.TryGetProperty("rag_chunks_loaded", out var rc) && rc.TryGetInt32(out var rcc))
                        result.RagChunksLoaded = rcc;
                    if (wr.TryGetProperty("failover_enabled", out var fe) && (fe.ValueKind == JsonValueKind.True || fe.ValueKind == JsonValueKind.False))
                        result.FailoverEnabled = fe.GetBoolean();
                    if (wr.TryGetProperty("active_provider_key", out var ap) && ap.ValueKind == JsonValueKind.String)
                        result.ActiveProviderKey = ap.GetString();
                    if (wr.TryGetProperty("active_model_name", out var am) && am.ValueKind == JsonValueKind.String)
                        result.ActiveModelName = am.GetString();
                    if (wr.TryGetProperty("probe_reply", out var pr) && pr.ValueKind == JsonValueKind.String)
                        result.ProbeReply = pr.GetString();
                    if (wr.TryGetProperty("fallback_notice", out var fn) && fn.ValueKind == JsonValueKind.String)
                        result.FallbackNotice = fn.GetString();
                    result.Message = probeProvider
                        ? $"TRAMSAI awake & AI probe answered via {result.ActiveProviderKey ?? "provider"}."
                        : "TRAMSAI awake & internal warmup verified.";
                }
                else if ((int)warmResp.StatusCode == 404)
                {
                    result.Message = "TRAMSAI /health is awake (redeploy TRAMSAI for /api/v1/warmup probe).";
                }
                else
                {
                    var detail = await ExtractFastApiDetailAsync(warmResp, ct);
                    result.Status = "Degraded";
                    result.Message = detail ?? $"TRAMSAI warmup returned HTTP {(int)warmResp.StatusCode}.";
                }
            }
            else
            {
                result.Message = "TRAMSAI /health is awake.";
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            result.IsReachable = false;
            result.Status = "Unreachable";
            result.Message = ex is TaskCanceledException
                ? "TRAMSAI wake-up request timed out (container may still be cold-starting)."
                : $"TRAMSAI wake-up error: {ex.Message}";
        }

        sw.Stop();
        result.LatencyMs = (int)sw.ElapsedMilliseconds;
        return result;
    }

    private string GetSanitizedBaseUrl() =>
        Uri.TryCreate(_baseUrl, UriKind.Absolute, out var uri)
            ? $"{uri.Scheme}://{uri.Authority}"
            : _baseUrl;

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativePath)
    {
        var msg = new HttpRequestMessage(method, $"{_baseUrl}{relativePath}");
        if (!string.IsNullOrWhiteSpace(_internalKey))
        {
            msg.Headers.TryAddWithoutValidation("X-Internal-Service-Token", _internalKey);
        }
        return msg;
    }

    private static async Task<string?> ExtractFastApiDetailAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try
        {
            var raw = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.TryGetProperty("detail", out var detail))
                return detail.GetString();
        }
        catch
        {
            // Ignore malformed non-JSON upstream error body
        }
        return null;
    }
}
