using System.Globalization;
using Microsoft.Extensions.Configuration;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public partial class AiMeterService : IAiMeterService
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

    public Task<ServiceResult<AiMeterAnalyzeResponseDto>> AnalyzeMeterAsync(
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
        CancellationToken ct = default) =>
        AnalyzeMetersAsync(
            tenantId,
            userId,
            isSystemUser,
            jwtRoles,
            new[] { file },
            expectedKind,
            vehicleHint,
            preferredProvider,
            language,
            conversationId,
            ct);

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
                Title = "Asset & Photo Review",
                Language = "en",
                ProviderKey = "gemini",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }, ct);
            conversationId = conv.ConversationId;
        }

        var chosenMediaId = request.SelectedMediaAssetId ?? request.MediaAssetId;

        var normalizedAction = request.TargetAction.Trim().ToLowerInvariant();
        if (request.BatchImplements is { Count: > 0 } && (normalizedAction == "create_implement" || normalizedAction == "create_implements_batch"))
        {
            normalizedAction = "create_implements_batch";
        }

        Dictionary<string, object?> args = normalizedAction switch
        {
            "create_vehicle" => new Dictionary<string, object?>
            {
                ["vehicleNumber"] = request.VehicleNumber,
                ["categoryName"] = request.VehicleCategoryName,
                ["typeName"] = request.VehicleTypeName,
                ["brandName"] = request.BrandName,
                ["modelName"] = request.ModelName,
                ["fuelName"] = request.FuelName,
                ["currentKilometers"] = request.ReadingValue,
                ["topSpeed"] = request.TopSpeed,
                ["manufacturingYear"] = request.ManufacturingYear,
                ["supportsImplements"] = request.SupportsImplements,
                ["ownershipType"] = request.OwnershipType ?? "Own",
                ["vehicleStatus"] = request.VehicleStatus ?? "Active",
                ["imageMediaAssetId"] = chosenMediaId,
                ["imageSelectionMode"] = request.ImageSelectionMode ?? "catalog",
                ["imageUrl"] = request.ImageUrl,
                ["description"] = request.Notes
            },
            "create_implement" => new Dictionary<string, object?>
            {
                ["implementCategory"] = request.ImplementCategory,
                ["implementName"] = request.ImplementName,
                ["compatibleVehicleType"] = request.CompatibleVehicleType ?? request.VehicleTypeName ?? "Tractor",
                ["ownershipType"] = request.OwnershipType ?? "Own",
                ["status"] = request.VehicleStatus ?? "Active",
                ["count"] = Math.Clamp(request.Count ?? 1, 1, 20),
                ["imageMediaAssetId"] = chosenMediaId,
                ["imageSelectionMode"] = request.ImageSelectionMode ?? "catalog",
                ["imageUrl"] = request.ImageUrl,
                ["description"] = request.Notes
            },
            "create_implements_batch" => new Dictionary<string, object?>
            {
                ["items"] = (request.BatchImplements ?? new List<AiImplementBatchItemRequestDto>())
                    .Select(i => new Dictionary<string, object?>
                    {
                        ["implementCategory"] = i.ImplementCategory,
                        ["implementName"] = i.ImplementName,
                        ["compatibleVehicleType"] = i.CompatibleVehicleType ?? "Tractor",
                        ["ownershipType"] = i.OwnershipType ?? "Own",
                        ["status"] = i.VehicleStatus ?? "Active",
                        ["count"] = Math.Clamp(i.Count, 1, 20),
                        ["imageMediaAssetId"] = i.SelectedMediaAssetId,
                        ["imageSelectionMode"] = i.ImageSelectionMode ?? "original",
                        ["imageUrl"] = i.ImageUrl,
                        ["description"] = i.Notes
                    }).ToList()
            },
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

        var preview = await _writePreview.PrepareWriteProposalAsync(perms, conversationId, normalizedAction, args, ct);
        if (preview.IsPermissionDenied)
            return ServiceResult<AiActionProposalDto>.Forbidden(preview.ErrorMessage ?? "Permission denied.");
        if (!preview.Succeeded || preview.Proposal == null)
            return ServiceResult<AiActionProposalDto>.BadRequest(preview.ErrorMessage ?? "Could not prepare save preview.");

        await _aiRepo.AddMessageAsync(new AiMessage
        {
            ConversationId = conversationId,
            TenantId = tenantId,
            UserId = userId,
            Role = "assistant",
            Content = $"Prepared review: {preview.Proposal.Summary}",
            Language = "en",
            CreatedAt = DateTime.UtcNow
        }, ct);

        return ServiceResult<AiActionProposalDto>.Ok(preview.Proposal);
    }
}
