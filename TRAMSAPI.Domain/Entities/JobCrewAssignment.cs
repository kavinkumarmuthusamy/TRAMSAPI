using TRAMSAPI.Domain.Common;

namespace TRAMSAPI.Domain.Entities;

public class JobCrewAssignment : ISoftDeletable
{
    public long JobCrewId { get; set; }
    public long TenantId { get; set; }
    public long JobVehicleLogId { get; set; }
    public long UserId { get; set; }
    public long RoleId { get; set; }
    public long? SalaryConfigId { get; set; }
    public decimal EarnedAmount { get; set; }
    public decimal? BataAllowance { get; set; } = 0m;
    public bool IsSettled { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public long? CreatedBy { get; set; }
    public bool IsDelete { get; set; } = false;

    // Navigation properties
    public virtual JobVehicleLog? JobVehicleLog { get; set; }
    public virtual User? User { get; set; }
    public virtual Role? Role { get; set; }
    public virtual SalaryConfig? SalaryConfig { get; set; }
    public virtual ICollection<AmountTally> AmountTallies { get; set; } = new List<AmountTally>();
}
