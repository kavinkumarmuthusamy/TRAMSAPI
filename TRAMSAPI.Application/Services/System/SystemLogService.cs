using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.System;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class SystemLogService : BaseService, ISystemLogService
{
    private readonly ISystemLogRepository _repository;
    private readonly IAuthRepository _authRepository;
    private readonly ICurrentUser _currentUser;
    private readonly IMemoryCache _memoryCache;

    public SystemLogService(
        ISystemLogRepository repository,
        IAuthRepository authRepository,
        ICurrentUser currentUser,
        IMemoryCache memoryCache,
        ILogger<SystemLogService> logger) : base(logger)
    {
        _repository = repository;
        _authRepository = authRepository;
        _currentUser = currentUser;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<ErrorLogDto>>> GetErrorLogsAsync(
        ErrorLogFilterDto filter,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var scopedTenantId = ResolveScopedTenantId(filter.TenantId);
            var suffix = $"err:u{filter.UserId}:src{filter.Source?.Trim().ToLowerInvariant()}:sc{filter.StatusCode}:m{filter.HttpMethod}:f{filter.FromDate?.ToString("yyyyMMdd")}:t{filter.ToDate?.ToString("yyyyMMdd")}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.SystemLogs,
                scopedTenantId ?? 0,
                async () =>
                {
                    var (items, totalCount) = await _repository.GetPagedErrorLogsAsync(scopedTenantId, filter, cancellationToken);
                    return PagedResultDto<ErrorLogDto>.Create(
                        items.Select(MapErrorLog).ToList(),
                        totalCount,
                        filter.NormalizedPageNumber,
                        filter.NormalizedPageSize);
                },
                VersionedCacheHelper.SystemLogReadTtl,
                suffix);

            return ServiceResult<PagedResultDto<ErrorLogDto>>.Ok(paged);
        }, "retrieving error logs");

    public Task<ServiceResult<ErrorLogDto>> GetErrorLogByIdAsync(
        long id,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repository.GetErrorLogByIdAsync(id, cancellationToken);
            if (entity == null)
            {
                return ServiceResult<ErrorLogDto>.NotFound($"Error log {id} was not found.");
            }

            if (!_currentUser.IsInRole("Developer") && entity.TenantId != _currentUser.TenantId)
            {
                return ServiceResult<ErrorLogDto>.Forbidden("You are not authorized to view this error log.");
            }

            return ServiceResult<ErrorLogDto>.Ok(MapErrorLog(entity));
        }, $"retrieving error log {id}");

    public Task<ServiceResult<ErrorLogDto>> LogClientErrorAsync(
        CreateClientErrorLogRequest request,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            HttpMethodType? parsedMethod = Enum.TryParse<HttpMethodType>(request.HttpMethod, true, out var m)
                ? m
                : null;

            var entity = new ErrorLog
            {
                TenantId = _currentUser.RequestedHeaderTenantId is > 0 && _currentUser.IsInRole("Developer")
                    ? _currentUser.RequestedHeaderTenantId
                    : _currentUser.TenantId,
                UserId = _currentUser.UserId,
                RequestPath = request.RequestPath?.Trim() is { Length: > 500 } p ? p[..500] : NormalizeOptional(request.RequestPath),
                HttpMethod = parsedMethod,
                StatusCode = request.StatusCode,
                ErrorMessage = request.ErrorMessage.Trim(),
                ExceptionType = request.ExceptionType?.Trim() is { Length: > 255 } et ? et[..255] : NormalizeOptional(request.ExceptionType),
                StackTrace = request.StackTrace,
                Source = NormalizeOptional(request.Source) ?? "UI",
                CreatedAt = DateTime.UtcNow
            };

            var saved = await _repository.AddErrorLogAsync(entity, cancellationToken);
            TramsCacheInvalidator.OnSystemLogChanged(_memoryCache, saved.TenantId ?? 0);
            return ServiceResult<ErrorLogDto>.Created(MapErrorLog(saved), "Client error logged.");
        }, "logging client error");

    public Task<ServiceResult<PagedResultDto<DataAuditDto>>> GetDataAuditsAsync(
        DataAuditFilterDto filter,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            if (!await IsActiveSystemDeveloperAsync(cancellationToken))
            {
                return ServiceResult<PagedResultDto<DataAuditDto>>.Forbidden(
                    "Data audit access is restricted to active system Developer accounts.");
            }

            var scopedTenantId = ResolveScopedTenantId(filter.TenantId);
            var suffix = $"audit:tb{filter.TableName?.Trim().ToLowerInvariant()}:rec{filter.RecordId?.Trim()}:act{filter.Action}:u{filter.UserId}:f{filter.FromDate?.ToString("yyyyMMdd")}:t{filter.ToDate?.ToString("yyyyMMdd")}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.SystemLogs,
                scopedTenantId ?? 0,
                async () =>
                {
                    var (items, totalCount) = await _repository.GetPagedDataAuditsAsync(scopedTenantId, filter, cancellationToken);
                    return PagedResultDto<DataAuditDto>.Create(
                        items.Select(MapDataAudit).ToList(),
                        totalCount,
                        filter.NormalizedPageNumber,
                        filter.NormalizedPageSize);
                },
                VersionedCacheHelper.SystemLogReadTtl,
                suffix);

            return ServiceResult<PagedResultDto<DataAuditDto>>.Ok(paged);
        }, "retrieving data audit logs");

    public Task<ServiceResult<DataAuditDto>> GetDataAuditByIdAsync(
        long id,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            if (!await IsActiveSystemDeveloperAsync(cancellationToken))
            {
                return ServiceResult<DataAuditDto>.Forbidden(
                    "Data audit access is restricted to active system Developer accounts.");
            }

            var entity = await _repository.GetDataAuditByIdAsync(id, cancellationToken);
            if (entity == null)
            {
                return ServiceResult<DataAuditDto>.NotFound($"Data audit {id} was not found.");
            }

            return ServiceResult<DataAuditDto>.Ok(MapDataAudit(entity));
        }, $"retrieving data audit {id}");

    public Task<ServiceResult<PagedResultDto<TableListDto>>> GetTablesAsync(
        PaginationFilterDto filter,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var cacheKey = CacheKeys.TableListAll();
            if (!_memoryCache.TryGetValue(cacheKey, out IReadOnlyList<TableListDto>? allTables) || allTables == null)
            {
                var entities = await _repository.GetAllTablesAsync(cancellationToken);
                allTables = entities.Select(t => new TableListDto
                {
                    TableListId = t.TableListId,
                    TableName = t.TableName,
                    CreatedAt = t.CreatedAt
                }).ToList();

                _memoryCache.Set(cacheKey, allTables, TimeSpan.FromMinutes(30));
            }

            IEnumerable<TableListDto> filtered = allTables;
            if (filter.NormalizedSearch is { } search)
            {
                filtered = filtered.Where(t => t.TableName.ToLowerInvariant().Contains(search));
            }

            var list = filtered.ToList();
            var page = filter.NormalizedPageNumber;
            var size = filter.NormalizedPageSize;
            var pagedItems = list.Skip((page - 1) * size).Take(size).ToList();

            return ServiceResult<PagedResultDto<TableListDto>>.Ok(
                PagedResultDto<TableListDto>.Create(pagedItems, list.Count, page, size));
        }, "retrieving database table catalog");

    public Task<ServiceResult<PagedResultDto<UserLoginHistoryDto>>> GetLoginHistoriesAsync(
        UserLoginHistoryFilterDto filter,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(async () =>
        {
            var scopedTenantId = ResolveScopedTenantId(filter.TenantId);
            var suffix = $"login:u{filter.UserId}:ev{filter.EventType}:f{filter.FromDate?.ToString("yyyyMMdd")}:t{filter.ToDate?.ToString("yyyyMMdd")}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.SystemLogs,
                scopedTenantId ?? 0,
                async () =>
                {
                    var (items, totalCount) = await _repository.GetPagedLoginHistoriesAsync(scopedTenantId, filter, cancellationToken);
                    return PagedResultDto<UserLoginHistoryDto>.Create(
                        items.Select(h => new UserLoginHistoryDto
                        {
                            LoginHistoryId = h.LoginHistoryId,
                            TenantId = h.TenantId,
                            UserId = h.UserId,
                            UserName = h.User?.Name,
                            UserEmail = h.User?.Email,
                            EventType = h.EventType,
                            EventTime = h.EventTime,
                            IpAddress = h.IpAddress,
                            DeviceInfo = h.DeviceInfo
                        }).ToList(),
                        totalCount,
                        filter.NormalizedPageNumber,
                        filter.NormalizedPageSize);
                },
                VersionedCacheHelper.SystemLogReadTtl,
                suffix);

            return ServiceResult<PagedResultDto<UserLoginHistoryDto>>.Ok(paged);
        }, "retrieving user login histories");

    private async Task<bool> IsActiveSystemDeveloperAsync(CancellationToken cancellationToken)
    {
        if (!_currentUser.UserId.HasValue || !_currentUser.IsSystemUser || !_currentUser.IsInRole("Developer"))
        {
            return false;
        }

        var userId = _currentUser.UserId.Value;
        var cacheKey = $"auth:sys-dev:{userId}";
        if (_memoryCache.TryGetValue(cacheKey, out bool isSysDev))
        {
            return isSysDev;
        }

        var user = await _authRepository.GetUserByIdAsync(userId, cancellationToken);
        isSysDev = user != null &&
                   !user.IsDelete &&
                   user.IsActive &&
                   user.IsSystemUser &&
                   user.UserRoleMappings.Any(m =>
                       m.IsActive &&
                       m.Role != null &&
                       m.Role.IsActive &&
                       string.Equals(m.Role.RoleName, "Developer", StringComparison.OrdinalIgnoreCase));

        _memoryCache.Set(cacheKey, isSysDev, TimeSpan.FromSeconds(30));
        return isSysDev;
    }

    private long? ResolveScopedTenantId(long? requestedTenantId)
    {
        var effective = requestedTenantId ?? _currentUser.RequestedHeaderTenantId;
        if (_currentUser.IsInRole("Developer"))
        {
            return effective is > 0 ? effective : null;
        }

        return _currentUser.TenantId;
    }

    private static ErrorLogDto MapErrorLog(ErrorLog e) => new()
    {
        ErrorLogId = e.ErrorLogId,
        TenantId = e.TenantId,
        UserId = e.UserId,
        RequestPath = e.RequestPath,
        HttpMethod = e.HttpMethod,
        StatusCode = e.StatusCode,
        ErrorMessage = e.ErrorMessage,
        ExceptionType = e.ExceptionType,
        StackTrace = e.StackTrace,
        Source = e.Source,
        CreatedAt = e.CreatedAt
    };

    private static DataAuditDto MapDataAudit(DataAudit a) => new()
    {
        DataAuditId = a.DataAuditId,
        TenantId = a.TenantId,
        TableName = a.TableName,
        RecordId = a.RecordId,
        Action = a.Action,
        OldValues = a.OldValues,
        NewValues = a.NewValues,
        ChangedColumns = a.ChangedColumns,
        UserId = a.UserId,
        Timestamp = a.Timestamp
    };
}
