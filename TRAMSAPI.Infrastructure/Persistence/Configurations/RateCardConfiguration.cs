using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TRAMSAPI.Domain.Entities;

namespace TRAMSAPI.Infrastructure.Persistence.Configurations;

public class RateCardConfiguration : IEntityTypeConfiguration<RateCard>
{
    public void Configure(EntityTypeBuilder<RateCard> builder)
    {
        builder.ToTable("tb_trams_rate_card");

        builder.HasKey(e => e.RateCardId);
        builder.Property(e => e.RateCardId)
               .HasColumnName("rate_card_id")
               .ValueGeneratedOnAdd();

        builder.Property(e => e.TenantId)
               .HasColumnName("tenant_id")
               .IsRequired();

        builder.Property(e => e.RateCardName)
               .HasColumnName("rate_card_name")
               .HasMaxLength(150)
               .IsRequired();

        builder.Property(e => e.VehicleTypeId)
               .HasColumnName("vehicle_type_id");

        builder.Property(e => e.VehicleId)
               .HasColumnName("vehicle_id");

        builder.Property(e => e.ImplementMasterId)
               .HasColumnName("implement_master_id");

        builder.Property(e => e.ImplementAssetId)
               .HasColumnName("implement_asset_id");

        builder.Property(e => e.CustomerId)
               .HasColumnName("customer_id");

        builder.Property(e => e.WaitingChargePerHour)
               .HasColumnName("waiting_charge_per_hour")
               .HasColumnType("numeric(18,2)");

        builder.Property(e => e.IsActive)
               .HasColumnName("is_active")
               .HasDefaultValue(true)
               .IsRequired();

        builder.Property(e => e.Description)
               .HasColumnName("description")
               .HasMaxLength(500);

        builder.Property(e => e.CreatedAt)
               .HasColumnName("created_at")
               .IsRequired();

        builder.Property(e => e.CreatedBy)
               .HasColumnName("created_by");

        builder.Property(e => e.UpdatedAt)
               .HasColumnName("updated_at");

        builder.Property(e => e.UpdatedBy)
               .HasColumnName("updated_by");

        builder.HasOne(e => e.VehicleType)
               .WithMany()
               .HasForeignKey(e => e.VehicleTypeId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Vehicle)
               .WithMany(v => v.RateCards)
               .HasForeignKey(e => e.VehicleId)
               .IsRequired(false)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.ImplementMaster)
               .WithMany()
               .HasForeignKey(e => e.ImplementMasterId)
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

        builder.HasIndex(e => new { e.TenantId, e.VehicleTypeId, e.VehicleId })
               .HasDatabaseName("ix_tb_trams_rate_card_tenant_vtype_veh")
               .HasFilter("is_delete = false");

        builder.HasQueryFilter(e => !e.IsDelete);
    }
}
