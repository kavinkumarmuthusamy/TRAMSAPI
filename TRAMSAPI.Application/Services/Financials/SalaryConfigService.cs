using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Application.Services;

public class SalaryConfigService : BaseService, ISalaryConfigService
{
    private readonly IFinancialRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public SalaryConfigService(IFinancialRepository repo, IMemoryCache memoryCache, ILogger<SalaryConfigService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<SalaryConfigDto>>> GetAllAsync(long tenantId, SalaryConfigFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"u{filter.UserId}:r{filter.RoleId}:vt{filter.VehicleTypeId}:v{filter.VehicleId}:sb{filter.SalaryBasis}:o{filter.IsTemporaryOverride}:a{filter.IsActive}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.SalaryConfigs,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedSalaryConfigsAsync(tenantId, filter, ct);
                    return PagedResultDto<SalaryConfigDto>.Create(items.Select(s => MapSalary(s)).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<SalaryConfigDto>>.Ok(paged);
        }, "retrieving salary configurations", ct);

    public Task<ServiceResult<SalaryConfigDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.SalaryConfigs,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetSalaryConfigByIdAsync(tenantId, id, ct);
                    return entity == null ? null : MapSalary(entity);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<SalaryConfigDto>.NotFound($"Salary config {id} not found.")
                : ServiceResult<SalaryConfigDto>.Ok(dto);
        }, $"retrieving salary config {id}", ct);

    public Task<ServiceResult<ResolveSalaryRuleDto>> ResolveRuleAsync(
        long tenantId,
        long userId,
        long? vehicleId,
        long? implementAssetId,
        long roleId,
        DateOnly? workDate = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var effectiveDate = workDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var resolved = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.SalaryConfigs,
                tenantId,
                async () =>
                {
                    var (configs, vehicleTypeId) = await _repo.GetSalaryRuleResolutionDataAsync(tenantId, userId, vehicleId, ct);
                    return SalaryRuleResolver.Resolve(
                        configs,
                        userId,
                        roleId,
                        vehicleId,
                        vehicleTypeId,
                        implementAssetId,
                        effectiveDate);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"resolve:u{userId}:v{vehicleId}:i{implementAssetId}:r{roleId}:d{effectiveDate:yyyyMMdd}");

            return ServiceResult<ResolveSalaryRuleDto>.Ok(resolved);
        }, "resolving salary rule", ct);

    public Task<ServiceResult<MonthlyPayrollSummaryDto>> GetMonthlyProrationAsync(
        long tenantId,
        long userId,
        int year,
        int month,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (year < 2000 || year > 2100 || month < 1 || month > 12)
                return ServiceResult<MonthlyPayrollSummaryDto>.BadRequest("Specify a valid Year and Month (1-12).");

            var summary = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.SalaryConfigs,
                tenantId,
                async () =>
                {
                    var data = await _repo.GetMonthlyPayrollContextAsync(tenantId, userId, year, month, ct);
                    if (data == null)
                        return null;

                    var daysInMonth = DateTime.DaysInMonth(year, month);
                    var monthStart = new DateOnly(year, month, 1);
                    var monthEnd = new DateOnly(year, month, daysInMonth);

                    var monthlyConfig = data.Configs
                        .Where(c => c.IsActive
                                    && !c.IsTemporaryOverride
                                    && c.SalaryBasis == SalaryBasisType.Monthly_Fixed
                                    && c.EffectiveFrom <= monthEnd
                                    && (!c.EffectiveTo.HasValue || c.EffectiveTo.Value >= monthStart))
                        .OrderByDescending(c => c.UserId.HasValue ? 1 : 0)
                        .ThenByDescending(c => c.EffectiveFrom)
                        .ThenByDescending(c => c.SalaryConfigId)
                        .FirstOrDefault();

                    var monthlyBase = monthlyConfig?.SalaryAmount ?? 0m;

                    var dailyWageDaysCount = data.CrewAssignments
                        .Where(c => c.SalaryConfig?.SalaryBasis == SalaryBasisType.Daily_Wage && c.JobVehicleLog != null)
                        .Select(c => c.JobVehicleLog!.WorkDate)
                        .Distinct()
                        .Count();

                    var effectiveMonthlyDays = Math.Max(0, daysInMonth - dailyWageDaysCount);
                    var proratedMonthlyPay = monthlyBase > 0
                        ? Math.Round(monthlyBase * effectiveMonthlyDays / daysInMonth, 2, MidpointRounding.AwayFromZero)
                        : 0m;

                    var dailyWageEarned = data.CrewAssignments
                        .Where(c => c.SalaryConfig?.SalaryBasis == SalaryBasisType.Daily_Wage)
                        .Sum(c => c.EarnedAmount);

                    var otherJobWagesEarned = data.CrewAssignments
                        .Where(c => c.SalaryConfig?.SalaryBasis != SalaryBasisType.Daily_Wage && c.SalaryConfig?.SalaryBasis != SalaryBasisType.Monthly_Fixed)
                        .Sum(c => c.EarnedAmount);

                    var bataTotal = data.CrewAssignments.Sum(c => c.BataAllowance ?? 0m);
                    var gross = proratedMonthlyPay + dailyWageEarned + otherJobWagesEarned + bataTotal;
                    var balance = Math.Max(0m, gross - data.PaidSoFar);

                    return new MonthlyPayrollSummaryDto
                    {
                        UserId = userId,
                        UserName = data.UserName,
                        Year = year,
                        Month = month,
                        DaysInMonth = daysInMonth,
                        MonthlyFixedBase = monthlyBase,
                        DailyWageOverrideDays = dailyWageDaysCount,
                        ProratedMonthlyPay = proratedMonthlyPay,
                        DailyWageEarned = dailyWageEarned,
                        OtherJobWagesEarned = otherJobWagesEarned,
                        BataTotal = bataTotal,
                        GrossCalculatedPay = gross,
                        PaidSoFar = data.PaidSoFar,
                        NetBalanceDue = balance
                    };
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"proration:u{userId}:{year}:{month}");

            return summary == null
                ? ServiceResult<MonthlyPayrollSummaryDto>.NotFound($"User {userId} not found.")
                : ServiceResult<MonthlyPayrollSummaryDto>.Ok(summary);
        }, "calculating monthly payroll proration", ct);

    public Task<ServiceResult<SalaryConfigDto>> CreateAsync(long tenantId, long actorUserId, CreateSalaryConfigRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var (error, refs) = await ValidateSalaryScopeAsync(tenantId, request.UserId, request.RoleId, request.VehicleTypeId, request.VehicleId, request.ImplementAssetId, request.EffectiveFrom, request.EffectiveTo, request.IsTemporaryOverride, ct);
            if (error != null)
                return error;

            var entity = new SalaryConfig
            {
                TenantId = tenantId,
                UserId = request.UserId,
                RoleId = request.RoleId,
                VehicleTypeId = request.VehicleTypeId,
                VehicleId = request.VehicleId,
                ImplementAssetId = request.ImplementAssetId,
                SalaryBasis = request.SalaryBasis,
                SalaryAmount = request.SalaryAmount,
                DefaultBata = request.DefaultBata ?? 0m,
                EffectiveFrom = request.EffectiveFrom,
                EffectiveTo = request.EffectiveTo,
                IsTemporaryOverride = request.IsTemporaryOverride,
                Notes = NormalizeOptional(request.Notes),
                IsActive = request.IsActive,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = actorUserId
            };

            var created = await _repo.AddSalaryConfigWithoutReloadAsync(entity, ct);
            TramsCacheInvalidator.OnSalaryOrTallyChanged(_memoryCache, tenantId);
            return ServiceResult<SalaryConfigDto>.Created(MapSalary(created, refs), "Salary configuration created successfully.");
        }, "creating salary config", ct);

    public Task<ServiceResult<SalaryConfigDto>> UpdateAsync(long tenantId, long id, UpdateSalaryConfigRequest request, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetSalaryConfigByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<SalaryConfigDto>.NotFound($"Salary config {id} not found.");

            var (error, refs) = await ValidateSalaryScopeAsync(tenantId, request.UserId, request.RoleId, request.VehicleTypeId, request.VehicleId, request.ImplementAssetId, request.EffectiveFrom, request.EffectiveTo, request.IsTemporaryOverride, ct);
            if (error != null)
                return error;

            entity.UserId = request.UserId;
            entity.RoleId = request.RoleId;
            entity.VehicleTypeId = request.VehicleTypeId;
            entity.VehicleId = request.VehicleId;
            entity.ImplementAssetId = request.ImplementAssetId;
            entity.SalaryBasis = request.SalaryBasis;
            entity.SalaryAmount = request.SalaryAmount;
            entity.DefaultBata = request.DefaultBata ?? 0m;
            entity.EffectiveFrom = request.EffectiveFrom;
            entity.EffectiveTo = request.EffectiveTo;
            entity.IsTemporaryOverride = request.IsTemporaryOverride;
            entity.Notes = NormalizeOptional(request.Notes);
            entity.IsActive = request.IsActive;

            await _repo.UpdateSalaryConfigAsync(entity, ct);
            TramsCacheInvalidator.OnSalaryOrTallyChanged(_memoryCache, tenantId);
            return ServiceResult<SalaryConfigDto>.Ok(MapSalary(entity, refs), "Salary configuration updated successfully.");
        }, $"updating salary config {id}", ct);

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetSalaryConfigByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Salary config {id} not found.");

            entity.IsDelete = true;
            entity.IsActive = false;
            await _repo.UpdateSalaryConfigAsync(entity, ct);
            TramsCacheInvalidator.OnSalaryOrTallyChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Salary config deleted successfully.");
        }, $"deleting salary config {id}", ct);

    private async Task<(ServiceResult<SalaryConfigDto>? Error, SalaryReferenceValidationResult? Refs)> ValidateSalaryScopeAsync(
        long tenantId,
        long? userId,
        long roleId,
        long? vehicleTypeId,
        long? vehicleId,
        long? implementAssetId,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        bool isTemporaryOverride,
        CancellationToken ct)
    {
        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
            return (ServiceResult<SalaryConfigDto>.BadRequest("EffectiveTo cannot be earlier than EffectiveFrom."), null);

        if (isTemporaryOverride && (!userId.HasValue || !effectiveTo.HasValue))
            return (ServiceResult<SalaryConfigDto>.BadRequest("Temporary overrides require both a Staff User and an EffectiveTo end date."), null);

        var refs = await _repo.ValidateSalaryReferencesAsync(
            tenantId, userId, roleId, vehicleTypeId, vehicleId, implementAssetId, ct);

        if (userId.HasValue && !refs.UserExists)
            return (ServiceResult<SalaryConfigDto>.NotFound($"User {userId.Value} not found."), null);

        if (!refs.RoleExists)
            return (ServiceResult<SalaryConfigDto>.NotFound($"Crew role {roleId} not found or inactive."), null);

        if (vehicleTypeId.HasValue && !refs.VehicleTypeExists)
            return (ServiceResult<SalaryConfigDto>.NotFound($"Vehicle type {vehicleTypeId.Value} not found."), null);

        if (vehicleId.HasValue && !refs.VehicleExists)
            return (ServiceResult<SalaryConfigDto>.NotFound($"Vehicle {vehicleId.Value} not found."), null);

        if (implementAssetId.HasValue && !refs.ImplementExists)
            return (ServiceResult<SalaryConfigDto>.NotFound($"Implement asset {implementAssetId.Value} not found."), null);

        return (null, refs);
    }

    private static SalaryConfigDto MapSalary(SalaryConfig s, SalaryReferenceValidationResult? resolved = null) => new()
    {
        SalaryConfigId = s.SalaryConfigId,
        TenantId = s.TenantId,
        UserId = s.UserId,
        UserName = resolved != null ? resolved.UserName : s.User?.Name,
        RoleId = s.RoleId,
        RoleName = resolved != null ? resolved.RoleName : s.Role?.RoleName,
        VehicleTypeId = s.VehicleTypeId,
        VehicleTypeName = resolved != null ? resolved.VehicleTypeName : s.VehicleType?.TypeName,
        VehicleId = s.VehicleId,
        VehicleNumber = resolved != null ? resolved.VehicleNumber : s.Vehicle?.VehicleNumber,
        ImplementAssetId = s.ImplementAssetId,
        ImplementCode = resolved != null ? resolved.ImplementCode : s.ImplementAsset?.ImplementCode,
        SalaryBasis = s.SalaryBasis,
        SalaryAmount = s.SalaryAmount,
        DefaultBata = s.DefaultBata,
        EffectiveFrom = s.EffectiveFrom,
        EffectiveTo = s.EffectiveTo,
        IsTemporaryOverride = s.IsTemporaryOverride,
        Notes = s.Notes,
        IsActive = s.IsActive,
        CreatedAt = s.CreatedAt
    };
}
