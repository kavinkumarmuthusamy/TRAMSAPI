using System.Text.Json.Serialization;

namespace TRAMSAPI.Application.DTOs.AI;

public class AiOpenDataSourceItemDto
{
    [JsonPropertyName("source_id")]
    public string SourceId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("auth")]
    public string Auth { get; set; } = string.Empty;

    [JsonPropertyName("benefit")]
    public string Benefit { get; set; } = string.Empty;

    [JsonPropertyName("example_prompt")]
    public string ExamplePrompt { get; set; } = string.Empty;
}

public class AiOpenDataLookupRequestDto
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "weather";

    [JsonPropertyName("query")]
    public string Query { get; set; } = string.Empty;

    [JsonPropertyName("origin")]
    public string? Origin { get; set; }

    [JsonPropertyName("destination")]
    public string? Destination { get; set; }

    [JsonPropertyName("mileage_kmpl")]
    public decimal? MileageKmpl { get; set; }

    [JsonPropertyName("fuel_price_inr")]
    public decimal? FuelPriceInr { get; set; }

    [JsonPropertyName("amount")]
    public decimal? Amount { get; set; }

    [JsonPropertyName("from_currency")]
    public string? FromCurrency { get; set; }

    [JsonPropertyName("to_currency")]
    public string? ToCurrency { get; set; }

    [JsonPropertyName("year")]
    public int? Year { get; set; }

    [JsonPropertyName("country_code")]
    public string CountryCode { get; set; } = "IN";
}

public class AiOpenDataLookupResponseDto
{
    [JsonPropertyName("found")]
    public bool Found { get; set; }

    [JsonPropertyName("source_id")]
    public string SourceId { get; set; } = string.Empty;

    [JsonPropertyName("source_name")]
    public string SourceName { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("data")]
    public Dictionary<string, object?> Data { get; set; } = new();

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}
