namespace Nudge.Web.Components;

/// <summary>
/// Marks a page that updates in place, in part or by being fetched
/// again (<see cref="Shared.LiveSignal"/>), so that it opens
/// a circuit anyway. The layout's navigation joins that circuit on
/// such a page, so its counts follow the page's writes; on any other
/// page it stays static, and no page opens a circuit for the
/// navigation alone.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class UpdatesInPlaceAttribute : Attribute
{
}
