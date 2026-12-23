using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class OperationsRepository : IOperationsRepository
{
    private readonly ApplicationDbContext _context;

    public OperationsRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    // ── RateCards ─────────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<RateCard> Items, int TotalCount)> GetPagedRateCardsAsync(
        long tenantId,
        RateCardFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.RateCards
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId);

        if (filter.VehicleTypeId.HasValue)
            query = query.Where(r => r.VehicleTypeId == filter.VehicleTypeId.Value);

        if (filter.VehicleId.HasValue)
            query = query.Where(r => r.VehicleId == filter.VehicleId.Value);

        if (filter.ImplementMasterId.HasValue)
            query = query.Where(r => r.ImplementMasterId == filter.ImplementMasterId.Value);

        if (filter.ImplementAssetId.HasValue)
            query = query.Where(r => r.ImplementAssetId == filter.ImplementAssetId.Value);

        if (filter.CustomerId.HasValue)
            query = query.Where(r => r.CustomerId == filter.CustomerId.Value);

        if (filter.IsActive.HasValue)
            query = query.Where(r => r.IsActive == filter.IsActive.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(r =>
                r.RateCardName.ToLower().Contains(s) ||
                (r.Description != null && r.Description.ToLower().Contains(s)) ||
                (r.VehicleType != null && r.VehicleType.TypeName.ToLower().Contains(s)) ||
                (r.Vehicle != null && r.Vehicle.VehicleNumber.ToLower().Contains(s)) ||
                (r.ImplementMaster != null && r.ImplementMaster.ImplementationName.ToLower().Contains(s)) ||
                (r.ImplementAsset != null && (r.ImplementAsset.ImplementCode.ToLower().Contains(s) ||
                                              (r.ImplementAsset.Name != null && r.ImplementAsset.Name.ToLower().Contains(s)))));
        }

        var pagedQuery = query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.RateCardId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(r => new RateCard
            {
                RateCardId = r.RateCardId,
                TenantId = r.TenantId,
                RateCardName = r.RateCardName,
                VehicleTypeId = r.VehicleTypeId,
                VehicleId = r.VehicleId,
                ImplementMasterId = r.ImplementMasterId,
                ImplementAssetId = r.ImplementAssetId,
                CustomerId = r.CustomerId,
                WaitingChargePerHour = r.WaitingChargePerHour,
                IsActive = r.IsActive,
                Description = r.Description,
                CreatedAt = r.CreatedAt,
                UpdatedAt = r.UpdatedAt,
                VehicleType = r.VehicleType == null ? null : new VehicleType { VehicleTypeId = r.VehicleType.VehicleTypeId, TypeName = r.VehicleType.TypeName },
                Vehicle = r.Vehicle == null ? null : new Vehicle { VehicleId = r.Vehicle.VehicleId, VehicleNumber = r.Vehicle.VehicleNumber },
                ImplementMaster = r.ImplementMaster == null ? null : new ImplementationMaster
                {
                    ImplementationMasterId = r.ImplementMaster.ImplementationMasterId,
                    ImplementationName = r.ImplementMaster.ImplementationName
                },
                ImplementAsset = r.ImplementAsset == null ? null : new ImplementAsset
                {
                    ImplementAssetId = r.ImplementAsset.ImplementAssetId,
                    ImplementCode = r.ImplementAsset.ImplementCode,
                    Name = r.ImplementAsset.Name
                },
                Items = r.Items
                    .OrderBy(i => i.ChargeType)
                    .ThenBy(i => i.RateCardItemId)
                    .Select(i => new RateCardItem
                    {
                        RateCardItemId = i.RateCardItemId,
                        TenantId = i.TenantId,
                        RateCardId = i.RateCardId,
                        ChargeType = i.ChargeType,
                        UnitType = i.UnitType,
                        UnitRate = i.UnitRate,
                        MinUnits = i.MinUnits,
                        IsMandatory = i.IsMandatory
                    })
                    .ToList()
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<RateCard?> GetRateCardByIdAsync(long tenantId, long id, bool asNoTracking = false, CancellationToken ct = default)
    {
        var query = _context.RateCards.AsQueryable();
        if (asNoTracking)
            query = query.AsNoTracking();

        return query
            .Include(r => r.VehicleType)
            .Include(r => r.Vehicle)
            .Include(r => r.ImplementMaster)
            .Include(r => r.ImplementAsset)
            .Include(r => r.Items)
            .FirstOrDefaultAsync(r => r.TenantId == tenantId && r.RateCardId == id, ct);
    }

    public async Task<RateCard> AddRateCardAsync(RateCard entity, CancellationToken ct = default)
    {
        await _context.RateCards.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetRateCardByIdAsync(entity.TenantId, entity.RateCardId, asNoTracking: true, ct))!;
    }

    public async Task UpdateRateCardAsync(RateCard entity, IReadOnlyList<RateCardItem>? replaceItems = null, CancellationToken ct = default)
    {
        if (replaceItems != null)
        {
            await _context.ExecuteInTransactionAsync(async token =>
            {
                foreach (var oldItem in entity.Items.ToList())
                {
                    oldItem.IsDelete = true;
                }

                foreach (var newItem in replaceItems)
                {
                    entity.Items.Add(newItem);
                }

                await _context.SaveChangesAsync(token);
            }, ct);
            return;
        }

        _context.RateCards.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    // ── Jobs & Multi-Vehicle Logs ─────────────────────────────────────────────
}
