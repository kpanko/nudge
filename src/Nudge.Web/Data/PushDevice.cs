using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Nudge.Web.Data;

/// <summary>
/// A phone that takes pushes: its Firebase Cloud Messaging token,
/// under the name of the API token it signed in with. One row per
/// phone; a phone that gets a new push token replaces its row.
/// </summary>
/// <remarks>
/// Bookkeeping, not the owner's data: like <see cref="Delivery"/>,
/// it is not recorded in the change log.
/// </remarks>
public sealed class PushDevice
{
    /// <summary>The longest push token kept. FCM's are about 160
    /// characters.</summary>
    public const int MaxTokenLength = 4096;

    public PushDevice(
        string device,
        string token,
        DateTimeOffset registeredAt)
    {
        Device = device;
        Token = token;
        RegisteredAt = registeredAt;
    }

    /// <summary>The name of the API token the phone uses.</summary>
    public string Device { get; private set; }

    /// <summary>Its push token.</summary>
    public string Token { get; private set; }

    public DateTimeOffset RegisteredAt { get; private set; }

    public void Replace(string token, DateTimeOffset at)
    {
        Token = token;
        RegisteredAt = at;
    }
}

internal sealed class PushDeviceConfiguration
    : IEntityTypeConfiguration<PushDevice>
{
    public void Configure(EntityTypeBuilder<PushDevice> builder)
    {
        builder.ToTable("PushDevices");
        builder.HasKey(device => device.Device);
        builder
            .Property(device => device.Device)
            .HasMaxLength(ApiTokenConfiguration.MaxNameLength);
        builder
            .Property(device => device.Token)
            .HasMaxLength(PushDevice.MaxTokenLength);
    }
}
