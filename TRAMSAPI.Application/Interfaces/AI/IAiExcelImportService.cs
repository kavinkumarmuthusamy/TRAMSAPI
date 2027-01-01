using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Uploads;

namespace TRAMSAPI.Application.Interfaces;

public interface IAiExcelImportService
{
    Task<ServiceResult<AiExcelAnalyzeResponseDto>> AnalyzeExcelAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        FileUploadInput? file,
        string? sheetName,
        string? targetModule,
        Dictionary<string, string>? columnMapping,
        string? rawText = null,
        string? fileName = null,
        CancellationToken ct = default);

    Task<ServiceResult<AiActionProposalDto>> PrepareImportPreviewAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        AiExcelPrepareImportRequestDto request,
        CancellationToken ct = default);
}
