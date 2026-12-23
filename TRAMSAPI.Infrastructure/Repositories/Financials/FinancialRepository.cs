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

public partial class FinancialRepository : IFinancialRepository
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

}
