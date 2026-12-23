using TRAMSAPI.Domain.Common;

namespace TRAMSAPI.Domain.Entities;

/// <summary>
/// Stores additional information required only for driver/operators.
/// </summary>
public class DriverOperatorDetail : ISoftDeletable
{
    public long DriverOperatorId { get; set; }
    public long TenantId { get; set; }
    public long UserId { get; set; }
    public string? LicenseNo { get; set; }
    public DateOnly? LicenseExpiryDate { get; set; }
    public string? LicenseFrontUrl { get; set; }
    public string? LicenseBackUrl { get; set; }
    public int? ExperienceYears { get; set; }
    public string? Specialization { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDelete { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public long CreatedBy { get; set; }

    // Navigation properties
    public virtual TenantMaster? Tenant { get; set; }
    public virtual User? User { get; set; }
}
