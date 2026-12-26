using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Nudge.Web.Data;
using Nudge.Web.Push;

namespace Nudge.Web.Tests.Api;

/// <summary>Pushes to the phone: the settings, the endpoints, the
/// work the background service does, and the FCM sender.</summary>
public sealed class PushTests : IDisposable
{
    /// <summary>The reminder of <see cref="ItemAsync"/>, an hour
    /// after <see cref="Api.Start"/>.</summary>
    private static readonly DateTimeOffset FireAt =
        new(2026, 11, 13, 18, 0, 0, TimeSpan.Zero);

    private static readonly Lazy<string> Key = new(
        () =>
        {
            using var rsa = RSA.Create(2048);
            return rsa.ExportPkcs8PrivateKeyPem();
        });

    private readonly Api _api = new();

    public void Dispose()
    {
        _api.Dispose();
    }

    private static string AccountJson(string? key = null)
    {
        return new JsonObject
        {
            ["type"] = "service_account",
            ["project_id"] = "nudge-test",
            ["private_key_id"] = "key-1",
            ["private_key"] = key ?? Key.Value,
            ["client_email"] = "push@nudge-test.example",
            ["token_uri"] = "https://tokens.example/token",
        }.ToJsonString();
    }

    private static string ServicesJson(string package = PushSettings.PackageName)
    {
        return $$$"""
            {"project_info":{"project_number":"1234","project_id":"nudge-test"},
             "client":[
               {"client_info":{"mobilesdk_app_id":"1:1234:android:other",
                 "android_client_info":{"package_name":"other.app"}},
                "api_key":[{"current_key":"key-other"}]},
               {"client_info":{"mobilesdk_app_id":"1:1234:android:abc",
                 "android_client_info":{"package_name":"{{{package}}}"}},
                "api_key":[{"current_key":"key-abc"}]}]}
            """;
    }

    private static PushSettings? Settings(
        string? account,
        string? services,
        out string? problem)
    {
        var values = new Dictionary<string, string?>();
        if (account is not null)
        {
            values[PushSettings.ServiceAccountSetting] = account;
        }

        if (services is not null)
        {
            values[PushSettings.GoogleServicesSetting] = services;
        }

        return PushSettings.From(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            out problem);
    }

    private async Task<(string Item, string Reminder)> ItemAsync()
    {
        var item = await _api.CreateItemAsync(
            """
            {"title":"Call the plumber",
             "reminders":[{"at":"2026-11-13T18:00:00Z"}]}
            """);
        return (
            item["id"]!.GetValue<string>(),
            item["reminders"]![0]!["id"]!.GetValue<string>());
    }

    private Task<Reply> RegisterAsync(string token)
    {
        return _api.SendAsync(
            "POST",
            "/api/push/devices",
            new JsonObject { ["token"] = token }.ToJsonString());
    }

    private async Task<T> WorkAsync<T>(
        FakeSender sender,
        Func<PushWork, Task<T>> step)
    {
        using var scope = _api.Services.CreateScope();
        var provider = scope.ServiceProvider;
        return await step(
            new PushWork(
                provider.GetRequiredService<NudgeDbContext>(),
                sender,
                provider.GetRequiredService<OwnerTimeZone>(),
                _api.Clock,
                NullLogger<PushWork>.Instance));
    }

    [Fact]
    public void Settings_WithNeither_IsOffWithoutAProblem()
    {
        Assert.Null(Settings(null, null, out var problem));
        Assert.Null(problem);
    }

    [Fact]
    public void Settings_WithOnlyOne_IsOffWithAProblem()
    {
        Assert.Null(Settings(AccountJson(), null, out var problem));
        Assert.Contains(PushSettings.GoogleServicesSetting, problem);
    }

    [Theory]
    [InlineData("not json", null)]
    [InlineData("[]", null)]
    [InlineData(null, "not json")]
    [InlineData(null, """{"project_info":[],"client":{}}""")]
    [InlineData("{}", null)]
    [InlineData("not base64 either!", null)]
    public void Settings_ThatCannotBeRead_AreOffWithAProblem(
        string? account,
        string? services)
    {
        Assert.Null(
            Settings(
                account ?? AccountJson(),
                services ?? ServicesJson(),
                out var problem));
        Assert.NotNull(problem);
    }

