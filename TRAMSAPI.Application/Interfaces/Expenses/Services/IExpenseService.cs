using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.Expenses;
using TRAMSAPI.Application.DTOs.Uploads;

namespace TRAMSAPI.Application.Interfaces;

public interface IExpenseService
{
    Task<ServiceResult<PagedResultDto<ExpenseDto>>> GetAllAsync(ExpenseFilterDto filter);
    Task<ServiceResult<ExpenseDto>> GetByIdAsync(long id);
    Task<ServiceResult<ExpenseSummaryDto>> GetSummaryAsync(ExpenseFilterDto filter);
    Task<ServiceResult<ExpenseDto>> CreateAsync(CreateExpenseRequestDto request, FileUploadInput? billImageFile = null);
    Task<ServiceResult<ExpenseDto>> UpdateAsync(long id, UpdateExpenseRequestDto request, FileUploadInput? billImageFile = null);
    Task<ServiceResult<bool>> DeleteAsync(long id);
}
