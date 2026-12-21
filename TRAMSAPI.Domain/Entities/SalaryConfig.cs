using TRAMSAPI.Domain.Common;
using TRAMSAPI.Domain.Enums;

namespace TRAMSAPI.Domain.Entities;

public class SalaryConfig : ISoftDeletable
{
    public long SalaryConfigId { get; set; }
    public long TenantId { get; set; }
    public long? UserId { get; set; }
    public long RoleId { get; set; } = 4L; // Default: Driver role (RoleId = 4)
    public long? VehicleTypeId { get; set; }
    public long? VehicleId { get; set; }
    public long? ImplementAssetId { get; set; }
    public SalaryBasisType SalaryBasis { get; set; } = SalaryBasisType.Daily_Wage;
    public decimal SalaryAmount { get; set; }
    public decimal? DefaultBata { get; set; } = 0m;
    public DateOnly EffectiveFrom { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? EffectiveTo { get; set; }
    public bool IsTemporaryOverride { get; set; } = false;
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDelete { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public long? CreatedBy { get; set; }

    // Navigation properties
    public virtual User? User { get; set; }
    public virtual Role? Role { get; set; }
    public virtual VehicleType? VehicleType { get; set; }
    public virtual Vehicle? Vehicle { get; set; }
    public virtual ImplementAsset? ImplementAsset { get; set; }
}
