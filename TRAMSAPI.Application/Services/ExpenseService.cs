using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Uploads;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class ExpenseService : BaseService, IExpenseService
{
    private readonly IExpenseRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly ICloudinaryService _cloudinary;
    private readonly IMemoryCache _memoryCache;

    public ExpenseService(
        IExpenseRepository repository,
        ICurrentUser currentUser,
        ICloudinaryService cloudinary,
        IMemoryCache memoryCache,
        ILogger<ExpenseService> logger) : base(logger)
    {
        _repository = repository;
        _currentUser = currentUser;
        _cloudinary = cloudinary;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<ExpenseDto>>> GetAllAsync(ExpenseFilterDto filter) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue)
            {
                return ServiceResult<PagedResultDto<ExpenseDto>>.Unauthorized("Tenant context is missing.");
            }

            if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate.Value > filter.ToDate.Value)
            {
                return ServiceResult<PagedResultDto<ExpenseDto>>.BadRequest("FromDate cannot be later than ToDate.");
            }

            var tenantId = ResolveTenantId(filter.TenantId);
            var suffix = $"p{filter.NormalizedPageNumber}:s{filter.NormalizedPageSize}:c{filter.ExpenseCategoryId}:v{filter.VehicleId}:i{filter.ImplementAssetId}:m{filter.VehicleMaintenanceRecordId}:fv{filter.IsForVehicle}:pm{filter.PaymentMode?.Trim().ToLowerInvariant()}:f{filter.FromDate}:t{filter.ToDate}:q{filter.NormalizedSearch}";

            var result = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Expenses,
                tenantId,
                async () =>
                {
                    var (items, totalCount) = await _repository.GetPagedAsync(tenantId, filter);
                    return PagedResultDto<ExpenseDto>.Create(
                        items.Select(e => MapToDto(e)).ToList(),
                        totalCount,
                        filter.NormalizedPageNumber,
                        filter.NormalizedPageSize);
                },
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch, VersionedCacheHelper.SignedReadTtl),
                suffix);

            return ServiceResult<PagedResultDto<ExpenseDto>>.Ok(result);
        }, "fetching expenses");

    public Task<ServiceResult<ExpenseDto>> GetByIdAsync(long id) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue)
            {
                return ServiceResult<ExpenseDto>.Unauthorized("Tenant context is missing.");
            }

            var tenantId = ResolveTenantId(null);
            var dto = await VersionedCacheHelper.GetOrCreateNullableAsync(
                _memoryCache,
                CacheScopes.Expenses,
                tenantId,
                async () =>
                {
                    var expense = await _repository.GetByIdAsync(tenantId, id);
                    return expense == null ? null : MapToDto(expense);
                },
                VersionedCacheHelper.SignedReadTtl,
                $"id:{id}");

            if (dto == null)
            {
                return ServiceResult<ExpenseDto>.NotFound("Expense not found.");
            }

            return ServiceResult<ExpenseDto>.Ok(dto);
        }, "fetching the expense");

    public Task<ServiceResult<ExpenseSummaryDto>> GetSummaryAsync(ExpenseFilterDto filter) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue)
            {
                return ServiceResult<ExpenseSummaryDto>.Unauthorized("Tenant context is missing.");
            }

            if (filter.FromDate.HasValue && filter.ToDate.HasValue && filter.FromDate.Value > filter.ToDate.Value)
            {
                return ServiceResult<ExpenseSummaryDto>.BadRequest("FromDate cannot be later than ToDate.");
            }

            var tenantId = ResolveTenantId(filter.TenantId);
            var suffix = $"sum:c{filter.ExpenseCategoryId}:v{filter.VehicleId}:i{filter.ImplementAssetId}:m{filter.VehicleMaintenanceRecordId}:fv{filter.IsForVehicle}:pm{filter.PaymentMode?.Trim().ToLowerInvariant()}:f{filter.FromDate}:t{filter.ToDate}:q{filter.NormalizedSearch}";

            var summary = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScopes.Expenses,
                tenantId,
                () => _repository.GetSummaryAsync(tenantId, filter),
                VersionedCacheHelper.ResolveQueryTtl(filter.NormalizedSearch),
                suffix);

            return ServiceResult<ExpenseSummaryDto>.Ok(summary);
        }, "fetching the expense summary");

    public Task<ServiceResult<ExpenseDto>> CreateAsync(CreateExpenseRequestDto request, FileUploadInput? billImageFile = null) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue || !_currentUser.UserId.HasValue)
            {
                return ServiceResult<ExpenseDto>.Unauthorized("User or tenant context is missing.");
            }

            var tenantId = ResolveTenantId(null);

            var validation = await _repository.ValidateExpenseReferencesWithNamesAsync(
                tenantId,
                request.ExpenseCategoryId,
                request.IsForVehicle,
                request.VehicleId,
                request.ImplementAssetId,
                request.VehicleMaintenanceRecordId,
                currentCategoryId: null);

            if (validation.Error != null)
            {
                return ServiceResult<ExpenseDto>.BadRequest(validation.Error);
            }

            var uploadedUrls = new List<string>();
            try
            {
                var billImageUrl = await MediaUploadHelper.ResolveCreateUrlAsync(
                    _cloudinary, billImageFile, request.BillImageUrl, tenantId, "expenses", uploadedUrls);

                var expense = new Expense
                {
                    TenantId = tenantId,
                    ExpenseCategoryId = request.ExpenseCategoryId,
                    IsForVehicle = request.IsForVehicle,
                    VehicleId = request.IsForVehicle ? request.VehicleId : null,
                    ImplementAssetId = request.IsForVehicle ? null : request.ImplementAssetId,
                    VehicleMaintenanceRecordId = request.IsForVehicle ? request.VehicleMaintenanceRecordId : null,
                    ExpenseDate = request.ExpenseDate,
                    Title = request.Title.Trim(),
                    Amount = request.Amount,
                    PaymentMode = request.PaymentMode.Trim(),
                    VendorName = NormalizeOptional(request.VendorName),
                    BillNumber = NormalizeOptional(request.BillNumber),
                    BillImageUrl = billImageUrl,
                    Description = NormalizeOptional(request.Description),
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = _currentUser.UserId.Value
                };

                var created = await _repository.AddWithoutReloadAsync(expense);
                TramsCacheInvalidator.OnExpenseChanged(_memoryCache, tenantId);
                return ServiceResult<ExpenseDto>.Created(MapToDto(created, validation), "Expense created successfully.");
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls);
                throw;
            }
        }, "creating the expense");

    public Task<ServiceResult<ExpenseDto>> UpdateAsync(long id, UpdateExpenseRequestDto request, FileUploadInput? billImageFile = null) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue)
            {
                return ServiceResult<ExpenseDto>.Unauthorized("Tenant context is missing.");
            }

            var tenantId = ResolveTenantId(null);
            var expense = await _repository.GetByIdAsync(tenantId, id);
            if (expense == null)
            {
                return ServiceResult<ExpenseDto>.NotFound("Expense not found.");
            }

            var validation = await _repository.ValidateExpenseReferencesWithNamesAsync(
                tenantId,
                request.ExpenseCategoryId,
                request.IsForVehicle,
                request.VehicleId,
                request.ImplementAssetId,
                request.VehicleMaintenanceRecordId,
                currentCategoryId: expense.ExpenseCategoryId);

            if (validation.Error != null)
            {
                return ServiceResult<ExpenseDto>.BadRequest(validation.Error);
            }

            var uploadedUrls = new List<string>();
            var urlsToDeleteOnSuccess = new List<string>();
            try
            {
                expense.BillImageUrl = await MediaUploadHelper.ResolveUpdateUrlAsync(
                    _cloudinary, billImageFile, request.BillImageUrl, expense.BillImageUrl, tenantId, "expenses", uploadedUrls, urlsToDeleteOnSuccess);
                expense.ExpenseCategoryId = request.ExpenseCategoryId;
                expense.IsForVehicle = request.IsForVehicle;
                expense.VehicleId = request.IsForVehicle ? request.VehicleId : null;
                expense.ImplementAssetId = request.IsForVehicle ? null : request.ImplementAssetId;
                expense.VehicleMaintenanceRecordId = request.IsForVehicle ? request.VehicleMaintenanceRecordId : null;
                expense.ExpenseDate = request.ExpenseDate;
                expense.Title = request.Title.Trim();
                expense.Amount = request.Amount;
                expense.PaymentMode = request.PaymentMode.Trim();
                expense.VendorName = NormalizeOptional(request.VendorName);
                expense.BillNumber = NormalizeOptional(request.BillNumber);
                expense.Description = NormalizeOptional(request.Description);

                await _repository.UpdateAsync(expense);
                TramsCacheInvalidator.OnExpenseChanged(_memoryCache, tenantId);
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls);
                throw;
            }

            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess);
            return ServiceResult<ExpenseDto>.Ok(MapToDto(expense, validation), "Expense updated successfully.");
        }, "updating the expense");

    public Task<ServiceResult<bool>> DeleteAsync(long id) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue)
            {
                return ServiceResult<bool>.Unauthorized("Tenant context is missing.");
            }

            var tenantId = ResolveTenantId(null);
            var expense = await _repository.GetByIdAsync(tenantId, id);
            if (expense == null)
            {
                return ServiceResult<bool>.NotFound("Expense not found.");
            }

            await _repository.DeleteAsync(expense);
            TramsCacheInvalidator.OnExpenseChanged(_memoryCache, tenantId);
            return ServiceResult<bool>.Ok(true, "Expense deleted successfully.");
        }, "deleting the expense");

    private long ResolveTenantId(long? requestedTenantId)
    {
        var effective = requestedTenantId ?? _currentUser.RequestedHeaderTenantId;
        return effective is > 0 && _currentUser.IsInRole("Developer")
            ? effective.Value
            : _currentUser.TenantId!.Value;
    }

    private ExpenseDto MapToDto(Expense expense, ExpenseValidationResult? resolved = null) => new()
    {
        ExpenseId = expense.ExpenseId,
        TenantId = expense.TenantId,
        ExpenseCategoryId = expense.ExpenseCategoryId,
        CategoryName = resolved?.CategoryName ?? expense.ExpenseCategory?.CategoryName,
        IsForVehicle = expense.IsForVehicle,
        VehicleId = expense.VehicleId,
        VehicleNumber = resolved?.VehicleNumber ?? expense.Vehicle?.VehicleNumber,
        ImplementAssetId = expense.ImplementAssetId,
        ImplementCode = resolved?.ImplementCode ?? expense.ImplementAsset?.ImplementCode,
        ImplementName = resolved?.ImplementName ?? expense.ImplementAsset?.Name,
        VehicleMaintenanceRecordId = expense.VehicleMaintenanceRecordId,
        ExpenseDate = expense.ExpenseDate,
        Title = expense.Title,
        Amount = expense.Amount,
        PaymentMode = expense.PaymentMode,
        VendorName = expense.VendorName,
        BillNumber = expense.BillNumber,
        BillImageUrl = _cloudinary.GetAccessibleUrl(expense.BillImageUrl),
        Description = expense.Description,
        CreatedAt = expense.CreatedAt,
        CreatedBy = expense.CreatedBy
    };
}
