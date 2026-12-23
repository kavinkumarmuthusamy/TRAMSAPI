using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public partial class FinancialRepository
{
    // ── SalaryConfigs ─────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<SalaryConfig> Items, int TotalCount)> GetPagedSalaryConfigsAsync(
        long tenantId,
        SalaryConfigFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.SalaryConfigs
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId);

        if (filter.UserId.HasValue)
            query = query.Where(s => s.UserId == filter.UserId.Value);

        if (filter.RoleId.HasValue)
            query = query.Where(s => s.RoleId == filter.RoleId.Value);

        if (filter.VehicleTypeId.HasValue)
            query = query.Where(s => s.VehicleTypeId == filter.VehicleTypeId.Value);

        if (filter.VehicleId.HasValue)
            query = query.Where(s => s.VehicleId == filter.VehicleId.Value);

        if (filter.SalaryBasis.HasValue)
            query = query.Where(s => s.SalaryBasis == filter.SalaryBasis.Value);

        if (filter.IsTemporaryOverride.HasValue)
            query = query.Where(s => s.IsTemporaryOverride == filter.IsTemporaryOverride.Value);

        if (filter.IsActive.HasValue)
            query = query.Where(s => s.IsActive == filter.IsActive.Value);

        if (filter.NormalizedSearch is { } search)
        {
            query = query.Where(s =>
                (s.User != null && s.User.Name.ToLower().Contains(search)) ||
                (s.Role != null && s.Role.RoleName.ToLower().Contains(search)) ||
                (s.VehicleType != null && s.VehicleType.TypeName.ToLower().Contains(search)) ||
                (s.Vehicle != null && s.Vehicle.VehicleNumber.ToLower().Contains(search)) ||
                (s.Notes != null && s.Notes.ToLower().Contains(search)));
        }

        var pagedQuery = query
            .OrderByDescending(s => s.IsTemporaryOverride)
            .ThenByDescending(s => s.EffectiveFrom)
            .ThenByDescending(s => s.SalaryConfigId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(s => new SalaryConfig
            {
                SalaryConfigId = s.SalaryConfigId,
                TenantId = s.TenantId,
                UserId = s.UserId,
                RoleId = s.RoleId,
                VehicleTypeId = s.VehicleTypeId,
                VehicleId = s.VehicleId,
                ImplementAssetId = s.ImplementAssetId,
                SalaryBasis = s.SalaryBasis,
                SalaryAmount = s.SalaryAmount,
                DefaultBata = s.DefaultBata,
                EffectiveFrom = s.EffectiveFrom,
                EffectiveTo = s.EffectiveTo,
                IsTemporaryOverride = s.IsTemporaryOverride,
                Notes = s.Notes,
                IsActive = s.IsActive,
                CreatedAt = s.CreatedAt,
                CreatedBy = s.CreatedBy,
                User = s.User == null ? null : new User { UserId = s.User.UserId, Name = s.User.Name },
                Role = s.Role == null ? null : new Role { RoleId = s.Role.RoleId, RoleName = s.Role.RoleName },
                VehicleType = s.VehicleType == null ? null : new VehicleType { VehicleTypeId = s.VehicleType.VehicleTypeId, TypeName = s.VehicleType.TypeName },
                Vehicle = s.Vehicle == null ? null : new Vehicle { VehicleId = s.Vehicle.VehicleId, VehicleNumber = s.Vehicle.VehicleNumber },
                ImplementAsset = s.ImplementAsset == null ? null : new ImplementAsset { ImplementAssetId = s.ImplementAsset.ImplementAssetId, ImplementCode = s.ImplementAsset.ImplementCode }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<SalaryConfig?> GetSalaryConfigByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        _context.SalaryConfigs
            .Include(s => s.User)
            .Include(s => s.Role)
            .Include(s => s.VehicleType)
            .Include(s => s.Vehicle)
            .Include(s => s.ImplementAsset)
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.SalaryConfigId == id, ct);

    public async Task<(IReadOnlyList<SalaryConfig> Configs, long? VehicleTypeId)> GetSalaryRuleResolutionDataAsync(
        long tenantId,
        long userId,
        long? vehicleId,
        CancellationToken ct = default)
    {
        var configs = await _context.SalaryConfigs
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IsActive && (c.UserId == userId || c.UserId == null))
            .ToListAsync(ct);

        long? vehicleTypeId = null;
        if (vehicleId.HasValue)
        {
            vehicleTypeId = await _context.Vehicles
                .AsNoTracking()
                .Where(v => v.TenantId == tenantId && v.VehicleId == vehicleId.Value)
                .Select(v => (long?)v.VehicleTypeId)
                .FirstOrDefaultAsync(ct);
        }

        return (configs, vehicleTypeId);
    }

    public async Task<MonthlyPayrollContextData?> GetMonthlyPayrollContextAsync(
        long tenantId,
        long userId,
        int year,
        int month,
        CancellationToken ct = default)
    {
        var user = await _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.UserId == userId)
            .Select(u => new { u.UserId, u.Name })
            .FirstOrDefaultAsync(ct);

        if (user == null)
            return null;

        var startDate = new DateOnly(year, month, 1);
        var endDate = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        var startUtc = DateTime.SpecifyKind(startDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
        var endUtc = DateTime.SpecifyKind(endDate.ToDateTime(TimeOnly.MaxValue), DateTimeKind.Utc);

        var configs = await _context.SalaryConfigs
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.IsActive && (c.UserId == userId || c.UserId == null))
            .ToListAsync(ct);

        var assignments = await _context.JobCrewAssignments
            .AsNoTracking()
            .Include(c => c.JobVehicleLog)
            .Include(c => c.SalaryConfig)
            .Where(c => c.TenantId == tenantId
                        && c.UserId == userId
                        && c.JobVehicleLog != null
                        && !c.JobVehicleLog.IsDelete
                        && c.JobVehicleLog.Job != null
                        && !c.JobVehicleLog.Job.IsDelete
                        && c.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled
                        && c.JobVehicleLog.WorkDate >= startDate
                        && c.JobVehicleLog.WorkDate <= endDate)
            .ToListAsync(ct);

        var paidSoFar = await _context.AmountTallies
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId
                        && t.UserId == userId
                        && t.CreatedAt >= startUtc
                        && t.CreatedAt <= endUtc
                        && (t.TransactionType == TransactionType.Salary || t.TransactionType == TransactionType.Bonus)
                        && (!t.JobCrewId.HasValue ||
                            (t.JobCrewAssignment != null &&
                             !t.JobCrewAssignment.IsDelete &&
                             t.JobCrewAssignment.JobVehicleLog != null &&
                             !t.JobCrewAssignment.JobVehicleLog.IsDelete &&
                             t.JobCrewAssignment.JobVehicleLog.Job != null &&
                             !t.JobCrewAssignment.JobVehicleLog.Job.IsDelete &&
                             t.JobCrewAssignment.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)))
            .SumAsync(t => (decimal?)t.Amount + (t.Incentive ?? 0m), ct) ?? 0m;

        return new MonthlyPayrollContextData
        {
            UserName = user.Name,
            Configs = configs,
            CrewAssignments = assignments,
            PaidSoFar = paidSoFar
        };
    }

    public async Task<SalaryReferenceValidationResult> ValidateSalaryReferencesAsync(
        long tenantId,
        long? userId,
        long roleId,
        long? vehicleTypeId,
        long? vehicleId,
        long? implementAssetId,
        CancellationToken ct = default)
    {
        var check = await _context.TablesList
            .AsNoTracking()
            .Select(_ => new
            {
                UserName = userId.HasValue
                    ? _context.Users
                        .Where(u => u.TenantId == tenantId && u.UserId == userId.Value)
                        .Select(u => u.Name)
                        .FirstOrDefault()
                    : null,
                RoleName = _context.Roles
                    .Where(r => (r.TenantId == tenantId || r.TenantId == 0) &&
                                r.RoleId == roleId &&
                                r.IsActive &&
                                !r.IsSystemRole &&
                                r.RoleName.ToLower() != "developer")
                    .Select(r => r.RoleName)
                    .FirstOrDefault(),
                VehicleTypeName = vehicleTypeId.HasValue
                    ? _context.VehicleTypes
                        .Where(t => (t.TenantId == tenantId || t.TenantId == 0) &&
                                    t.VehicleTypeId == vehicleTypeId.Value &&
                                    t.Status != VehicleMasterStatus.Deleted)
                        .Select(t => t.TypeName)
                        .FirstOrDefault()
                    : null,
                VehicleNumber = vehicleId.HasValue
                    ? _context.Vehicles
                        .Where(v => v.TenantId == tenantId && v.VehicleId == vehicleId.Value)
                        .Select(v => v.VehicleNumber)
                        .FirstOrDefault()
                    : null,
                ImplementCode = implementAssetId.HasValue
                    ? _context.ImplementAssets
                        .Where(i => i.TenantId == tenantId && i.ImplementAssetId == implementAssetId.Value)
                        .Select(i => i.ImplementCode)
                        .FirstOrDefault()
                    : null
            })
            .FirstAsync(ct);

        return new SalaryReferenceValidationResult(
            !userId.HasValue || check.UserName != null,
            check.UserName,
            check.RoleName != null,
            check.RoleName,
            !vehicleTypeId.HasValue || check.VehicleTypeName != null,
            check.VehicleTypeName,
            !vehicleId.HasValue || check.VehicleNumber != null,
            check.VehicleNumber,
            !implementAssetId.HasValue || check.ImplementCode != null,
            check.ImplementCode);
    }

    public async Task<SalaryConfig> AddSalaryConfigAsync(SalaryConfig entity, CancellationToken ct = default)
    {
        await _context.SalaryConfigs.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetSalaryConfigByIdAsync(entity.TenantId, entity.SalaryConfigId, ct))!;
    }

    public async Task<SalaryConfig> AddSalaryConfigWithoutReloadAsync(SalaryConfig entity, CancellationToken ct = default)
    {
        await _context.SalaryConfigs.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public async Task UpdateSalaryConfigAsync(SalaryConfig entity, CancellationToken ct = default)
    {
        if (_context.Entry(entity).State == EntityState.Detached)
            _context.SalaryConfigs.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    public Task<bool> UserExistsAsync(long tenantId, long userId, CancellationToken ct = default) =>
        _context.Users.AnyAsync(u => u.TenantId == tenantId && u.UserId == userId, ct);

    public Task<string?> GetUserNameByIdAsync(long tenantId, long userId, CancellationToken ct = default) =>
        _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.UserId == userId)
            .Select(u => (string?)u.Name)
            .FirstOrDefaultAsync(ct);

    public Task<bool> RoleExistsForCrewAsync(long tenantId, long roleId, CancellationToken ct = default) =>
        _context.Roles.AnyAsync(r =>
            (r.TenantId == tenantId || r.TenantId == 0) &&
            r.RoleId == roleId &&
            r.IsActive &&
            !r.IsSystemRole &&
            r.RoleName.ToLower() != "developer", ct);

    public Task<bool> VehicleTypeExistsAsync(long tenantId, long vehicleTypeId, CancellationToken ct = default) =>
        _context.VehicleTypes.AnyAsync(t =>
            (t.TenantId == tenantId || t.TenantId == 0) &&
            t.VehicleTypeId == vehicleTypeId &&
            t.Status != VehicleMasterStatus.Deleted, ct);

    public Task<bool> VehicleExistsAsync(long tenantId, long vehicleId, CancellationToken ct = default) =>
        _context.Vehicles.AnyAsync(v => v.TenantId == tenantId && v.VehicleId == vehicleId, ct);

    public Task<bool> ImplementAssetExistsAsync(long tenantId, long implementAssetId, CancellationToken ct = default) =>
        _context.ImplementAssets.AnyAsync(i => i.TenantId == tenantId && i.ImplementAssetId == implementAssetId, ct);

}
