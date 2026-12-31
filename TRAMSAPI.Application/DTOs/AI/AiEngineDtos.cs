using System.Text.Json.Serialization;

namespace TRAMSAPI.Application.DTOs.AI;

public class AiEngineToolDefinitionDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("is_write")]
    public bool IsWrite { get; set; }

    [JsonPropertyName("is_destructive")]
    public bool IsDestructive { get; set; }

    [JsonPropertyName("menu_key")]
    public string MenuKey { get; set; } = string.Empty;

    [JsonPropertyName("required_action")]
    public string RequiredAction { get; set; } = string.Empty;

    [JsonPropertyName("parameters_schema")]
    public Dictionary<string, object> ParametersSchema { get; set; } = new();
}

public class AiEngineHistoryTurnDto
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "user";

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;
}

public class AiEngineToolCallDto
{
    [JsonPropertyName("call_id")]
    public string CallId { get; set; } = string.Empty;

    [JsonPropertyName("tool_name")]
    public string ToolName { get; set; } = string.Empty;

    [JsonPropertyName("arguments")]
    public Dictionary<string, object?> Arguments { get; set; } = new();
}

public class AiEngineToolOutputDto
{
    [JsonPropertyName("call_id")]
    public string CallId { get; set; } = string.Empty;

    [JsonPropertyName("tool_name")]
    public string ToolName { get; set; } = string.Empty;

    [JsonPropertyName("succeeded")]
    public bool Succeeded { get; set; } = true;

    [JsonPropertyName("output_json")]
    public string OutputJson { get; set; } = "{}";
}

public class AiEngineMediaContextDto
{
    [JsonPropertyName("media_asset_id")]
    public long? MediaAssetId { get; set; }

    [JsonPropertyName("asset_kind")]
    public string AssetKind { get; set; } = "meter_photo";

    [JsonPropertyName("extracted_summary")]
    public string ExtractedSummary { get; set; } = string.Empty;

    [JsonPropertyName("raw_ocr_text")]
    public string RawOcrText { get; set; } = string.Empty;

    [JsonPropertyName("injection_detected")]
    public bool InjectionDetected { get; set; }
}

public class AiEngineFeedbackHintDto
{
    [JsonPropertyName("prompt_example")]
    public string PromptExample { get; set; } = string.Empty;

    [JsonPropertyName("corrected_guidance")]
    public string CorrectedGuidance { get; set; } = string.Empty;
}

public class AiEngineChatTurnRequestDto
{
    [JsonPropertyName("company_name")]
    public string CompanyName { get; set; } = string.Empty;

    [JsonPropertyName("user_display_name")]
    public string UserDisplayName { get; set; } = string.Empty;

    [JsonPropertyName("user_roles")]
    public List<string> UserRoles { get; set; } = new();

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("language")]
    public string Language { get; set; } = "auto";

    [JsonPropertyName("preferred_provider")]
    public string? PreferredProvider { get; set; }

    [JsonPropertyName("reference_date")]
    public string ReferenceDate { get; set; } = string.Empty;

    [JsonPropertyName("permitted_tools")]
    public List<AiEngineToolDefinitionDto> PermittedTools { get; set; } = new();

    [JsonPropertyName("denied_capabilities")]
    public List<string> DeniedCapabilities { get; set; } = new();

    [JsonPropertyName("history")]
    public List<AiEngineHistoryTurnDto> History { get; set; } = new();

    [JsonPropertyName("tool_round_outputs")]
    public List<AiEngineToolOutputDto> ToolRoundOutputs { get; set; } = new();

    [JsonPropertyName("media_context")]
    public AiEngineMediaContextDto? MediaContext { get; set; }

    [JsonPropertyName("approved_feedback_hints")]
    public List<AiEngineFeedbackHintDto> ApprovedFeedbackHints { get; set; } = new();

    [JsonPropertyName("use_rag")]
    public bool UseRag { get; set; } = true;

    [JsonPropertyName("allow_failover")]
    public bool? AllowFailover { get; set; }
}

public class AiEngineUsageDto
{
    [JsonPropertyName("provider_key")]
    public string ProviderKey { get; set; } = string.Empty;

    [JsonPropertyName("model_name")]
    public string ModelName { get; set; } = string.Empty;

    [JsonPropertyName("prompt_tokens")]
    public int PromptTokens { get; set; }

    [JsonPropertyName("completion_tokens")]
    public int CompletionTokens { get; set; }

    [JsonPropertyName("total_tokens")]
    public int TotalTokens { get; set; }

    [JsonPropertyName("estimated_cost_usd")]
    public decimal EstimatedCostUsd { get; set; }

    [JsonPropertyName("latency_ms")]
    public int LatencyMs { get; set; }
}

