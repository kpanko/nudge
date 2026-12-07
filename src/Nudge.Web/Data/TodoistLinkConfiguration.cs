using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Nudge.Web.Data;

internal sealed class TodoistLinkConfiguration
    : IEntityTypeConfiguration<TodoistLink>
{
    public void Configure(EntityTypeBuilder<TodoistLink> builder)
    {
        builder.ToTable("TodoistLinks");

        builder.HasKey(link => link.Id);
        builder.Property(link => link.Id).ValueGeneratedNever();

        // One Nudge row for each thing in Todoist.
        builder
            .HasIndex(link => new { link.Kind, link.TodoistId })
            .IsUnique();
        builder.HasIndex(link => link.TargetId);
    }
}
