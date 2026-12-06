using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nudge.Core;

namespace Nudge.Web.Data;

internal sealed class CompletionConfiguration
    : IEntityTypeConfiguration<Completion>
{
    public void Configure(EntityTypeBuilder<Completion> builder)
    {
        builder.ToTable("Completions");

        builder.HasKey(completion => completion.Id);
        builder.Property(completion => completion.Id).ValueGeneratedNever();

        // Read-only properties are left out unless named here.
        builder.Property(completion => completion.OccurrenceDate);
        builder.Property(completion => completion.DueDate);
        builder.Property(completion => completion.CompletedAt);

        // An item's completions, in the order they were made.
        builder.HasIndex(
            completion => new { completion.ItemId, completion.CompletedAt });
    }
}