public class AiEngineChatTurnResponseDto
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "final_answer";

    [JsonPropertyName("reply")]
    public string Reply { get; set; } = string.Empty;

    [JsonPropertyName("detected_language")]
    public string DetectedLanguage { get; set; } = "en";

    [JsonPropertyName("normalized_query_hint")]
    public string NormalizedQueryHint { get; set; } = string.Empty;

    [JsonPropertyName("tool_calls")]
    public List<AiEngineToolCallDto> ToolCalls { get; set; } = new();

    [JsonPropertyName("clarification_options")]
    public List<AiEngineClarificationItemDto> ClarificationOptions { get; set; } = new();

    [JsonPropertyName("citations")]
    public List<AiEngineRagCitationItemDto> Citations { get; set; } = new();

    [JsonPropertyName("usage")]
    public AiEngineUsageDto Usage { get; set; } = new();

    [JsonPropertyName("injection_warning")]
    public string? InjectionWarning { get; set; }

    [JsonPropertyName("fallback_notice")]
    public string? FallbackNotice { get; set; }
}

public class AiEngineClarificationItemDto
{
    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("value")]
    public string Value { get; set; } = string.Empty;

    [JsonPropertyName("metadata")]
    public Dictionary<string, object?> Metadata { get; set; } = new();
}

public class AiEngineRagCitationItemDto
{
    [JsonPropertyName("source_file")]
    public string SourceFile { get; set; } = string.Empty;

    [JsonPropertyName("section")]
    public string Section { get; set; } = string.Empty;

    [JsonPropertyName("snippet")]
    public string Snippet { get; set; } = string.Empty;

    [JsonPropertyName("score")]
    public double Score { get; set; }
}

public class AiEngineInputImageDto
{
    [JsonPropertyName("mime_type")]
    public string MimeType { get; set; } = "image/jpeg";

    [JsonPropertyName("image_base64")]
    public string ImageBase64 { get; set; } = string.Empty;
}

public class AiEngineMeterRequestDto
{
    [JsonPropertyName("preferred_provider")]
    public string? PreferredProvider { get; set; }

    [JsonPropertyName("expected_kind")]
    public string ExpectedKind { get; set; } = "auto";

    [JsonPropertyName("language")]
    public string Language { get; set; } = "en";

    [JsonPropertyName("vehicle_hint")]
    public string? VehicleHint { get; set; }

    [JsonPropertyName("mime_type")]
    public string MimeType { get; set; } = "image/jpeg";

    [JsonPropertyName("image_base64")]
    public string ImageBase64 { get; set; } = string.Empty;

    [JsonPropertyName("images")]
    public List<AiEngineInputImageDto> Images { get; set; } = new();

    [JsonPropertyName("raw_ocr_text")]
    public string? RawOcrText { get; set; }

    [JsonPropertyName("generate_studio_image")]
    public bool GenerateStudioImage { get; set; } = false;

    [JsonPropertyName("allow_failover")]
    public bool? AllowFailover { get; set; }
}

public class AiEngineMeterResponseDto
{
    [JsonPropertyName("meter_type")]
    public string MeterType { get; set; } = "unknown";

    [JsonPropertyName("detected_asset_kind")]
    public string? DetectedAssetKind { get; set; }

    [JsonPropertyName("document_title")]
    public string? DocumentTitle { get; set; }

    [JsonPropertyName("reading_value")]
    public decimal? ReadingValue { get; set; }

    [JsonPropertyName("unit")]
    public string? Unit { get; set; }

    [JsonPropertyName("confidence")]
    public double Confidence { get; set; }

    [JsonPropertyName("vehicle_hint")]
    public string? VehicleHint { get; set; }

    [JsonPropertyName("vehicle_category_hint")]
    public string? VehicleCategoryHint { get; set; }

    [JsonPropertyName("vehicle_type_hint")]
    public string? VehicleTypeHint { get; set; }

    [JsonPropertyName("brand_hint")]
    public string? BrandHint { get; set; }

    [JsonPropertyName("model_hint")]
    public string? ModelHint { get; set; }

    [JsonPropertyName("fuel_type_hint")]
    public string? FuelTypeHint { get; set; }

    [JsonPropertyName("plate_color")]
    public string? PlateColor { get; set; }

    [JsonPropertyName("rto_state")]
    public string? RtoState { get; set; }

    [JsonPropertyName("rto_office")]
    public string? RtoOffice { get; set; }

    [JsonPropertyName("plate_series_type")]
    public string? PlateSeriesType { get; set; }

    [JsonPropertyName("fuel_signals")]
    public List<string> FuelSignals { get; set; } = new();

    [JsonPropertyName("top_speed_hint")]
    public decimal? TopSpeedHint { get; set; }

    [JsonPropertyName("typical_power_or_capacity")]
    public string? TypicalPowerOrCapacity { get; set; }

    [JsonPropertyName("service_interval_hint")]
    public string? ServiceIntervalHint { get; set; }

    [JsonPropertyName("contributing_providers")]
    public List<string> ContributingProviders { get; set; } = new();

