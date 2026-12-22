using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Infrastructure.Persistence.Configurations;

public class JobCrewAssignmentConfiguration : IEntityTypeConfiguration<JobCrewAssignment>
{
    public void Configure(EntityTypeBuilder<JobCrewAssignment> builder)
    {
        builder.ToTable("tb_trams_job_crew_assignment");

        builder.HasKey(e => e.JobCrewId);
        builder.Property(e => e.JobCrewId)
               .HasColumnName("job_crew_id")
               .ValueGeneratedOnAdd();

        builder.Property(e => e.TenantId)
               .HasColumnName("tenant_id")
               .IsRequired();

        builder.Property(e => e.JobVehicleLogId)
               .HasColumnName("job_vehicle_log_id")
               .IsRequired();

        builder.Property(e => e.UserId)
               .HasColumnName("user_id")
               .IsRequired();

        builder.Property(e => e.RoleId)
               .HasColumnName("role_id")
               .IsRequired();

        builder.Property(e => e.SalaryConfigId)
               .HasColumnName("salary_config_id");

        builder.Property(e => e.EarnedAmount)
               .HasColumnName("earned_amount")
               .HasColumnType("numeric(18,2)")
               .HasDefaultValue(0m)
               .IsRequired();

        builder.Property(e => e.BataAllowance)
               .HasColumnName("bata_allowance")
               .HasColumnType("numeric(18,2)")
               .HasDefaultValue(0m);

        builder.Property(e => e.IsSettled)
               .HasColumnName("is_settled")
               .HasDefaultValue(false)
               .IsRequired();

        builder.Property(e => e.CreatedAt)
               .HasColumnName("created_at")
               .IsRequired();

        builder.Property(e => e.CreatedBy)
               .HasColumnName("created_by");

        builder.HasOne(e => e.JobVehicleLog)
               .WithMany(l => l.CrewAssignments)
               .HasForeignKey(e => e.JobVehicleLogId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.User)
               .WithMany()
               .HasForeignKey(e => e.UserId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Role)
               .WithMany()
               .HasForeignKey(e => e.RoleId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.SalaryConfig)
               .WithMany()
               .HasForeignKey(e => e.SalaryConfigId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Restrict);

        builder.Property(e => e.IsDelete)
               .HasColumnName("is_delete")
               .HasDefaultValue(false)
               .IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.JobVehicleLogId })
               .HasDatabaseName("ix_tb_trams_job_crew_log")
               .HasFilter("is_delete = false");

        builder.HasIndex(e => new { e.TenantId, e.UserId, e.IsSettled })
               .HasDatabaseName("ix_tb_trams_job_crew_user_settled")
               .HasFilter("is_delete = false");

        builder.HasQueryFilter(e => !e.IsDelete);
    }
}
