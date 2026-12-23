using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class RateCardService : BaseService, IRateCardService
{
    private readonly IOperationsRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public RateCardService(
        IOperationsRepository repo,
        IMemoryCache memoryCache,
        ILogger<RateCardService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<RateCardDto>>> GetAllAsync(long tenantId, RateCardFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var ttl = VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch);
            var suffix = $"p:{filter.NormalizedPageNumber}:s:{filter.NormalizedPageSize}:vt:{filter.VehicleTypeId?.ToString() ?? "all"}:v:{filter.VehicleId?.ToString() ?? "all"}:im:{filter.ImplementMasterId?.ToString() ?? "all"}:ia:{filter.ImplementAssetId?.ToString() ?? "all"}:c:{filter.CustomerId?.ToString() ?? "all"}:act:{filter.IsActive?.ToString() ?? "all"}:q:{filter.NormalizedSearch ?? string.Empty}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.RateCards,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedRateCardsAsync(tenantId, filter, ct);
                    var customerIds = items.Where(r => r.CustomerId.HasValue).Select(r => r.CustomerId!.Value).Distinct().ToList();
                    var customerNames = await _repo.GetCustomerNamesAsync(tenantId, customerIds, ct);

                    return PagedResultDto<RateCardDto>.Create(
                        items.Select(r => MapRateCard(r, r.CustomerId.HasValue ? customerNames.GetValueOrDefault(r.CustomerId.Value) : null)).ToList(),
                        total,
                        filter.NormalizedPageNumber,
                        filter.NormalizedPageSize);
                },
                ttl,
                suffix);

            return ServiceResult<PagedResultDto<RateCardDto>>.Ok(paged);
        }, "retrieving rate cards", ct);

    public Task<ServiceResult<RateCardDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.RateCards,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetRateCardByIdAsync(tenantId, id, asNoTracking: true, ct);
                    if (entity == null)
                        return null;

                    string? customerName = null;
                    if (entity.CustomerId.HasValue)
                    {
                        var names = await _repo.GetCustomerNamesAsync(tenantId, [entity.CustomerId.Value], ct);
                        customerName = names.GetValueOrDefault(entity.CustomerId.Value);
                    }

                    return MapRateCard(entity, customerName);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<RateCardDto>.NotFound($"Rate card {id} not found.")
                : ServiceResult<RateCardDto>.Ok(dto);
        }, $"retrieving rate card {id}", ct);

    public Task<ServiceResult<RateCardDto>> CreateAsync(long tenantId, long actorUserId, CreateRateCardRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (await ValidateRateCardTargetAsync(tenantId, request.VehicleTypeId, request.VehicleId, request.ImplementMasterId, request.ImplementAssetId, request.CustomerId, request.Items, ct) is { } validationError)
                return validationError;

            var entity = new RateCard
            {
                TenantId = tenantId,
                RateCardName = request.RateCardName.Trim(),
                VehicleTypeId = request.VehicleTypeId,
                VehicleId = request.VehicleId,
                ImplementMasterId = request.ImplementMasterId,
                ImplementAssetId = request.ImplementAssetId,
                CustomerId = request.CustomerId,
                WaitingChargePerHour = request.WaitingChargePerHour,
                IsActive = request.IsActive,
                Description = NormalizeOptional(request.Description),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId,
                Items = request.Items.Select(i => new RateCardItem
                {
                    TenantId = tenantId,
                    ChargeType = i.ChargeType,
                    UnitType = i.UnitType,
                    UnitRate = i.UnitRate,
                    MinUnits = i.MinUnits ?? 0m,
                    IsMandatory = i.IsMandatory
                }).ToList()
            };

            var created = await _repo.AddRateCardAsync(entity, ct);
            TramsCacheInvalidator.OnRateCardChanged(_memoryCache, tenantId);
            string? customerName = created.CustomerId.HasValue
                ? (await _repo.GetCustomerNamesAsync(tenantId, [created.CustomerId.Value], ct)).GetValueOrDefault(created.CustomerId.Value)
                : null;

            return ServiceResult<RateCardDto>.Created(MapRateCard(created, customerName), "Rate card created successfully.");
        }, "creating rate card", ct);

    public Task<ServiceResult<RateCardDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateRateCardRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetRateCardByIdAsync(tenantId, id, asNoTracking: false, ct);
            if (entity == null)
                return ServiceResult<RateCardDto>.NotFound($"Rate card {id} not found.");

            if (await ValidateRateCardTargetAsync(tenantId, request.VehicleTypeId, request.VehicleId, request.ImplementMasterId, request.ImplementAssetId, request.CustomerId, request.Items, ct) is { } validationError)
                return validationError;

            entity.RateCardName = request.RateCardName.Trim();
            entity.VehicleTypeId = request.VehicleTypeId;
            entity.VehicleId = request.VehicleId;
            entity.ImplementMasterId = request.ImplementMasterId;
            entity.ImplementAssetId = request.ImplementAssetId;
            entity.CustomerId = request.CustomerId;
            entity.WaitingChargePerHour = request.WaitingChargePerHour;
            entity.IsActive = request.IsActive;
            entity.Description = NormalizeOptional(request.Description);
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = actorUserId;

            var newItems = request.Items.Select(i => new RateCardItem
            {
                TenantId = tenantId,
                RateCardId = id,
                ChargeType = i.ChargeType,
                UnitType = i.UnitType,
                UnitRate = i.UnitRate,
                MinUnits = i.MinUnits ?? 0m,
                IsMandatory = i.IsMandatory
            }).ToList();

            await _repo.UpdateRateCardAsync(entity, newItems, ct);
            TramsCacheInvalidator.OnRateCardChanged(_memoryCache, tenantId);
            var reloaded = await _repo.GetRateCardByIdAsync(tenantId, id, asNoTracking: true, ct) ?? entity;
            string? customerName = reloaded.CustomerId.HasValue
                ? (await _repo.GetCustomerNamesAsync(tenantId, [reloaded.CustomerId.Value], ct)).GetValueOrDefault(reloaded.CustomerId.Value)
                : null;

            return ServiceResult<RateCardDto>.Ok(MapRateCard(reloaded, customerName), "Rate card updated successfully.");
        }, $"updating rate card {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetRateCardByIdAsync(tenantId, id, asNoTracking: false, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Rate card {id} not found.");

            entity.IsDelete = true;
            foreach (var item in entity.Items)
            {
                item.IsDelete = true;
            }

            await _repo.UpdateRateCardAsync(entity, null, ct);
            TramsCacheInvalidator.OnRateCardChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Rate card deleted successfully.");
        }, $"deleting rate card {id}", ct);

    private async Task<ServiceResult<RateCardDto>?> ValidateRateCardTargetAsync(
        long tenantId,
        long? vehicleTypeId,
        long? vehicleId,
        long? implementMasterId,
        long? implementAssetId,
        long? customerId,
        IReadOnlyList<UpsertRateCardItemRequest>? items,
        CancellationToken ct)
    {
        if (!vehicleTypeId.HasValue && !vehicleId.HasValue && !implementMasterId.HasValue && !implementAssetId.HasValue)
            return ServiceResult<RateCardDto>.BadRequest("Select a Vehicle Type, Vehicle, Implement Master, or Implement Asset.");

        if (vehicleId.HasValue && implementAssetId.HasValue)
            return ServiceResult<RateCardDto>.BadRequest("A Rate Card cannot target both a Vehicle and an Implement Asset.");

        if (implementMasterId.HasValue && (vehicleTypeId.HasValue || vehicleId.HasValue || implementAssetId.HasValue))
            return ServiceResult<RateCardDto>.BadRequest("A Rate Card targeting an Implement Master cannot also target a Vehicle Type, Vehicle, or Implement Asset.");

        if (items == null || items.Count == 0)
            return ServiceResult<RateCardDto>.BadRequest("Add at least one unit rate line item.");

        var refs = await _repo.ValidateRateCardReferencesAsync(
            tenantId, vehicleTypeId, vehicleId, implementMasterId, implementAssetId, customerId, ct);

        if (vehicleTypeId.HasValue && !refs.VehicleTypeExists)
            return ServiceResult<RateCardDto>.NotFound($"Vehicle type {vehicleTypeId.Value} not found.");

        if (vehicleId.HasValue && !refs.VehicleExists)
            return ServiceResult<RateCardDto>.NotFound($"Vehicle {vehicleId.Value} not found.");

        if (implementMasterId.HasValue && !refs.ImplementMasterExists)
            return ServiceResult<RateCardDto>.NotFound($"Implement master {implementMasterId.Value} not found.");

        if (implementAssetId.HasValue && !refs.ImplementAssetExists)
            return ServiceResult<RateCardDto>.NotFound($"Implement asset {implementAssetId.Value} not found.");

        if (customerId.HasValue && !refs.CustomerExists)
            return ServiceResult<RateCardDto>.NotFound($"Customer user {customerId.Value} not found.");

        return null;
    }

    internal static RateCardDto MapRateCard(RateCard r, string? customerName = null) => new()
    {
        RateCardId = r.RateCardId,
        TenantId = r.TenantId,
        RateCardName = r.RateCardName,
        VehicleTypeId = r.VehicleTypeId,
        VehicleTypeName = r.VehicleType?.TypeName,
        VehicleId = r.VehicleId,
        VehicleNumber = r.Vehicle?.VehicleNumber,
        ImplementMasterId = r.ImplementMasterId,
        ImplementationName = r.ImplementMaster?.ImplementationName,
        ImplementAssetId = r.ImplementAssetId,
        ImplementCode = r.ImplementAsset?.ImplementCode,
        ImplementName = r.ImplementAsset?.Name,
        CustomerId = r.CustomerId,
        CustomerName = customerName,
        WaitingChargePerHour = r.WaitingChargePerHour,
        IsActive = r.IsActive,
        Description = r.Description,
        Items = r.Items.Where(i => !i.IsDelete).Select(i => new RateCardItemDto
        {
            RateCardItemId = i.RateCardItemId,
            TenantId = i.TenantId,
            RateCardId = i.RateCardId,
            ChargeType = i.ChargeType,
            UnitType = i.UnitType,
            UnitRate = i.UnitRate,
            MinUnits = i.MinUnits,
            IsMandatory = i.IsMandatory
        }).ToList(),
        CreatedAt = r.CreatedAt,
        UpdatedAt = r.UpdatedAt
    };
}