    [Fact]
    public void Settings_WithABadKey_AreOff()
    {
        Assert.Null(
            Settings(AccountJson("not a key"), ServicesJson(), out var problem));
        Assert.Contains("private_key", problem);
    }

    [Fact]
    public void Settings_WithAPublicKey_AreOff()
    {
        using var rsa = RSA.Create(2048);

        Assert.Null(
            Settings(
                AccountJson(rsa.ExportSubjectPublicKeyInfoPem()),
                ServicesJson(),
                out var problem));
        Assert.Contains("private_key", problem);
    }

    [Fact]
    public void Settings_WithABrokenKey_AreOff()
    {
        var broken = "-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----";

        Assert.Null(Settings(AccountJson(broken), ServicesJson(), out var problem));
        Assert.Contains("private_key", problem);
    }

    [Fact]
    public async Task Sync_KeepsATokenRegisteredWhileSending()
    {
        await RegisterAsync("push-token-1");
        await _api.CreateItemAsync("""{"title":"Buy stamps"}""");
        var sender = new FakeSender
        {
            Outcome = PushOutcome.Gone,
            During = () => RegisterAsync("push-token-2").GetAwaiter().GetResult(),
        };

        await WorkAsync(sender, work => work.SyncIfChangedAsync(0, default));

        Assert.Contains("push-token-2", Assert.Single(_api.Rows("PushDevices")), StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_WithoutTheApp_AreOff()
    {
        Assert.Null(
            Settings(AccountJson(), ServicesJson("other.app2"), out var problem));
        Assert.Contains(PushSettings.PackageName, problem);
    }

    [Fact]
    public void Settings_TakeTheAppsValues()
    {
        var settings = Settings(AccountJson(), ServicesJson(), out var problem);

        Assert.Null(problem);
        Assert.Equal(
            new PhoneFirebaseConfig("nudge-test", "1:1234:android:abc", "key-abc", "1234"),
            settings!.Phone);
        Assert.Equal("push@nudge-test.example", settings.Account.ClientEmail);
    }

    [Fact]
    public void Settings_TakeBase64Too()
    {
        static string Base64(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        }

        var settings = Settings(
            Base64(AccountJson()),
            Base64(ServicesJson()) + "\n",
            out var problem);

        Assert.Null(problem);
        Assert.Equal("1234", settings!.Phone.SenderId);
    }

    [Fact]
    public async Task Config_WhenPushIsOff_Is404()
    {
        var reply = await _api.SendAsync("GET", "/api/push/config");

        Assert.Equal(HttpStatusCode.NotFound, reply.Status);
    }

    [Fact]
    public async Task Config_WhenPushIsOn_GivesThePhonesValues()
    {
        var settings = Settings(AccountJson(), ServicesJson(), out _)!;
        using var api = new Api(services: s => s.AddSingleton(settings));

        var reply = await api.SendAsync("GET", "/api/push/config");

        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal("1:1234:android:abc", reply.Json["applicationId"]!.GetValue<string>());
        Assert.Equal("1234", reply.Json["senderId"]!.GetValue<string>());
        Assert.DoesNotContain("private", reply.Body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Register_KeepsOneTokenPerDevice_AndIsNotAChange()
    {
        var changes = _api.Count("Changes");

        var first = await RegisterAsync("push-token-1");
        var second = await RegisterAsync("push-token-2");

        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal(HttpStatusCode.OK, second.Status);
        Assert.Equal(Api.TokenName, second.Json["device"]!.GetValue<string>());
        var rows = _api.Rows("PushDevices");
        var row = Assert.Single(rows);
        Assert.Contains(Api.TokenName, row, StringComparison.Ordinal);
        Assert.Contains("push-token-2", row, StringComparison.Ordinal);
        Assert.Equal(changes, _api.Count("Changes"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"token":""}""")]
    [InlineData("""{"token":3}""")]
    [InlineData("not json")]
    public async Task Register_RefusesAMalformedBody(string body)
    {
        var reply = await _api.SendAsync("POST", "/api/push/devices", body);

        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Empty(_api.Rows("PushDevices"));
    }

    [Fact]
    public async Task Sync_IsSentOnlyAfterAChange()
    {
        await RegisterAsync("push-token-1");
        var sender = new FakeSender();
        var seen = await WorkAsync(sender, work => work.LastChangeAsync(default));

        var quiet = await WorkAsync(sender, work => work.SyncIfChangedAsync(seen, default));
        Assert.Empty(sender.Sent);

        await _api.CreateItemAsync("""{"title":"Buy stamps"}""");
        var after = await WorkAsync(sender, work => work.SyncIfChangedAsync(quiet, default));
        var again = await WorkAsync(sender, work => work.SyncIfChangedAsync(after, default));

        Assert.Equal(seen, quiet);
        Assert.True(after > quiet);
        Assert.Equal(after, again);
        var sent = Assert.Single(sender.Sent);
        Assert.Equal(("push-token-1", "sync"), sent);
    }

    /// <summary>The request that wakes the sleeping server can be a
    /// change, and is the first thing after the start. A reminder
    /// answered on the web is no change, and asks for a push.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Service_PushesAChangeMadeRightAfterItStarts(
        bool answered)
    {
        await RegisterAsync("push-token-1");
        await _api.CreateItemAsync("""{"title":"From before the start"}""");
        var sender = new FakeSender();
        var services = new ServiceCollection();
        services.AddScoped(
            _ =>
            {
                var provider = _api.Services.CreateScope().ServiceProvider;
                return new PushWork(
                    provider.GetRequiredService<NudgeDbContext>(),
                    sender,
                    provider.GetRequiredService<OwnerTimeZone>(),
                    _api.Clock,
                    NullLogger<PushWork>.Instance);
            });
        await using var provider = services.BuildServiceProvider();
        var signal = new PushSignal();
        using var service = new PushService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            signal,
            NullLogger<PushService>.Instance);

        await service.StartAsync(default);
        if (answered)
        {
            signal.Ask();
        }
        else
        {
            await _api.CreateItemAsync("""{"title":"Buy stamps"}""");
        }

        for (var i = 0; i < 100 && sender.Sent.Count == 0; i++)
        {
            await Task.Delay(100);
        }

        await service.StopAsync(default);
        Assert.Equal(("push-token-1", "sync"), Assert.Single(sender.Sent));
    }

    [Fact]
    public async Task Sync_SkipsARowWhoseTokenIsNotActive()
    {
        await RegisterAsync("push-token-1");
        using (var scope = _api.Services.CreateScope())
        {
            // As a registration that raced its phone's sign-out
            // leaves it: a row under a name no active token has.
            var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
            db.PushDevices.Add(
                new PushDevice("phone-invented-gone", "push-token-2", FireAt));
            await db.SaveChangesAsync();
        }

        await _api.CreateItemAsync("""{"title":"Buy stamps"}""");
        var sender = new FakeSender();

        await WorkAsync(sender, work => work.SyncIfChangedAsync(0, default));

        Assert.Equal(("push-token-1", "sync"), Assert.Single(sender.Sent));
    }

    [Fact]
    public async Task Sync_ForgetsAPhoneFirebaseNoLongerKnows()
    {
        await RegisterAsync("push-token-1");
        await _api.CreateItemAsync("""{"title":"Buy stamps"}""");
        var sender = new FakeSender { Outcome = PushOutcome.Gone };

        await WorkAsync(sender, work => work.SyncIfChangedAsync(0, default));

        Assert.Single(sender.Sent);
        Assert.Empty(_api.Rows("PushDevices"));
    }

    [Fact]
    public async Task Backup_WaitsFiveMinutes_ThenPushesOnce()
    {
        await ItemAsync();
        await RegisterAsync("push-token-1");
        var sender = new FakeSender();
        var changes = _api.Count("Changes");

        _api.Clock.Now = FireAt.AddMinutes(4);
        var early = await WorkAsync(sender, work => work.BackupAsync(default));
        _api.Clock.Now = FireAt.AddMinutes(6);
        var due = await WorkAsync(sender, work => work.BackupAsync(default));
        var again = await WorkAsync(sender, work => work.BackupAsync(default));

        Assert.Equal(0, early);
        Assert.Equal(1, due);
        Assert.Equal(0, again);
        Assert.Equal(("push-token-1", "remind"), Assert.Single(sender.Sent));
        var logged = Assert.Single(_api.Rows("Deliveries"));
        Assert.Contains("Pushed", logged, StringComparison.Ordinal);
        Assert.Contains(PushWork.ServerDevice, logged, StringComparison.Ordinal);
        Assert.Equal(changes, _api.Count("Changes"));
    }

    [Theory]
    [InlineData("shown", 0)]
    [InlineData("fired", 0)]
    [InlineData("blocked", 0)]
    [InlineData("scheduled", 1)]
    public async Task Backup_SkipsWhatAPhoneConfirmed(string kind, int pushed)
    {
        var (item, reminder) = await ItemAsync();
        await RegisterAsync("push-token-1");
        var entry = new JsonObject
        {
            ["id"] = Guid.NewGuid().ToString(),
            ["itemId"] = item,
            ["reminderId"] = reminder,
            ["fireAt"] = FireAt.ToString("O"),
            ["kind"] = kind,
            ["at"] = FireAt.ToString("O"),
        };
        var posted = await _api.SendAsync(
            "POST",
            "/api/deliveries",
            $$"""{"deliveries":[{{entry.ToJsonString()}}]}""");
        Assert.Equal(HttpStatusCode.OK, posted.Status);
        var sender = new FakeSender();

        _api.Clock.Now = FireAt.AddMinutes(6);
        var count = await WorkAsync(sender, work => work.BackupAsync(default));

        Assert.Equal(pushed, count);
        Assert.Equal(pushed, sender.Sent.Count);
    }

    [Fact]
    public async Task Backup_SkipsCompletedItems_OldFirings_AndNoPhones()
    {
        var (item, _) = await ItemAsync();
        var sender = new FakeSender();
        _api.Clock.Now = FireAt.AddMinutes(6);

        var noPhone = await WorkAsync(sender, work => work.BackupAsync(default));

        await RegisterAsync("push-token-1");
        _api.Clock.Now = FireAt.AddDays(1).AddMinutes(1);
        var old = await WorkAsync(sender, work => work.BackupAsync(default));

        _api.Clock.Now = FireAt.AddMinutes(6);
        await _api.SendAsync("POST", $"/api/items/{item}/complete");
        var done = await WorkAsync(sender, work => work.BackupAsync(default));

        Assert.Equal(0, noPhone);
        Assert.Equal(0, old);
        Assert.Equal(0, done);
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public void Message_IsDataOnly_AtHighPriority()
    {
        var message = FcmSender.Message(
            "push-token-1",
            new Dictionary<string, string> { ["kind"] = "sync" });

        Assert.Equal(
            """{"message":{"token":"push-token-1","data":{"kind":"sync"},"android":{"priority":"HIGH","collapse_key":"sync","ttl":"86400s"}}}""",
            message.ToJsonString());
    }

    [Fact]
    public void Assertion_IsSignedByTheServiceAccount()
    {
        var account = ServiceAccount.Parse(AccountJson());
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        var jwt = FcmSender.Assertion(account, now);

        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        var claims = JsonNode.Parse(Decode(parts[1]))!;
        Assert.Equal("push@nudge-test.example", claims["iss"]!.GetValue<string>());
        Assert.Equal("https://tokens.example/token", claims["aud"]!.GetValue<string>());
        Assert.Equal(1_800_003_600, claims["exp"]!.GetValue<long>());
        using var rsa = RSA.Create();
        rsa.ImportFromPem(Key.Value);
        Assert.True(
            rsa.VerifyData(
                Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]),
                Decode(parts[2]),
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "{}", PushOutcome.Sent)]
    [InlineData(HttpStatusCode.NotFound, "{}", PushOutcome.Gone)]
    [InlineData(
        HttpStatusCode.BadRequest,
        """{"error":{"details":[{"errorCode":"UNREGISTERED"}]}}""",
        PushOutcome.Gone)]
    [InlineData(
        HttpStatusCode.BadRequest,
        """{"error":{"status":"INVALID_ARGUMENT","details":[{"fieldViolations":[{"field":"message.token"}]}]}}""",
        PushOutcome.Gone)]
    [InlineData(
        HttpStatusCode.BadRequest,
        """{"error":{"status":"INVALID_ARGUMENT"}}""",
        PushOutcome.Failed)]
    [InlineData(HttpStatusCode.InternalServerError, "{}", PushOutcome.Failed)]
    public async Task Sender_GetsATokenOnce_AndReadsFcmsAnswer(
        HttpStatusCode status,
        string body,
        PushOutcome expected)
    {
        var handler = new FakeGoogle(status, body);
        var sender = new FcmSender(
            new HttpClient(handler),
            Settings(AccountJson(), ServicesJson(), out _)!,
            _api.Clock,
            NullLogger<FcmSender>.Instance);
        var data = new Dictionary<string, string> { ["kind"] = "sync" };

        var first = await sender.SendAsync("push-token-1", data, default);
        var second = await sender.SendAsync("push-token-1", data, default);

        Assert.Equal(expected, first);
        Assert.Equal(expected, second);
        Assert.Equal(1, handler.TokenRequests);
        Assert.Equal(2, handler.Sends);
        Assert.Equal(
            "https://fcm.googleapis.com/v1/projects/nudge-test/messages:send",
            handler.LastSendUri);
        Assert.Equal("Bearer access-1", handler.LastAuthorization);
    }

    [Fact]
    public async Task Sender_WithoutAToken_Fails()
    {
        var handler = new FakeGoogle(HttpStatusCode.OK, "{}", tokenStatus: HttpStatusCode.BadRequest);
        var sender = new FcmSender(
            new HttpClient(handler),
            Settings(AccountJson(), ServicesJson(), out _)!,
            _api.Clock,
            NullLogger<FcmSender>.Instance);

        var outcome = await sender.SendAsync(
            "push-token-1",
            new Dictionary<string, string> { ["kind"] = "sync" },
            default);

        Assert.Equal(PushOutcome.Failed, outcome);
        Assert.Equal(0, handler.Sends);
    }

    private static byte[] Decode(string base64Url)
    {
        var text = base64Url.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(
            text.PadRight(text.Length + ((4 - (text.Length % 4)) % 4), '='));
    }

    private sealed class FakeSender : IPushSender
    {
        public PushOutcome Outcome { get; init; } = PushOutcome.Sent;

        public List<(string Token, string Kind)> Sent { get; } = [];

        /// <summary>Runs while a push is on its way.</summary>
        public Action? During { get; init; }

        public Task<PushOutcome> SendAsync(
            string token,
            IReadOnlyDictionary<string, string> data,
            CancellationToken cancellationToken)
        {
            Sent.Add((token, data["kind"]));
            During?.Invoke();
            return Task.FromResult(Outcome);
        }
    }

    private sealed class FakeGoogle(
        HttpStatusCode status,
        string body,
        HttpStatusCode tokenStatus = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int TokenRequests { get; private set; }

        public int Sends { get; private set; }

        public string? LastSendUri { get; private set; }

        public string? LastAuthorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri!.Host == "tokens.example")
            {
                TokenRequests++;
                var form = await request.Content!.ReadAsStringAsync(cancellationToken);
                Assert.Contains("grant_type=urn", form, StringComparison.Ordinal);
                return new HttpResponseMessage(tokenStatus)
                {
                    Content = new StringContent(
                        """{"access_token":"access-1","expires_in":3600}"""),
                };
            }

            Sends++;
            LastSendUri = request.RequestUri.ToString();
            LastAuthorization = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body),
            };
        }
    }
}
