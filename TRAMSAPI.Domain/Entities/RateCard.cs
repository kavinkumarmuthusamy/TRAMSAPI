using TRAMSAPI.Domain.Common;

namespace TRAMSAPI.Domain.Entities;

public class RateCard : ISoftDeletable
{
    public long RateCardId { get; set; }
    public long TenantId { get; set; }
    public string RateCardName { get; set; } = string.Empty;
    public long? VehicleTypeId { get; set; }
    public long? VehicleId { get; set; }
    public long? ImplementMasterId { get; set; }
    public long? ImplementAssetId { get; set; }
    public long? CustomerId { get; set; }
    public decimal? WaitingChargePerHour { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Description { get; set; }
    public bool IsDelete { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public long? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }

    // Navigation properties
    public virtual VehicleType? VehicleType { get; set; }
    public virtual Vehicle? Vehicle { get; set; }
    public virtual ImplementationMaster? ImplementMaster { get; set; }
    public virtual ImplementAsset? ImplementAsset { get; set; }
    public virtual ICollection<RateCardItem> Items { get; set; } = new List<RateCardItem>();
}
