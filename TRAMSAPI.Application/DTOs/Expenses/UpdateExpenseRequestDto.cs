using System.ComponentModel.DataAnnotations;

namespace TRAMSAPI.Application.DTOs.Expenses;

public class UpdateExpenseRequestDto
{
    [Required(ErrorMessage = "Expense category is required.")]
    [Range(1, long.MaxValue, ErrorMessage = "Invalid expense category ID.")]
    public long ExpenseCategoryId { get; set; }

    public bool IsForVehicle { get; set; } = true;

    public long? VehicleId { get; set; }

    public long? ImplementAssetId { get; set; }

    public long? VehicleMaintenanceRecordId { get; set; }

    [Required(ErrorMessage = "Expense date is required.")]
    public DateOnly ExpenseDate { get; set; }

    [Required(ErrorMessage = "Title is required.")]
    [StringLength(150, ErrorMessage = "Title cannot exceed 150 characters.")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Amount is required.")]
    [Range(typeof(decimal), "0.01", "9999999999999999.99", ErrorMessage = "Amount must be greater than 0.")]
    public decimal Amount { get; set; }

    [Required(ErrorMessage = "Payment mode is required.")]
    [StringLength(50, ErrorMessage = "Payment mode cannot exceed 50 characters.")]
    public string PaymentMode { get; set; } = string.Empty;

    [StringLength(150, ErrorMessage = "Vendor name cannot exceed 150 characters.")]
    public string? VendorName { get; set; }

    [StringLength(100, ErrorMessage = "Bill number cannot exceed 100 characters.")]
    public string? BillNumber { get; set; }

    [StringLength(500, ErrorMessage = "Bill image URL cannot exceed 500 characters.")]
    public string? BillImageUrl { get; set; }

    [StringLength(500, ErrorMessage = "Description cannot exceed 500 characters.")]
    public string? Description { get; set; }
}
