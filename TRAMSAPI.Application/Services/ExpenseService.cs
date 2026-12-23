using Microsoft.Extensions.Logging;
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

    public ExpenseService(
        IExpenseRepository repository,
        ICurrentUser currentUser,
        ICloudinaryService cloudinary,
        ILogger<ExpenseService> logger) : base(logger)
    {
        _repository = repository;
        _currentUser = currentUser;
        _cloudinary = cloudinary;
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
            var (items, totalCount) = await _repository.GetPagedAsync(tenantId, filter);

            var result = PagedResultDto<ExpenseDto>.Create(
                items.Select(MapToDto).ToList(),
                totalCount,
                filter.NormalizedPageNumber,
                filter.NormalizedPageSize);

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
            var expense = await _repository.GetByIdAsync(tenantId, id);
            if (expense == null)
            {
                return ServiceResult<ExpenseDto>.NotFound("Expense not found.");
            }

            return ServiceResult<ExpenseDto>.Ok(MapToDto(expense));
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
            var summary = await _repository.GetSummaryAsync(tenantId, filter);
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

            var validationError = await ValidateExpenseReferencesAsync(
                tenantId,
                request.ExpenseCategoryId,
                request.IsForVehicle,
                request.VehicleId,
                request.ImplementAssetId,
                request.VehicleMaintenanceRecordId,
                currentCategoryId: null);

            if (validationError != null)
            {
                return ServiceResult<ExpenseDto>.BadRequest(validationError);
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

                var created = await _repository.AddAsync(expense);
                return ServiceResult<ExpenseDto>.Created(MapToDto(created), "Expense created successfully.");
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

            var validationError = await ValidateExpenseReferencesAsync(
                tenantId,
                request.ExpenseCategoryId,
                request.IsForVehicle,
                request.VehicleId,
                request.ImplementAssetId,
                request.VehicleMaintenanceRecordId,
                currentCategoryId: expense.ExpenseCategoryId);

            if (validationError != null)
            {
                return ServiceResult<ExpenseDto>.BadRequest(validationError);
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
            }
            catch
            {
                await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, uploadedUrls);
                throw;
            }

            await MediaUploadHelper.CleanupUrlsAsync(_cloudinary, urlsToDeleteOnSuccess);
            var updated = await _repository.GetByIdAsync(tenantId, id);
            return ServiceResult<ExpenseDto>.Ok(MapToDto(updated!), "Expense updated successfully.");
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
            return ServiceResult<bool>.Ok(true, "Expense deleted successfully.");
        }, "deleting the expense");

    private long ResolveTenantId(long? requestedTenantId)
    {
        var effective = requestedTenantId ?? _currentUser.RequestedHeaderTenantId;
        return effective is > 0 && _currentUser.IsInRole("Developer")
            ? effective.Value
            : _currentUser.TenantId!.Value;
    }

    private Task<string?> ValidateExpenseReferencesAsync(
        long tenantId,
        long expenseCategoryId,
        bool isForVehicle,
        long? vehicleId,
        long? implementAssetId,
        long? vehicleMaintenanceRecordId,
        long? currentCategoryId) =>
        _repository.ValidateExpenseReferencesAsync(
            tenantId,
            expenseCategoryId,
            isForVehicle,
            vehicleId,
            implementAssetId,
            vehicleMaintenanceRecordId,
            currentCategoryId);

    private ExpenseDto MapToDto(Expense expense) => new()
    {
        ExpenseId = expense.ExpenseId,
        TenantId = expense.TenantId,
        ExpenseCategoryId = expense.ExpenseCategoryId,
        CategoryName = expense.ExpenseCategory?.CategoryName,
        IsForVehicle = expense.IsForVehicle,
        VehicleId = expense.VehicleId,
        VehicleNumber = expense.Vehicle?.VehicleNumber,
        ImplementAssetId = expense.ImplementAssetId,
        ImplementCode = expense.ImplementAsset?.ImplementCode,
        ImplementName = expense.ImplementAsset?.Name,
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
