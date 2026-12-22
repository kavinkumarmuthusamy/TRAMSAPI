using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Infrastructure.Persistence.Configurations;

public class SalaryConfigConfiguration : IEntityTypeConfiguration<SalaryConfig>
{
    public void Configure(EntityTypeBuilder<SalaryConfig> builder)
    {
        builder.ToTable("tb_trams_salary_config");

        builder.HasKey(e => e.SalaryConfigId);
        builder.Property(e => e.SalaryConfigId)
               .HasColumnName("salary_config_id")
               .ValueGeneratedOnAdd();

        builder.Property(e => e.TenantId)
               .HasColumnName("tenant_id")
               .IsRequired();

        builder.Property(e => e.UserId)
               .HasColumnName("user_id");

        builder.Property(e => e.RoleId)
               .HasColumnName("role_id")
               .IsRequired();

        builder.Property(e => e.VehicleTypeId)
               .HasColumnName("vehicle_type_id");

        builder.Property(e => e.VehicleId)
               .HasColumnName("vehicle_id");

        builder.Property(e => e.ImplementAssetId)
               .HasColumnName("implement_asset_id");

        builder.Property(e => e.SalaryBasis)
               .HasColumnName("salary_basis")
               .HasConversion<int>()
               .IsRequired();

        builder.Property(e => e.SalaryAmount)
               .HasColumnName("salary_amount")
               .HasColumnType("numeric(18,2)")
               .IsRequired();

        builder.Property(e => e.DefaultBata)
               .HasColumnName("default_bata")
               .HasColumnType("numeric(18,2)")
               .HasDefaultValue(0m);

        builder.Property(e => e.EffectiveFrom)
               .HasColumnName("effective_from")
               .HasColumnType("date")
               .IsRequired();

        builder.Property(e => e.EffectiveTo)
               .HasColumnName("effective_to")
               .HasColumnType("date");

        builder.Property(e => e.IsTemporaryOverride)
               .HasColumnName("is_temporary_override")
               .HasDefaultValue(false)
               .IsRequired();

        builder.Property(e => e.Notes)
               .HasColumnName("notes")
               .HasMaxLength(255);

        builder.Property(e => e.IsActive)
               .HasColumnName("is_active")
               .HasDefaultValue(true)
               .IsRequired();

        builder.Property(e => e.CreatedAt)
               .HasColumnName("created_at")
               .IsRequired();

        builder.Property(e => e.CreatedBy)
               .HasColumnName("created_by");

        builder.HasOne(e => e.User)
               .WithMany(u => u.SalaryConfigs)
               .HasForeignKey(e => e.UserId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Role)
               .WithMany()
               .HasForeignKey(e => e.RoleId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.VehicleType)
               .WithMany()
               .HasForeignKey(e => e.VehicleTypeId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Vehicle)
               .WithMany()
               .HasForeignKey(e => e.VehicleId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ImplementAsset)
               .WithMany()
               .HasForeignKey(e => e.ImplementAssetId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Restrict);

        builder.Property(e => e.IsDelete)
               .HasColumnName("is_delete")
               .HasDefaultValue(false)
               .IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.UserId, e.RoleId, e.IsActive })
               .HasDatabaseName("ix_tb_trams_salary_config_lookup")
               .HasFilter("is_delete = false");

        builder.HasQueryFilter(e => !e.IsDelete);
    }
}
