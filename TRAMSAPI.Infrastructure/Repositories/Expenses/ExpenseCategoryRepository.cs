using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Domain.Entities;
using TRAMSAPI.Infrastructure.Persistence;

namespace TRAMSAPI.Infrastructure.Repositories;

public class ExpenseCategoryRepository : IExpenseCategoryRepository
{
    private readonly ApplicationDbContext _context;
    private readonly ILogger<ExpenseCategoryRepository> _logger;

    public ExpenseCategoryRepository(
        ApplicationDbContext context,
        ILogger<ExpenseCategoryRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public Task<IReadOnlyList<ExpenseCategory>> GetAllByTenantAsync(long tenantId, ExpenseCategoryFilterDto filter) =>
        ExecuteAsync(async () =>
        {
            var query = _context.ExpenseCategories
                .AsNoTracking()
                .Where(c => (c.TenantId == tenantId || c.TenantId == 0) && !c.IsDelete);

            if (filter.IsActive.HasValue)
            {
                query = query.Where(c => c.IsActive == filter.IsActive.Value);
            }

            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var search = filter.Search.Trim().ToLower();
                query = query.Where(c =>
                    c.CategoryName.ToLower().Contains(search) ||
                    (c.Description != null && c.Description.ToLower().Contains(search)));
            }

            return (IReadOnlyList<ExpenseCategory>)await query
                .OrderByDescending(c => c.TenantId == tenantId)
                .ThenBy(c => c.CategoryName)
                .ToListAsync();
        }, nameof(GetAllByTenantAsync), tenantId);

    public Task<ExpenseCategory?> GetByIdAsync(long tenantId, long expenseCategoryId) =>
        ExecuteAsync(
            () => _context.ExpenseCategories
                .FirstOrDefaultAsync(c => (c.TenantId == tenantId || c.TenantId == 0) && c.ExpenseCategoryId == expenseCategoryId && !c.IsDelete),
            nameof(GetByIdAsync),
            tenantId);

    public Task<bool> ExistsByNameAsync(long tenantId, string categoryName, long? excludeCategoryId = null) =>
        ExecuteAsync(() =>
        {
            var normalizedName = categoryName.Trim().ToLower();
            return _context.ExpenseCategories.AnyAsync(c =>
                (c.TenantId == tenantId || c.TenantId == 0) &&
                !c.IsDelete &&
                c.CategoryName.ToLower() == normalizedName &&
                (!excludeCategoryId.HasValue || c.ExpenseCategoryId != excludeCategoryId.Value));
        }, nameof(ExistsByNameAsync), tenantId);

    public Task<bool> HasExpensesAsync(long tenantId, long expenseCategoryId) =>
        ExecuteAsync(
            () => _context.Expenses
                .AnyAsync(e => (tenantId == 0 || e.TenantId == tenantId) && e.ExpenseCategoryId == expenseCategoryId && !e.IsDelete),
            nameof(HasExpensesAsync),
            tenantId);

    public Task<ExpenseCategory> AddAsync(ExpenseCategory category) =>
        ExecuteAsync(async () =>
        {
            await _context.ExpenseCategories.AddAsync(category);
            await _context.SaveChangesAsync();
            return category;
        }, nameof(AddAsync), category.TenantId);

    public Task UpdateAsync(ExpenseCategory category) =>
        ExecuteAsync(async () =>
        {
            _context.ExpenseCategories.Update(category);
            await _context.SaveChangesAsync();
        }, nameof(UpdateAsync), category.TenantId);

    public Task DeleteAsync(ExpenseCategory category) =>
        ExecuteAsync(async () =>
        {
            if (_context.Entry(category).State == EntityState.Detached)
            {
                _context.ExpenseCategories.Attach(category);
            }

            category.IsDelete = true;
            _context.Entry(category).Property(c => c.IsDelete).IsModified = true;
            await _context.SaveChangesAsync();
        }, nameof(DeleteAsync), category.TenantId);

    private async Task<T> ExecuteAsync<T>(Func<Task<T>> operation, string operationName, long tenantId)
    {
        try
        {
            return await operation();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Database error in ExpenseCategoryRepository.{Operation} for TenantId {TenantId}", operationName, tenantId);
            throw;
        }
    }

    private async Task ExecuteAsync(Func<Task> operation, string operationName, long tenantId)
    {
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Database error in ExpenseCategoryRepository.{Operation} for TenantId {TenantId}", operationName, tenantId);
            throw;
        }
    }
}
