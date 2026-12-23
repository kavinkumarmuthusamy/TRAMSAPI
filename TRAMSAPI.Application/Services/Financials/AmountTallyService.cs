using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class AmountTallyService : BaseService, IAmountTallyService
{
    private readonly IFinancialRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public AmountTallyService(IFinancialRepository repo, IMemoryCache memoryCache, ILogger<AmountTallyService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<AmountTallyDto>>> GetAllAsync(long tenantId, AmountTallyFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate > filter.ToDate)
                return ServiceResult<PagedResultDto<AmountTallyDto>>.BadRequest("FromDate cannot be later than ToDate.");

            var suffix = $"u{filter.UserId}:jc{filter.JobCrewId}:tt{filter.TransactionType}:f{filter.FromDate?.ToString("yyyyMMdd")}:t{filter.ToDate?.ToString("yyyyMMdd")}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.AmountTallies,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedTalliesAsync(tenantId, filter, ct);
                    return PagedResultDto<AmountTallyDto>.Create(items.Select(MapTally).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<AmountTallyDto>>.Ok(paged);
        }, "retrieving amount tallies", ct);

    public Task<ServiceResult<AmountTallyDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.AmountTallies,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetTallyByIdAsync(tenantId, id, ct);
                    return entity == null ? null : MapTally(entity);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<AmountTallyDto>.NotFound($"Amount tally {id} not found.")
                : ServiceResult<AmountTallyDto>.Ok(dto);
        }, $"retrieving amount tally {id}", ct);

    public Task<ServiceResult<IReadOnlyList<UnsettledCrewAssignmentDto>>> GetUnsettledCrewAsync(
        long tenantId,
        long? userId = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var items = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.UnsettledCrew,
                tenantId,
                () => _repo.GetUnsettledCrewAssignmentsAsync(tenantId, userId, ct),
                VersionedCacheHelper.DefaultReadTtl,
                $"u{userId}");

            return ServiceResult<IReadOnlyList<UnsettledCrewAssignmentDto>>.Ok(items);
        }, "retrieving unsettled crew assignments", ct);

    public Task<ServiceResult<AmountTallyDto>> CreateAsync(long tenantId, long actorUserId, CreateAmountTallyRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var ctx = await _repo.GetTallyCreationContextAsync(tenantId, request.UserId, request.JobCrewId, ct);
            if (ctx.UserName == null)
                return ServiceResult<AmountTallyDto>.NotFound($"User {request.UserId} not found.");

            if (request.JobCrewId.HasValue)
            {
                if (ctx.CrewAssignment == null || ctx.JobKey == null)
                    return ServiceResult<AmountTallyDto>.NotFound($"Crew assignment {request.JobCrewId.Value} not found.");
                if (ctx.JobStatus == JobStatusType.Cancelled)
                    return ServiceResult<AmountTallyDto>.Conflict("Cannot settle crew wage assignment for a cancelled job.");
                if (ctx.CrewAssignment.UserId != request.UserId)
                    return ServiceResult<AmountTallyDto>.BadRequest("Selected crew assignment belongs to a different staff user.");
                if (ctx.CrewAssignment.IsSettled)
                    return ServiceResult<AmountTallyDto>.Conflict("Selected crew wage assignment has already been settled.");
            }

            var entity = new AmountTally
            {
                TenantId = tenantId,
                UserId = request.UserId,
                JobCrewId = request.JobCrewId,
                Amount = request.Amount,
                TransactionType = request.TransactionType,
                Incentive = request.Incentive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddTallyWithoutReloadAsync(entity, settleCrew: request.JobCrewId.HasValue, ct);
            TramsCacheInvalidator.OnSalaryOrTallyChanged(_memoryCache, tenantId);

            return ServiceResult<AmountTallyDto>.Created(new AmountTallyDto
            {
                AmountTallyId = created.AmountTallyId,
                TenantId = created.TenantId,
                UserId = created.UserId,
                UserName = ctx.UserName,
                JobCrewId = created.JobCrewId,
                JobKey = ctx.JobKey,
                WorkDate = ctx.WorkDate,
                VehicleNumber = ctx.VehicleNumber,
                RoleId = ctx.CrewAssignment?.RoleId,
                CrewRoleLabel = ctx.RoleName,
                Amount = created.Amount,
                TransactionType = created.TransactionType,
                Incentive = created.Incentive,
                CreatedAt = created.CreatedAt
            }, "Amount tally entry recorded successfully.");
        }, "creating amount tally", ct);

    public Task<ServiceResult<AmountTallyDto>> UpdateAsync(long tenantId, long id, UpdateAmountTallyRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetTallyByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<AmountTallyDto>.NotFound($"Amount tally {id} not found.");

            entity.Amount = request.Amount;
            entity.TransactionType = request.TransactionType;
            entity.Incentive = request.Incentive;

            await _repo.UpdateTallyAsync(entity, ct);
            TramsCacheInvalidator.OnSalaryOrTallyChanged(_memoryCache, tenantId);
            return ServiceResult<AmountTallyDto>.Ok(MapTally(entity), "Amount tally updated successfully.");
        }, $"updating amount tally {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetTallyByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Amount tally {id} not found.");

            var linkedCrewId = entity.JobCrewId;
            entity.IsDelete = true;
            await _repo.UpdateTallyAsync(entity, ct);

            if (linkedCrewId.HasValue && !await _repo.HasOtherActiveTallyForCrewAsync(tenantId, linkedCrewId.Value, id, ct))
            {
                await _repo.SetCrewSettledStatusAsync(tenantId, linkedCrewId.Value, isSettled: false, ct);
            }

            TramsCacheInvalidator.OnSalaryOrTallyChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Amount tally deleted successfully.");
        }, $"deleting amount tally {id}", ct);

    private static AmountTallyDto MapTally(AmountTally t) => new()
    {
        AmountTallyId = t.AmountTallyId,
        TenantId = t.TenantId,
        UserId = t.UserId,
        UserName = t.User?.Name,
        JobCrewId = t.JobCrewId,
        JobKey = t.JobCrewAssignment?.JobVehicleLog?.Job?.JobKey,
        WorkDate = t.JobCrewAssignment?.JobVehicleLog?.WorkDate,
        VehicleNumber = t.JobCrewAssignment?.JobVehicleLog?.Vehicle?.VehicleNumber,
        RoleId = t.JobCrewAssignment?.RoleId,
        CrewRoleLabel = t.JobCrewAssignment?.Role?.RoleName,
        Amount = t.Amount,
        TransactionType = t.TransactionType,
        Incentive = t.Incentive,
        CreatedAt = t.CreatedAt
    };
}
