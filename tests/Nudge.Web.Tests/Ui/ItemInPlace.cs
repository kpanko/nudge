using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Nudge.Web.Auth;
using Nudge.Web.Components;

namespace Nudge.Web.Tests.Ui;

/// <summary>
/// The item page's writes, made as its circuit makes them: from the
/// fields of a section of the page as it was sent (read from the
/// page's HTML, its <c>data-section</c>), with the values a test
/// changes, through <see cref="ItemEdits"/> in a scope where the
/// circuit is open, with the owner as its user and no request. Each
/// write gets a key of its own, as the page's section has one per
/// write. The browser tests drive the page itself.
/// </summary>
internal sealed class ItemInPlace(WebUiHost host)
{
    /// <summary>The owner as a circuit knows them.</summary>
    public static ClaimsPrincipal Owner()
    {
        return new ClaimsPrincipal(
            new ClaimsIdentity(
                [
                    new Claim(
                        OwnerAuthentication.EmailClaim,
                        WebUiHost.OwnerEmail),
                    new Claim(
                        OwnerAuthentication.SubjectClaim,
                        WebUiHost.OwnerSubject),
                ],
                OwnerAuthentication.IdentityType));
    }

    /// <summary>Runs work in a circuit's scope: open, with the owner.
    /// </summary>
    public async Task<T> InCircuitAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await services
            .GetRequiredService<InPlaceCircuit>()
            .OnCircuitOpenedAsync(null!, CancellationToken.None);
        var authentication = (IHostEnvironmentAuthenticationStateProvider)
            services.GetRequiredService<AuthenticationStateProvider>();
        authentication.SetAuthenticationState(
            Task.FromResult(new AuthenticationState(Owner())));
        return await work(services);
    }

    /// <summary>
    /// Saves a section of an item's page as shown, with these fields
    /// changed (a null value leaves a field out). The due edit names
    /// one changed field; the repeat edit also sends the shown rule.
    /// </summary>
    public Task<WebWriteResult> SubmitAsync(
        UiPage page,
        string section,
        params (string Name, string? Value)[] changes)
    {
        var path = page.Path.Split('?')[0];
        var id = Guid.Parse(path["/items/".Length..]);
        var shown = page.Section(section);
        var fields = new Dictionary<string, string>(shown);
        if (section == "repeat")
        {
            fields["ruleShown"] = shown.GetValueOrDefault("rule", "");
        }

        foreach (var (name, value) in changes)
        {
            if (value is null)
            {
                fields.Remove(name);
            }
            else
            {
                fields[name] = value;
            }
        }

        string Field(string name)
        {
            return fields.GetValueOrDefault(name, "");
        }

        return InCircuitAsync(
            services =>
            {
                var edits = services.GetRequiredService<ItemEdits>();
                var key = WebWrites.NewKey();
                return section switch
                {
                    "title" => edits.TitleAsync(key, id, Field("title")),
                    "notes" => edits.NotesAsync(key, id, Field("notes")),
                    "list" => edits.ListAsync(key, id, Field("list")),
                    "priority" => edits.PriorityAsync(
                        key,
                        id,
                        Field("priority")),
                    "project" => edits.ProjectAsync(
                        key,
                        id,
                        Field("projectId")),
                    "do-not-auto-reschedule" => edits.DoNotAutoRescheduleAsync(
                        key,
                        id,
                        Field("doNotAutoReschedule") == "true"),
                    "defer" => edits.DeferAsync(key, id, Field("deferUntil")),
                    "deadline" => edits.DeadlineAsync(
                        key,
                        id,
                        Field("deadline")),
                    "duration" => edits.DurationAsync(
                        key,
                        id,
                        Field("duration")),
                    "due" => changes.Single().Name == "time"
                        ? edits.DueAsync(key, id, DueField.Time, Field("time"))
                        : edits.DueAsync(key, id, DueField.Date, Field("date")),
                    "clear-due" => edits.ClearDueAsync(key, id),
                    "repeat" => edits.RepeatAsync(
                        key,
                        id,
                        Field("preset"),
                        Field("rule"),
                        Field("ruleShown"),
                        Field("mode"),
                        Field("start")),
                    "stop-repeating" => edits.StopRepeatingAsync(key, id),
                    "add-reminder" => edits.AddReminderAsync(
                        key,
                        id,
                        Field("reminder"),
                        Field("offsetMinutes")),
                    "add-context" => edits.AddContextAsync(
                        key,
                        id,
                        Field("contextId")),
                    "complete" => edits.CompleteAsync(
                        key,
                        id,
                        Field("occurrence")),
                    _ when section.StartsWith(
                            "remove-reminder-",
                            StringComparison.Ordinal) =>
                        edits.RemoveReminderAsync(
                            key,
                            id,
                            Guid.Parse(section["remove-reminder-".Length..])),
                    _ when section.StartsWith(
                            "remove-context-",
                            StringComparison.Ordinal) =>
                        edits.RemoveContextAsync(
                            key,
                            id,
                            Guid.Parse(section["remove-context-".Length..])),
                    _ => throw new ArgumentException(
                        $"No section {section}.",
                        nameof(section)),
                };
            });
    }

    /// <summary>Takes back a change, as the Undo bar does.</summary>
    public Task<WebWriteResult> UndoAsync(long changeId)
    {
        return InCircuitAsync(
            services => services
                .GetRequiredService<WebWrites>()
                .UndoAsync(WebWrites.NewKey(), changeId));
    }

    /// <summary>A change as the Undo bar reads it to show it.</summary>
    public Task<Nudge.Web.Data.Change?> ShownAsync(long changeId)
    {
        return InCircuitAsync(
            services => services
                .GetRequiredService<UiQueries>()
                .ChangeAsync(changeId));
    }
}
