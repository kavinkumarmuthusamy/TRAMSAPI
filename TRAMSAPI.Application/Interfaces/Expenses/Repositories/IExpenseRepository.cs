using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Application.Interfaces;

public sealed record ExpenseValidationResult(
    string? Error,
    string? CategoryName,
    string? VehicleNumber,
    string? ImplementCode,
    string? ImplementName);

public interface IExpenseRepository
{
    Task<(IReadOnlyList<Expense> Items, int TotalCount)> GetPagedAsync(long tenantId, ExpenseFilterDto filter);
    Task<Expense?> GetByIdAsync(long tenantId, long expenseId);
    Task<ExpenseSummaryDto> GetSummaryAsync(long tenantId, ExpenseFilterDto filter);
    Task<ExpenseCategory?> GetCategoryAsync(long tenantId, long expenseCategoryId);
    Task<bool> VehicleExistsAsync(long tenantId, long vehicleId);
    Task<VehicleMaintenanceRecord?> GetMaintenanceRecordAsync(long tenantId, long maintenanceRecordId);
    Task<string?> ValidateExpenseReferencesAsync(
        long tenantId,
        long expenseCategoryId,
        bool isForVehicle,
        long? vehicleId,
        long? implementAssetId,
        long? vehicleMaintenanceRecordId,
        long? currentCategoryId);
    Task<ExpenseValidationResult> ValidateExpenseReferencesWithNamesAsync(
        long tenantId,
        long expenseCategoryId,
        bool isForVehicle,
        long? vehicleId,
        long? implementAssetId,
        long? vehicleMaintenanceRecordId,
        long? currentCategoryId);
    Task<Expense> AddAsync(Expense expense);
    Task<Expense> AddWithoutReloadAsync(Expense expense);
    Task UpdateAsync(Expense expense);
    Task DeleteAsync(Expense expense);
}