public class JobService : BaseService, IJobService
{
    private readonly IOperationsRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public JobService(
        IOperationsRepository repo,
        IMemoryCache memoryCache,
        ILogger<JobService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<JobDto>>> GetAllAsync(long tenantId, JobFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate > filter.ToDate)
                return ServiceResult<PagedResultDto<JobDto>>.BadRequest("FromDate cannot be later than ToDate.");

            var ttl = VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch);
            var suffix = $"v:{filter.VehicleId?.ToString() ?? "all"}:ia:{filter.ImplementAssetId?.ToString() ?? "all"}:d:{filter.DriverId?.ToString() ?? "all"}:c:{filter.CustomerId?.ToString() ?? "all"}:st:{filter.JobStatus?.ToString() ?? "all"}:f:{filter.FromDate?.ToString("yyyy-MM-dd") ?? "none"}:t:{filter.ToDate?.ToString("yyyy-MM-dd") ?? "none"}:p:{filter.NormalizedPageNumber}:s:{filter.NormalizedPageSize}:q:{filter.NormalizedSearch ?? string.Empty}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Jobs,
                tenantId,
                async () =>
                {
                    var (dtos, total) = await _repo.GetPagedJobDtosAsync(tenantId, filter, ct);
                    return PagedResultDto<JobDto>.Create(dtos, total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                ttl,
                suffix);

            return ServiceResult<PagedResultDto<JobDto>>.Ok(paged);
        }, "retrieving jobs", ct);

    public Task<ServiceResult<JobDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Jobs,
                tenantId,
                () => _repo.GetJobDtoByIdAsync(tenantId, id, ct),
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<JobDto>.NotFound($"Job {id} not found.")
                : ServiceResult<JobDto>.Ok(dto);
        }, $"retrieving job {id}", ct);

    public Task<ServiceResult<JobVehicleSetupDto>> GetVehicleSetupAsync(
        long tenantId,
        long vehicleId,
        long? implementAssetId = null,
        long? customerId = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            ServiceResult<JobVehicleSetupDto>? validationError = null;
            var suffix = $"setup:v:{vehicleId}:i:{implementAssetId?.ToString() ?? "none"}:c:{customerId?.ToString() ?? "none"}";
            var setupDto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.JobSetup,
                tenantId,
                async () =>
                {
                    var vehicle = await _repo.GetVehicleByIdAsync(tenantId, vehicleId, ct);
                    if (vehicle == null)
                    {
                        validationError = ServiceResult<JobVehicleSetupDto>.NotFound($"Vehicle {vehicleId} not found.");
                        return null;
                    }

                    IReadOnlyList<JobImplementOptionDto> implements = Array.Empty<JobImplementOptionDto>();
                    long? implementMasterId = null;

                    if (vehicle.IsImplement)
                    {
                        implements = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                            _memoryCache,
                            CacheScopes.JobSetup,
                            tenantId,
                            () => _repo.GetCompatibleImplementsAsync(tenantId, vehicle.VehicleTypeId, ct),
                            VersionedCacheHelper.DefaultReadTtl,
                            $"compat-vt:{vehicle.VehicleTypeId}");

                        if (implementAssetId.HasValue)
                        {
                            var compatibleAsset = implements.FirstOrDefault(i => i.ImplementAssetId == implementAssetId.Value);
                            if (compatibleAsset == null)
                            {
                                var asset = await _repo.GetImplementAssetByIdAsync(tenantId, implementAssetId.Value, ct);
                                validationError = asset == null
                                    ? ServiceResult<JobVehicleSetupDto>.NotFound($"Implement asset {implementAssetId.Value} not found.")
                                    : ServiceResult<JobVehicleSetupDto>.BadRequest("Selected implement is not compatible with the chosen vehicle type.");
                                return null;
                            }

                            implementMasterId = compatibleAsset.ImplementMasterId;
                        }
                    }
                    else if (implementAssetId.HasValue)
                    {
                        validationError = ServiceResult<JobVehicleSetupDto>.BadRequest("Selected vehicle does not use implements.");
                        return null;
                    }

                    var rateCards = await _repo.GetRateCardsForVehicleSetupAsync(tenantId, vehicleId, vehicle.VehicleTypeId, implementAssetId, implementMasterId, customerId, ct);
                    var customerIds = rateCards.Where(r => r.CustomerId.HasValue).Select(r => r.CustomerId!.Value).Distinct().ToList();
                    var customerNames = customerIds.Count > 0
                        ? await _repo.GetCustomerNamesAsync(tenantId, customerIds, ct)
                        : new Dictionary<long, string>();
                    var lastEndReading = await _repo.GetLastJobEndReadingAsync(tenantId, vehicleId, implementAssetId, ct);

                    return new JobVehicleSetupDto
                    {
                        VehicleId = vehicle.VehicleId,
                        VehicleNumber = vehicle.VehicleNumber,
                        VehicleTypeId = vehicle.VehicleTypeId,
                        IsImplement = vehicle.IsImplement,
                        CurrentKilometers = vehicle.CurrentKilometers,
                        LastEndReading = lastEndReading,
                        SelectedImplementAssetId = implementAssetId,
                        Implements = implements,
                        RateCards = rateCards.Select(r => RateCardService.MapRateCard(
                            r,
                            r.CustomerId.HasValue ? customerNames.GetValueOrDefault(r.CustomerId.Value) : null)).ToList()
                    };
                },
                VersionedCacheHelper.DefaultReadTtl,
                suffix);

            return validationError ?? ServiceResult<JobVehicleSetupDto>.Ok(setupDto!);
        }, "retrieving vehicle job setup", ct);

    public Task<ServiceResult<PagedResultDto<CustomerDropdownDto>>> GetCustomersAsync(
        long tenantId,
        PaginationFilterDto filter,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var ttl = VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch);
            var suffix = $"p:{filter.NormalizedPageNumber}:s:{filter.NormalizedPageSize}:q:{filter.NormalizedSearch ?? string.Empty}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Customers,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedCustomersAsync(tenantId, filter, ct);
                    var dtos = items.Select(u => new CustomerDropdownDto
                    {
                        UserId = u.UserId,
                        Name = u.Name,
                        Email = u.Email,
                        PhoneNo = u.PhoneNo
                    }).ToList();

                    return PagedResultDto<CustomerDropdownDto>.Create(dtos, total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                ttl,
                suffix);

            return ServiceResult<PagedResultDto<CustomerDropdownDto>>.Ok(paged);
        }, "retrieving customer users", ct);

    public Task<ServiceResult<IReadOnlyList<CrewCandidateDropdownDto>>> GetCrewCandidatesAsync(
        long tenantId,
        string? search = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var normalizedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim().ToLowerInvariant();
            var ttl = VersionedCacheHelper.ResolveQueryTtl(normalizedSearch);
            var candidates = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.CrewCandidates,
                tenantId,
                () => _repo.GetCrewCandidatesAsync(tenantId, search, ct),
                ttl,
                $"q:{normalizedSearch ?? string.Empty}");

            return ServiceResult<IReadOnlyList<CrewCandidateDropdownDto>>.Ok(candidates);
        }, "retrieving crew candidates", ct);

    public Task<ServiceResult<JobDto>> CreateAsync(long tenantId, long actorUserId, CreateJobRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var buildResult = await BuildValidatedLogsAsync(
                tenantId,
                actorUserId,
                request.CustomerId,
                request.JobStartDate,
                request.JobEndDate,
                request.JobStatus,
                request.VehicleLogs,
                existingJob: null,
                ct);

            if (buildResult.Error != null)
                return buildResult.Error;

            var logs = buildResult.Logs!;
            var subtotal = logs.Sum(l => l.LineTotalAmount);
            var additional = logs.SelectMany(l => l.AdditionalJobs).Sum(w => w.Amount);

            var entity = new Job
            {
                TenantId = tenantId,
                CustomerId = request.CustomerId,
                JobStartDate = request.JobStartDate,
                JobEndDate = request.JobEndDate,
                WorkLocation = NormalizeOptional(request.WorkLocation),
                JobStatus = request.JobStatus,
                SubtotalAmount = subtotal,
                AdditionalAmount = additional,
                TotalAmount = subtotal + additional,
                Notes = NormalizeOptional(request.Notes),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId,
                VehicleLogs = logs
            };

            foreach (var w in logs.SelectMany(l => l.AdditionalJobs))
            {
                w.Job = entity;
                entity.AdditionalJobs.Add(w);
            }

            var created = await _repo.AddJobAsync(entity, ct);

            if (buildResult.MaxKilometersByVehicle.Count > 0)
                await _repo.UpdateVehicleKilometersBatchAsync(tenantId, buildResult.MaxKilometersByVehicle, ct);

            if (entity.JobStatus == JobStatusType.In_Progress)
                await _repo.SyncAssetAssignedStatusesAsync(tenantId, buildResult.TouchedVehicleIds, buildResult.TouchedImplementIds, ct);

            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);

            var dto = await _repo.GetJobDtoByIdAsync(tenantId, created.JobId, ct);
            var label = dto?.VehicleSummary ?? $"{logs.Count} vehicle log(s)";
            return ServiceResult<JobDto>.Created(
                dto!,
                $"Job {created.JobKey} created ({label}, Client: {dto?.CustomerName ?? $"Client #{created.CustomerId}"}).");
        }, "creating job", ct);

    public Task<ServiceResult<JobDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateJobRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetJobByIdAsync(tenantId, id, asNoTracking: false, ct);
            if (entity == null)
                return ServiceResult<JobDto>.NotFound($"Job {id} not found.");

            if (entity.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<JobDto>.Conflict("Cancelled jobs cannot be modified.");

            var (collected, discount, paymentCount) = await _repo.GetActiveJobPaymentTotalsAsync(tenantId, id, null, ct);

            if (request.JobStatus == JobStatusType.Cancelled)
            {
                if (paymentCount > 0)
                    return ServiceResult<JobDto>.Conflict("Cannot cancel a job that has recorded payments.");

                if (await _repo.HasActiveAmountTallyForJobAsync(tenantId, id, ct))
                    return ServiceResult<JobDto>.Conflict("Cannot cancel a job that has settled crew wage payouts.");
            }

            var buildResult = await BuildValidatedLogsAsync(
                tenantId,
                actorUserId,
                request.CustomerId,
                request.JobStartDate,
                request.JobEndDate,
                request.JobStatus,
                request.VehicleLogs,
                existingJob: entity,
                ct);

            if (buildResult.Error != null)
                return buildResult.Error;

            var logs = buildResult.Logs!;
            var subtotal = logs.Sum(l => l.LineTotalAmount);
            var unlinkedAdditional = entity.AdditionalJobs
                .Where(a => !a.IsDelete && !a.JobVehicleLogId.HasValue)
                .Sum(a => a.Amount);
            var logAdditional = logs.SelectMany(l => l.AdditionalJobs).Sum(w => w.Amount);
            var additional = unlinkedAdditional + logAdditional;
            var newTotal = subtotal + additional;

            if (paymentCount > 0 && newTotal + 0.01m < collected + discount)
            {
                return ServiceResult<JobDto>.Conflict(
                    $"Cannot reduce job total ({newTotal:0.00}) below already recorded payments and discounts ({collected + discount:0.00}).");
            }

            var previousStatus = entity.JobStatus;
            entity.CustomerId = request.CustomerId;
            entity.JobStartDate = request.JobStartDate;
            entity.JobEndDate = request.JobEndDate;
            entity.WorkLocation = NormalizeOptional(request.WorkLocation);
            entity.JobStatus = request.JobStatus;
            entity.SubtotalAmount = subtotal;
            entity.AdditionalAmount = additional;
            entity.TotalAmount = newTotal;
            entity.Notes = NormalizeOptional(request.Notes);
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = actorUserId;

            await _repo.UpdateJobAsync(entity, logs, ct);

            if (buildResult.MaxKilometersByVehicle.Count > 0)
                await _repo.UpdateVehicleKilometersBatchAsync(tenantId, buildResult.MaxKilometersByVehicle, ct);

            if (previousStatus == JobStatusType.In_Progress || request.JobStatus == JobStatusType.In_Progress)
                await _repo.SyncAssetAssignedStatusesAsync(tenantId, buildResult.TouchedVehicleIds, buildResult.TouchedImplementIds, ct);

            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);

            var reloaded = await _repo.GetJobDtoByIdAsync(tenantId, id, ct);
            return ServiceResult<JobDto>.Ok(reloaded!, "Job updated successfully.");
        }, $"updating job {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetJobByIdAsync(tenantId, id, asNoTracking: false, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Job {id} not found.");

            var (_, _, paymentCount) = await _repo.GetActiveJobPaymentTotalsAsync(tenantId, id, null, ct);
            if (paymentCount > 0)
                return ServiceResult<bool>.Conflict("Cannot delete a job that has recorded payments. Delete payments first.");

            if (await _repo.HasActiveAmountTallyForJobAsync(tenantId, id, ct))
                return ServiceResult<bool>.Conflict("Cannot delete a job that has settled crew wage payouts.");

            var previousStatus = entity.JobStatus;
            var touchedVehicles = entity.VehicleLogs.Select(l => l.VehicleId).Distinct().ToList();
            var touchedImplements = entity.VehicleLogs.Where(l => l.ImplementAssetId.HasValue).Select(l => l.ImplementAssetId!.Value).Distinct().ToList();

            await _repo.SoftDeleteJobAsync(entity, ct);
            if (previousStatus == JobStatusType.In_Progress)
                await _repo.SyncAssetAssignedStatusesAsync(tenantId, touchedVehicles, touchedImplements, ct);

            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Job deleted successfully.");
        }, $"deleting job {id}", ct);

    private async Task<(
        ServiceResult<JobDto>? Error,
        List<JobVehicleLog>? Logs,
        Dictionary<long, decimal> MaxKilometersByVehicle,
        HashSet<long> TouchedVehicleIds,
        HashSet<long> TouchedImplementIds)> BuildValidatedLogsAsync(
        long tenantId,
        long actorUserId,
        long customerId,
        DateOnly jobStartDate,
        DateOnly? jobEndDate,
        JobStatusType jobStatus,
        IReadOnlyList<UpsertJobVehicleLogRequest> logRequests,
        Job? existingJob,
        CancellationToken ct)
    {
        var maxKm = new Dictionary<long, decimal>();
        var touchedVehicles = new HashSet<long>();
        var touchedImplements = new HashSet<long>();

        if (jobEndDate.HasValue && jobEndDate.Value < jobStartDate)
            return (ServiceResult<JobDto>.BadRequest("JobEndDate cannot be earlier than JobStartDate."), null, maxKm, touchedVehicles, touchedImplements);

        if (logRequests == null || logRequests.Count == 0)
            return (ServiceResult<JobDto>.BadRequest("Add at least one vehicle work log."), null, maxKm, touchedVehicles, touchedImplements);

        if (!await _repo.CustomerExistsAsync(tenantId, customerId, ct))
            return (ServiceResult<JobDto>.NotFound($"Customer user {customerId} not found or does not have an active Customer/Client role."), null, maxKm, touchedVehicles, touchedImplements);

        var existingLogsById = existingJob?.VehicleLogs.ToDictionary(l => l.JobVehicleLogId) ?? new Dictionary<long, JobVehicleLog>();
        var existingVehicles = existingJob?.VehicleLogs.Select(l => l.VehicleId).ToHashSet();
        var existingImplements = existingJob?.VehicleLogs.Where(l => l.ImplementAssetId.HasValue).Select(l => l.ImplementAssetId!.Value).ToHashSet();

        foreach (var existingLog in existingLogsById.Values)
        {
            touchedVehicles.Add(existingLog.VehicleId);
            if (existingLog.ImplementAssetId.HasValue)
                touchedImplements.Add(existingLog.ImplementAssetId.Value);
        }

        if (existingJob != null)
        {
            var requestedLogIds = new HashSet<long>();
            foreach (var r in logRequests)
            {
                if (r.JobVehicleLogId.HasValue)
                {
                    if (!existingLogsById.ContainsKey(r.JobVehicleLogId.Value))
                        return (ServiceResult<JobDto>.BadRequest($"Vehicle log {r.JobVehicleLogId.Value} does not belong to Job {existingJob.JobId}."), null, maxKm, touchedVehicles, touchedImplements);
                    if (!requestedLogIds.Add(r.JobVehicleLogId.Value))
                        return (ServiceResult<JobDto>.BadRequest($"Duplicate JobVehicleLogId {r.JobVehicleLogId.Value} in request."), null, maxKm, touchedVehicles, touchedImplements);
                }
            }

            var linkedAdditionalLogs = await _repo.GetActiveAdditionalLogIdsAsync(tenantId, existingJob.JobId, ct);
            foreach (var oldLog in existingLogsById.Values)
            {
                if (!requestedLogIds.Contains(oldLog.JobVehicleLogId))
                {
                    if (linkedAdditionalLogs.Contains(oldLog.JobVehicleLogId))
                        return (ServiceResult<JobDto>.BadRequest($"Cannot remove vehicle log #{oldLog.JobVehicleLogId} because waiting charges are linked to it."), null, maxKm, touchedVehicles, touchedImplements);

                    if (oldLog.CrewAssignments.Any(c => c.IsSettled))
                        return (ServiceResult<JobDto>.Conflict($"Cannot remove vehicle log #{oldLog.JobVehicleLogId} because one or more crew wage assignments are already settled."), null, maxKm, touchedVehicles, touchedImplements);
                }
            }
        }

        var vehicleIds = logRequests.Select(l => l.VehicleId).Distinct().ToList();
        var implementIds = logRequests.Where(l => l.ImplementAssetId.HasValue).Select(l => l.ImplementAssetId!.Value).Distinct().ToList();
        var rateCardIds = logRequests.Where(l => l.RateCardId.HasValue).Select(l => l.RateCardId!.Value).Distinct().ToList();
        var crewUserIds = logRequests.SelectMany(l => l.CrewAssignments).Select(c => c.UserId).Distinct().ToList();
        var crewRoleIds = logRequests.SelectMany(l => l.CrewAssignments).Select(c => c.RoleId).Distinct().ToList();

        foreach (var vId in vehicleIds) touchedVehicles.Add(vId);
        foreach (var iId in implementIds) touchedImplements.Add(iId);

        var vehicles = await _repo.GetVehiclesByIdsAsync(tenantId, vehicleIds, ct);
        var implements = implementIds.Count > 0
            ? await _repo.GetImplementAssetsByIdsAsync(tenantId, implementIds, ct)
            : new Dictionary<long, ImplementAsset>();
        var rateCards = rateCardIds.Count > 0
            ? await _repo.GetRateCardsByIdsAsync(tenantId, rateCardIds, ct)
            : new Dictionary<long, RateCard>();
        var activeUsers = crewUserIds.Count > 0
            ? await _repo.GetActiveUserIdsAsync(tenantId, crewUserIds, ct)
            : new HashSet<long>();
        var validCrewRoles = crewRoleIds.Count > 0
            ? await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Roles,
                tenantId,
                () => _repo.GetValidCrewRoleIdsAsync(tenantId, crewRoleIds, ct),
                VersionedCacheHelper.DefaultReadTtl,
                $"crew-roles:{string.Join(",", crewRoleIds.OrderBy(id => id))}")
            : new HashSet<long>();
        var salaryConfigs = crewUserIds.Count > 0
            ? await _repo.GetActiveSalaryConfigsForCrewResolutionAsync(tenantId, crewUserIds, ct)
            : Array.Empty<SalaryConfig>();

        // Pre-batch implement compatibility & conflict lookups across all logs in one round-trip each
        var implementVehicleTypeIds = implementIds.Count > 0
            ? vehicles.Values.Where(v => v.IsImplement).Select(v => v.VehicleTypeId).Distinct().ToList()
            : new List<long>();
        var compatByVehicleType = implementIds.Count > 0 && implementVehicleTypeIds.Count > 0
            ? await _repo.GetCompatibleImplementIdsByVehicleTypesAsync(tenantId, implementVehicleTypeIds, implementIds, ct)
            : new Dictionary<long, HashSet<long>>();
        var inProgressLogs = jobStatus == JobStatusType.In_Progress
            ? await _repo.GetInProgressAssetLogsAsync(tenantId, vehicleIds, implementIds, existingJob?.JobId, ct)
            : Array.Empty<(long VehicleId, long? ImplementAssetId, DateTime? StartTime, DateTime? EndTime)>();
        var scheduledDates = jobStatus == JobStatusType.Scheduled
            ? logRequests.Select(l => l.WorkDate).Distinct().ToList()
            : new List<DateOnly>();
        var scheduledConflicts = jobStatus == JobStatusType.Scheduled
            ? await _repo.GetScheduledVehicleConflictsBatchAsync(tenantId, vehicleIds, scheduledDates, existingJob?.JobId, ct)
            : new Dictionary<(long VehicleId, DateOnly WorkDate), string>();

        var now = DateTime.UtcNow;
        var builtLogs = new List<JobVehicleLog>(logRequests.Count);

        for (var idx = 0; idx < logRequests.Count; idx++)
        {
            var logReq = logRequests[idx];
            var logNum = idx + 1;

            JobVehicleLog? matchedExistingLog = null;
            if (logReq.JobVehicleLogId.HasValue)
                existingLogsById.TryGetValue(logReq.JobVehicleLogId.Value, out matchedExistingLog);

            if (logReq.EndReading.HasValue && logReq.StartReading.HasValue && logReq.EndReading.Value < logReq.StartReading.Value)
                return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: EndReading cannot be less than StartReading."), null, maxKm, touchedVehicles, touchedImplements);

            if (jobStatus == JobStatusType.Completed &&
                logReq.StartReading.HasValue &&
                !logReq.EndReading.HasValue &&
                !(logReq.StartTime.HasValue && logReq.EndTime.HasValue))
                return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: EndReading is required when completing a job with a StartReading."), null, maxKm, touchedVehicles, touchedImplements);

            if (logReq.EndTime.HasValue && logReq.StartTime.HasValue && logReq.EndTime.Value < logReq.StartTime.Value)
                return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: EndTime cannot be earlier than StartTime."), null, maxKm, touchedVehicles, touchedImplements);

            if (!vehicles.TryGetValue(logReq.VehicleId, out var vehicle))
                return (ServiceResult<JobDto>.NotFound($"Vehicle {logReq.VehicleId} not found (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

            if ((existingVehicles == null || !existingVehicles.Contains(logReq.VehicleId)) &&
                (vehicle.VehicleStatus == Status.Inactive || vehicle.VehicleStatus == Status.Maintenance))
            {
                return (ServiceResult<JobDto>.BadRequest($"Vehicle {vehicle.VehicleNumber} is currently {vehicle.VehicleStatus}."), null, maxKm, touchedVehicles, touchedImplements);
            }

            if (!vehicle.IsImplement && logReq.ImplementAssetId.HasValue)
                return (ServiceResult<JobDto>.BadRequest($"Vehicle {vehicle.VehicleNumber} does not use implements (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

            if (vehicle.IsImplement && !logReq.ImplementAssetId.HasValue)
                return (ServiceResult<JobDto>.BadRequest($"Vehicle {vehicle.VehicleNumber} requires selecting an Implement (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

            ImplementAsset? selectedImplement = null;
            if (logReq.ImplementAssetId.HasValue)
            {
                if (!implements.TryGetValue(logReq.ImplementAssetId.Value, out selectedImplement))
                    return (ServiceResult<JobDto>.NotFound($"Implement asset {logReq.ImplementAssetId.Value} not found (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                if ((existingImplements == null || !existingImplements.Contains(selectedImplement.ImplementAssetId)) &&
                    (selectedImplement.Status == Status.Inactive || selectedImplement.Status == Status.Maintenance))
                {
                    return (ServiceResult<JobDto>.BadRequest($"Implement {selectedImplement.ImplementCode} is currently {selectedImplement.Status}."), null, maxKm, touchedVehicles, touchedImplements);
                }

                if (!compatByVehicleType.TryGetValue(vehicle.VehicleTypeId, out var allowedImpls))
                {
                    allowedImpls = await _repo.GetCompatibleImplementIdsAsync(tenantId, vehicle.VehicleTypeId, implementIds, ct);
                    compatByVehicleType[vehicle.VehicleTypeId] = allowedImpls;
                }

                if (!allowedImpls.Contains(selectedImplement.ImplementAssetId))
                    return (ServiceResult<JobDto>.BadRequest($"Implement {selectedImplement.ImplementCode} is not compatible with vehicle {vehicle.VehicleNumber}."), null, maxKm, touchedVehicles, touchedImplements);
            }

            if (jobStatus == JobStatusType.In_Progress)
            {
                var startUtc = logReq.StartTime?.ToUniversalTime();
                var endUtc = logReq.EndTime?.ToUniversalTime();
                var hasStartEnd = startUtc.HasValue && endUtc.HasValue;

                var vehicleConflict = inProgressLogs.Any(l =>
                    l.VehicleId == vehicle.VehicleId &&
                    (!hasStartEnd || !l.StartTime.HasValue || !l.EndTime.HasValue ||
                     (l.StartTime.Value < endUtc!.Value && l.EndTime.Value > startUtc!.Value)));

                var implementConflict = !vehicleConflict &&
                    logReq.ImplementAssetId.HasValue &&
                    inProgressLogs.Any(l =>
                        l.ImplementAssetId == logReq.ImplementAssetId.Value &&
                        (!hasStartEnd || !l.StartTime.HasValue || !l.EndTime.HasValue ||
                         (l.StartTime.Value < endUtc!.Value && l.EndTime.Value > startUtc!.Value)));

                if (vehicleConflict)
                    return (ServiceResult<JobDto>.Conflict($"Vehicle {vehicle.VehicleNumber} is already assigned to another active In-Progress job (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                if (implementConflict && selectedImplement != null)
                    return (ServiceResult<JobDto>.Conflict($"Implement {selectedImplement.ImplementCode} is already assigned to another active In-Progress job (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                foreach (var prev in builtLogs)
                {
                    var timesOverlapOrOpenEnded = prev.StartTime.HasValue && prev.EndTime.HasValue && startUtc.HasValue && endUtc.HasValue
                        ? prev.StartTime.Value < endUtc.Value && prev.EndTime.Value > startUtc.Value
                        : prev.WorkDate == logReq.WorkDate;

                    if (!timesOverlapOrOpenEnded)
                        continue;

                    if (prev.VehicleId == vehicle.VehicleId)
                        return (ServiceResult<JobDto>.Conflict($"Vehicle {vehicle.VehicleNumber} cannot be assigned twice in overlapping In-Progress logs (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                    if (selectedImplement != null && prev.ImplementAssetId == selectedImplement.ImplementAssetId)
                        return (ServiceResult<JobDto>.Conflict($"Implement {selectedImplement.ImplementCode} cannot be assigned twice in overlapping In-Progress logs (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);
                }
            }

            if (jobStatus == JobStatusType.Scheduled)
            {
                var todayUtc = DateOnly.FromDateTime(DateTime.UtcNow);
                var isNewOrChangedScheduledDate =
                    (existingJob == null || existingJob.JobStartDate != jobStartDate) &&
                    (matchedExistingLog == null || matchedExistingLog.WorkDate != logReq.WorkDate);
                if (isNewOrChangedScheduledDate && (jobStartDate < todayUtc || logReq.WorkDate < todayUtc))
                {
                    return (ServiceResult<JobDto>.BadRequest(
                        $"Vehicle log #{logNum}: Scheduled Date cannot be earlier than today."),
                        null, maxKm, touchedVehicles, touchedImplements);
                }

                scheduledConflicts.TryGetValue((vehicle.VehicleId, logReq.WorkDate), out var conflictingJobKey);

                if (!string.IsNullOrWhiteSpace(conflictingJobKey))
                {
                    return (ServiceResult<JobDto>.Conflict(
                        $"Vehicle {vehicle.VehicleNumber} is already scheduled on {logReq.WorkDate:dd MMM yyyy} ({conflictingJobKey})."),
                        null, maxKm, touchedVehicles, touchedImplements);
                }

                if (builtLogs.Any(prev => prev.VehicleId == vehicle.VehicleId && prev.WorkDate == logReq.WorkDate))
                {
                    return (ServiceResult<JobDto>.Conflict(
                        $"Vehicle {vehicle.VehicleNumber} is already scheduled on {logReq.WorkDate:dd MMM yyyy} (log #{logNum})."),
                        null, maxKm, touchedVehicles, touchedImplements);
                }
            }

            RateCard? selectedRateCard = null;
            if (logReq.RateCardId.HasValue)
            {
                if (!rateCards.TryGetValue(logReq.RateCardId.Value, out selectedRateCard))
                    return (ServiceResult<JobDto>.NotFound($"Rate card {logReq.RateCardId.Value} not found (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                var keepingExistingCard = matchedExistingLog?.RateCardId == selectedRateCard.RateCardId;
                if (!selectedRateCard.IsActive && !keepingExistingCard)
                    return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' is inactive (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                if (selectedRateCard.ImplementAssetId.HasValue && selectedRateCard.ImplementAssetId.Value != logReq.ImplementAssetId)
                    return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' is for a different implement asset (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                if (selectedRateCard.ImplementMasterId.HasValue &&
                    (selectedImplement == null || selectedImplement.ImplementMasterId != selectedRateCard.ImplementMasterId.Value))
                    return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' is for a different implement master (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                if (selectedRateCard.VehicleId.HasValue && selectedRateCard.VehicleId.Value != logReq.VehicleId)
                    return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' is for a different vehicle (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                if (!selectedRateCard.VehicleId.HasValue &&
                    !selectedRateCard.ImplementAssetId.HasValue &&
                    !selectedRateCard.ImplementMasterId.HasValue &&
                    selectedRateCard.VehicleTypeId.HasValue &&
                    selectedRateCard.VehicleTypeId.Value != vehicle.VehicleTypeId)
                    return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' does not match vehicle type for {vehicle.VehicleNumber} (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                if (selectedRateCard.CustomerId.HasValue && selectedRateCard.CustomerId.Value != customerId)
                    return (ServiceResult<JobDto>.BadRequest($"Rate card '{selectedRateCard.RateCardName}' belongs to a different customer contract (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);
            }

            if (logReq.BillingItems == null || logReq.BillingItems.Count == 0)
                return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum} must contain at least one billing item."), null, maxKm, touchedVehicles, touchedImplements);

            var existingBillingById = matchedExistingLog?.BillingItems.ToDictionary(b => b.JobBillingItemId) ?? new Dictionary<long, JobBillingItem>();
            var seenBillingIds = new HashSet<long>();
            var billingItems = new List<JobBillingItem>(logReq.BillingItems.Count);
            foreach (var b in logReq.BillingItems)
            {
                if (b.JobBillingItemId.HasValue)
                {
                    if (matchedExistingLog == null || !existingBillingById.ContainsKey(b.JobBillingItemId.Value))
                        return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Billing item {b.JobBillingItemId.Value} does not belong to this vehicle log."), null, maxKm, touchedVehicles, touchedImplements);
                    if (!seenBillingIds.Add(b.JobBillingItemId.Value))
                        return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Duplicate JobBillingItemId {b.JobBillingItemId.Value}."), null, maxKm, touchedVehicles, touchedImplements);
                }

                if (selectedRateCard != null)
                {
                    var matchingRateItem = selectedRateCard.Items.FirstOrDefault(ri => !ri.IsDelete && ri.ChargeType == b.ChargeType && ri.UnitType == b.UnitType);
                    if (matchingRateItem is { IsMandatory: true, MinUnits: > 0 } && b.Quantity < matchingRateItem.MinUnits.Value)
                        return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: {b.ChargeType} ({b.UnitType}) requires at least {matchingRateItem.MinUnits.Value} minimum units."), null, maxKm, touchedVehicles, touchedImplements);
                }

                var lineAmt = Math.Round(b.Quantity * b.RatePerUnit, 2, MidpointRounding.AwayFromZero);
                billingItems.Add(new JobBillingItem
                {
                    JobBillingItemId = b.JobBillingItemId ?? 0,
                    TenantId = tenantId,
                    ChargeType = b.ChargeType,
                    UnitType = b.UnitType,
                    Quantity = b.Quantity,
                    RatePerUnit = b.RatePerUnit,
                    Amount = lineAmt,
                    Description = NormalizeOptional(b.Description)
                });
            }

            var lineTotal = billingItems.Sum(b => b.Amount);

            if (selectedRateCard != null)
            {
                var mandatoryGroups = selectedRateCard.Items
                    .Where(ri => !ri.IsDelete && ri.IsMandatory)
                    .GroupBy(ri => ri.ChargeType);

                foreach (var group in mandatoryGroups)
                {
                    var satisfied = billingItems.Any(b =>
                        b.ChargeType == group.Key &&
                        group.Any(ri => ri.UnitType == b.UnitType));

                    if (!satisfied)
                    {
                        return (ServiceResult<JobDto>.BadRequest(
                            $"Vehicle log #{logNum}: Rate card '{selectedRateCard.RateCardName}' requires a mandatory {group.Key} billing item."),
                            null, maxKm, touchedVehicles, touchedImplements);
                    }
                }
            }

            if (logReq.EndReading.HasValue && billingItems.Any(b => b.UnitType == UnitsType.Kilometers))
            {
                if (!maxKm.TryGetValue(vehicle.VehicleId, out var curMax) || logReq.EndReading.Value > curMax)
                    maxKm[vehicle.VehicleId] = logReq.EndReading.Value;
            }

            var existingCrewById = matchedExistingLog?.CrewAssignments.ToDictionary(c => c.JobCrewId) ?? new Dictionary<long, JobCrewAssignment>();
            var seenCrewIds = new HashSet<long>();
            var seenCrewRoleKeys = new HashSet<(long UserId, long RoleId)>();

            var crewEntities = new List<JobCrewAssignment>(logReq.CrewAssignments.Count);
            foreach (var c in logReq.CrewAssignments)
            {
                if (c.JobCrewId.HasValue)
                {
                    if (matchedExistingLog == null || !existingCrewById.ContainsKey(c.JobCrewId.Value))
                        return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Crew assignment {c.JobCrewId.Value} does not belong to this vehicle log."), null, maxKm, touchedVehicles, touchedImplements);
                    if (!seenCrewIds.Add(c.JobCrewId.Value))
                        return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Duplicate JobCrewId {c.JobCrewId.Value}."), null, maxKm, touchedVehicles, touchedImplements);
                }

                if (!seenCrewRoleKeys.Add((c.UserId, c.RoleId)))
                    return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Duplicate crew assignment for user {c.UserId} with role {c.RoleId}."), null, maxKm, touchedVehicles, touchedImplements);

                if (!activeUsers.Contains(c.UserId))
                    return (ServiceResult<JobDto>.NotFound($"Crew user {c.UserId} not found or inactive (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                JobCrewAssignment? existingCrew = null;
                if (c.JobCrewId.HasValue)
                    existingCrewById.TryGetValue(c.JobCrewId.Value, out existingCrew);

                var keepingSettledCrewRole = existingCrew is { IsSettled: true } && existingCrew.RoleId == c.RoleId;
                if (!keepingSettledCrewRole && !validCrewRoles.Contains(c.RoleId))
                    return (ServiceResult<JobDto>.NotFound($"Crew role {c.RoleId} not found or inactive (log #{logNum})."), null, maxKm, touchedVehicles, touchedImplements);

                var resolved = SalaryRuleResolver.Resolve(
                    salaryConfigs,
                    c.UserId,
                    c.RoleId,
                    vehicle.VehicleId,
                    vehicle.VehicleTypeId,
                    logReq.ImplementAssetId,
                    logReq.WorkDate);

                long? salaryConfigId = c.SalaryConfigId ?? (resolved.Matched ? resolved.SalaryConfigId : null);
                decimal bataAllowance = Math.Round(c.BataAllowance ?? (resolved.Matched ? resolved.DefaultBata : 0m), 2, MidpointRounding.AwayFromZero);

                decimal earnedAmount;
                if (c.EarnedAmount.HasValue)
                {
                    earnedAmount = Math.Round(c.EarnedAmount.Value, 2, MidpointRounding.AwayFromZero);
                }
                else if (resolved.Matched)
                {
                    var workedUnits = SalaryRuleResolver.InferWorkedUnitsIfNeeded(resolved.SalaryBasis, 0m, billingItems);
                    earnedAmount = SalaryRuleResolver.CalculateEarnedAmount(resolved.SalaryBasis, resolved.RateApplied, workedUnits, lineTotal);
                }
                else
                {
                    earnedAmount = 0m;
                }

                if (existingCrew is { IsSettled: true })
                {
                    if (existingCrew.UserId != c.UserId ||
                        existingCrew.RoleId != c.RoleId ||
                        (c.EarnedAmount.HasValue && earnedAmount != existingCrew.EarnedAmount) ||
                        (c.BataAllowance.HasValue && bataAllowance != (existingCrew.BataAllowance ?? 0m)))
                    {
                        return (ServiceResult<JobDto>.Conflict($"Vehicle log #{logNum}: Crew assignment #{existingCrew.JobCrewId} is already settled and cannot change staff or wage amounts."), null, maxKm, touchedVehicles, touchedImplements);
                    }
                }

                crewEntities.Add(new JobCrewAssignment
                {
                    JobCrewId = c.JobCrewId ?? 0,
                    TenantId = tenantId,
                    UserId = c.UserId,
                    RoleId = c.RoleId,
                    SalaryConfigId = existingCrew?.IsSettled == true ? existingCrew.SalaryConfigId : salaryConfigId,
                    EarnedAmount = existingCrew?.IsSettled == true ? existingCrew.EarnedAmount : earnedAmount,
                    BataAllowance = existingCrew?.IsSettled == true ? existingCrew.BataAllowance : bataAllowance,
                    IsSettled = existingCrew?.IsSettled ?? false,
                    CreatedAt = existingCrew?.CreatedAt ?? now,
                    CreatedBy = existingCrew?.CreatedBy ?? actorUserId
                });
            }

            if (matchedExistingLog != null)
            {
                var settledOmitted = matchedExistingLog.CrewAssignments.FirstOrDefault(oldCrew => oldCrew.IsSettled && !seenCrewIds.Contains(oldCrew.JobCrewId));
                if (settledOmitted != null)
                    return (ServiceResult<JobDto>.Conflict($"Vehicle log #{logNum}: Cannot remove crew assignment #{settledOmitted.JobCrewId} because it has already been settled."), null, maxKm, touchedVehicles, touchedImplements);
            }

            var existingWaitingById = matchedExistingLog?.AdditionalJobs
                .Where(w => !w.IsDelete)
                .ToDictionary(w => w.WaitingId) ?? new Dictionary<long, AdditionalJob>();
            var seenWaitingIds = new HashSet<long>();
            var waitingEntities = new List<AdditionalJob>(logReq.WaitingCharges?.Count ?? 0);

            if (logReq.WaitingCharges != null)
            {
                for (var wIdx = 0; wIdx < logReq.WaitingCharges.Count; wIdx++)
                {
                    var wReq = logReq.WaitingCharges[wIdx];
                    var wNum = wIdx + 1;

                    if (wReq.WaitingId.HasValue)
                    {
                        if (matchedExistingLog == null || !existingWaitingById.ContainsKey(wReq.WaitingId.Value))
                            return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Waiting charge {wReq.WaitingId.Value} does not belong to this vehicle log."), null, maxKm, touchedVehicles, touchedImplements);
                        if (!seenWaitingIds.Add(wReq.WaitingId.Value))
                            return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}: Duplicate WaitingId {wReq.WaitingId.Value}."), null, maxKm, touchedVehicles, touchedImplements);
                    }

                    if (wReq.WaitingEndTime < wReq.WaitingStartTime)
                        return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}, Waiting #{wNum}: WaitingEndTime cannot be earlier than WaitingStartTime."), null, maxKm, touchedVehicles, touchedImplements);

                    decimal waitingAmount;
                    if (wReq.Amount.HasValue)
                    {
                        waitingAmount = Math.Round(wReq.Amount.Value, 2, MidpointRounding.AwayFromZero);
                    }
                    else if (selectedRateCard?.WaitingChargePerHour is > 0)
                    {
                        var hours = (decimal)(wReq.WaitingEndTime - wReq.WaitingStartTime).TotalHours;
                        waitingAmount = Math.Round(hours * selectedRateCard.WaitingChargePerHour.Value, 2, MidpointRounding.AwayFromZero);
                    }
                    else
                    {
                        return (ServiceResult<JobDto>.BadRequest($"Vehicle log #{logNum}, Waiting #{wNum}: Amount is required when WaitingChargePerHour is not configured on the rate card."), null, maxKm, touchedVehicles, touchedImplements);
                    }

                    AdditionalJob? existingWaiting = null;
                    if (wReq.WaitingId.HasValue)
                        existingWaitingById.TryGetValue(wReq.WaitingId.Value, out existingWaiting);

                    waitingEntities.Add(new AdditionalJob
                    {
                        WaitingId = wReq.WaitingId ?? 0,
                        TenantId = tenantId,
                        JobId = existingJob?.JobId ?? 0,
                        JobVehicleLogId = matchedExistingLog?.JobVehicleLogId,
                        WaitingStartTime = wReq.WaitingStartTime.ToUniversalTime(),
                        WaitingEndTime = wReq.WaitingEndTime.ToUniversalTime(),
                        Amount = waitingAmount,
                        Reason = NormalizeOptional(wReq.Reason),
                        CreatedAt = existingWaiting?.CreatedAt ?? now,
                        CreatedBy = existingWaiting?.CreatedBy ?? actorUserId
                    });
                }
            }

            builtLogs.Add(new JobVehicleLog
            {
                JobVehicleLogId = logReq.JobVehicleLogId ?? 0,
                TenantId = tenantId,
                WorkDate = logReq.WorkDate,
                VehicleId = logReq.VehicleId,
                ImplementAssetId = logReq.ImplementAssetId,
                RateCardId = logReq.RateCardId,
                StartReading = logReq.StartReading,
                EndReading = logReq.EndReading,
                StartTime = logReq.StartTime?.ToUniversalTime(),
                EndTime = logReq.EndTime?.ToUniversalTime(),
                LineTotalAmount = lineTotal,
                Remarks = NormalizeOptional(logReq.Remarks),
                CreatedAt = matchedExistingLog?.CreatedAt ?? now,
                CreatedBy = matchedExistingLog?.CreatedBy ?? actorUserId,
                BillingItems = billingItems,
                AdditionalJobs = waitingEntities,
                CrewAssignments = crewEntities
            });
        }

        return (null, builtLogs, maxKm, touchedVehicles, touchedImplements);
    }
}

public class AdditionalJobService : BaseService, IAdditionalJobService
{
    private readonly IOperationsRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public AdditionalJobService(
        IOperationsRepository repo,
        IMemoryCache memoryCache,
        ILogger<AdditionalJobService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<AdditionalJobDto>>> GetAllAsync(long tenantId, long? jobId, PaginationFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var ttl = VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch);
            var suffix = $"job:{jobId?.ToString() ?? "all"}:p:{filter.NormalizedPageNumber}:s:{filter.NormalizedPageSize}:q:{filter.NormalizedSearch ?? string.Empty}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.WaitingCharges,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedAdditionalJobsAsync(tenantId, jobId, filter, ct);
                    return PagedResultDto<AdditionalJobDto>.Create(items.Select(MapWaiting).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                ttl,
                suffix);

            return ServiceResult<PagedResultDto<AdditionalJobDto>>.Ok(paged);
        }, "retrieving waiting charges", ct);

    public Task<ServiceResult<AdditionalJobDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.WaitingCharges,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetAdditionalJobByIdAsync(tenantId, id, ct);
                    return entity == null ? null : MapWaiting(entity);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<AdditionalJobDto>.NotFound($"Additional job entry {id} not found.")
                : ServiceResult<AdditionalJobDto>.Ok(dto);
        }, $"retrieving additional job entry {id}", ct);

    public Task<ServiceResult<AdditionalJobDto>> CreateAsync(long tenantId, long actorUserId, CreateAdditionalJobRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (request.WaitingEndTime < request.WaitingStartTime)
                return ServiceResult<AdditionalJobDto>.BadRequest("WaitingEndTime cannot be earlier than WaitingStartTime.");

            var job = await _repo.GetJobByIdAsync(tenantId, request.JobId, asNoTracking: true, ct);
            if (job == null)
                return ServiceResult<AdditionalJobDto>.NotFound($"Job {request.JobId} not found.");

            if (job.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<AdditionalJobDto>.Conflict("Cannot add waiting charges to a cancelled job.");

            if (request.JobVehicleLogId.HasValue && job.VehicleLogs.All(l => l.JobVehicleLogId != request.JobVehicleLogId.Value))
                return ServiceResult<AdditionalJobDto>.BadRequest($"Vehicle log {request.JobVehicleLogId.Value} does not belong to Job {request.JobId}.");

            var (amountError, resolvedAmount) = await ResolveWaitingAmountAsync(
                tenantId, request.JobId, request.JobVehicleLogId, request.WaitingStartTime, request.WaitingEndTime, request.Amount, ct);
            if (amountError != null)
                return amountError;

            var entity = new AdditionalJob
            {
                TenantId = tenantId,
                JobId = request.JobId,
                JobVehicleLogId = request.JobVehicleLogId,
                WaitingStartTime = request.WaitingStartTime.ToUniversalTime(),
                WaitingEndTime = request.WaitingEndTime.ToUniversalTime(),
                Amount = resolvedAmount,
                Reason = NormalizeOptional(request.Reason),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddAdditionalJobAsync(entity, ct);
            await _repo.RecalculateJobTotalsAsync(tenantId, request.JobId, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            return ServiceResult<AdditionalJobDto>.Created(MapWaiting(created), "Waiting time entry added successfully.");
        }, "creating additional job entry", ct);

    public Task<ServiceResult<AdditionalJobDto>> UpdateAsync(long tenantId, long id, UpdateAdditionalJobRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (request.WaitingEndTime < request.WaitingStartTime)
                return ServiceResult<AdditionalJobDto>.BadRequest("WaitingEndTime cannot be earlier than WaitingStartTime.");

            var entity = await _repo.GetAdditionalJobByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<AdditionalJobDto>.NotFound($"Additional job entry {id} not found.");

            if (entity.Job == null || entity.Job.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<AdditionalJobDto>.Conflict("Cannot modify waiting charges on a deleted or cancelled job.");

            if (request.JobVehicleLogId.HasValue && !await _repo.JobVehicleLogBelongsToJobAsync(tenantId, entity.JobId, request.JobVehicleLogId.Value, ct))
                return ServiceResult<AdditionalJobDto>.BadRequest($"Vehicle log {request.JobVehicleLogId.Value} does not belong to Job {entity.JobId}.");

            var (amountError, resolvedAmount) = await ResolveWaitingAmountAsync(
                tenantId, entity.JobId, request.JobVehicleLogId, request.WaitingStartTime, request.WaitingEndTime, request.Amount, ct);
            if (amountError != null)
                return amountError;

            entity.JobVehicleLogId = request.JobVehicleLogId;
            entity.WaitingStartTime = request.WaitingStartTime.ToUniversalTime();
            entity.WaitingEndTime = request.WaitingEndTime.ToUniversalTime();
            entity.Amount = resolvedAmount;
            entity.Reason = NormalizeOptional(request.Reason);

            await _repo.UpdateAdditionalJobAsync(entity, ct);
            await _repo.RecalculateJobTotalsAsync(tenantId, entity.JobId, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            var reloaded = await _repo.GetAdditionalJobByIdAsync(tenantId, id, ct) ?? entity;
            return ServiceResult<AdditionalJobDto>.Ok(MapWaiting(reloaded), "Waiting time entry updated successfully.");
        }, $"updating additional job entry {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetAdditionalJobByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Additional job entry {id} not found.");

            if (entity.Job == null || entity.Job.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<bool>.Conflict("Cannot delete waiting charges on a deleted or cancelled job.");

            entity.IsDelete = true;
            await _repo.UpdateAdditionalJobAsync(entity, ct);
            await _repo.RecalculateJobTotalsAsync(tenantId, entity.JobId, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Waiting time entry deleted successfully.");
        }, $"deleting additional job entry {id}", ct);

    private async Task<(ServiceResult<AdditionalJobDto>? Error, decimal Amount)> ResolveWaitingAmountAsync(
        long tenantId,
        long jobId,
        long? jobVehicleLogId,
        DateTime startTime,
        DateTime endTime,
        decimal? requestedAmount,
        CancellationToken ct)
    {
        if (requestedAmount.HasValue)
            return (null, Math.Round(requestedAmount.Value, 2, MidpointRounding.AwayFromZero));

        if (!jobVehicleLogId.HasValue)
            return (ServiceResult<AdditionalJobDto>.BadRequest("Amount is required when no vehicle log with WaitingChargePerHour is selected."), 0m);

        var rateCard = await _repo.GetJobVehicleLogRateCardAsync(tenantId, jobId, jobVehicleLogId.Value, ct);
        if (rateCard?.WaitingChargePerHour is not > 0)
            return (ServiceResult<AdditionalJobDto>.BadRequest("Amount is required when the linked vehicle log has no WaitingChargePerHour configured."), 0m);

        var hours = (decimal)(endTime - startTime).TotalHours;
        return (null, Math.Round(hours * rateCard.WaitingChargePerHour.Value, 2, MidpointRounding.AwayFromZero));
    }

    private static AdditionalJobDto MapWaiting(AdditionalJob a) => new()
    {
        WaitingId = a.WaitingId,
        TenantId = a.TenantId,
        JobId = a.JobId,
        JobKey = a.Job?.JobKey,
        JobVehicleLogId = a.JobVehicleLogId,
        VehicleNumber = a.JobVehicleLog?.Vehicle?.VehicleNumber,
        WorkDate = a.JobVehicleLog?.WorkDate,
        WaitingStartTime = a.WaitingStartTime,
        WaitingEndTime = a.WaitingEndTime,
        Amount = a.Amount,
        Reason = a.Reason,
        CreatedAt = a.CreatedAt
    };
}

public class JobPaymentService : BaseService, IJobPaymentService
{
    private readonly IOperationsRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public JobPaymentService(
        IOperationsRepository repo,
        IMemoryCache memoryCache,
        ILogger<JobPaymentService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<JobPaymentDto>>> GetAllAsync(long tenantId, JobPaymentFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var ttl = VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch);
            var suffix = $"job:{filter.JobId?.ToString() ?? "all"}:c:{filter.CustomerId?.ToString() ?? "all"}:jk:{filter.JobKey?.Trim().ToUpperInvariant() ?? "all"}:st:{filter.SettlementStatus?.ToString() ?? "all"}:p:{filter.NormalizedPageNumber}:s:{filter.NormalizedPageSize}:q:{filter.NormalizedSearch ?? string.Empty}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.JobPayments,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedJobPaymentsAsync(tenantId, filter, ct);
                    var customerIds = items.Where(p => p.Job != null).Select(p => p.Job!.CustomerId).Distinct().ToList();
                    var customerNames = await _repo.GetCustomerNamesAsync(tenantId, customerIds, ct);
                    return PagedResultDto<JobPaymentDto>.Create(
                        items.Select(p => MapPayment(p, p.Job != null ? customerNames.GetValueOrDefault(p.Job.CustomerId) : null)).ToList(),
                        total,
                        filter.NormalizedPageNumber,
                        filter.NormalizedPageSize);
                },
                ttl,
                suffix);

            return ServiceResult<PagedResultDto<JobPaymentDto>>.Ok(paged);
        }, "retrieving job payments", ct);

    public Task<ServiceResult<JobPaymentDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.JobPayments,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetJobPaymentByIdAsync(tenantId, id, ct);
                    if (entity == null)
                        return null;

                    var customerNames = entity.Job != null
                        ? await _repo.GetCustomerNamesAsync(tenantId, [entity.Job.CustomerId], ct)
                        : new Dictionary<long, string>();

                    return MapPayment(entity, entity.Job != null ? customerNames.GetValueOrDefault(entity.Job.CustomerId) : null);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<JobPaymentDto>.NotFound($"Job payment {id} not found.")
                : ServiceResult<JobPaymentDto>.Ok(dto);
        }, $"retrieving job payment {id}", ct);

    public Task<ServiceResult<JobPaymentDto>> CreateAsync(long tenantId, long actorUserId, CreateJobPaymentRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var job = await ResolveJobAsync(tenantId, request.JobId, request.JobKey, ct);
            if (job == null)
                return ServiceResult<JobPaymentDto>.NotFound("Referenced Job was not found.");

            if (await ValidatePaymentAsync(tenantId, job, request.CollectedAmount, request.Discount, excludePaymentId: null, ct) is { } validationError)
                return validationError;

            var entity = new JobPayment
            {
                TenantId = tenantId,
                JobId = job.JobId,
                JobKey = job.JobKey,
                CollectedAmount = request.CollectedAmount,
                Discount = request.Discount,
                SettlementStatus = request.SettlementStatus,
                PaymentType = NormalizeOptional(request.PaymentType),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddJobPaymentAsync(entity, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            var customerNames = await _repo.GetCustomerNamesAsync(tenantId, [job.CustomerId], ct);
            return ServiceResult<JobPaymentDto>.Created(
                MapPayment(created, customerNames.GetValueOrDefault(job.CustomerId)),
                "Job payment recorded successfully.");
        }, "recording job payment", ct);

    public Task<ServiceResult<IReadOnlyList<JobPaymentDto>>> CreateClientBatchAsync(
        long tenantId,
        long actorUserId,
        CreateClientBatchJobPaymentRequest request,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!await _repo.CustomerExistsAsync(tenantId, request.CustomerId, ct))
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.NotFound($"Customer user {request.CustomerId} not found.");

            var orderedDistinctJobIds = new List<long>();
            var seen = new HashSet<long>();
            foreach (var jobId in request.JobIds)
            {
                if (jobId > 0 && seen.Add(jobId))
                    orderedDistinctJobIds.Add(jobId);
            }

            if (orderedDistinctJobIds.Count == 0)
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest("Select at least one valid job.");

            var discountTotal = request.Discount ?? 0m;
            var totalToApply = request.CollectedAmount + discountTotal;
            if (totalToApply <= 0m)
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest("CollectedAmount or Discount must be greater than zero.");

            var jobs = await _repo.GetJobsWithPaymentsByIdsAsync(tenantId, orderedDistinctJobIds, ct);
            var jobsById = jobs.ToDictionary(j => j.JobId);

            var selectedRows = new List<(Job Job, decimal RemainingDue)>(orderedDistinctJobIds.Count);
            foreach (var jobId in orderedDistinctJobIds)
            {
                if (!jobsById.TryGetValue(jobId, out var job))
                    return ServiceResult<IReadOnlyList<JobPaymentDto>>.NotFound($"Job {jobId} was not found.");

                if (job.CustomerId != request.CustomerId)
                    return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest($"Job {job.JobKey} does not belong to the selected client.");

                if (job.JobStatus == JobStatusType.Cancelled)
                    return ServiceResult<IReadOnlyList<JobPaymentDto>>.Conflict($"Cannot record payments for cancelled job {job.JobKey}.");

                var existingApplied = job.JobPayments
                    .Where(p => !p.IsDelete)
                    .Sum(p => p.CollectedAmount + (p.Discount ?? 0m));

                var remainingDue = Math.Max(0m, job.TotalAmount - existingApplied);
                if (remainingDue <= 0.01m)
                    return ServiceResult<IReadOnlyList<JobPaymentDto>>.Conflict($"Job {job.JobKey} is already fully paid.");

                selectedRows.Add((job, remainingDue));
            }

            var totalSelectedDue = selectedRows.Sum(r => r.RemainingDue);
            if (totalToApply > totalSelectedDue + 0.01m)
            {
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest(
                    $"Collected + discount ({totalToApply:0.00}) exceeds the selected jobs' total due ({totalSelectedDue:0.00}).");
            }

            var remainingCollected = request.CollectedAmount;
            var remainingDiscount = discountTotal;
            var now = DateTime.UtcNow;
            var paymentType = NormalizeOptional(request.PaymentType);
            var newPayments = new List<JobPayment>();

            foreach (var (job, due) in selectedRows)
            {
                if (remainingCollected <= 0m && remainingDiscount <= 0m)
                    break;

                var allocCollected = Math.Min(due, remainingCollected);
                var dueAfterCash = due - allocCollected;
                var allocDiscount = Math.Min(dueAfterCash, remainingDiscount);
                var appliedForJob = allocCollected + allocDiscount;

                if (appliedForJob <= 0m)
                    continue;

                remainingCollected -= allocCollected;
                remainingDiscount -= allocDiscount;

                var remainingAfter = due - appliedForJob;
                var settlementStatus = remainingAfter <= 0.01m
                    ? SettlementType.Fully_Paid
                    : SettlementType.Partially_Paid;

                newPayments.Add(new JobPayment
                {
                    TenantId = tenantId,
                    JobId = job.JobId,
                    JobKey = job.JobKey,
                    CollectedAmount = Math.Round(allocCollected, 2, MidpointRounding.AwayFromZero),
                    Discount = allocDiscount > 0m ? Math.Round(allocDiscount, 2, MidpointRounding.AwayFromZero) : null,
                    SettlementStatus = settlementStatus,
                    PaymentType = paymentType,
                    CreatedAt = now,
                    CreatedBy = actorUserId
                });
            }

            if (newPayments.Count == 0)
                return ServiceResult<IReadOnlyList<JobPaymentDto>>.BadRequest("Payment amount could not be applied to any selected job.");

            await _repo.AddJobPaymentsBatchAsync(newPayments, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);

            var customerNames = await _repo.GetCustomerNamesAsync(tenantId, [request.CustomerId], ct);
            var customerName = customerNames.GetValueOrDefault(request.CustomerId);
            foreach (var p in newPayments)
            {
                p.Job = jobsById[p.JobId];
            }

            var dtos = newPayments.Select(p => MapPayment(p, customerName)).ToList();
            return ServiceResult<IReadOnlyList<JobPaymentDto>>.Created(
                dtos,
                $"Recorded payment across {dtos.Count} job(s).");
        }, "recording client batch job payment", ct);

    public Task<ServiceResult<JobPaymentDto>> UpdateAsync(long tenantId, long id, long actorUserId, UpdateJobPaymentRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetJobPaymentByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<JobPaymentDto>.NotFound($"Job payment {id} not found.");

            var job = await ResolveJobAsync(tenantId, request.JobId, request.JobKey, ct);
            if (job == null)
                return ServiceResult<JobPaymentDto>.NotFound("Referenced Job was not found.");

            if (await ValidatePaymentAsync(tenantId, job, request.CollectedAmount, request.Discount, excludePaymentId: id, ct) is { } validationError)
                return validationError;

            entity.JobId = job.JobId;
            entity.JobKey = job.JobKey;
            entity.CollectedAmount = request.CollectedAmount;
            entity.Discount = request.Discount;
            entity.SettlementStatus = request.SettlementStatus;
            entity.PaymentType = NormalizeOptional(request.PaymentType);
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = actorUserId;

            await _repo.UpdateJobPaymentAsync(entity, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            var reloaded = await _repo.GetJobPaymentByIdAsync(tenantId, id, ct) ?? entity;
            var customerNames = await _repo.GetCustomerNamesAsync(tenantId, [job.CustomerId], ct);
            return ServiceResult<JobPaymentDto>.Ok(
                MapPayment(reloaded, customerNames.GetValueOrDefault(job.CustomerId)),
                "Job payment updated successfully.");
        }, $"updating job payment {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetJobPaymentByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Job payment {id} not found.");

            if (entity.Job == null || entity.Job.JobStatus == JobStatusType.Cancelled)
                return ServiceResult<bool>.Conflict("Cannot delete payments on a deleted or cancelled job.");

            entity.IsDelete = true;
            await _repo.UpdateJobPaymentAsync(entity, ct);
            TramsCacheInvalidator.OnJobMutation(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Job payment deleted successfully.");
        }, $"deleting job payment {id}", ct);

    private async Task<ServiceResult<JobPaymentDto>?> ValidatePaymentAsync(
        long tenantId,
        Job job,
        decimal collectedAmount,
        decimal? discount,
        long? excludePaymentId,
        CancellationToken ct)
    {
        if (job.JobStatus == JobStatusType.Cancelled)
            return ServiceResult<JobPaymentDto>.Conflict("Cannot record or modify payments for a cancelled job.");

        var discountAmt = discount ?? 0m;
        if (collectedAmount == 0m && discountAmt == 0m)
            return ServiceResult<JobPaymentDto>.BadRequest("CollectedAmount or Discount must be greater than zero.");

        var (existingCollected, existingDiscount, _) = await _repo.GetActiveJobPaymentTotalsAsync(tenantId, job.JobId, excludePaymentId, ct);
        var cumulativeApplied = existingCollected + existingDiscount + collectedAmount + discountAmt;
        if (job.TotalAmount > 0m && cumulativeApplied > job.TotalAmount + 0.01m)
        {
            var remaining = Math.Max(0m, job.TotalAmount - existingCollected - existingDiscount);
            return ServiceResult<JobPaymentDto>.BadRequest(
                $"Collected + discount ({collectedAmount + discountAmt:0.00}) exceeds the remaining job balance ({remaining:0.00}).");
        }

        return null;
    }

    private async Task<Job?> ResolveJobAsync(long tenantId, long? jobId, string? jobKey, CancellationToken ct)
    {
        if (jobId.HasValue)
            return await _repo.GetJobByIdAsync(tenantId, jobId.Value, asNoTracking: true, ct);

        if (!string.IsNullOrWhiteSpace(jobKey))
            return await _repo.GetJobByKeyAsync(tenantId, jobKey.Trim().ToUpperInvariant(), ct);

        return null;
    }

    private static JobPaymentDto MapPayment(JobPayment p, string? customerName = null) => new()
    {
        JobPaymentId = p.JobPaymentId,
        TenantId = p.TenantId,
        JobId = p.JobId,
        JobKey = p.Job?.JobKey ?? p.JobKey,
        CustomerId = p.Job?.CustomerId,
        CustomerName = customerName,
        JobTotalAmount = p.Job?.TotalAmount,
        CollectedAmount = p.CollectedAmount,
        Discount = p.Discount,
        SettlementStatus = p.SettlementStatus,
        PaymentType = p.PaymentType,
        CreatedAt = p.CreatedAt,
        UpdatedAt = p.UpdatedAt
    };
}