    [JsonPropertyName("supports_implements_hint")]
    public bool? SupportsImplementsHint { get; set; }

    [JsonPropertyName("ownership_type_hint")]
    public string? OwnershipTypeHint { get; set; }

    [JsonPropertyName("manufacturing_year_hint")]
    public int? ManufacturingYearHint { get; set; }

    [JsonPropertyName("implement_category_hint")]
    public string? ImplementCategoryHint { get; set; }

    [JsonPropertyName("implement_name_hint")]
    public string? ImplementNameHint { get; set; }

    [JsonPropertyName("asset_description_hint")]
    public string? AssetDescriptionHint { get; set; }

    [JsonPropertyName("missing_fields")]
    public List<string> MissingFields { get; set; } = new();

    [JsonPropertyName("per_image_notes")]
    public List<string> PerImageNotes { get; set; } = new();

    [JsonPropertyName("primary_image_index")]
    public int PrimaryImageIndex { get; set; }

    [JsonPropertyName("subject_bbox")]
    public List<int>? SubjectBbox { get; set; }

    [JsonPropertyName("studio_image_base64")]
    public string? StudioImageBase64 { get; set; }

    [JsonPropertyName("studio_mime_type")]
    public string? StudioMimeType { get; set; }

    [JsonPropertyName("catalog_image_url")]
    public string? CatalogImageUrl { get; set; }

    [JsonPropertyName("catalog_image_candidates")]
    public List<string> CatalogImageCandidates { get; set; } = new();

    [JsonPropertyName("catalog_with_vehicle_candidates")]
    public List<string> CatalogWithVehicleCandidates { get; set; } = new();

    [JsonPropertyName("detected_items")]
    public List<AiEngineDetectedImplementItemDto> DetectedItems { get; set; } = new();

    [JsonPropertyName("bill_amount")]
    public decimal? BillAmount { get; set; }

    [JsonPropertyName("subtotal_amount")]
    public decimal? SubtotalAmount { get; set; }

    [JsonPropertyName("tax_amount")]
    public decimal? TaxAmount { get; set; }

    [JsonPropertyName("vendor_name")]
    public string? VendorName { get; set; }

    [JsonPropertyName("bill_number")]
    public string? BillNumber { get; set; }

    [JsonPropertyName("bill_date")]
    public string? BillDate { get; set; }

    [JsonPropertyName("payment_mode")]
    public string? PaymentMode { get; set; }

    [JsonPropertyName("category_hint")]
    public string? CategoryHint { get; set; }

    [JsonPropertyName("fuel_liters")]
    public decimal? FuelLiters { get; set; }

    [JsonPropertyName("price_per_liter")]
    public decimal? PricePerLiter { get; set; }

    [JsonPropertyName("maintenance_type_hint")]
    public string? MaintenanceTypeHint { get; set; }

    [JsonPropertyName("next_service_reading")]
    public decimal? NextServiceReading { get; set; }

    [JsonPropertyName("driver_name")]
    public string? DriverName { get; set; }

    [JsonPropertyName("license_no")]
    public string? LicenseNo { get; set; }

    [JsonPropertyName("license_expiry_date")]
    public string? LicenseExpiryDate { get; set; }

    [JsonPropertyName("line_items")]
    public List<string> LineItems { get; set; } = new();

    [JsonPropertyName("detected_text")]
    public string DetectedText { get; set; } = string.Empty;

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    [JsonPropertyName("injection_detected")]
    public bool InjectionDetected { get; set; }

    [JsonPropertyName("requires_review")]
    public bool RequiresReview { get; set; } = true;

    [JsonPropertyName("fallback_notice")]
    public string? FallbackNotice { get; set; }

    [JsonPropertyName("usage")]
    public AiEngineUsageDto Usage { get; set; } = new();
}

public class AiEngineDetectedImplementItemDto
{
    [JsonPropertyName("image_index")]
    public int ImageIndex { get; set; }

    [JsonPropertyName("implement_category")]
    public string? ImplementCategory { get; set; }

    [JsonPropertyName("implement_name")]
    public string? ImplementName { get; set; }

    [JsonPropertyName("compatible_vehicle_type")]
    public string? CompatibleVehicleType { get; set; }

    [JsonPropertyName("ownership_type")]
    public string? OwnershipType { get; set; }

    [JsonPropertyName("description")]
    public string? Description { get; set; }

    [JsonPropertyName("default_count")]
    public int DefaultCount { get; set; } = 1;

    [JsonPropertyName("catalog_image_url")]
    public string? CatalogImageUrl { get; set; }

    [JsonPropertyName("catalog_image_candidates")]
    public List<string> CatalogImageCandidates { get; set; } = new();

    [JsonPropertyName("catalog_with_vehicle_candidates")]
    public List<string> CatalogWithVehicleCandidates { get; set; } = new();
}
