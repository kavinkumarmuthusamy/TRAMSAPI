using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Services;

public class ExpenseCategoryService : BaseService, IExpenseCategoryService
{
    private const string CacheScope = "expense-categories";

    private readonly IExpenseCategoryRepository _repository;
    private readonly ICurrentUser _currentUser;
    private readonly IMemoryCache _memoryCache;

    public ExpenseCategoryService(
        IExpenseCategoryRepository repository,
        ICurrentUser currentUser,
        IMemoryCache memoryCache,
        ILogger<ExpenseCategoryService> logger) : base(logger)
    {
        _repository = repository;
        _currentUser = currentUser;
        _memoryCache = memoryCache;
    }

    public Task<ServiceResult<PagedResultDto<ExpenseCategoryDto>>> GetAllAsync(ExpenseCategoryFilterDto filter) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue)
            {
                return ServiceResult<PagedResultDto<ExpenseCategoryDto>>.Unauthorized("Tenant context is missing.");
            }

            var tenantId = ResolveTenantId(filter.TenantId);
            var allCategories = await VersionedCacheHelper.GetOrCreateTenantLookupAsync(
                _memoryCache,
                CacheScope,
                tenantId,
                () => _repository.GetAllByTenantAsync(tenantId, new ExpenseCategoryFilterDto()));

            IEnumerable<ExpenseCategory> filtered = allCategories;
            if (filter.IsActive.HasValue)
                filtered = filtered.Where(c => c.IsActive == filter.IsActive.Value);
            if (filter.NormalizedSearch is { } search)
            {
                filtered = filtered.Where(c =>
                    c.CategoryName.ToLowerInvariant().Contains(search) ||
                    (c.Description != null && c.Description.ToLowerInvariant().Contains(search)));
            }

            var categories = filtered.ToList();
            return ServiceResult<PagedResultDto<ExpenseCategoryDto>>.Ok(
                ToPagedResult(categories, filter, MapToDto));
        }, "fetching expense categories");

    public Task<ServiceResult<ExpenseCategoryDto>> GetByIdAsync(long id) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue)
            {
                return ServiceResult<ExpenseCategoryDto>.Unauthorized("Tenant context is missing.");
            }

            var tenantId = ResolveTenantId(null);
            var category = await _repository.GetByIdAsync(tenantId, id);
            if (category == null)
            {
                return ServiceResult<ExpenseCategoryDto>.NotFound("Expense category not found.");
            }

            return ServiceResult<ExpenseCategoryDto>.Ok(MapToDto(category));
        }, "fetching the expense category");

    public Task<ServiceResult<ExpenseCategoryDto>> CreateAsync(CreateExpenseCategoryRequestDto request) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue || !_currentUser.UserId.HasValue)
            {
                return ServiceResult<ExpenseCategoryDto>.Unauthorized("User or tenant context is missing.");
            }

            var tenantId = ResolveMasterWriteTenantId(request.TenantId);
            var categoryName = request.CategoryName.Trim();

            if (string.IsNullOrWhiteSpace(categoryName))
            {
                return ServiceResult<ExpenseCategoryDto>.BadRequest("Category name is required.");
            }

            if (await _repository.ExistsByNameAsync(tenantId, categoryName))
            {
                return ServiceResult<ExpenseCategoryDto>.Conflict($"Expense category '{categoryName}' already exists.");
            }

            var category = new ExpenseCategory
            {
                TenantId = tenantId,
                CategoryName = categoryName,
                Description = NormalizeOptional(request.Description),
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = _currentUser.UserId.Value
            };

            var created = await _repository.AddAsync(category);
            TramsCacheInvalidator.OnExpenseCategoryChanged(_memoryCache, tenantId);
            return ServiceResult<ExpenseCategoryDto>.Created(MapToDto(created), "Expense category created successfully.");
        }, "creating the expense category");

    public Task<ServiceResult<ExpenseCategoryDto>> UpdateAsync(long id, UpdateExpenseCategoryRequestDto request) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue)
            {
                return ServiceResult<ExpenseCategoryDto>.Unauthorized("Tenant context is missing.");
            }

            var tenantId = ResolveTenantId(null);
            var category = await _repository.GetByIdAsync(tenantId, id);
            if (category == null)
            {
                return ServiceResult<ExpenseCategoryDto>.NotFound("Expense category not found.");
            }

            if (category.TenantId == 0 && !_currentUser.IsInRole("Developer"))
            {
                return ServiceResult<ExpenseCategoryDto>.Forbidden("Shared global master records (Tenant 0) can only be modified by system administrators.");
            }

            var categoryName = request.CategoryName.Trim();
            if (string.IsNullOrWhiteSpace(categoryName))
            {
                return ServiceResult<ExpenseCategoryDto>.BadRequest("Category name is required.");
            }

            if (await _repository.ExistsByNameAsync(tenantId, categoryName, excludeCategoryId: id))
            {
                return ServiceResult<ExpenseCategoryDto>.Conflict($"Expense category '{categoryName}' already exists.");
            }

            category.CategoryName = categoryName;
            category.Description = NormalizeOptional(request.Description);
            category.IsActive = request.IsActive;

            await _repository.UpdateAsync(category);
            TramsCacheInvalidator.OnExpenseCategoryChanged(_memoryCache, category.TenantId);
            return ServiceResult<ExpenseCategoryDto>.Ok(MapToDto(category), "Expense category updated successfully.");
        }, "updating the expense category");

    public Task<ServiceResult<bool>> DeleteAsync(long id) =>
        ExecuteAsync(async () =>
        {
            if (!_currentUser.TenantId.HasValue)
            {
                return ServiceResult<bool>.Unauthorized("Tenant context is missing.");
            }

            var tenantId = ResolveTenantId(null);
            var category = await _repository.GetByIdAsync(tenantId, id);
            if (category == null)
            {
                return ServiceResult<bool>.NotFound("Expense category not found.");
            }

            if (category.TenantId == 0 && !_currentUser.IsInRole("Developer"))
            {
                return ServiceResult<bool>.Forbidden("Shared global master records (Tenant 0) can only be deleted by system administrators.");
            }

            if (await _repository.HasExpensesAsync(category.TenantId, id))
            {
                return ServiceResult<bool>.Conflict(
                    "Cannot delete this expense category because it is used by existing expenses. Deactivate it instead.");
            }

            await _repository.DeleteAsync(category);
            TramsCacheInvalidator.OnExpenseCategoryChanged(_memoryCache, category.TenantId);
            return ServiceResult<bool>.Ok(true, "Expense category deleted successfully.");
        }, "deleting the expense category");

    private long ResolveTenantId(long? requestedTenantId)
    {
        var effective = requestedTenantId ?? _currentUser.RequestedHeaderTenantId;
        return effective is > 0 && _currentUser.IsInRole("Developer")
            ? effective.Value
            : _currentUser.TenantId!.Value;
    }

    private long ResolveMasterWriteTenantId(long? requestedTenantId)
    {
        var effective = requestedTenantId ?? _currentUser.RequestedHeaderTenantId;
        return effective is >= 0 && _currentUser.IsInRole("Developer")
            ? effective.Value
            : _currentUser.TenantId!.Value;
    }

    private static ExpenseCategoryDto MapToDto(ExpenseCategory category) => new()
    {
        ExpenseCategoryId = category.ExpenseCategoryId,
        TenantId = category.TenantId,
        CategoryName = category.CategoryName,
        Description = category.Description,
        IsActive = category.IsActive,
        CreatedAt = category.CreatedAt,
        CreatedBy = category.CreatedBy
    };
}
