using System.Text.Json.Serialization;

namespace TRAMSAPI.Application.DTOs.AI;

public class AiEngineAssetEnrichRequestDto
{
    [JsonPropertyName("asset_kind")]
    public string AssetKind { get; set; } = "auto";

    [JsonPropertyName("query")]
    public string? Query { get; set; }

    [JsonPropertyName("vehicle_number")]
    public string? VehicleNumber { get; set; }

    [JsonPropertyName("plate_color")]
    public string? PlateColor { get; set; }

    [JsonPropertyName("brand_name")]
    public string? BrandName { get; set; }

    [JsonPropertyName("model_name")]
    public string? ModelName { get; set; }

    [JsonPropertyName("vehicle_category_name")]
    public string? VehicleCategoryName { get; set; }

    [JsonPropertyName("vehicle_type_name")]
    public string? VehicleTypeName { get; set; }

    [JsonPropertyName("fuel_name")]
    public string? FuelName { get; set; }

    [JsonPropertyName("implement_category")]
    public string? ImplementCategory { get; set; }

    [JsonPropertyName("implement_name")]
    public string? ImplementName { get; set; }

    [JsonPropertyName("preferred_provider")]
    public string? PreferredProvider { get; set; }

    [JsonPropertyName("use_multi_ai")]
    public bool UseMultiAi { get; set; } = true;
}

public class AiEngineAssetEnrichResponseDto
{
    [JsonPropertyName("asset_kind")]
    public string AssetKind { get; set; } = "vehicle";

    [JsonPropertyName("vehicle_number")]
    public string? VehicleNumber { get; set; }

    [JsonPropertyName("rto_state")]
    public string? RtoState { get; set; }

    [JsonPropertyName("rto_office")]
    public string? RtoOffice { get; set; }

    [JsonPropertyName("plate_color")]
    public string? PlateColor { get; set; }

    [JsonPropertyName("plate_series_type")]
    public string? PlateSeriesType { get; set; }

    [JsonPropertyName("brand_name")]
    public string? BrandName { get; set; }

    [JsonPropertyName("model_name")]
    public string? ModelName { get; set; }

    [JsonPropertyName("vehicle_category_name")]
    public string? VehicleCategoryName { get; set; }

    [JsonPropertyName("vehicle_type_name")]
    public string? VehicleTypeName { get; set; }

    [JsonPropertyName("fuel_type_name")]
    public string? FuelTypeName { get; set; }

    [JsonPropertyName("fuel_signals")]
    public List<string> FuelSignals { get; set; } = new();

    [JsonPropertyName("supports_implements")]
    public bool? SupportsImplements { get; set; }

    [JsonPropertyName("recommended_top_speed")]
    public decimal? RecommendedTopSpeed { get; set; }

    [JsonPropertyName("manufacturing_year_hint")]
    public int? ManufacturingYearHint { get; set; }

    [JsonPropertyName("ownership_type_hint")]
    public string? OwnershipTypeHint { get; set; }

    [JsonPropertyName("typical_power_or_capacity")]
    public string? TypicalPowerOrCapacity { get; set; }

    [JsonPropertyName("service_interval_hint")]
    public string? ServiceIntervalHint { get; set; }

    [JsonPropertyName("implement_category")]
    public string? ImplementCategory { get; set; }

    [JsonPropertyName("implement_name")]
    public string? ImplementName { get; set; }

    [JsonPropertyName("compatible_vehicle_type")]
    public string? CompatibleVehicleType { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    [JsonPropertyName("contributing_providers")]
    public List<string> ContributingProviders { get; set; } = new();

    [JsonPropertyName("consensus_notes")]
    public List<string> ConsensusNotes { get; set; } = new();

    [JsonPropertyName("missing_fields")]
    public List<string> MissingFields { get; set; } = new();

    [JsonPropertyName("suggested_prompts")]
    public List<string> SuggestedPrompts { get; set; } = new();

    [JsonPropertyName("catalog_image_url")]
    public string? CatalogImageUrl { get; set; }

    [JsonPropertyName("catalog_image_candidates")]
    public List<string> CatalogImageCandidates { get; set; } = new();

    [JsonPropertyName("catalog_with_vehicle_candidates")]
    public List<string> CatalogWithVehicleCandidates { get; set; } = new();

    [JsonPropertyName("vin_decoded")]
    public Dictionary<string, string>? VinDecoded { get; set; }

    [JsonPropertyName("knowledge_summary")]
    public string? KnowledgeSummary { get; set; }

    [JsonPropertyName("fallback_notice")]
    public string? FallbackNotice { get; set; }

    [JsonPropertyName("usage")]
    public AiEngineUsageDto Usage { get; set; } = new();
}

public class AiAssetEnrichRequestDto
{
    public string AssetKind { get; set; } = "auto";
    public string? Query { get; set; }
    public string? VehicleNumber { get; set; }
    public string? PlateColor { get; set; }
    public string? BrandName { get; set; }
    public string? ModelName { get; set; }
    public string? VehicleCategoryName { get; set; }
    public string? VehicleTypeName { get; set; }
    public string? FuelName { get; set; }
    public string? ImplementCategory { get; set; }
    public string? ImplementName { get; set; }
    public string? PreferredProvider { get; set; }
    public bool UseMultiAi { get; set; } = true;
}

public class AiAssetEnrichResponseDto
{
    public string AssetKind { get; set; } = "vehicle";
    public string? VehicleNumber { get; set; }
    public string? RtoState { get; set; }
    public string? RtoOffice { get; set; }
    public string? PlateColor { get; set; }
    public string? PlateSeriesType { get; set; }
    public string? BrandName { get; set; }
    public long? MatchedVehicleBrandId { get; set; }
    public string? ModelName { get; set; }
    public string? VehicleCategoryName { get; set; }
    public long? MatchedVehicleCategoryId { get; set; }
    public string? VehicleTypeName { get; set; }
    public long? MatchedVehicleTypeId { get; set; }
    public string? FuelTypeName { get; set; }
    public long? MatchedFuelTypeId { get; set; }
    public List<string> FuelSignals { get; set; } = new();
    public bool? SupportsImplements { get; set; }
    public decimal? RecommendedTopSpeed { get; set; }
    public int? ManufacturingYearHint { get; set; }
    public string? OwnershipTypeHint { get; set; }
    public string? TypicalPowerOrCapacity { get; set; }
    public string? ServiceIntervalHint { get; set; }
    public string? ImplementCategory { get; set; }
    public long? MatchedImplementationMasterId { get; set; }
    public string? ImplementName { get; set; }
    public string? CompatibleVehicleType { get; set; }
    public string? Description { get; set; }
    public double Confidence { get; set; }
    public List<string> ContributingProviders { get; set; } = new();
    public List<string> ConsensusNotes { get; set; } = new();
    public List<string> MissingFields { get; set; } = new();
    public List<string> SuggestedPrompts { get; set; } = new();
    public string? CatalogImageUrl { get; set; }
    public List<string> CatalogImageCandidates { get; set; } = new();
    public List<string> CatalogWithVehicleCandidates { get; set; } = new();
    public Dictionary<string, string>? VinDecoded { get; set; }
    public string? KnowledgeSummary { get; set; }
    public long? ExistingVehicleId { get; set; }
    public string? ExistingVehicleSummary { get; set; }
    public string? FallbackNotice { get; set; }
}
