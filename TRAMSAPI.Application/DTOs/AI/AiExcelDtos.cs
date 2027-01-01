using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace TRAMSAPI.Application.DTOs.AI;

public class AiExcelFieldDefDto
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("required")]
    public bool Required { get; set; }

    [JsonPropertyName("data_type")]
    public string DataType { get; set; } = "string";
}

public class AiExcelParsedRowDto
{
    [JsonPropertyName("row_index")]
    public int RowIndex { get; set; }

    [JsonPropertyName("raw")]
    public Dictionary<string, string> Raw { get; set; } = new();

    [JsonPropertyName("mapped")]
    public Dictionary<string, object?> Mapped { get; set; } = new();

    [JsonPropertyName("is_valid")]
    public bool IsValid { get; set; } = true;

    [JsonPropertyName("errors")]
    public List<string> Errors { get; set; } = new();
}

public class AiEngineExcelAnalyzeRequestDto
{
    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("file_base64")]
    public string FileBase64 { get; set; } = string.Empty;

    [JsonPropertyName("raw_text")]
    public string? RawText { get; set; }

    [JsonPropertyName("sheet_name")]
    public string? SheetName { get; set; }

    [JsonPropertyName("target_module")]
    public string? TargetModule { get; set; }

    [JsonPropertyName("column_mapping")]
    public Dictionary<string, string>? ColumnMapping { get; set; }
}

public class AiExcelAnalyzeResponseDto
{
    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("sheets")]
    public List<string> Sheets { get; set; } = new();

    [JsonPropertyName("selected_sheet")]
    public string SelectedSheet { get; set; } = string.Empty;

    [JsonPropertyName("columns")]
    public List<string> Columns { get; set; } = new();

    [JsonPropertyName("detected_module")]
    public string DetectedModule { get; set; } = "expenses";

    [JsonPropertyName("module_label")]
    public string ModuleLabel { get; set; } = "Expenses";

    [JsonPropertyName("required_menu_key")]
    public string RequiredMenuKey { get; set; } = "expenses";

    [JsonPropertyName("module_confidence")]
    public double ModuleConfidence { get; set; }

    [JsonPropertyName("column_mapping")]
    public Dictionary<string, string> ColumnMapping { get; set; } = new();

    [JsonPropertyName("available_fields")]
    public List<AiExcelFieldDefDto> AvailableFields { get; set; } = new();

    [JsonPropertyName("rows")]
    public List<AiExcelParsedRowDto> Rows { get; set; } = new();

    [JsonPropertyName("total_rows")]
    public int TotalRows { get; set; }

    [JsonPropertyName("valid_rows")]
    public int ValidRows { get; set; }

    [JsonPropertyName("invalid_rows")]
    public int InvalidRows { get; set; }

    [JsonPropertyName("max_confirm_batch")]
    public int MaxConfirmBatch { get; set; } = 50;

    [JsonPropertyName("injection_detected")]
    public bool InjectionDetected { get; set; }

    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = new();

    public bool CanImportModule { get; set; } = true;
}

public class AiExcelPrepareImportRequestDto
{
    public long? ConversationId { get; set; }

    [Required, MaxLength(200)]
    public string FileName { get; set; } = "upload.xlsx";

    [MaxLength(120)]
    public string? SheetName { get; set; }

    [Required, MaxLength(40)]
    public string TargetModule { get; set; } = "expenses";

    [Required]
    public List<Dictionary<string, object?>> Rows { get; set; } = new();
}
