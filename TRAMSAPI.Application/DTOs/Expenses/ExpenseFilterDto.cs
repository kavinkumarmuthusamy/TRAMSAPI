using TRAMSAPI.Application.DTOs.Common;

namespace TRAMSAPI.Application.DTOs.Expenses;

public class ExpenseFilterDto : PaginationFilterDto
{
    public long? ExpenseCategoryId { get; set; }
    public long? VehicleId { get; set; }
    public long? ImplementAssetId { get; set; }
    public long? VehicleMaintenanceRecordId { get; set; }
    public bool? IsForVehicle { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string? PaymentMode { get; set; }
}
