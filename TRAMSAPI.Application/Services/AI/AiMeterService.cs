using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class AiMeterService : IAiMeterService
{
    private readonly IAiRepository _aiRepo;
    private readonly IAiPermissionChecker _permChecker;
    private readonly ICloudinaryService _cloudinary;
    private readonly IVehicleService _vehicleService;
    private readonly IAiEngineClient _engineClient;
    private readonly IAiWritePreviewService _writePreview;
    private readonly int _retentionDays;

    public AiMeterService(
        IAiRepository aiRepo,
        IAiPermissionChecker permChecker,
        ICloudinaryService cloudinary,
        IVehicleService vehicleService,
        IAiEngineClient engineClient,
        IAiWritePreviewService writePreview,
        IConfiguration configuration)
    {
        _aiRepo = aiRepo;
        _permChecker = permChecker;
        _cloudinary = cloudinary;
        _vehicleService = vehicleService;
        _engineClient = engineClient;
        _writePreview = writePreview;
        _retentionDays = int.TryParse(configuration["AiSettings:RetentionDays"], out var d) && d > 0 ? d : 90;
    }

    public async Task<ServiceResult<AiMeterAnalyzeResponseDto>> AnalyzeMeterAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        FileUploadInput file,
        string expectedKind,
        string? vehicleHint,
        string? preferredProvider,
        string language,
        long? conversationId,
        CancellationToken ct = default)
    {
        var perms = await _permChecker.GetLivePermissionsAsync(tenantId, userId, isSystemUser, jwtRoles, ct);
        if (perms == null)
            return ServiceResult<AiMeterAnalyzeResponseDto>.Unauthorized("Account or organization is inactive.");

        if (file.Length <= 0)
            return ServiceResult<AiMeterAnalyzeResponseDto>.BadRequest("Please upload a valid photo.");

        // Read into memory buffer once and execute Cloudinary upload + Python OCR in parallel (never stored as base64 in DB)
        using var ms = new MemoryStream();
        await file.Stream.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();

        using var uploadStream = new MemoryStream(bytes, writable: false);
        var uploadTask = _cloudinary.UploadAsync(
            uploadStream,
            file.FileName,
            file.ContentType,
            bytes.LongLength,
            tenantId,
            "ai-uploads",
            isPrivate: true,
            cancellationToken: ct);

        var extractTask = _engineClient.ExtractMeterAsync(new AiEngineMeterRequestDto
        {
            PreferredProvider = preferredProvider,
            ExpectedKind = expectedKind,
            Language = language,
            VehicleHint = vehicleHint,
            MimeType = file.ContentType,
            ImageBase64 = Convert.ToBase64String(bytes),
            AllowFailover = true
        }, ct);

        await Task.WhenAll(uploadTask, extractTask);
        var uploadRes = uploadTask.Result;
        var engineRes = extractTask.Result;

        var assetKind = string.Equals(expectedKind, "expense_bill", StringComparison.OrdinalIgnoreCase)
            ? AiMediaAssetKind.ExpenseBill
            : AiMediaAssetKind.MeterPhoto;

        long? matchedVehicleId = null;
        string? matchedVehicleNumber = null;
        decimal? currentKm = null;

        var lookupHint = !string.IsNullOrWhiteSpace(engineRes.VehicleHint) ? engineRes.VehicleHint : vehicleHint;
        if (!string.IsNullOrWhiteSpace(lookupHint) && perms.HasPermission("vehicles", "View"))
        {
            var found = await _vehicleService.GetAllAsync(tenantId, new PaginationFilterDto
            {
                TenantId = tenantId,
                PageNumber = 1,
                PageSize = 100
            });
            var hintNorm = new string(lookupHint.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            var matchedVehicles = (found.Data?.Items ?? Array.Empty<DTOs.VehicleResponseDto>())
                .Where(v =>
                {
                    var vn = new string(v.VehicleNumber.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
                    return string.Equals(vn, hintNorm, StringComparison.Ordinal)
                           || (hintNorm.Length >= 4 && vn.Contains(hintNorm, StringComparison.Ordinal));
                })
                .ToList();
            if (matchedVehicles.Count == 1)
            {
                matchedVehicleId = matchedVehicles[0].VehicleId;
                matchedVehicleNumber = matchedVehicles[0].VehicleNumber;
                currentKm = matchedVehicles[0].CurrentKilometers;
            }
        }

        var extractionSummary = JsonSerializer.Serialize(new
        {
            engineRes.MeterType,
            engineRes.DocumentTitle,
            engineRes.ReadingValue,
            engineRes.Unit,
            engineRes.Confidence,
            MatchedVehicleId = matchedVehicleId,
            MatchedVehicleNumber = matchedVehicleNumber,
            engineRes.BillAmount,
            engineRes.SubtotalAmount,
            engineRes.TaxAmount,
            engineRes.VendorName,
            engineRes.BillNumber,
            engineRes.BillDate,
            engineRes.PaymentMode,
            engineRes.CategoryHint,
            engineRes.FuelLiters,
            engineRes.PricePerLiter,
            engineRes.MaintenanceTypeHint,
            engineRes.NextServiceReading,
            engineRes.DriverName,
            engineRes.LicenseNo,
            engineRes.LicenseExpiryDate,
            engineRes.LineItems
        });

        // Persist media asset once with ExtractionJson already attached (saves an extra DB round-trip)
        var media = await _aiRepo.AddMediaAssetAsync(new AiMediaAsset
        {
            TenantId = tenantId,
            UserId = userId,
            ConversationId = conversationId,
            AssetKind = assetKind,
            StorageUrl = uploadRes.Url,
            PublicId = uploadRes.PublicId,
            FileName = file.FileName,
            ContentType = file.ContentType,
            FileSizeBytes = bytes.LongLength,
            ExtractionJson = extractionSummary.Length > 2000 ? extractionSummary[..2000] : extractionSummary,
            InjectionDetected = engineRes.InjectionDetected,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(_retentionDays)
        }, ct);

        await _aiRepo.AddUsageLogAsync(new AiUsageLog
        {
            TenantId = tenantId,
            UserId = userId,
            ConversationId = conversationId,
            Purpose = assetKind == AiMediaAssetKind.ExpenseBill ? AiTaskPurpose.DocumentOcr : AiTaskPurpose.MeterOcr,
            ProviderKey = engineRes.Usage.ProviderKey,
            ModelName = engineRes.Usage.ModelName,
            PromptTokens = engineRes.Usage.PromptTokens,
            CompletionTokens = engineRes.Usage.CompletionTokens,
            TotalTokens = engineRes.Usage.TotalTokens,
            EstimatedCostUsd = engineRes.Usage.EstimatedCostUsd,
            LatencyMs = engineRes.Usage.LatencyMs,
            Succeeded = true,
            CreatedAt = DateTime.UtcNow
        }, ct);

        return ServiceResult<AiMeterAnalyzeResponseDto>.Ok(new AiMeterAnalyzeResponseDto
        {
            MediaAssetId = media.MediaAssetId,
            StorageUrl = _cloudinary.GetAccessibleUrl(media.StorageUrl) ?? media.StorageUrl,
            MeterType = engineRes.MeterType,
            DocumentTitle = engineRes.DocumentTitle,
            ReadingValue = engineRes.ReadingValue,
            Unit = engineRes.Unit,
            Confidence = engineRes.Confidence,
            VehicleHint = engineRes.VehicleHint,
            MatchedVehicleId = matchedVehicleId,
            MatchedVehicleNumber = matchedVehicleNumber,
            CurrentVehicleKilometers = currentKm,
            BillAmount = engineRes.BillAmount,
            SubtotalAmount = engineRes.SubtotalAmount,
            TaxAmount = engineRes.TaxAmount,
            VendorName = engineRes.VendorName,
            BillNumber = engineRes.BillNumber,
            BillDate = engineRes.BillDate,
            PaymentMode = engineRes.PaymentMode,
            CategoryHint = engineRes.CategoryHint,
            FuelLiters = engineRes.FuelLiters,
            PricePerLiter = engineRes.PricePerLiter,
            MaintenanceTypeHint = engineRes.MaintenanceTypeHint,
            NextServiceReading = engineRes.NextServiceReading,
            DriverName = engineRes.DriverName,
            LicenseNo = engineRes.LicenseNo,
            LicenseExpiryDate = engineRes.LicenseExpiryDate,
            LineItems = engineRes.LineItems,
            DetectedText = engineRes.DetectedText,
            Warnings = engineRes.Warnings,
            InjectionDetected = engineRes.InjectionDetected,
            RequiresReview = true,
            FallbackNotice = engineRes.FallbackNotice,
            ProviderKey = engineRes.Usage.ProviderKey,
            ModelName = engineRes.Usage.ModelName
        });
    }

    public async Task<ServiceResult<AiActionProposalDto>> PrepareSavePreviewAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        AiMeterPrepareSaveRequestDto request,
        CancellationToken ct = default)
    {
        var perms = await _permChecker.GetLivePermissionsAsync(tenantId, userId, isSystemUser, jwtRoles, ct);
        if (perms == null)
            return ServiceResult<AiActionProposalDto>.Unauthorized("Account or organization is inactive.");

        var conversationId = request.ConversationId ?? 0;
        if (conversationId <= 0)
        {
            var conv = await _aiRepo.CreateConversationAsync(new AiConversation
            {
                TenantId = tenantId,
                UserId = userId,
                Title = "Meter / Bill Photo Review",
                Language = "en",
                ProviderKey = "gemini",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }, ct);
            conversationId = conv.ConversationId;
        }

        Dictionary<string, object?> args = request.TargetAction.Trim().ToLowerInvariant() switch
        {
            "create_expense" => new Dictionary<string, object?>
            {
                ["title"] = request.Title,
                ["categoryName"] = request.CategoryName,
                ["amount"] = request.Amount,
                ["expenseDate"] = request.ExpenseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["paymentMode"] = request.PaymentMode ?? "Cash",
                ["vendorName"] = request.VendorName,
                ["billNumber"] = request.BillNumber,
                ["vehicleId"] = request.VehicleId is > 0 ? request.VehicleId : null,
                ["description"] = request.Notes
            },
            "create_user" => new Dictionary<string, object?>
            {
                ["name"] = request.DriverName,
                ["roleName"] = "Driver",
                ["phoneNo"] = request.PhoneNo,
                ["licenseNo"] = request.LicenseNo,
                ["licenseExpiryDate"] = request.LicenseExpiryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            },
            _ => new Dictionary<string, object?>
            {
                ["vehicleId"] = request.VehicleId,
                ["readingValue"] = request.ReadingValue,
                ["serviceReading"] = request.ReadingValue,
                ["nextServiceReading"] = request.NextServiceReading,
                ["maintenanceTypeId"] = request.MaintenanceTypeId,
                ["serviceDate"] = request.ServiceDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["description"] = request.Notes
            }
        };

        var preview = await _writePreview.PrepareWriteProposalAsync(perms, conversationId, request.TargetAction, args, ct);
        if (preview.IsPermissionDenied)
            return ServiceResult<AiActionProposalDto>.Forbidden(preview.ErrorMessage ?? "Permission denied.");
        if (!preview.Succeeded || preview.Proposal == null)
            return ServiceResult<AiActionProposalDto>.BadRequest(preview.ErrorMessage ?? "Could not prepare meter save preview.");

        return ServiceResult<AiActionProposalDto>.Ok(preview.Proposal);
    }
}
