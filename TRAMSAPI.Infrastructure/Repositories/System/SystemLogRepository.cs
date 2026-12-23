using Microsoft.EntityFrameworkCore;
using TRAMSAPI.Application.DTOs.System;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public class SystemLogRepository : ISystemLogRepository
{
    private readonly ApplicationDbContext _context;

    public SystemLogRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<(IReadOnlyList<ErrorLog> Items, int TotalCount)> GetPagedErrorLogsAsync(
        long? scopedTenantId,
        ErrorLogFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var query = _context.ErrorLogs.AsNoTracking().AsQueryable();

        if (scopedTenantId.HasValue)
            query = query.Where(e => e.TenantId == scopedTenantId.Value);

        if (filter.UserId.HasValue)
            query = query.Where(e => e.UserId == filter.UserId.Value);

        if (!string.IsNullOrWhiteSpace(filter.Source))
        {
            var src = filter.Source.Trim().ToLower();
            query = query.Where(e => e.Source != null && e.Source.ToLower() == src);
        }

        if (filter.StatusCode.HasValue)
            query = query.Where(e => e.StatusCode == filter.StatusCode.Value);

        if (filter.HttpMethod.HasValue)
            query = query.Where(e => e.HttpMethod == filter.HttpMethod.Value);

        if (filter.FromDate.HasValue)
            query = query.Where(e => e.CreatedAt >= DateTime.SpecifyKind(filter.FromDate.Value, DateTimeKind.Utc));

        if (filter.ToDate.HasValue)
            query = query.Where(e => e.CreatedAt <= DateTime.SpecifyKind(filter.ToDate.Value, DateTimeKind.Utc));

        if (filter.NormalizedSearch is { } search)
        {
            query = query.Where(e =>
                (e.ErrorMessage != null && e.ErrorMessage.ToLower().Contains(search)) ||
                (e.RequestPath != null && e.RequestPath.ToLower().Contains(search)) ||
                (e.ExceptionType != null && e.ExceptionType.ToLower().Contains(search)));
        }

        var pagedQuery = query
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.ErrorLogId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize);

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, cancellationToken);
    }

    public async Task<ErrorLog?> GetErrorLogByIdAsync(long id, CancellationToken cancellationToken = default) =>
        await _context.ErrorLogs.AsNoTracking().FirstOrDefaultAsync(e => e.ErrorLogId == id, cancellationToken);

    public async Task<ErrorLog> AddErrorLogAsync(ErrorLog errorLog, CancellationToken cancellationToken = default)
    {
        await _context.ErrorLogs.AddAsync(errorLog, cancellationToken);
        await _context.SaveChangesAsync(cancellationToken);
        return errorLog;
    }

    public async Task<(IReadOnlyList<DataAudit> Items, int TotalCount)> GetPagedDataAuditsAsync(
        long? scopedTenantId,
        DataAuditFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var query = _context.DataAudits.AsNoTracking().AsQueryable();

        if (scopedTenantId.HasValue)
            query = query.Where(a => a.TenantId == scopedTenantId.Value);

        if (!string.IsNullOrWhiteSpace(filter.TableName))
        {
            var tbl = filter.TableName.Trim().ToLower();
            query = query.Where(a => a.TableName.ToLower() == tbl);
        }

        if (!string.IsNullOrWhiteSpace(filter.RecordId))
        {
            var rec = filter.RecordId.Trim();
            query = query.Where(a => a.RecordId == rec);
        }

        if (filter.Action.HasValue)
            query = query.Where(a => a.Action == filter.Action.Value);

        if (filter.UserId.HasValue)
            query = query.Where(a => a.UserId == filter.UserId.Value);

        if (filter.FromDate.HasValue)
            query = query.Where(a => a.Timestamp >= DateTime.SpecifyKind(filter.FromDate.Value, DateTimeKind.Utc));

        if (filter.ToDate.HasValue)
            query = query.Where(a => a.Timestamp <= DateTime.SpecifyKind(filter.ToDate.Value, DateTimeKind.Utc));

        if (filter.NormalizedSearch is { } search)
        {
            query = query.Where(a =>
                a.TableName.ToLower().Contains(search) ||
                a.RecordId.ToLower().Contains(search) ||
                (a.ChangedColumns != null && a.ChangedColumns.ToLower().Contains(search)));
        }

        var pagedQuery = query
            .OrderByDescending(a => a.Timestamp)
            .ThenByDescending(a => a.DataAuditId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize);

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, cancellationToken);
    }

    public async Task<DataAudit?> GetDataAuditByIdAsync(long id, CancellationToken cancellationToken = default) =>
        await _context.DataAudits.AsNoTracking().FirstOrDefaultAsync(a => a.DataAuditId == id, cancellationToken);

    public async Task<IReadOnlyList<TableList>> GetAllTablesAsync(CancellationToken cancellationToken = default) =>
        await _context.TablesList
            .AsNoTracking()
            .OrderBy(t => t.TableListId)
            .ToListAsync(cancellationToken);

    public async Task<(IReadOnlyList<UserLoginHistory> Items, int TotalCount)> GetPagedLoginHistoriesAsync(
        long? scopedTenantId,
        UserLoginHistoryFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var query = _context.UserLoginHistories
            .AsNoTracking()
            .AsQueryable();

        if (scopedTenantId.HasValue)
            query = query.Where(h => h.TenantId == scopedTenantId.Value);

        if (filter.UserId.HasValue)
            query = query.Where(h => h.UserId == filter.UserId.Value);

        if (filter.EventType.HasValue)
            query = query.Where(h => h.EventType == filter.EventType.Value);

        if (filter.FromDate.HasValue)
            query = query.Where(h => h.EventTime >= DateTime.SpecifyKind(filter.FromDate.Value, DateTimeKind.Utc));

        if (filter.ToDate.HasValue)
            query = query.Where(h => h.EventTime <= DateTime.SpecifyKind(filter.ToDate.Value, DateTimeKind.Utc));

        if (filter.NormalizedSearch is { } search)
        {
            query = query.Where(h =>
                (h.IpAddress != null && h.IpAddress.ToLower().Contains(search)) ||
                (h.DeviceInfo != null && h.DeviceInfo.ToLower().Contains(search)) ||
                (h.User != null && (h.User.Name.ToLower().Contains(search) || (h.User.Email != null && h.User.Email.ToLower().Contains(search)))));
        }

        var pagedQuery = query
            .OrderByDescending(h => h.EventTime)
            .ThenByDescending(h => h.LoginHistoryId)
            .Skip((filter.NormalizedPageNumber - 1) * filter.NormalizedPageSize)
            .Take(filter.NormalizedPageSize)
            .Select(h => new UserLoginHistory
            {
                LoginHistoryId = h.LoginHistoryId,
                TenantId = h.TenantId,
                UserId = h.UserId,
                EventType = h.EventType,
                EventTime = h.EventTime,
                IpAddress = h.IpAddress,
                DeviceInfo = h.DeviceInfo,
                User = h.User == null ? null : new User { UserId = h.User.UserId, Name = h.User.Name, Email = h.User.Email }
            });

        return await PagedQueryHelper.ExecutePagedAsync(query, pagedQuery, filter.NormalizedPageNumber, cancellationToken);
    }
}
