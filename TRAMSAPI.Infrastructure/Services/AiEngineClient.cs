using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TRAMSAPI.Application.Common.Exceptions;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Infrastructure.Services;

public class AiEngineClient : IAiEngineClient
{
    private static readonly HttpClient SharedClient = new() { Timeout = TimeSpan.FromSeconds(75) };
    private readonly string _baseUrl;
    private readonly string _internalKey;

    public AiEngineClient(IConfiguration configuration)
    {
        var configuredUrl = Environment.GetEnvironmentVariable("TRAMSAI_URL")
                            ?? configuration["AiSettings:ServiceUrl"]
                            ?? "http://127.0.0.1:8000";
        _baseUrl = configuredUrl.TrimEnd('/');
        _internalKey = Environment.GetEnvironmentVariable("TRAMSAI_INTERNAL_KEY")
                       ?? configuration["AiSettings:InternalApiKey"]
                       ?? string.Empty;
    }

    public async Task<IReadOnlyList<AiProviderInfoDto>> GetProvidersAsync(CancellationToken ct = default)
    {
        using var req = CreateRequest(HttpMethod.Get, "/api/v1/providers");
        using var resp = await SharedClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new BadGatewayException($"TRAMSAI providers endpoint failed with status {(int)resp.StatusCode}.");

        var items = await resp.Content.ReadFromJsonAsync<List<AiProviderInfoDto>>(cancellationToken: ct);
        return items ?? new List<AiProviderInfoDto>();
    }

    public async Task<AiEngineChatTurnResponseDto> RunChatTurnAsync(
        AiEngineChatTurnRequestDto request,
        CancellationToken ct = default)
    {
        using var req = CreateRequest(HttpMethod.Post, "/api/v1/chat/turn");
        req.Content = JsonContent.Create(request);

        using var resp = await SharedClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var errDetail = await ExtractFastApiDetailAsync(resp, ct);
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
        using var req = CreateRequest(HttpMethod.Post, "/api/v1/ocr/meter");
        req.Content = JsonContent.Create(request);

        using var resp = await SharedClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var errDetail = await ExtractFastApiDetailAsync(resp, ct);
            if ((int)resp.StatusCode == 400)
                throw new BadRequestException(errDetail ?? "Invalid image payload for meter analysis.");
            if ((int)resp.StatusCode == 503)
                throw new ServiceUnavailableException(errDetail ?? "Configured Vision AI provider is unavailable.");
            throw new BadGatewayException(errDetail ?? $"AI vision extraction failed with status {(int)resp.StatusCode}.");
        }

        var body = await resp.Content.ReadFromJsonAsync<AiEngineMeterResponseDto>(cancellationToken: ct);
        return body ?? throw new BadGatewayException("Empty meter extraction response from TRAMSAI.");
    }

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
