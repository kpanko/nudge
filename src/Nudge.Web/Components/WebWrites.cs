using System.Text.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Nudge.Core;
using Nudge.Web.Api;
using Nudge.Web.Data;

namespace Nudge.Web.Components;

/// <summary>What a write from the web UI came to: the change it
/// recorded, if any, or why it was refused.</summary>
public sealed record WebWriteResult(
    long? ChangeId,
    string? Error)
{
    /// <summary>Where to go instead of the form's own target, when
    /// the write found that page gone.</summary>
    public string? Then { get; init; }

    public static WebWriteResult Invalid(string error)
    {
        return new WebWriteResult(null, error);
    }
}

/// <summary>What a project's Edit dialog changed: a new name (null
/// keeps the name), a new parent if <paramref name="Move"/> (a
/// null parent is the top level), and whether it is a checklist (null
/// keeps that as it is).</summary>
public sealed record ProjectEdit(
    string? Name,
    bool Move,
    Guid? ParentId,
    bool? Checklist = null);

/// <summary>
/// The web UI's writes. Each one is the API's own work (the same
/// handler in <c>ItemEndpoints</c> and the others) carried out by
/// the same <see cref="WriteRunner"/> core, in a scope of its own as
/// an API request would be: one transaction, recorded in the change
/// log as made by <see cref="ChangeSource.WebUi"/>, undoable, and
/// kept against the form's idempotency key, so a form sent twice is
/// carried out once. The method and path kept with the key are the
/// API endpoint's that does the same.
/// </summary>
/// <remarks>
/// A write comes either from a posted form (a static page) or from
/// an interactive page, in its circuit (see
/// <see cref="InPlaceCircuit"/>). From a form, the fingerprint kept
/// with the key is the form's as sent, and the owner is the
/// request's user. In a circuit there is no request: the fingerprint
/// is the write's own (its API method, path and body), and the owner
/// is the circuit's user, checked on every write.
/// </remarks>
public sealed class WebWrites(
    IServiceScopeFactory scopes,
    IHttpContextAccessor accessor,
    ChangeSource source,
    InPlaceCircuit circuit,
    AuthenticationStateProvider authentication,
    IConfiguration configuration,
    Nudge.Web.Auth.OwnerSignIn signIn,
    WriteSignal signal,
    ILogger<WebWrites> logger)
{
    /// <summary>What a form's key is: 32 hexadecimal digits, as a
    /// GUID without hyphens. It is kept as <c>web-</c> and the key.
    /// </summary>
    public static string NewKey()
    {
        return Guid.NewGuid().ToString("N");
    }

    /// <summary>The idempotency key a form's key is kept under, or
    /// null if it is not one this UI makes.</summary>
    public static string? RecordKey(string? key)
    {
        return key is { Length: 32 } && key.All(Uri.IsHexDigit)
            ? $"web-{key}"
            : null;
    }

    /// <summary>
    /// What makes two sendings of a form with the same key the same
    /// request: the address it was sent to, query included (the
    /// notice's undo names its change there), and every field as
    /// sent (the form's name, its values, where to go after), but
    /// not the antiforgery token. Taken from the request alone, so
    /// that a repeat can be recognised before the page is rendered;
    /// see <see cref="WebUi.UseUiReplay"/>.
    /// </summary>
    public static string FormFingerprint(
        HttpRequest request,
        IFormCollection form)
    {
        var fields = form
            .Where(field => field.Key is not (AntiforgeryField or "key"))
            .OrderBy(field => field.Key, StringComparer.Ordinal)
            .Select(field => new[] { field.Key }.Concat(field.Value!))
            .ToList();
        return WriteRunner.Fingerprint(
            "POST",
            (request.Path.Value ?? "/") + request.QueryString.Value,
            JsonSerializer.SerializeToUtf8Bytes(fields));
    }

    /// <summary>Where the browser goes after a write: a path on this
    /// site (anything else is the home page), with the change to
    /// offer to undo.</summary>
    public static string Target(
        string? then,
        long? changeId)
    {
        var path = Nudge.Web.Auth.OwnerAuthentication
            .LocalReturnUrl(then)
            .Split('?', '#')[0];
        return changeId is { } id ? $"{path}?change={id}" : path;
    }

    private const string AntiforgeryField = "__RequestVerificationToken";

    public Task<WebWriteResult> CaptureAsync(
        string key,
        string? title)
    {
        return RunAsync<ItemCreate, ItemView>(
            key,
            "POST",
            "/api/items",
            new ItemCreate { Title = title ?? "" },
            ["title"],
            [],
            Described<ItemCreate, ItemView>(
                ItemEndpoints.CreateAsync,
                _ => ChangeWords.Captured));
    }

    /// <summary>Captures a line its date words and tokens were read
    /// from: the change names the title, due date, project, contexts,
    /// priority and deadline, so that words read by mistake are seen
    /// in the Undo bar or notice. A line that names a project goes
    /// into it as a next action, as Todoist files a task with a
    /// #project there and not in its inbox.</summary>
    public Task<WebWriteResult> CaptureAsync(
        string key,
        CapturedText captured,
        DateOnly today)
    {
        if (captured.Due is null
            && captured.Repeat is null
            && !captured.HasTokens)
        {
            return CaptureAsync(key, captured.Title);
        }

        return CreateAsync(key, captured, today, captured.Project?.Id);
    }

    /// <summary>Captures a line into a project, as a next action: an
    /// item added on a project's page is already sorted, as Todoist
    /// files a task added there in the project, not its inbox. Its
    /// date words and tokens are read as in the inbox; a #project
    /// in it files the item there instead.</summary>
    public Task<WebWriteResult> CaptureIntoProjectAsync(
        string key,
        CapturedText captured,
        DateOnly today,
        Guid projectId)
    {
        return CreateAsync(
            key,
            captured,
            today,
            captured.Project?.Id ?? projectId);
    }

    private Task<WebWriteResult> CreateAsync(
        string key,
        CapturedText captured,
        DateOnly today,
        Guid? projectId)
    {
        var present = new List<string> { "title" };
        if (projectId is not null)
        {
            present.Add("list");
            present.Add("projectId");
        }

        if (captured.Due is not null)
        {
            present.Add("due");
        }

        if (captured.Repeat is not null)
        {
            present.Add("repeat");
        }

        if (captured.Contexts.Count > 0)
        {
            present.Add("contextIds");
        }

        if (captured.Priority is not null)
        {
            present.Add("priority");
        }

        if (captured.Deadline is not null)
        {
            present.Add("deadline");
        }

        var described = captured.Due is not null
            || captured.Repeat is not null
            || captured.HasTokens;
        return RunAsync<ItemCreate, ItemView>(
            key,
            "POST",
            "/api/items",
            new ItemCreate
            {
                Title = captured.Title,
                List = projectId is null ? null : ItemState.NextAction,
                ProjectId = projectId,
                Due = captured.Due,
                Repeat = captured.Repeat,
                ContextIds = captured.Contexts.Count > 0
                    ? captured.Contexts.Select(c => c.Id).ToList()
                    : null,
                Priority = captured.Priority,
                Deadline = captured.Deadline,
            },
            present,
            [],
            Described<ItemCreate, ItemView>(
                ItemEndpoints.CreateAsync,
                _ => described
                    ? CaptureDescription(captured, today)
                    : ChangeWords.Captured));
    }

    /// <summary>"Create item 'meeting notes', due Mon 7 Dec", and the
    /// repeat in words when there is one, then the project, contexts,
    /// priority and deadline its tokens named.</summary>
    public static string CaptureDescription(
        CapturedText captured,
        DateOnly today)
    {
        var due = captured.Due?.Date ?? captured.Repeat?.Start;
        var text = $"Create item '{captured.Title}'";
        if (due is { } date)
        {
            text += $", due {Plain.Absolute(date, today)}";
        }

        if (captured.Repeat is { } repeat
            && Plain.RuleWords(RecurrenceRule.Parse(repeat.Rule))
                is { Length: > 0 } words)
        {
            text += ", " + char.ToLowerInvariant(words[0]) + words[1..];
        }

        if (captured.Project is { } project)
        {
            text += $", in {project.Name}";
        }

        foreach (var context in captured.Contexts)
        {
            text += $", @{context.Name}";
        }

        if (captured.Priority is { } priority)
        {
            text += ", " + Words.Priority(priority).ToLowerInvariant();
        }

        if (captured.Deadline is { } deadline)
        {
            text += $", deadline {Plain.Absolute(deadline, today)}";
        }

        return text;
    }

    /// <summary>Edits an item; only the properties named in
    /// <paramref name="present"/> (in JSON) are changed.</summary>
    public Task<WebWriteResult> EditAsync(
        string key,
        Guid id,
        ItemPatch patch,
        IReadOnlySet<string> present)
    {
        return RunAsync<ItemPatch, ItemView>(
            key,
            "PATCH",
            $"/api/items/{id}",
            patch,
            present,
            Route(("id", id)),
            Described<ItemPatch, ItemView>(
                id,
                ItemEndpoints.EditAsync,
                done => ChangeWords.Edited(
                    done.Item,
                    done.TitleBefore,
                    present,
                    done.Today)));
    }

    public Task<WebWriteResult> DeferAsync(
        string key,
        Guid id,
        DateOnly? until)
    {
        return EditAsync(
            key,
            id,
            new ItemPatch { DeferUntil = until },
            new HashSet<string> { "deferUntil" });
    }

    public Task<WebWriteResult> UpdateDueAsync(
        string key,
        Guid id,
        DateOnly? date,
        TimeOnly? time)
    {
        return RunAsync<DueInput, ItemView>(
            key,
            "PUT",
            $"/api/items/{id}/due",
            new DueInput { Date = date.GetValueOrDefault(), Time = time },
            date is null ? ["time"] : ["date"],
            Route(("id", id)),
            Described<DueInput, ItemView>(
                id,
                write => ItemEndpoints.RescheduleAsync(
                    write,
                    keepOmitted: true),
                done => ChangeWords.Rescheduled(
                    done.Item,
                    timeOnly: date is null,
                    done.Today)));
    }

    public Task<WebWriteResult> ClearDueAsync(
        string key,
        Guid id)
    {
        return NoBodyAsync(
            key,
            "DELETE",
            $"/api/items/{id}/due",
            Route(("id", id)),
            Described<NoBody, ItemView>(
                id,
                ItemEndpoints.ClearDueAsync,
                done => ChangeWords.DueCleared(done.Item)));
    }

    public Task<WebWriteResult> RepeatAsync(
        string key,
        Guid id,
        string? rule,
        RecurrenceMode mode,
        DateOnly? start)
    {
        return RunAsync<RepeatInput, ItemView>(
            key,
            "PUT",
            $"/api/items/{id}/repeat",
            new RepeatInput { Rule = rule ?? "", Mode = mode, Start = start },
            start is null ? ["rule", "mode"] : ["rule", "mode", "start"],
            Route(("id", id)),
            Described<RepeatInput, ItemView>(
                id,
                ItemEndpoints.RepeatAsync,
                done => ChangeWords.Repeating(done.Item, done.Today)));
    }

    public Task<WebWriteResult> StopRepeatingAsync(
        string key,
        Guid id)
    {
        return NoBodyAsync(
            key,
            "DELETE",
            $"/api/items/{id}/repeat",
            Route(("id", id)),
            Described<NoBody, ItemView>(
                id,
                ItemEndpoints.StopRepeatingAsync,
                done => ChangeWords.StoppedRepeating(done.Item)));
    }

    /// <param name="occurrence">The occurrence the page showed, for
    /// a repeating item; a stale one is refused.</param>
    public Task<WebWriteResult> CompleteAsync(
        string key,
        Guid id,
        DateOnly? occurrence)
    {
        return RunAsync<CompleteRequest, ItemView>(
            key,
            "POST",
            $"/api/items/{id}/complete",
            new CompleteRequest { Occurrence = occurrence },
            occurrence is null ? [] : ["occurrence"],
            Route(("id", id)),
            Described<CompleteRequest, ItemView>(
                id,
                ItemEndpoints.CompleteAsync,
                done => ChangeWords.Completed(done.Item, done.Today)));
    }

    public Task<WebWriteResult> DeleteAsync(
        string key,
        Guid id)
    {
        return NoBodyAsync(
            key,
            "DELETE",
            $"/api/items/{id}",
            Route(("id", id)),
            Described<NoBody, ItemView>(
                id,
                ItemEndpoints.DeleteAsync,
                done => ChangeWords.Deleted(done.Item)));
    }

    public Task<WebWriteResult> AddContextAsync(
        string key,
        Guid id,
        Guid contextId)
    {
        return NoBodyAsync(
            key,
            "PUT",
            $"/api/items/{id}/contexts/{contextId}",
            Route(("id", id), ("contextId", contextId)),
            Described<NoBody, ItemView>(
                id,
                ItemEndpoints.AddContextAsync,
                done => ChangeWords.ContextAdded(
                    done.Item,
                    ContextName(done.Db, contextId))));
    }

    public Task<WebWriteResult> RemoveContextAsync(
        string key,
        Guid id,
        Guid contextId)
    {
        return NoBodyAsync(
            key,
            "DELETE",
            $"/api/items/{id}/contexts/{contextId}",
            Route(("id", id), ("contextId", contextId)),
            Described<NoBody, ItemView>(
                id,
                ItemEndpoints.RemoveContextAsync,
                done => ChangeWords.ContextRemoved(
                    done.Item,
                    ContextName(done.Db, contextId))));
    }

    /// <summary>Adds a reminder some minutes from the due date
    /// (negative for before it).</summary>
    public Task<WebWriteResult> AddReminderAsync(
        string key,
        Guid id,
        int offsetMinutes)
    {
        return RunAsync<ReminderInput, ItemView>(
            key,
            "POST",
            $"/api/items/{id}/reminders",
            new ReminderInput { OffsetMinutes = offsetMinutes },
            ["offsetMinutes"],
            Route(("id", id)),
            Described<ReminderInput, ItemView>(
                id,
                ItemEndpoints.AddReminderAsync,
                done => ChangeWords.ReminderAdded(
                    done.Item,
                    offsetMinutes)));
    }

    public Task<WebWriteResult> RemoveReminderAsync(
        string key,
        Guid id,
        Guid reminderId)
    {
        return NoBodyAsync(
            key,
            "DELETE",
            $"/api/items/{id}/reminders/{reminderId}",
            Route(("id", id), ("reminderId", reminderId)),
            Described<NoBody, ItemView>(
                id,
                ItemEndpoints.RemoveReminderAsync,
                done => ChangeWords.ReminderRemoved(done.Item)));
    }

    public Task<WebWriteResult> CreateProjectAsync(
        string key,
        string? name,
        Guid? parentId)
    {
        return RunAsync<ProjectCreate, ProjectView>(
            key,
            "POST",
            "/api/projects",
            new ProjectCreate { Name = name ?? "", ParentId = parentId },
            parentId is null ? ["name"] : ["name", "parentId"],
            [],
            Described<ProjectCreate, ProjectView>(
                ProjectEndpoints.CreateAsync,
                write => ChangeWords.ProjectCreated(
                    Added<Project>(write.Db).Name)));
    }

    /// <summary>Renames a project, moves it, makes it a checklist or
    /// not, or several of these, as its page's Edit dialog sends them:
    /// only what was changed.</summary>
    public Task<WebWriteResult> EditProjectAsync(
        string key,
        Guid id,
        ProjectEdit edit)
    {
        var named = new List<string>();
        if (edit.Name is not null)
        {
            named.Add("name");
        }

        if (edit.Move)
        {
            named.Add("parentId");
        }

        if (edit.Checklist is not null)
        {
            named.Add("checklist");
        }

        return RunAsync<ProjectPatch, ProjectView>(
            key,
            "PATCH",
            $"/api/projects/{id}",
            new ProjectPatch
            {
                Name = edit.Name,
                ParentId = edit.ParentId,
                Checklist = edit.Checklist,
            },
            named,
            Route(("id", id)),
            DescribedProject<ProjectPatch>(
                id,
                ProjectEndpoints.EditAsync,
                (project, nameBefore) => ChangeWords.ProjectEdited(
                    nameBefore,
                    project.Name,
                    edit.Name is not null,
                    edit.Move,
                    project.Parent?.Name,
                    edit.Checklist)));
    }

    /// <summary>Deletes a project with the projects under it and the
    /// items in all of them, as one change.</summary>
    public Task<WebWriteResult> DeleteProjectAsync(
        string key,
        Guid id)
    {
        return NoBodyAsync(
            key,
            "DELETE",
            $"/api/projects/{id}",
            Route(("id", id)),
            DescribedProject<NoBody>(
                id,
                ProjectEndpoints.DeleteAsync,
                (project, nameBefore) =>
                    ChangeWords.ProjectDeleted(nameBefore)));
    }

    public Task<WebWriteResult> CreateContextAsync(
        string key,
        string? name)
    {
        return RunAsync<ContextCreate, ContextView>(
            key,
            "POST",
            "/api/contexts",
            new ContextCreate { Name = name ?? "" },
            ["name"],
            [],
            Described<ContextCreate, ContextView>(
                ContextEndpoints.CreateAsync,
                write => ChangeWords.ContextCreated(
                    Added<Context>(write.Db).Name)));
    }

    public Task<WebWriteResult> UndoAsync(
        string key,
        long changeId)
    {
        return RunAsync<NoBody, ChangeView>(
            key,
            "POST",
            $"/api/changes/{changeId}/undo",
            NoBody.Value,
            [],
            new RouteValueDictionary
            {
                ["id"] = changeId.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
            },
            async write =>
            {
                // Set before the work, which saves the undo itself.
                if (await write.Db.Changes
                        .AsNoTracking()
                        .Where(change => change.Id == changeId)
                        .Select(change => change.Description)
                        .SingleOrDefaultAsync() is { } undone)
                {
                    write.Db.Description = ChangeWords.Undid(undone);
                }

                return await ChangeEndpoints.UndoAsync(write);
            });
    }

    /// <summary>What an item write did, for its words: the item as
    /// the write left it, its title before, and the owner's day.
    /// </summary>
    private sealed record ItemWritten(
        Item Item,
        string TitleBefore,
        DateOnly Today,
        NudgeDbContext Db);

    /// <summary>
    /// An item write whose change is described by
    /// <paramref name="words"/>, worked out after the work and before
    /// the save, in the same transaction. The item is read first, as
    /// the work reads it (the context gives both the same object), to
    /// keep its title from before. A write the work refuses gets no
    /// words: nothing is kept, and the refusal is logged by method
    /// and path only.
    /// </summary>
    private static Func<Write<TBody>, Task<WriteOutcome<TData>>>
        Described<TBody, TData>(
        Guid id,
        Func<Write<TBody>, Task<WriteOutcome<TData>>> work,
        Func<ItemWritten, string> words)
    {
        return async write =>
        {
            var item = await write.Db.Items
                .SingleOrDefaultAsync(item => item.Id == id);
            var titleBefore = item?.Title;
            var outcome = await work(write);
            if (item is not null)
            {
                write.Db.Description = words(
                    new ItemWritten(
                        item,
                        titleBefore!,
                        Today(write),
                        write.Db));
            }

            return outcome;
        };
    }

    /// <summary>A project write, described as an item write is: every
    /// project is read first, as the work reads them (the context
    /// gives both the same objects), so that the words see the project
    /// and its new parent as the work left them, and its name from
    /// before is kept. A write the work refuses gets no words.
    /// </summary>
    private static Func<Write<TBody>, Task<WriteOutcome<ProjectView>>>
        DescribedProject<TBody>(
        Guid id,
        Func<Write<TBody>, Task<WriteOutcome<ProjectView>>> work,
        Func<Project, string, string> words)
    {
        return async write =>
        {
            var project = (await write.Db.Projects.ToListAsync())
                .SingleOrDefault(p => p.Id == id);
            var nameBefore = project?.Name;
            var outcome = await work(write);
            if (project is not null)
            {
                write.Db.Description = words(project, nameBefore!);
            }

            return outcome;
        };
    }

    /// <summary>A write described by <paramref name="words"/> from
    /// what it was sent, after the work.</summary>
    private static Func<Write<TBody>, Task<WriteOutcome<TData>>>
        Described<TBody, TData>(
        Func<Write<TBody>, Task<WriteOutcome<TData>>> work,
        Func<Write<TBody>, string> words)
    {
        return async write =>
        {
            var outcome = await work(write);
            write.Db.Description = words(write);
            return outcome;
        };
    }

    private static DateOnly Today<TBody>(Write<TBody> write)
    {
        return DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(write.Now, write.Zone).DateTime);
    }

    /// <summary>The one row of a type the work added, as it will
    /// be saved (its name cleaned, for example).</summary>
    private static T Added<T>(NudgeDbContext db)
        where T : class
    {
        return db.ChangeTracker
            .Entries<T>()
            .Single(entry => entry.State == EntityState.Added)
            .Entity;
    }

    /// <summary>The context's name, read by the work.</summary>
    private static string? ContextName(
        NudgeDbContext db,
        Guid contextId)
    {
        return db.Contexts.Local
            .SingleOrDefault(context => context.Id == contextId)
            ?.Name;
    }

    private static RouteValueDictionary Route(
        params (string Name, Guid Value)[] values)
    {
        var route = new RouteValueDictionary();
        foreach (var (name, value) in values)
        {
            route[name] = value.ToString();
        }

        return route;
    }

    private Task<WebWriteResult> NoBodyAsync<TData>(
        string key,
        string method,
        string path,
        RouteValueDictionary route,
        Func<Write<NoBody>, Task<WriteOutcome<TData>>> work)
    {
        return RunAsync(
            key,
            method,
            path,
            NoBody.Value,
            [],
            route,
            work);
    }

    private async Task<WebWriteResult> RunAsync<TBody, TData>(
        string key,
        string method,
        string path,
        TBody body,
        IReadOnlyCollection<string> named,
        RouteValueDictionary route,
        Func<Write<TBody>, Task<WriteOutcome<TData>>> work)
    {
        var present = named.ToHashSet(StringComparer.Ordinal);
        var (origin, refusal) = circuit.Open
            ? await InPlaceOriginAsync(key, method, path, body, present)
            : FormOrigin(key);
        if (origin is null)
        {
            return WebWriteResult.Invalid(refusal!);
        }

        await using var scope = scopes.CreateAsyncScope();
        var runner = scope.ServiceProvider.GetRequiredService<WriteRunner>();
        try
        {
            var done = await runner.ExecuteAsync(
                new WriteRequest<TBody>(
                    origin.Source,
                    // Each write gives its own words, after its work.
                    "",
                    body,
                    present,
                    route,
                    DryRun: false,
                    origin.Key,
                    method,
                    path,
                    origin.Fingerprint),
                work,
                origin.Aborted);
            signal.Raise();
            return new WebWriteResult(done.ChangeId, null);
        }
        catch (ApiProblem problem)
        {
            if (problem.Cause is not null)
            {
                // The method and path, not the description, which can
                // name an item's title (see CaptureDescription).
                logger.LogWarning(
                    problem.Cause,
                    "{Method} {Path} from the web UI was refused: {Problem}",
                    method,
                    path,
                    problem.Detail ?? problem.Title);
            }

            return WebWriteResult.Invalid(Message(problem));
        }
    }

    /// <summary>Who makes a write, the key and fingerprint it is
    /// kept under, and what cancels it.</summary>
    private sealed record Origin(
        string Source,
        string Key,
        string Fingerprint,
        CancellationToken Aborted);

    /// <summary>A write from a posted form: the request's.</summary>
    private (Origin? Origin, string? Refusal) FormOrigin(string key)
    {
        var http = accessor.HttpContext
            ?? throw new InvalidOperationException(
                "A write from the web UI was made outside a request.");
        if (RecordKey(key) is not { } recordKey
            || !http.Request.HasFormContentType)
        {
            return (
                null,
                "The form is out of date. Reload the page and try again.");
        }

        return (
            new Origin(
                source.For(http),
                recordKey,
                FormFingerprint(http.Request, http.Request.Form),
                http.RequestAborted),
            null);
    }

    /// <summary>
    /// A write from an interactive page. The circuit's user is the one
    /// it was opened with; it must still be the owner the configuration
    /// allows now. The fingerprint
    /// is the API write's: the same key sent again with the same write
    /// is carried out once, and with another write it is refused.
    /// Nothing cancels it once begun, as nothing aborts a request.
    /// </summary>
    private async Task<(Origin? Origin, string? Refusal)> InPlaceOriginAsync<TBody>(
        string key,
        string method,
        string path,
        TBody body,
        IReadOnlySet<string> present)
    {
        if (RecordKey(key) is not { } recordKey)
        {
            return (
                null,
                "The page is out of date. Reload it and try again.");
        }

        // Read again, as the cookie is on every request: an owner
        // changed in the configuration shuts out an open circuit too.
        // (Signing out in another tab does not reach it: the cookie
        // holds no state on the server.)
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        if (!Nudge.Web.Auth.OwnerAuthentication.StillAllowed(
                user,
                configuration,
                signIn))
        {
            return (null, "You are signed out. Reload the page to sign in.");
        }

        var sent = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                body,
                present = present.Order(StringComparer.Ordinal).ToList(),
            },
            JsonSetup.Options);
        return (
            new Origin(
                source.For(user),
                recordKey,
                WriteRunner.Fingerprint(method, path, sent),
                CancellationToken.None),
            null);
    }

    /// <summary>A refusal in words for the page: what was wrong with
    /// each field, or the detail, or the title.</summary>
    private static string Message(ApiProblem problem)
    {
        if (problem.Status == StatusCodes.Status422UnprocessableEntity)
        {
            // The form's key was used before with other values: the
            // page was sent, changed and sent again.
            return "This form was already sent with other values."
                + " Reload the page and try again.";
        }

        if (problem.Errors is { Count: > 0 } errors)
        {
            return string.Join(
                " ",
                errors.SelectMany(
                    error => error.Value.Select(
                        message => $"{Field(error.Key)}: {message}")));
        }

        return problem.Detail ?? problem.Title;
    }

    private static string Field(string name)
    {
        return name.Length == 0
            ? name
            : char.ToUpperInvariant(name[0]) + name[1..];
    }
}
