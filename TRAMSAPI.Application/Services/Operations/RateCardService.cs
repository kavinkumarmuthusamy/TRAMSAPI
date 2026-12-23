using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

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
