namespace TRAMSAPI.Application.DTOs.Expenses;

public class ExpenseDto
{
    public long ExpenseId { get; set; }
    public long TenantId { get; set; }
    public long ExpenseCategoryId { get; set; }
    public string? CategoryName { get; set; }
    public bool IsForVehicle { get; set; }
    public long? VehicleId { get; set; }
    public string? VehicleNumber { get; set; }
    public long? ImplementAssetId { get; set; }
    public string? ImplementCode { get; set; }
    public string? ImplementName { get; set; }
    public long? VehicleMaintenanceRecordId { get; set; }
    public DateOnly ExpenseDate { get; set; }
    public string Title { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string PaymentMode { get; set; } = string.Empty;
    public string? VendorName { get; set; }
    public string? BillNumber { get; set; }
    public string? BillImageUrl { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public long CreatedBy { get; set; }
}
