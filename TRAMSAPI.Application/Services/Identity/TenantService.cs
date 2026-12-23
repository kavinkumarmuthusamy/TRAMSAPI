using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Identity;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class TenantService : BaseService, ITenantService
{
    private readonly IIdentityRepository _repo;
    private readonly ICurrentUser _currentUser;
    private readonly ICloudinaryService _cloudinary;
    private readonly IMemoryCache _memoryCache;

    public TenantService(
        IIdentityRepository repo,
        ICurrentUser currentUser,
        ICloudinaryService cloudinary,
        IMemoryCache memoryCache,
        ILogger<TenantService> logger)
        : base(logger)
    {
        _repo = repo;
        _currentUser = currentUser;
        _cloudinary = cloudinary;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<TenantDto>>> GetAllAsync(PaginationFilterDto filter, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            long? scoped = _currentUser.IsInRole("Developer") ? filter.TenantId : _currentUser.TenantId;
            var cacheTenant = scoped ?? 0;
            var suffix = $"p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:q{filter.NormalizedSearch}";
            var paged = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Tenants,
                cacheTenant,
                async () =>
                {
                    var (items, total) = await _repo.GetPagedTenantsAsync(scoped, filter, ct);
                    return PagedResultDto<TenantDto>.Create(items.Select(MapTenant).ToList(), total, filter.NormalizedPageNumber, filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<PagedResultDto<TenantDto>>.Ok(paged);
        }, "retrieving tenants");

    public Task<ServiceResult<TenantDto>> GetByIdAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.IsInRole("Developer") && _currentUser.TenantId != id)
                return ServiceResult<TenantDto>.Forbidden("You are not authorized to access this tenant.");

            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Tenants,
                id,
                async () =>
                {
                    var tenant = await _repo.GetTenantByIdAsync(id, ct);
                    return tenant == null ? null : MapTenant(tenant);
                },
                VersionedCacheHelper.DefaultReadTtl,
                $"id:{id}");

            return dto == null
                ? ServiceResult<TenantDto>.NotFound($"Tenant {id} not found.")
                : ServiceResult<TenantDto>.Ok(dto);
        }, $"retrieving tenant {id}");

    public Task<ServiceResult<TenantDto>> CreateAsync(CreateTenantRequest request, long actorUserId, FileUploadInput? logoFile = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            var uploadedUrls = new List<string>();
            try
            {
                var scopeTenantId = _currentUser.TenantId ?? 0;
                var logoUrl = await MediaUploadHelper.ResolveCreateUrlAsync(
                    _cloudinary, logoFile, request.LogoUrl, scopeTenantId, "tenants", uploadedUrls, ct);

                var entity = new TenantMaster
                {
                    BusinessName = request.BusinessName.Trim(),
                    CompanyEmail = NormalizeOptional(request.CompanyEmail)?.ToLowerInvariant(),
                    CompanyPhoneNo = NormalizeOptional(request.CompanyPhoneNo),
                    LogoUrl = logoUrl,
                    IsActive = request.IsActive,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = actorUserId
                };

                var created = await _repo.AddTenantAsync(entity, ct);
                TramsCacheInvalidator.OnTenantChanged(_memoryCache, created.TenantId);
                return ServiceResult<TenantDto>.Created(MapTenant(created), "Tenant created successfully.");
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }
        }, "creating tenant");

    public Task<ServiceResult<TenantDto>> UpdateAsync(long id, UpdateTenantRequest request, long actorUserId, FileUploadInput? logoFile = null, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.IsInRole("Developer") && _currentUser.TenantId != id)
                return ServiceResult<TenantDto>.Forbidden("You are not authorized to modify this tenant.");

            var tenant = await _repo.GetTenantByIdAsync(id, ct);
            if (tenant == null)
                return ServiceResult<TenantDto>.NotFound($"Tenant {id} not found.");

            var uploadedUrls = new List<string>();
            var urlsToDeleteOnSuccess = new List<string>();
            try
            {
                tenant.LogoUrl = await MediaUploadHelper.ResolveUpdateUrlAsync(
                    _cloudinary, logoFile, request.LogoUrl, tenant.LogoUrl, id, "tenants", uploadedUrls, urlsToDeleteOnSuccess, ct);
                tenant.BusinessName = request.BusinessName.Trim();
                tenant.CompanyEmail = NormalizeOptional(request.CompanyEmail)?.ToLowerInvariant();
                tenant.CompanyPhoneNo = NormalizeOptional(request.CompanyPhoneNo);
                tenant.IsActive = request.IsActive;
                tenant.UpdatedAt = DateTime.UtcNow;
                tenant.UpdatedBy = actorUserId;

                await _repo.UpdateTenantAsync(tenant, ct);
                TramsCacheInvalidator.OnTenantChanged(_memoryCache, id);
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls, ct);
                throw;
            }

            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess, ct);
            return ServiceResult<TenantDto>.Ok(MapTenant(tenant), "Tenant updated successfully.");
        }, $"updating tenant {id}");

    public Task<ServiceResult<bool>> DeleteAsync(long id, CancellationToken ct = default) =>
        ExecuteAsync(async () =>
        {
            if (id == 1)
                return ServiceResult<bool>.Conflict("System root tenant cannot be deleted.");

            var tenant = await _repo.GetTenantByIdAsync(id, ct);
            if (tenant == null)
                return ServiceResult<bool>.NotFound($"Tenant {id} not found.");

            tenant.IsDelete = true;
            tenant.IsActive = false;
            tenant.UpdatedAt = DateTime.UtcNow;
            await _repo.UpdateTenantAsync(tenant, ct);
            TramsCacheInvalidator.OnTenantChanged(_memoryCache, id);
            return ServiceResult<bool>.Ok(true, "Tenant deleted successfully.");
        }, $"deleting tenant {id}");

    private static TenantDto MapTenant(TenantMaster t) => new()
    {
        TenantId = t.TenantId,
        BusinessName = t.BusinessName,
        TenantCode = t.TenantCode,
        CompanyEmail = t.CompanyEmail,
        CompanyPhoneNo = t.CompanyPhoneNo,
        LogoUrl = t.LogoUrl,
        IsActive = t.IsActive,
        CreatedAt = t.CreatedAt,
        CreatedBy = t.CreatedBy,
        UpdatedAt = t.UpdatedAt
    };
}
