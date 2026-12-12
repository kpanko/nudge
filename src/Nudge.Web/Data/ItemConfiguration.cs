using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nudge.Core;

namespace Nudge.Web.Data;

internal sealed class ItemConfiguration : IEntityTypeConfiguration<Item>
{
    // A repeating item has a rule, a mode, a start day and the day
    // of its current occurrence; an item that does not repeat has
    // none of the four.
    private const string RepeatsFullyOrNotAtAll =
        "(RecurrenceRule IS NULL) = (RecurrenceMode IS NULL)"
        + " AND (RecurrenceRule IS NULL) = (RecurrenceAnchor IS NULL)"
        + " AND (RecurrenceRule IS NULL) = (OccurrenceDate IS NULL)";

    // Without a due date there is no due time, and the item does
    // not repeat.
    private const string NoDueDateMeansNoTimeAndNoRule =
        "DueDate IS NOT NULL"
        + " OR (DueTime IS NULL AND RecurrenceRule IS NULL)";

    // A duration is a whole number of minutes, up to a week.
    private static readonly string DurationInRange =
        "Duration IS NULL"
        + $" OR Duration BETWEEN 1 AND {Item.MaxDurationMinutes}";

    public void Configure(EntityTypeBuilder<Item> builder)
    {
        // The checks repeat rules that Item already keeps, so that a
        // row which breaks them cannot be written by any other route.
        builder.ToTable(
            "Items",
            table =>
            {
                table.HasCheckConstraint(
                    "CK_Items_Recurrence",
                    RepeatsFullyOrNotAtAll);
                table.HasCheckConstraint(
                    "CK_Items_Due",
                    NoDueDateMeansNoTimeAndNoRule);
                table.HasCheckConstraint(
                    "CK_Items_Duration",
                    DurationInRange);
            });

        // Ids are made by the entity, never by the database. Saying
        // so is what lets EF Core see that a reminder or context
        // added to an item it already tracks is new.
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();

        // A deleted item stays in the table but is left out of
        // every query that does not ask for deleted items by name,
        // with IgnoreQueryFilters. Nothing has to remember to skip
        // it.
        builder.HasQueryFilter(item => item.DeletedAt == null);

        builder.ComplexProperty(
            item => item.Recurrence,
            recurrence =>
            {
                recurrence
                    .Property(r => r.Rule)
                    .HasColumnName("RecurrenceRule");
                recurrence
                    .Property(r => r.Mode)
                    .HasColumnName("RecurrenceMode");
                recurrence
                    .Property(r => r.Anchor)
                    .HasColumnName("RecurrenceAnchor");
            });

        // The row of a project that still has items cannot be
        // removed. ClientNoAction, not Restrict: with Restrict, EF
        // Core takes a tracked item out of a project that is being
        // removed, so the item would lose its project instead of the
        // removal failing.
        builder
            .HasOne(item => item.Project)
            .WithMany()
            .HasForeignKey("ProjectId")
            .OnDelete(DeleteBehavior.ClientNoAction);

        builder
            .HasMany(item => item.Contexts)
            .WithMany()
            .UsingEntity(
                "ItemContexts",
                right => right
                    .HasOne(typeof(Context))
                    .WithMany()
                    .HasForeignKey("ContextId"),
                left => left
                    .HasOne(typeof(Item))
                    .WithMany()
                    .HasForeignKey("ItemId"),
                join => join.HasKey("ItemId", "ContextId"));

        // A reminder belongs to one item and goes when the item goes.
        builder
            .HasMany(item => item.Reminders)
            .WithOne()
            .HasForeignKey("ItemId")
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        // The record of each completion. Item keeps only the ones
        // made through it, in a field with no property, so this
        // navigation is how they are saved and is never loaded. An
        // item's row is never removed, and its history must not go
        // with it if that were tried: ClientNoAction refuses.
        builder
            .HasMany<Completion>("_completions")
            .WithOne()
            .HasForeignKey(completion => completion.ItemId)
            .IsRequired()
            .OnDelete(DeleteBehavior.ClientNoAction);

        builder.Navigation(item => item.Project).AutoInclude();
        builder.Navigation(item => item.Contexts).AutoInclude();
        builder.Navigation(item => item.Reminders).AutoInclude();
    }
}
