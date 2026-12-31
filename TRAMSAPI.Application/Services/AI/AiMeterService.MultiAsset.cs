using System.Globalization;
using System.Text.Json;
using TRAMSAPI.Application.DTOs.AI;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public partial class AiMeterService
{
    public async Task<ServiceResult<AiMeterAnalyzeResponseDto>> AnalyzeMetersAsync(
        long tenantId,
        long userId,
        bool isSystemUser,
        IReadOnlyList<string> jwtRoles,
        IReadOnlyList<FileUploadInput> files,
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

        if (files.Count == 0)
            return ServiceResult<AiMeterAnalyzeResponseDto>.BadRequest("Please upload 1 to 3 valid photos.");
        if (files.Count > 3)
            return ServiceResult<AiMeterAnalyzeResponseDto>.BadRequest("Maximum 3 photos can be analyzed together.");

        var buffers = new List<(FileUploadInput Meta, byte[] Bytes)>(files.Count);
        foreach (var f in files)
        {
            if (f.Length <= 0)
                return ServiceResult<AiMeterAnalyzeResponseDto>.BadRequest("Uploaded photo cannot be empty.");
            using var ms = new MemoryStream();
            await f.Stream.CopyToAsync(ms, ct);
            var bytes = ms.ToArray();
            if (bytes.Length == 0)
                return ServiceResult<AiMeterAnalyzeResponseDto>.BadRequest("Uploaded photo cannot be empty.");
            buffers.Add((f, bytes));
        }

        // Upload all 1..3 originals to Cloudinary + call Python multi-image Vision/Studio engine in parallel
        var uploadTasks = buffers.Select(b =>
        {
            var stream = new MemoryStream(b.Bytes, writable: false);
            return _cloudinary.UploadAsync(
                stream,
                b.Meta.FileName,
                b.Meta.ContentType,
                b.Bytes.LongLength,
                tenantId,
                "ai-uploads",
                isPrivate: true,
                cancellationToken: ct);
        }).ToArray();

        var extractTask = _engineClient.ExtractMeterAsync(new AiEngineMeterRequestDto
        {
            PreferredProvider = preferredProvider,
            ExpectedKind = expectedKind,
            Language = language,
            VehicleHint = vehicleHint,
            MimeType = buffers[0].Meta.ContentType,
            ImageBase64 = Convert.ToBase64String(buffers[0].Bytes),
            Images = buffers.Select(b => new AiEngineInputImageDto
            {
                MimeType = b.Meta.ContentType,
                ImageBase64 = Convert.ToBase64String(b.Bytes)
            }).ToList(),
            GenerateStudioImage = false,
            AllowFailover = true
        }, ct);

        await Task.WhenAll(Task.WhenAll(uploadTasks), extractTask);
        var uploadResults = uploadTasks.Select(t => t.Result).ToList();
        var engineRes = extractTask.Result;

        var primaryIdx = Math.Clamp(engineRes.PrimaryImageIndex, 0, buffers.Count - 1);
        var effectiveKind = (engineRes.DetectedAssetKind ?? engineRes.MeterType ?? expectedKind).Trim().ToLowerInvariant();
        var assetKind = effectiveKind == "expense_bill"
            ? AiMediaAssetKind.ExpenseBill
            : effectiveKind == "driver_license"
                ? AiMediaAssetKind.LicenseDocument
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

        // Upload clean Studio background-removed PNG if Python produced one
        AiMediaAsset? studioMedia = null;
        if (!string.IsNullOrWhiteSpace(engineRes.StudioImageBase64))
        {
            try
            {
                var studioBytes = Convert.FromBase64String(engineRes.StudioImageBase64);
                using var studioStream = new MemoryStream(studioBytes, writable: false);
                var studioUpload = await _cloudinary.UploadAsync(
                    studioStream,
                    "studio-cutout.png",
                    engineRes.StudioMimeType ?? "image/png",
                    studioBytes.LongLength,
                    tenantId,
                    "ai-uploads",
                    isPrivate: true,
                    cancellationToken: ct);

                studioMedia = await _aiRepo.AddMediaAssetAsync(new AiMediaAsset
                {
                    TenantId = tenantId,
                    UserId = userId,
                    ConversationId = conversationId,
                    AssetKind = assetKind,
                    StorageUrl = studioUpload.Url,
                    PublicId = studioUpload.PublicId,
                    FileName = "studio-cutout.png",
                    ContentType = engineRes.StudioMimeType ?? "image/png",
                    FileSizeBytes = studioBytes.LongLength,
                    ExtractionJson = JsonSerializer.Serialize(new { Source = "studio-cutout", PrimaryIndex = primaryIdx }),
                    InjectionDetected = engineRes.InjectionDetected,
                    CreatedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow.AddDays(_retentionDays)
                }, ct);
            }
            catch
            {
                // Studio cutout upload failure never discards original analysis
            }
        }

        var originalAssets = new List<AiMediaAsset>(buffers.Count);
        for (var i = 0; i < buffers.Count; i++)
        {
            var isPrimary = i == primaryIdx;
            var placeholderSummary = isPrimary
                ? "{\"Pending\":true}"
                : JsonSerializer.Serialize(new { MultiUploadIndex = i, Note = engineRes.PerImageNotes.ElementAtOrDefault(i) });

            var savedMedia = await _aiRepo.AddMediaAssetAsync(new AiMediaAsset
            {
                TenantId = tenantId,
                UserId = userId,
                ConversationId = conversationId,
                AssetKind = assetKind,
                StorageUrl = uploadResults[i].Url,
                PublicId = uploadResults[i].PublicId,
                FileName = buffers[i].Meta.FileName,
                ContentType = buffers[i].Meta.ContentType,
                FileSizeBytes = buffers[i].Bytes.LongLength,
                ExtractionJson = placeholderSummary,
                InjectionDetected = engineRes.InjectionDetected,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(_retentionDays)
            }, ct);
            originalAssets.Add(savedMedia);
        }

        var primaryMedia = originalAssets[primaryIdx];
        var compactSummary = BuildCompactSummaryJson(engineRes, matchedVehicleId, matchedVehicleNumber, primaryMedia.MediaAssetId, studioMedia?.MediaAssetId);
        await _aiRepo.UpdateMediaAssetExtractionAsync(primaryMedia.MediaAssetId, compactSummary, engineRes.InjectionDetected, ct);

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

        var primaryOrigUrl = _cloudinary.GetAccessibleUrl(primaryMedia.StorageUrl) ?? primaryMedia.StorageUrl ?? string.Empty;
        var studioUrl = studioMedia != null ? (_cloudinary.GetAccessibleUrl(studioMedia.StorageUrl) ?? studioMedia.StorageUrl) : null;
        var previews = originalAssets.Select((m, idx) => new AiAnalyzedImagePreviewDto
        {
            Index = idx,
            MediaAssetId = m.MediaAssetId,
            StorageUrl = _cloudinary.GetAccessibleUrl(m.StorageUrl) ?? m.StorageUrl ?? string.Empty,
            FileName = m.FileName,
            IsPrimary = idx == primaryIdx,
            Note = engineRes.PerImageNotes.ElementAtOrDefault(idx)
        }).ToList();

        var catalogUrl = string.IsNullOrWhiteSpace(engineRes.CatalogImageUrl) ? null : engineRes.CatalogImageUrl.Trim();
        var candidates = engineRes.CatalogImageCandidates?
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList() ?? new List<string>();
        if (catalogUrl != null && !candidates.Contains(catalogUrl, StringComparer.OrdinalIgnoreCase))
            candidates.Insert(0, catalogUrl);

        return ServiceResult<AiMeterAnalyzeResponseDto>.Ok(new AiMeterAnalyzeResponseDto
        {
            MediaAssetId = primaryMedia.MediaAssetId,
            StorageUrl = catalogUrl ?? studioUrl ?? primaryOrigUrl,
            StudioStorageUrl = studioUrl,
            StudioMediaAssetId = studioMedia?.MediaAssetId,
            OriginalStorageUrl = primaryOrigUrl,
            CatalogImageUrl = catalogUrl,
            CatalogImageCandidates = candidates,
            CatalogWithVehicleCandidates = (engineRes.CatalogWithVehicleCandidates ?? new List<string>())
                .Where(u => !string.IsNullOrWhiteSpace(u))
                .Select(u => u.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4)
                .ToList(),
            DetectedItems = (engineRes.DetectedItems ?? new List<AiEngineDetectedImplementItemDto>())
                .Select(d => new AiDetectedImplementItemDto
                {
                    ImageIndex = Math.Clamp(d.ImageIndex, 0, Math.Max(0, previews.Count - 1)),
                    ImplementCategory = d.ImplementCategory,
                    ImplementName = d.ImplementName,
                    CompatibleVehicleType = d.CompatibleVehicleType ?? "Tractor",
                    OwnershipType = d.OwnershipType ?? "Own",
                    Description = d.Description,
                    DefaultCount = Math.Clamp(d.DefaultCount, 1, 20),
                    CatalogImageUrl = d.CatalogImageUrl,
                    CatalogImageCandidates = d.CatalogImageCandidates ?? new List<string>(),
                    CatalogWithVehicleCandidates = d.CatalogWithVehicleCandidates ?? new List<string>()
                })
                .ToList(),
            PrimaryImageIndex = primaryIdx,
            ImagePreviews = previews,
            MeterType = engineRes.MeterType ?? "auto",
            DetectedAssetKind = engineRes.DetectedAssetKind ?? engineRes.MeterType,
            DocumentTitle = engineRes.DocumentTitle,
            ReadingValue = engineRes.ReadingValue,
            Unit = engineRes.Unit,
            Confidence = engineRes.Confidence,
            VehicleHint = engineRes.VehicleHint,
            VehicleCategoryHint = engineRes.VehicleCategoryHint,
            VehicleTypeHint = engineRes.VehicleTypeHint,
            BrandHint = engineRes.BrandHint,
            ModelHint = engineRes.ModelHint,
            FuelTypeHint = engineRes.FuelTypeHint,
            PlateColor = engineRes.PlateColor,
            RtoState = engineRes.RtoState,
            RtoOffice = engineRes.RtoOffice,
            PlateSeriesType = engineRes.PlateSeriesType,
            FuelSignals = engineRes.FuelSignals,
            TopSpeedHint = engineRes.TopSpeedHint,
            TypicalPowerOrCapacity = engineRes.TypicalPowerOrCapacity,
            ServiceIntervalHint = engineRes.ServiceIntervalHint,
            ContributingProviders = engineRes.ContributingProviders.Count > 0
                ? engineRes.ContributingProviders
                : (string.IsNullOrWhiteSpace(engineRes.Usage.ProviderKey) ? new List<string>() : new List<string> { engineRes.Usage.ProviderKey }),
            SupportsImplementsHint = engineRes.SupportsImplementsHint,
            OwnershipTypeHint = engineRes.OwnershipTypeHint,
            ManufacturingYearHint = engineRes.ManufacturingYearHint,
            ImplementCategoryHint = engineRes.ImplementCategoryHint,
            ImplementNameHint = engineRes.ImplementNameHint,
            AssetDescriptionHint = engineRes.AssetDescriptionHint,
            MissingFields = engineRes.MissingFields,
            PerImageNotes = engineRes.PerImageNotes,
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

    private static string BuildCompactSummaryJson(
        AiEngineMeterResponseDto r,
        long? matchedVehicleId,
        string? matchedVehicleNumber,
        long primaryMediaAssetId,
        long? studioMediaAssetId)
    {
        var json = JsonSerializer.Serialize(new
        {
            r.MeterType,
            r.DetectedAssetKind,
            r.DocumentTitle,
            r.ReadingValue,
            r.Unit,
            r.Confidence,
            r.VehicleHint,
            MatchedVehicleId = matchedVehicleId,
            MatchedVehicleNumber = matchedVehicleNumber,
            r.VehicleCategoryHint,
            r.VehicleTypeHint,
            r.BrandHint,
            r.ModelHint,
            r.FuelTypeHint,
            r.PlateColor,
            r.RtoState,
            r.RtoOffice,
            r.TopSpeedHint,
            r.SupportsImplementsHint,
            r.OwnershipTypeHint,
            r.ImplementCategoryHint,
            r.ImplementNameHint,
            AssetDescriptionHint = r.AssetDescriptionHint is { Length: > 240 } ? r.AssetDescriptionHint[..240] : r.AssetDescriptionHint,
            PrimaryMediaAssetId = primaryMediaAssetId,
            StudioMediaAssetId = studioMediaAssetId,
            r.MissingFields,
            r.BillAmount,
            r.VendorName,
            r.BillNumber,
            r.BillDate,
            r.PaymentMode,
            r.CategoryHint,
            r.MaintenanceTypeHint,
            r.NextServiceReading,
            r.DriverName,
            r.LicenseNo,
            r.LicenseExpiryDate
        });
        return json.Length <= 2000 ? json : JsonSerializer.Serialize(new
        {
            r.MeterType,
            r.DetectedAssetKind,
            r.DocumentTitle,
            r.VehicleHint,
            MatchedVehicleNumber = matchedVehicleNumber,
            r.BrandHint,
            r.ModelHint,
            r.ImplementCategoryHint,
            r.ImplementNameHint,
            r.ReadingValue,
            r.BillAmount,
            PrimaryMediaAssetId = primaryMediaAssetId,
            StudioMediaAssetId = studioMediaAssetId
        });
    }
}
