using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class DriverService : BaseService, IDriverService
{
    private readonly IIdentityRepository _repo;
    private readonly ICloudinaryService _cloudinary;
    private readonly IMemoryCache _memoryCache;

    public DriverService(
        IIdentityRepository repo,
        ICloudinaryService cloudinary,
        IMemoryCache memoryCache,
        ILogger<DriverService> logger) : base(logger)
    {
        _repo = repo;
        _cloudinary = cloudinary;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<DriverOperatorDto>>> GetAllAsync(long tenantId, DriverFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var suffix = $"a{filter.IsActive}:p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Drivers,
                tenantId,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedDriversAsync(tenantId, filter, ct);
                    return PagedResultDto<DriverOperatorDto>.Create(items.Select(d => MapDriver(d)).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch, VersionedCacheHelper.SignedReadTtl),
                suffix);

            return ServiceResult<PagedResultDto<DriverOperatorDto>>.Ok(paged);
        }, "retrieving drivers");

    public Task<ServiceResult<DriverOperatorDto>> GetByIdAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Drivers,
                tenantId,
                async () =>
                {
                    var entity = await _repo.GetDriverByIdAsync(tenantId, id, ct);
                    return entity == null ? null : MapDriver(entity);
                },
                VersionedCacheHelper.SignedReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<DriverOperatorDto>.NotFound($"Driver profile {id} not found.")
                : ServiceResult<DriverOperatorDto>.Ok(dto);
        }, $"retrieving driver {id}");

    public Task<ServiceResult<DriverOperatorDto>> CreateAsync(long tenantId, long actorUserId, CreateDriverOperatorRequest request, DriverMediaFiles? files = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var check = await _repo.GetDriverCreationCheckAsync(tenantId, request.UserId, ct);
            if (!check.UserExists)
                return ServiceResult<DriverOperatorDto>.NotFound($"User {request.UserId} not found in tenant.");

            if (check.DriverAlreadyExists)
                return ServiceResult<DriverOperatorDto>.Conflict($"User '{check.UserName}' already has a driver profile.");

            var uploadedUrls = new List<string>();
            try
            {
                var urls = await MediaUploadHelper.ResolveCreateUrlsBatchAsync(
                    _cloudinary,
                    tenantId,
                    [
                        (files?.LicenseFront, request.LicenseFrontUrl, "drivers"),
                        (files?.LicenseBack, request.LicenseBackUrl, "drivers")
                    ],
                    uploadedUrls,
                    ct);

                var entity = new DriverOperatorDetail
                {
                    TenantId = tenantId,
                    UserId = request.UserId,
                    LicenseNo = NormalizeOptional(request.LicenseNo),
                    LicenseExpiryDate = request.LicenseExpiryDate,
                    LicenseFrontUrl = urls[0],
                    LicenseBackUrl = urls[1],
                    ExperienceYears = request.ExperienceYears,
                    Specialization = NormalizeOptional(request.Specialization),
                    IsActive = request.IsActive,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = actorUserId
                };

                var created = await _repo.AddDriverWithoutReloadAsync(entity, ct);
                TramsCacheInvalidator.OnDriverChanged(_memoryCache, tenantId);
                return ServiceResult<DriverOperatorDto>.Created(MapDriver(created, check), "Driver profile created successfully.");
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }
        }, "creating driver profile");

    public Task<ServiceResult<DriverOperatorDto>> UpdateAsync(long tenantId, long id, UpdateDriverOperatorRequest request, DriverMediaFiles? files = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetDriverByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<DriverOperatorDto>.NotFound($"Driver profile {id} not found.");

            var uploadedUrls = new List<string>();
            var urlsToDeleteOnSuccess = new List<string>();
            try
            {
                var urls = await MediaUploadHelper.ResolveUpdateUrlsBatchAsync(
                    _cloudinary,
                    tenantId,
                    [
                        (files?.LicenseFront, request.LicenseFrontUrl, entity.LicenseFrontUrl, "drivers"),
                        (files?.LicenseBack, request.LicenseBackUrl, entity.LicenseBackUrl, "drivers")
                    ],
                    uploadedUrls,
                    urlsToDeleteOnSuccess,
                    ct);

                entity.LicenseFrontUrl = urls[0];
                entity.LicenseBackUrl = urls[1];
                entity.LicenseNo = NormalizeOptional(request.LicenseNo);
                entity.LicenseExpiryDate = request.LicenseExpiryDate;
                entity.ExperienceYears = request.ExperienceYears;
                entity.Specialization = NormalizeOptional(request.Specialization);
                entity.IsActive = request.IsActive;

                await _repo.UpdateDriverAsync(entity, ct);
                TramsCacheInvalidator.OnDriverChanged(_memoryCache, tenantId);
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }

            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess, ct);
            return ServiceResult<DriverOperatorDto>.Ok(MapDriver(entity), "Driver profile updated successfully.");
        }, $"updating driver profile {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long tenantId, long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var entity = await _repo.GetDriverByIdAsync(tenantId, id, ct);
            if (entity == null)
                return ServiceResult<bool>.NotFound($"Driver profile {id} not found.");

            entity.IsDelete = true;
            entity.IsActive = false;
            await _repo.UpdateDriverAsync(entity, ct);
            TramsCacheInvalidator.OnDriverChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Driver profile deleted successfully.");
        }, $"deleting driver profile {id}");

    private DriverOperatorDto MapDriver(DriverOperatorDetail d, DriverCreationCheckResult? check = null) => new()
    {
        DriverOperatorId = d.DriverOperatorId,
        TenantId = d.TenantId,
        UserId = d.UserId,
        DriverName = check?.UserName ?? d.User?.Name,
        DriverEmail = check?.UserEmail ?? d.User?.Email,
        DriverPhone = check?.UserPhoneNo ?? d.User?.PhoneNo,
        LicenseNo = d.LicenseNo,
        LicenseExpiryDate = d.LicenseExpiryDate,
        LicenseFrontUrl = _cloudinary.GetAccessibleUrl(d.LicenseFrontUrl),
        LicenseBackUrl = _cloudinary.GetAccessibleUrl(d.LicenseBackUrl),
        ExperienceYears = d.ExperienceYears,
        Specialization = d.Specialization,
        IsActive = d.IsActive,
        CreatedAt = d.CreatedAt
    };
}
