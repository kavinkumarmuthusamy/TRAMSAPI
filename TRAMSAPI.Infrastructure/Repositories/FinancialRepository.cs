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

public class FinancialRepository : IFinancialRepository
{
    private readonly ApplicationDbContext _context;

    public FinancialRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    // ── AccountNumbers ────────────────────────────────────────────────────────
    public async Task<(IReadOnlyList<AccountNumber> Items, int TotalCount)> GetPagedAccountsAsync(
        long tenantId,
        long? userId,
        PaginationFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.AccountNumbers
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId);

        if (userId.HasValue)
            query = query.Where(a => a.UserId == userId.Value);

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(a =>
                a.Nonencrypted.ToString().Contains(s) ||
                a.BankName.ToLower().Contains(s) ||
                a.IFSC.ToLower().Contains(s) ||
                (a.User != null && a.User.Name.ToLower().Contains(s)));
        }

        var pagedQuery = query
            .OrderByDescending(a => a.CreatedAt)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(a => new AccountNumber
            {
                AccountId = a.AccountId,
                TenantId = a.TenantId,
                UserId = a.UserId,
                AccountNo = a.AccountNo,
                Nonencrypted = a.Nonencrypted,
                BankName = a.BankName,
                IFSC = a.IFSC,
                BranchName = a.BranchName,
                MobileNumber = a.MobileNumber,
                CreatedAt = a.CreatedAt,
                CreatedBy = a.CreatedBy,
                User = a.User == null ? null : new User { UserId = a.User.UserId, Name = a.User.Name }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<AccountNumber?> GetAccountByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        _context.AccountNumbers
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.AccountId == id, ct);

    public async Task<AccountNumber> AddAccountAsync(AccountNumber entity, CancellationToken ct = default)
    {
        await _context.AccountNumbers.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public async Task UpdateAccountAsync(AccountNumber entity, CancellationToken ct = default)
    {
        if (_context.Entry(entity).State == EntityState.Detached)
            _context.AccountNumbers.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

    // ── AmountTallies & Crew Settlement ───────────────────────────────────────
    public async Task<(IReadOnlyList<AmountTally> Items, int TotalCount)> GetPagedTalliesAsync(
        long tenantId,
        AmountTallyFilterDto filter,
        CancellationToken ct = default)
    {
        var query = _context.AmountTallies
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId &&
                        (!t.JobCrewId.HasValue ||
                         (t.JobCrewAssignment != null &&
                          !t.JobCrewAssignment.IsDelete &&
                          t.JobCrewAssignment.JobVehicleLog != null &&
                          !t.JobCrewAssignment.JobVehicleLog.IsDelete &&
                          t.JobCrewAssignment.JobVehicleLog.Job != null &&
                          !t.JobCrewAssignment.JobVehicleLog.Job.IsDelete &&
                          t.JobCrewAssignment.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)));

        if (filter.UserId.HasValue)
            query = query.Where(t => t.UserId == filter.UserId.Value);

        if (filter.JobCrewId.HasValue)
            query = query.Where(t => t.JobCrewId == filter.JobCrewId.Value);

        if (filter.TransactionType.HasValue)
            query = query.Where(t => t.TransactionType == filter.TransactionType.Value);

        if (filter.FromDate.HasValue)
            query = query.Where(t => t.CreatedAt >= DateTime.SpecifyKind(filter.FromDate.Value, DateTimeKind.Utc));

        if (filter.ToDate.HasValue)
            query = query.Where(t => t.CreatedAt <= DateTime.SpecifyKind(filter.ToDate.Value, DateTimeKind.Utc));

        if (filter.NormalizedSearch is { } s)
        {
            query = query.Where(t =>
                (t.User != null && (t.User.Name.ToLower().Contains(s) || t.User.PhoneNo.ToLower().Contains(s))) ||
                (t.JobCrewAssignment != null && t.JobCrewAssignment.JobVehicleLog != null &&
                 t.JobCrewAssignment.JobVehicleLog.Job != null &&
                 t.JobCrewAssignment.JobVehicleLog.Job.JobKey.ToLower().Contains(s)));
        }

        var pagedQuery = query
            .OrderByDescending(t => t.CreatedAt)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(t => new AmountTally
            {
                AmountTallyId = t.AmountTallyId,
                TenantId = t.TenantId,
                UserId = t.UserId,
                JobCrewId = t.JobCrewId,
                Amount = t.Amount,
                TransactionType = t.TransactionType,
                Incentive = t.Incentive,
                CreatedAt = t.CreatedAt,
                CreatedBy = t.CreatedBy,
                User = t.User == null ? null : new User { UserId = t.User.UserId, Name = t.User.Name },
                JobCrewAssignment = t.JobCrewAssignment == null ? null : new JobCrewAssignment
                {
                    JobCrewId = t.JobCrewAssignment.JobCrewId,
                    RoleId = t.JobCrewAssignment.RoleId,
                    Role = t.JobCrewAssignment.Role == null ? null : new Role
                    {
                        RoleId = t.JobCrewAssignment.Role.RoleId,
                        RoleName = t.JobCrewAssignment.Role.RoleName
                    },
                    JobVehicleLog = t.JobCrewAssignment.JobVehicleLog == null ? null : new JobVehicleLog
                    {
                        WorkDate = t.JobCrewAssignment.JobVehicleLog.WorkDate,
                        Vehicle = t.JobCrewAssignment.JobVehicleLog.Vehicle == null ? null : new Vehicle { VehicleNumber = t.JobCrewAssignment.JobVehicleLog.Vehicle.VehicleNumber },
                        Job = t.JobCrewAssignment.JobVehicleLog.Job == null ? null : new Job { JobKey = t.JobCrewAssignment.JobVehicleLog.Job.JobKey }
                    }
                }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, ct);
    }

    public Task<AmountTally?> GetTallyByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        _context.AmountTallies
            .Include(t => t.User)
            .Include(t => t.JobCrewAssignment)
                .ThenInclude(c => c!.Role)
            .Include(t => t.JobCrewAssignment)
                .ThenInclude(c => c!.JobVehicleLog)
                    .ThenInclude(l => l!.Job)
            .Include(t => t.JobCrewAssignment)
                .ThenInclude(c => c!.JobVehicleLog)
                    .ThenInclude(l => l!.Vehicle)
            .FirstOrDefaultAsync(t =>
                t.TenantId == tenantId &&
                t.AmountTallyId == id &&
                (!t.JobCrewId.HasValue ||
                 (t.JobCrewAssignment != null &&
                  !t.JobCrewAssignment.IsDelete &&
                  t.JobCrewAssignment.JobVehicleLog != null &&
                  !t.JobCrewAssignment.JobVehicleLog.IsDelete &&
                  t.JobCrewAssignment.JobVehicleLog.Job != null &&
                  !t.JobCrewAssignment.JobVehicleLog.Job.IsDelete &&
                  t.JobCrewAssignment.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)), ct);

    public async Task<IReadOnlyList<UnsettledCrewAssignmentDto>> GetUnsettledCrewAssignmentsAsync(
        long tenantId,
        long? userId,
        CancellationToken ct = default)
    {
        var query = _context.JobCrewAssignments
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId &&
                        !c.IsDelete &&
                        !c.IsSettled &&
                        c.User != null &&
                        !c.User.IsDelete &&
                        c.JobVehicleLog != null &&
                        !c.JobVehicleLog.IsDelete &&
                        c.JobVehicleLog.Job != null &&
                        !c.JobVehicleLog.Job.IsDelete &&
                        c.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled);

        if (userId.HasValue)
            query = query.Where(c => c.UserId == userId.Value);

        return await query
            .OrderByDescending(c => c.JobVehicleLog!.WorkDate)
            .ThenByDescending(c => c.JobCrewId)
            .Select(c => new UnsettledCrewAssignmentDto
            {
                JobCrewId = c.JobCrewId,
                JobId = c.JobVehicleLog!.JobId,
                JobKey = c.JobVehicleLog.Job!.JobKey,
                JobVehicleLogId = c.JobVehicleLogId,
                WorkDate = c.JobVehicleLog.WorkDate,
                VehicleNumber = c.JobVehicleLog.Vehicle != null ? c.JobVehicleLog.Vehicle.VehicleNumber : null,
                UserId = c.UserId,
                UserName = c.User != null ? c.User.Name : null,
                RoleId = c.RoleId,
                RoleName = c.Role != null ? c.Role.RoleName : null,
                SalaryConfigId = c.SalaryConfigId,
                EarnedAmount = c.EarnedAmount,
                BataAllowance = c.BataAllowance ?? 0m
            })
            .ToListAsync(ct);
    }

    public async Task<TallyCreationContext> GetTallyCreationContextAsync(long tenantId, long userId, long? jobCrewId, CancellationToken ct = default)
    {
        var userName = await _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.UserId == userId)
            .Select(u => u.Name)
            .FirstOrDefaultAsync(ct);

        if (userName == null || !jobCrewId.HasValue)
            return new TallyCreationContext(userName, null, null, null, null, null, null);

        var crewRow = await _context.JobCrewAssignments
            .Where(c => c.TenantId == tenantId && c.JobCrewId == jobCrewId.Value)
            .Select(c => new
            {
                Crew = c,
                JobKey = c.JobVehicleLog != null && !c.JobVehicleLog.IsDelete && c.JobVehicleLog.Job != null && !c.JobVehicleLog.Job.IsDelete
                    ? c.JobVehicleLog.Job.JobKey
                    : null,
                JobStatus = c.JobVehicleLog != null && c.JobVehicleLog.Job != null
                    ? (JobStatusType?)c.JobVehicleLog.Job.JobStatus
                    : null,
                WorkDate = c.JobVehicleLog != null ? (DateOnly?)c.JobVehicleLog.WorkDate : null,
                VehicleNumber = c.JobVehicleLog != null && c.JobVehicleLog.Vehicle != null
                    ? c.JobVehicleLog.Vehicle.VehicleNumber
                    : null,
                RoleName = c.Role != null ? c.Role.RoleName : null
            })
            .FirstOrDefaultAsync(ct);

        if (crewRow == null || crewRow.JobKey == null)
            return new TallyCreationContext(userName, null, null, null, null, null, null);

        return new TallyCreationContext(
            userName,
            crewRow.Crew,
            crewRow.JobStatus,
            crewRow.JobKey,
            crewRow.WorkDate,
            crewRow.VehicleNumber,
            crewRow.RoleName);
    }

    public Task<JobCrewAssignment?> GetCrewAssignmentByIdAsync(long tenantId, long jobCrewId, CancellationToken ct = default) =>
        _context.JobCrewAssignments
            .Include(c => c.JobVehicleLog)
                .ThenInclude(l => l!.Job)
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.JobCrewId == jobCrewId, ct);

    public async Task SetCrewSettledStatusAsync(long tenantId, long jobCrewId, bool isSettled, CancellationToken ct = default)
    {
        var crew = await _context.JobCrewAssignments.FirstOrDefaultAsync(c => c.TenantId == tenantId && c.JobCrewId == jobCrewId, ct);
        if (crew != null && crew.IsSettled != isSettled)
        {
            crew.IsSettled = isSettled;
            await _context.SaveChangesAsync(ct);
        }
    }

    public Task<bool> HasOtherActiveTallyForCrewAsync(long tenantId, long jobCrewId, long excludeAmountTallyId, CancellationToken ct = default) =>
        _context.AmountTallies.AnyAsync(t =>
            t.TenantId == tenantId &&
            t.JobCrewId == jobCrewId &&
            t.AmountTallyId != excludeAmountTallyId, ct);

    public async Task<AmountTally> AddTallyAsync(AmountTally entity, CancellationToken ct = default)
    {
        await _context.AmountTallies.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return (await GetTallyByIdAsync(entity.TenantId, entity.AmountTallyId, ct))!;
    }

    public async Task<AmountTally> AddTallyWithoutReloadAsync(AmountTally entity, bool settleCrew, CancellationToken ct = default)
    {
        if (settleCrew && entity.JobCrewId.HasValue)
        {
            var crew = _context.JobCrewAssignments.Local.FirstOrDefault(c => c.JobCrewId == entity.JobCrewId.Value)
                ?? await _context.JobCrewAssignments.FirstOrDefaultAsync(c => c.TenantId == entity.TenantId && c.JobCrewId == entity.JobCrewId.Value, ct);
            if (crew != null && !crew.IsSettled)
                crew.IsSettled = true;
        }

        await _context.AmountTallies.AddAsync(entity, ct);
        await _context.SaveChangesAsync(ct);
        return entity;
    }

    public async Task UpdateTallyAsync(AmountTally entity, CancellationToken ct = default)
    {
        if (_context.Entry(entity).State == EntityState.Detached)
            _context.AmountTallies.Update(entity);
        await _context.SaveChangesAsync(ct);
    }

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

    // ── Reports ───────────────────────────────────────────────────────────────
    public async Task<DashboardSummaryDto> GetDashboardSummaryAsync(long tenantId, CancellationToken ct = default)
    {
        const string sql = @"
SELECT
    (SELECT COUNT(*)::bigint FROM trams.tb_trams_vehicle WHERE tenant_id = @tid AND is_delete = false) AS ""TotalVehicles"",
    (SELECT COUNT(*)::bigint FROM trams.tb_trams_driver_operator_detail WHERE tenant_id = @tid AND is_delete = false AND is_active = true) AS ""ActiveDrivers"",
    j.""TotalJobs"",
    j.""TotalJobAmount"",
    p.""TotalCollected"",
    p.""TotalDiscount"",
    (SELECT COALESCE(SUM(amount), 0) FROM trams.tb_trams_expense WHERE tenant_id = @tid AND is_delete = false) AS ""TotalExpenses"",
    (SELECT COUNT(*)::bigint FROM trams.tb_trams_vehicle_maintenance_record WHERE tenant_id = @tid AND is_delete = false) AS ""MaintenanceCount""
FROM (
    SELECT COUNT(*)::bigint AS ""TotalJobs"", COALESCE(SUM(total_amount), 0) AS ""TotalJobAmount""
    FROM trams.tb_trams_job
    WHERE tenant_id = @tid AND is_delete = false AND job_status != 4
) j
CROSS JOIN (
    SELECT COALESCE(SUM(p.collected_amount), 0) AS ""TotalCollected"", COALESCE(SUM(COALESCE(p.discount, 0)), 0) AS ""TotalDiscount""
    FROM trams.tb_trams_job_payment p
    INNER JOIN trams.tb_trams_job jb ON jb.job_id = p.job_id AND jb.tenant_id = p.tenant_id
    WHERE p.tenant_id = @tid AND p.is_delete = false AND jb.is_delete = false AND jb.job_status != 4
) p";

        var row = await _context.Database
            .SqlQueryRaw<DashboardSummaryRawRow>(sql, new NpgsqlParameter("tid", tenantId))
            .SingleAsync(ct);

        var pending = Math.Max(0m, row.TotalJobAmount - row.TotalCollected - row.TotalDiscount);

        return new DashboardSummaryDto
        {
            TotalVehicles = (int)row.TotalVehicles,
            ActiveDrivers = (int)row.ActiveDrivers,
            TotalJobs = (int)row.TotalJobs,
            TotalJobRevenue = row.TotalJobAmount,
            TotalCollectedPayments = row.TotalCollected,
            PendingReceivables = pending,
            TotalExpenses = row.TotalExpenses,
            MaintenanceRecordsCount = (int)row.MaintenanceCount,
            NetOperatingBalance = row.TotalCollected - row.TotalExpenses
        };
    }

    public async Task<PagedResultDto<FinancialReportRowDto>> GetFinancialReportAsync(
        long tenantId,
        ReportFilterDto filter,
        CancellationToken ct = default)
    {
        var jobsQuery = _context.Jobs
            .AsNoTracking()
            .Where(j => j.TenantId == tenantId && j.JobStatus != JobStatusType.Cancelled);

        if (filter.FromDate.HasValue)
            jobsQuery = jobsQuery.Where(j => j.JobStartDate >= filter.FromDate.Value);

        if (filter.ToDate.HasValue)
            jobsQuery = jobsQuery.Where(j => j.JobStartDate <= filter.ToDate.Value);

        if (filter.NormalizedSearch is { } s)
        {
            jobsQuery = jobsQuery.Where(j =>
                j.JobKey.ToLower().Contains(s) ||
                j.VehicleLogs.Any(l =>
                    (l.Vehicle != null && l.Vehicle.VehicleNumber.ToLower().Contains(s)) ||
                    l.CrewAssignments.Any(c => c.User != null && c.User.Name.ToLower().Contains(s))));
        }

        var pageQuery = jobsQuery
            .OrderByDescending(j => j.JobStartDate)
            .ThenByDescending(j => j.JobId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(j => new FinancialReportProjection
            {
                JobId = j.JobId,
                JobKey = j.JobKey,
                JobDate = j.JobStartDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                JobAmount = j.SubtotalAmount,
                WaitingCharges = j.AdditionalAmount
            });

        var (projected, totalCount) = await PagedQueryHelper.ExecutePagedAsync(
            jobsQuery,
            pageQuery,
            filter.NormalizedPageNumber,
            ct);

        if (projected.Count == 0)
            return PagedResultDto<FinancialReportRowDto>.Create(Array.Empty<FinancialReportRowDto>(), totalCount, filter.NormalizedPageNumber, filter.NormalizedPageSize);

        var jobIds = projected.Select(p => p.JobId).ToArray();
        var vehiclesByJob = new Dictionary<long, List<string>>();
        var crewByJob = new Dictionary<long, List<string>>();
        var paymentsByJob = new Dictionary<long, (decimal Collected, decimal Discount, bool HasFullyPaid)>();

        var conn = (NpgsqlConnection)_context.Database.GetDbConnection();
        var shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose)
            await conn.OpenAsync(ct);

        try
        {
            await using var batch = conn.CreateBatch();
            batch.Transaction = _context.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction;

            var cmdVehicles = batch.CreateBatchCommand();
            cmdVehicles.CommandText = @"
SELECT DISTINCT l.job_id, v.vehicle_number
FROM trams.tb_trams_job_vehicle_log l
INNER JOIN trams.tb_trams_vehicle v ON v.vehicle_id = l.vehicle_id
WHERE l.tenant_id = @tid AND l.is_delete = false AND v.is_delete = false AND l.job_id = ANY(@jobIds)
ORDER BY l.job_id, v.vehicle_number;";
            cmdVehicles.Parameters.AddWithValue("tid", tenantId);
            cmdVehicles.Parameters.AddWithValue("jobIds", jobIds);
            batch.BatchCommands.Add(cmdVehicles);

            var cmdCrew = batch.CreateBatchCommand();
            cmdCrew.CommandText = @"
SELECT DISTINCT l.job_id, u.name
FROM trams.tb_trams_job_crew_assignment c
INNER JOIN trams.tb_trams_job_vehicle_log l ON l.job_vehicle_log_id = c.job_vehicle_log_id
INNER JOIN trams.tb_trams_user u ON u.user_id = c.user_id
WHERE c.tenant_id = @tid AND c.is_delete = false AND l.is_delete = false AND u.is_delete = false AND l.job_id = ANY(@jobIds)
ORDER BY l.job_id, u.name;";
            cmdCrew.Parameters.AddWithValue("tid", tenantId);
            cmdCrew.Parameters.AddWithValue("jobIds", jobIds);
            batch.BatchCommands.Add(cmdCrew);

            var cmdPayments = batch.CreateBatchCommand();
            cmdPayments.CommandText = @"
SELECT job_id,
       COALESCE(SUM(collected_amount), 0),
       COALESCE(SUM(COALESCE(discount, 0)), 0),
       COALESCE(BOOL_OR(settlement_status = 1), false)
FROM trams.tb_trams_job_payment
WHERE tenant_id = @tid AND is_delete = false AND job_id = ANY(@jobIds)
GROUP BY job_id;";
            cmdPayments.Parameters.AddWithValue("tid", tenantId);
            cmdPayments.Parameters.AddWithValue("jobIds", jobIds);
            batch.BatchCommands.Add(cmdPayments);

            await using var reader = await batch.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                var jId = reader.GetInt64(0);
                var vn = reader.GetString(1);
                if (!vehiclesByJob.TryGetValue(jId, out var list))
                {
                    list = new List<string>();
                    vehiclesByJob[jId] = list;
                }
                list.Add(vn);
            }

            if (await reader.NextResultAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var jId = reader.GetInt64(0);
                    var name = reader.GetString(1);
                    if (!crewByJob.TryGetValue(jId, out var list))
                    {
                        list = new List<string>();
                        crewByJob[jId] = list;
                    }
                    list.Add(name);
                }
            }

            if (await reader.NextResultAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    paymentsByJob[reader.GetInt64(0)] = (
                        reader.GetDecimal(1),
                        reader.GetDecimal(2),
                        reader.GetBoolean(3));
                }
            }
        }
        finally
        {
            if (shouldClose)
                await conn.CloseAsync();
        }

        var rows = projected.Select(item =>
        {
            paymentsByJob.TryGetValue(item.JobId, out var pay);
            var gross = item.JobAmount + item.WaitingCharges;
            var balance = Math.Max(0m, gross - pay.Collected - pay.Discount);
            var status = pay.HasFullyPaid || (gross > 0 && balance == 0)
                ? "Fully Paid"
                : pay.Collected > 0
                    ? "Partially Paid"
                    : "Pending";

            return new FinancialReportRowDto
            {
                JobKey = item.JobKey,
                JobDate = item.JobDate,
                VehicleNumber = vehiclesByJob.TryGetValue(item.JobId, out var vns) && vns.Count > 0 ? string.Join(", ", vns) : null,
                DriverName = crewByJob.TryGetValue(item.JobId, out var cns) && cns.Count > 0 ? string.Join(", ", cns) : null,
                JobAmount = item.JobAmount,
                WaitingCharges = item.WaitingCharges,
                CollectedAmount = pay.Collected,
                Discount = pay.Discount,
                BalanceAmount = balance,
                SettlementStatus = status
            };
        }).ToList();

        return PagedResultDto<FinancialReportRowDto>.Create(rows, totalCount, filter.NormalizedPageNumber, filter.NormalizedPageSize);
    }

    public async Task<PagedResultDto<VehicleUtilizationReportRowDto>> GetVehicleUtilizationReportAsync(
        long tenantId,
        ReportFilterDto filter,
        CancellationToken ct = default)
    {
        var vehicleQuery = _context.Vehicles
            .AsNoTracking()
            .Where(v => v.TenantId == tenantId);

        if (filter.NormalizedSearch is { } s)
        {
            vehicleQuery = vehicleQuery.Where(v =>
                v.VehicleNumber.ToLower().Contains(s) ||
                (v.ModelName != null && v.ModelName.ToLower().Contains(s)));
        }

        var pageQuery = vehicleQuery
            .OrderBy(v => v.VehicleNumber)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(v => new VehicleUtilProjection
            {
                VehicleId = v.VehicleId,
                VehicleNumber = v.VehicleNumber,
                ModelName = v.ModelName,
                JobsCount = _context.JobVehicleLogs
                    .Where(l => l.TenantId == tenantId &&
                                l.VehicleId == v.VehicleId &&
                                l.Job != null &&
                                !l.Job.IsDelete &&
                                l.Job.JobStatus != JobStatusType.Cancelled)
                    .Select(l => l.JobId)
                    .Distinct()
                    .Count(),
                TotalJobRevenue = _context.JobVehicleLogs
                    .Where(l => l.TenantId == tenantId &&
                                l.VehicleId == v.VehicleId &&
                                l.Job != null &&
                                !l.Job.IsDelete &&
                                l.Job.JobStatus != JobStatusType.Cancelled)
                    .Sum(l => (decimal?)l.LineTotalAmount) ?? 0m,
                TotalExpenses = _context.Expenses
                    .Where(e => e.TenantId == tenantId && e.VehicleId == v.VehicleId)
                    .Sum(e => (decimal?)e.Amount) ?? 0m,
                MaintenanceCount = _context.VehicleMaintenanceRecords.Count(m => m.TenantId == tenantId && m.VehicleId == v.VehicleId)
            });

        var (projected, totalCount) = await PagedQueryHelper.ExecutePagedAsync(
            vehicleQuery,
            pageQuery,
            filter.NormalizedPageNumber,
            ct);

        var rows = projected.Select(item => new VehicleUtilizationReportRowDto
        {
            VehicleId = item.VehicleId,
            VehicleNumber = item.VehicleNumber,
            ModelName = item.ModelName,
            JobsCount = item.JobsCount,
            TotalJobRevenue = item.TotalJobRevenue,
            TotalExpenses = item.TotalExpenses,
            MaintenanceCount = item.MaintenanceCount,
            NetProfit = item.TotalJobRevenue - item.TotalExpenses
        }).ToList();

        return PagedResultDto<VehicleUtilizationReportRowDto>.Create(rows, totalCount, filter.NormalizedPageNumber, filter.NormalizedPageSize);
    }

    public async Task<PagedResultDto<DriverPayrollReportRowDto>> GetDriverPayrollReportAsync(
        long tenantId,
        ReportFilterDto filter,
        CancellationToken ct = default)
    {
        var staffQuery = _context.Users
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId &&
                        !u.IsSystemUser &&
                        (_context.DriverOperatorDetails.Any(d => d.TenantId == tenantId && d.UserId == u.UserId) ||
                         _context.SalaryConfigs.Any(sc => sc.TenantId == tenantId && sc.UserId == u.UserId && sc.IsActive) ||
                         _context.JobCrewAssignments.Any(ca =>
                             ca.TenantId == tenantId &&
                             ca.UserId == u.UserId &&
                             ca.JobVehicleLog != null &&
                             !ca.JobVehicleLog.IsDelete &&
                             ca.JobVehicleLog.Job != null &&
                             !ca.JobVehicleLog.Job.IsDelete &&
                             ca.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)));

        if (filter.NormalizedSearch is { } s)
        {
            staffQuery = staffQuery.Where(u =>
                u.Name.ToLower().Contains(s) ||
                u.PhoneNo.ToLower().Contains(s));
        }

        var pageQuery = staffQuery
            .OrderBy(u => u.Name)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(u => new DriverPayrollProjection
            {
                UserId = u.UserId,
                DriverName = u.Name,
                PhoneNo = u.PhoneNo,
                ConfiguredSalary = _context.SalaryConfigs
                    .Where(sc => sc.TenantId == tenantId && sc.UserId == u.UserId && sc.IsActive)
                    .OrderByDescending(sc => sc.IsTemporaryOverride)
                    .ThenByDescending(sc => sc.EffectiveFrom)
                    .ThenByDescending(sc => sc.SalaryConfigId)
                    .Select(sc => (decimal?)sc.SalaryAmount)
                    .FirstOrDefault(),
                SalaryBasis = _context.SalaryConfigs
                    .Where(sc => sc.TenantId == tenantId && sc.UserId == u.UserId && sc.IsActive)
                    .OrderByDescending(sc => sc.IsTemporaryOverride)
                    .ThenByDescending(sc => sc.EffectiveFrom)
                    .ThenByDescending(sc => sc.SalaryConfigId)
                    .Select(sc => (SalaryBasisType?)sc.SalaryBasis)
                    .FirstOrDefault(),
                CompletedJobs = _context.JobCrewAssignments
                    .Where(c => c.TenantId == tenantId &&
                                c.UserId == u.UserId &&
                                c.JobVehicleLog != null &&
                                !c.JobVehicleLog.IsDelete &&
                                c.JobVehicleLog.Job != null &&
                                !c.JobVehicleLog.Job.IsDelete &&
                                c.JobVehicleLog.Job.JobStatus == JobStatusType.Completed)
                    .Select(c => c.JobVehicleLog!.JobId)
                    .Distinct()
                    .Count(),
                TotalEarnedWages = _context.JobCrewAssignments
                    .Where(c => c.TenantId == tenantId &&
                                c.UserId == u.UserId &&
                                c.JobVehicleLog != null &&
                                !c.JobVehicleLog.IsDelete &&
                                c.JobVehicleLog.Job != null &&
                                !c.JobVehicleLog.Job.IsDelete &&
                                c.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)
                    .Sum(c => (decimal?)(c.EarnedAmount + (c.BataAllowance ?? 0m))) ?? 0m,
                TotalPaidSalaryAndBonuses = _context.AmountTallies
                    .Where(t => t.TenantId == tenantId &&
                                t.UserId == u.UserId &&
                                (t.TransactionType == TransactionType.Salary || t.TransactionType == TransactionType.Bonus) &&
                                (!t.JobCrewId.HasValue ||
                                 (t.JobCrewAssignment != null &&
                                  !t.JobCrewAssignment.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.Job.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)))
                    .Sum(t => (decimal?)t.Amount) ?? 0m,
                TotalIncentives = _context.AmountTallies
                    .Where(t => t.TenantId == tenantId &&
                                t.UserId == u.UserId &&
                                (!t.JobCrewId.HasValue ||
                                 (t.JobCrewAssignment != null &&
                                  !t.JobCrewAssignment.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.Job.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)))
                    .Sum(t => t.Incentive ?? 0m),
                TotalDeductions = _context.AmountTallies
                    .Where(t => t.TenantId == tenantId &&
                                t.UserId == u.UserId &&
                                (t.TransactionType == TransactionType.Fine || t.TransactionType == TransactionType.Withdrawal) &&
                                (!t.JobCrewId.HasValue ||
                                 (t.JobCrewAssignment != null &&
                                  !t.JobCrewAssignment.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job != null &&
                                  !t.JobCrewAssignment.JobVehicleLog.Job.IsDelete &&
                                  t.JobCrewAssignment.JobVehicleLog.Job.JobStatus != JobStatusType.Cancelled)))
                    .Sum(t => (decimal?)t.Amount) ?? 0m
            });

        var (projected, totalCount) = await PagedQueryHelper.ExecutePagedAsync(
            staffQuery,
            pageQuery,
            filter.NormalizedPageNumber,
            ct);

        var rows = projected.Select(item => new DriverPayrollReportRowDto
        {
            UserId = item.UserId,
            DriverName = item.DriverName,
            PhoneNo = item.PhoneNo,
            ConfiguredSalary = item.ConfiguredSalary,
            SalaryType = item.SalaryBasis?.ToString(),
            CompletedJobs = item.CompletedJobs,
            TotalEarnedWages = item.TotalEarnedWages,
            TotalPaidSalaryAndBonuses = item.TotalPaidSalaryAndBonuses,
            TotalIncentives = item.TotalIncentives,
            TotalDeductions = item.TotalDeductions
        }).ToList();

        return PagedResultDto<DriverPayrollReportRowDto>.Create(rows, totalCount, filter.NormalizedPageNumber, filter.NormalizedPageSize);
    }

    private sealed class DashboardSummaryRawRow
    {
        public long TotalVehicles { get; set; }
        public long ActiveDrivers { get; set; }
        public long TotalJobs { get; set; }
        public decimal TotalJobAmount { get; set; }
        public decimal TotalCollected { get; set; }
        public decimal TotalDiscount { get; set; }
        public decimal TotalExpenses { get; set; }
        public long MaintenanceCount { get; set; }
    }

    private sealed class FinancialReportProjection
    {
        public long JobId { get; init; }
        public required string JobKey { get; init; }
        public DateTime JobDate { get; init; }
        public decimal JobAmount { get; init; }
        public decimal WaitingCharges { get; init; }
    }

    private sealed class VehicleUtilProjection
    {
        public long VehicleId { get; init; }
        public required string VehicleNumber { get; init; }
        public string? ModelName { get; init; }
        public int JobsCount { get; init; }
        public decimal TotalJobRevenue { get; init; }
        public decimal TotalExpenses { get; init; }
        public int MaintenanceCount { get; init; }
    }

    private sealed class DriverPayrollProjection
    {
        public long UserId { get; init; }
        public required string DriverName { get; init; }
        public required string PhoneNo { get; init; }
        public decimal? ConfiguredSalary { get; init; }
        public SalaryBasisType? SalaryBasis { get; init; }
        public int CompletedJobs { get; init; }
        public decimal TotalEarnedWages { get; init; }
        public decimal TotalPaidSalaryAndBonuses { get; init; }
        public decimal TotalIncentives { get; init; }
        public decimal TotalDeductions { get; init; }
    }
}
