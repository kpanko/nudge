using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Nudge.Web.Data;

internal sealed class DeliveryConfiguration
    : IEntityTypeConfiguration<Delivery>
{
    public void Configure(EntityTypeBuilder<Delivery> builder)
    {
        builder.ToTable("Deliveries");

        builder.HasKey(delivery => delivery.Id);
        builder.Property(delivery => delivery.Id).ValueGeneratedNever();
        builder
            .Property(delivery => delivery.Kind)
            .HasConversion<string>()
            .HasMaxLength(16);
        builder
            .Property(delivery => delivery.Device)
            .HasMaxLength(ApiTokenConfiguration.MaxNameLength);

        // No foreign keys: an entry outlives a deleted item, and one
        // may arrive for an item this server never had.
        builder.HasIndex(delivery => delivery.FireAt);
        builder.HasIndex(delivery => delivery.ReminderId);
    }
}
