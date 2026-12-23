using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Financials;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public class ReportService : BaseService, IReportService
{
    private readonly IFinancialRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public ReportService(IFinancialRepository repo, IMemoryCache memoryCache, ILogger<ReportService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<DashboardSummaryDto>> GetDashboardSummaryAsync(long tenantId, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var summary = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Reports,
                tenantId,
                () => _repo.GetDashboardSummaryAsync(tenantId, ct),
                VersionedCacheHelper.DefaultReadTtl,
                "dashboard");

            return ServiceResult<DashboardSummaryDto>.Ok(summary);
        }, "generating dashboard summary", ct);

    public Task<ServiceResult<PagedResultDto<FinancialReportRowDto>>> GetFinancialReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate > filter.ToDate)
                return ServiceResult<PagedResultDto<FinancialReportRowDto>>.BadRequest("FromDate cannot be later than ToDate.");

            var suffix = $"fin:f{filter.FromDate}:t{filter.ToDate}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var report = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Reports,
                tenantId,
                () => _repo.GetFinancialReportAsync(tenantId, filter, ct),
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<FinancialReportRowDto>>.Ok(report);
        }, "generating financial report", ct);

    public Task<ServiceResult<PagedResultDto<VehicleUtilizationReportRowDto>>> GetVehicleUtilizationReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"veh:f{filter.FromDate}:t{filter.ToDate}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var report = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Reports,
                tenantId,
                () => _repo.GetVehicleUtilizationReportAsync(tenantId, filter, ct),
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<VehicleUtilizationReportRowDto>>.Ok(report);
        }, "generating vehicle utilization report", ct);

    public Task<ServiceResult<PagedResultDto<DriverPayrollReportRowDto>>> GetDriverPayrollReportAsync(long tenantId, ReportFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"drv:f{filter.FromDate}:t{filter.ToDate}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var report = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Reports,
                tenantId,
                () => _repo.GetDriverPayrollReportAsync(tenantId, filter, ct),
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<DriverPayrollReportRowDto>>.Ok(report);
        }, "generating driver payroll report", ct);
}
