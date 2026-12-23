using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Operations;
using TRAMSAPI.Application.Interfaces;

namespace TRAMSAPI.Application.Services;

public partial class JobService : BaseService, IJobService
{
    private readonly IOperationsRepository _repo;
    private readonly IMemoryCache _memoryCache;

    public JobService(
        IOperationsRepository repo,
        IMemoryCache memoryCache,
        ILogger<JobService> logger) : base(logger)
    {
        _repo = repo;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<JobDto>>> GetAllAsync(long tenantId, JobFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate > filter.ToDate)
                return ServiceResult<PagedResultDto<JobDto>>.BadRequest("FromDate cannot be later than ToDate.");

            var ttl = VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch);
            var suffix = $"v:{filter.VehicleId?.ToString() ?? "all"}:ia:{filter.ImplementAssetId?.ToString() ?? "all"}:d:{filter.DriverId?.ToString() ?? "all"}:c:{filter.CustomerId?.ToString() ?? "all"}:st:{filter.JobStatus?.ToString() ?? "all"}:f:{filter.FromDate?.ToString("yyyy-MM-dd") ?? "none"}:t:{filter.ToDate?.ToString("yyyy-MM-dd") ?? "none"}:p:{filter.NormalizedPageNumber}:s:{filter.NormalizedPageSize}:q:{filter.NormalizedSearch ?? string.Empty}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Jobs,
                tenantId,
                async () =>
                {
                    var (dtos, total) = await _repo.GetPagedJobDtosAsync(tenantId, filter, ct);
                    return PagedResultDto<JobDto>.Create(dtos, total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                ttl,
                suffix);

            return ServiceResult<PagedResultDto<JobDto>>.Ok(paged);
        }, "retrieving jobs", ct);

    public Task<ServiceResult<JobDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Jobs,
                tenantId,
                () => _repo.GetJobDtoByIdAsync(tenantId, id, ct),
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<JobDto>.NotFound($"Job {id} not found.")
                : ServiceResult<JobDto>.Ok(dto);
        }, $"retrieving job {id}", ct);

    public Task<ServiceResult<JobVehicleSetupDto>> GetVehicleSetupAsync(
        long tenantId,
        long vehicleId,
        long? implementAssetId = null,
        long? customerId = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            ServiceResult<JobVehicleSetupDto>? validationError = null;
            var suffix = $"setup:v:{vehicleId}:i:{implementAssetId?.ToString() ?? "none"}:c:{customerId?.ToString() ?? "none"}";
            var setupDto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.JobSetup,
                tenantId,
                async () =>
                {
                    var vehicle = await _repo.GetVehicleByIdAsync(tenantId, vehicleId, ct);
                    if (vehicle == null)
                    {
                        validationError = ServiceResult<JobVehicleSetupDto>.NotFound($"Vehicle {vehicleId} not found.");
                        return null;
                    }

                    IReadOnlyList<JobImplementOptionDto> implements = Array.Empty<JobImplementOptionDto>();
                    long? implementMasterId = null;

                    if (vehicle.IsImplement)
                    {
                        implements = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                            _memoryCache,
                            CacheScopes.JobSetup,
                            tenantId,
                            () => _repo.GetCompatibleImplementsAsync(tenantId, vehicle.VehicleTypeId, ct),
                            VersionedCacheHelper.DefaultReadTtl,
                            $"compat-vt:{vehicle.VehicleTypeId}");

                        if (implementAssetId.HasValue)
                        {
                            var compatibleAsset = implements.FirstOrDefault(i => i.ImplementAssetId == implementAssetId.Value);
                            if (compatibleAsset == null)
                            {
                                var asset = await _repo.GetImplementAssetByIdAsync(tenantId, implementAssetId.Value, ct);
                                validationError = asset == null
                                    ? ServiceResult<JobVehicleSetupDto>.NotFound($"Implement asset {implementAssetId.Value} not found.")
                                    : ServiceResult<JobVehicleSetupDto>.BadRequest("Selected implement is not compatible with the chosen vehicle type.");
                                return null;
                            }

                            implementMasterId = compatibleAsset.ImplementMasterId;
                        }
                    }
                    else if (implementAssetId.HasValue)
                    {
                        validationError = ServiceResult<JobVehicleSetupDto>.BadRequest("Selected vehicle does not use implements.");
                        return null;
                    }

                    var rateCards = await _repo.GetRateCardsForVehicleSetupAsync(tenantId, vehicleId, vehicle.VehicleTypeId, implementAssetId, implementMasterId, customerId, ct);
                    var customerIds = rateCards.Where(r => r.CustomerId.HasValue).Select(r => r.CustomerId!.Value).Distinct().ToList();
                    var customerNames = customerIds.Count > 0
                        ? await _repo.GetCustomerNamesAsync(tenantId, customerIds, ct)
                        : new Dictionary<long, string>();
                    var lastEndReading = await _repo.GetLastJobEndReadingAsync(tenantId, vehicleId, implementAssetId, ct);

                    return new JobVehicleSetupDto
                    {
                        VehicleId = vehicle.VehicleId,
                        VehicleNumber = vehicle.VehicleNumber,
                        VehicleTypeId = vehicle.VehicleTypeId,
                        IsImplement = vehicle.IsImplement,
                        CurrentKilometers = vehicle.CurrentKilometers,
                        LastEndReading = lastEndReading,
                        SelectedImplementAssetId = implementAssetId,
                        Implements = implements,
                        RateCards = rateCards.Select(r => RateCardService.MapRateCard(
                            r,
                            r.CustomerId.HasValue ? customerNames.GetValueOrDefault(r.CustomerId.Value) : null)).ToList()
                    };
                },
                VersionedCacheHelper.DefaultReadTtl,
                suffix);

            return validationError ?? ServiceResult<JobVehicleSetupDto>.Ok(setupDto!);
        }, "retrieving vehicle job setup", ct);

    public Task<ServiceResult<PagedResultDto<CustomerDropdownDto>>> GetCustomersAsync(
        long tenantId,
        PaginationFilterDto filter,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var ttl = VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch);
            var suffix = $"p:{filter.NormalizedPageNumber}:s:{filter.NormalizedPageSize}:q:{filter.NormalizedSearch ?? string.Empty}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Customers,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedCustomersAsync(tenantId, filter, ct);
                    var dtos = items.Select(u => new CustomerDropdownDto
                    {
                        UserId = u.UserId,
                        Name = u.Name,
                        Email = u.Email,
                        PhoneNo = u.PhoneNo
                    }).ToList();

                    return PagedResultDto<CustomerDropdownDto>.Create(dtos, total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                ttl,
                suffix);

            return ServiceResult<PagedResultDto<CustomerDropdownDto>>.Ok(paged);
        }, "retrieving customer users", ct);

    public Task<ServiceResult<IReadOnlyList<CrewCandidateDropdownDto>>> GetCrewCandidatesAsync(
        long tenantId,
        string? search = null,
        CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var normalizedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim().ToLowerInvariant();
            var ttl = VersionedCacheHelper.ResolveQueryTtl(normalizedSearch);
            var candidates = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.CrewCandidates,
                tenantId,
                () => _repo.GetCrewCandidatesAsync(tenantId, search, ct),
                ttl,
                $"q:{normalizedSearch ?? string.Empty}");

            return ServiceResult<IReadOnlyList<CrewCandidateDropdownDto>>.Ok(candidates);
        }, "retrieving crew candidates", ct);
}
