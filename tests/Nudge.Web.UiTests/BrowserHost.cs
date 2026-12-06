using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Nudge.Core;
using Nudge.Web.Auth;
using Nudge.Web.Data;
using Nudge.Web.Tests;
using Nudge.Web.Tests.Ui;

namespace Nudge.Web.UiTests;

/// <summary>
/// The real app served by Kestrel on a free port of the loopback
/// address, on a database of its own with a little invented
/// data, signed in to through <see cref="FakeGoogle"/>. The fake
/// Google's sign-in page is served by the test, on the app's host
/// at <see cref="SignInPagePath"/> (a branch added by a startup
/// filter, before anything of the app's): it sends the browser
/// straight back to the app with a code, as Google does once the
/// owner has chosen their account. (A Playwright route cannot stand
/// in for it: routes do not see a request reached by a redirect.)
/// </summary>
internal sealed class BrowserHost : IAsyncDisposable
{
    public const string OwnerEmail = "owner@example.test";
    public const string OwnerSubject = "100000000000000000001";

    /// <summary>Where the test serves the fake Google's sign-in
    /// page.</summary>
    public const string SignInPagePath = "/test-only/fake-google/auth";

    private readonly WebApplicationFactory<Program> _app;
    private readonly X509Certificate2 _certificate = Certificate();
    private readonly LookSettings? _look;

    /// <param name="look">Set for the look-around host (see
    /// <see cref="LookAround"/>), null for a test.</param>
    private BrowserHost(FixedClock? clock, LookSettings? look)
    {
        _look = look;
        Factory = look is null
            ? new NudgeWebFactory { Clock = clock }
            : new NudgeWebFactory
            {
                Clock = clock,
                DatabasePath = look.DatabasePath,
            };
        _app = Factory.WithWebHostBuilder(
            builder =>
            {
                if (look is not null)
                {
                    builder.UseSetting(OwnerTimeZone.Setting, look.TimeZone);
                    // Its console is for the address and the seed.
                    builder.ConfigureLogging(
                        logging => logging.AddFilter(
                            level => level >= LogLevel.Warning));
                    // An open page keeps its circuit's connection,
                    // which would hold up stopping for a minute.
                    builder.ConfigureServices(
                        services => services.Configure<HostOptions>(
                            options => options.ShutdownTimeout =
                                TimeSpan.FromSeconds(3)));
                }

                builder.UseSetting(
                    OwnerSignIn.ClientIdSetting,
                    FakeGoogle.ClientId);
                builder.UseSetting(
                    OwnerSignIn.ClientSecretSetting,
                    "not-a-real-secret");
                builder.UseSetting(OwnerSignIn.EmailSetting, OwnerEmail);
                builder.ConfigureLogging(
                    logging => logging.AddProvider(Log));
                builder.ConfigureTestServices(
                    services =>
                    {
                        services.Configure<OpenIdConnectOptions>(
                            OwnerAuthentication.GoogleScheme,
                            options =>
                            {
                                Google.Configure(options);
                                options.Configuration!.AuthorizationEndpoint =
                                    BaseAddress + SignInPagePath;
                            });
                        services.AddSingleton<IStartupFilter>(
                            new SignInPage(this));
                        services.ConfigureDbContext<NudgeDbContext>(
                            options => options.AddInterceptors(Saves));
                    });
            });
        // Port 0: the system picks a free port as Kestrel binds, and
        // the address is read back once it has started, so no other
        // process can take the port in between.
        _app.UseKestrel(
            options => options.Listen(
                IPAddress.Loopback,
                0,
                listen =>
                {
                    if (look is null)
                    {
                        listen.UseHttps(_certificate);
                    }
                }));
    }

    /// <summary>What the look-around host differs in: where its
    /// database is, the owner's time zone, and plain HTTP behind a
    /// stand-in for Fly's proxy (see <see cref="SignInPage"/>), so
    /// that a browser that cannot be told to accept a certificate
    /// made for the run can still sign in.</summary>
    public sealed record LookSettings(string DatabasePath, string TimeZone);

    /// <summary>Where the browser reaches the app: HTTPS, as in
    /// production, with a certificate made for the run that the
    /// browser is told to accept. (Over plain HTTP the app's
    /// antiforgery, set to Secure cookies only, refuses to work.)
    /// The look-around host's is plain HTTP, which the app takes for
    /// HTTPS as it does behind Fly's proxy.
    /// </summary>
    public string BaseAddress { get; private set; } = "";

    public FakeGoogle Google { get; } = new();

    /// <summary>Holds a save of the app's while a test acts.
    /// </summary>
    public SaveGate Saves { get; } = new();

    /// <summary>The app's warnings and errors.</summary>
    public ServerLog Log { get; } = new();

    public NudgeWebFactory Factory { get; }

    /// <summary>The running app's services, to seed a test's data.
    /// </summary>
    public IServiceProvider Services => _app.Services;

    /// <summary>
    /// Waits until a page that updates in place works in place: its
    /// circuit is up and its list read (it renders a hidden
    /// <c>data-live</c> marker then). Until then Blazor may still draw
    /// the list again from nothing, and an element found before is
    /// gone.
    /// </summary>
    public static Task WaitUntilLiveAsync(Microsoft.Playwright.IPage page)
    {
        return page.Locator("[data-live]").WaitForAsync(
            new Microsoft.Playwright.LocatorWaitForOptions
            {
                State = Microsoft.Playwright.WaitForSelectorState.Attached,
            });
    }

    /// <param name="clock">A clock for the app to take the time from
    /// instead of the real one.</param>
    public static async Task<BrowserHost> StartAsync(
        FixedClock? clock = null)
    {
        var host = await StartAsync(clock, null);
        await host.SeedAsync();
        return host;
    }

    /// <summary>The look-around host: on an empty database, for the
    /// verify skill's seed to fill; see <see cref="LookSettings"/>.
    /// </summary>
    public static Task<BrowserHost> StartEmptyAsync(LookSettings look)
    {
        return StartAsync(null, look);
    }

    private static async Task<BrowserHost> StartAsync(
        FixedClock? clock,
        LookSettings? look)
    {
        var host = new BrowserHost(clock, look);
        try
        {
            host._app.StartServer();
            host.BaseAddress = host._app.Services
                .GetRequiredService<IServer>()
                .Features
                .Get<IServerAddressesFeature>()!
                .Addresses
                .Single()
                .TrimEnd('/');
            return host;
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }
    }

    /// <summary>The fake Google's sign-in page: a form that posts
    /// a code for the owner back to the app at once.</summary>
    private async Task SignInPageAsync(HttpContext http)
    {
        var query = http.Request.Query;
        var code = Google.Issue(
            OwnerEmail,
            true,
            OwnerSubject,
            query["nonce"].ToString());
        var redirect = query["redirect_uri"].ToString();
        if (_look is not null && redirect.StartsWith(
                "https://",
                StringComparison.Ordinal))
        {
            // The app built it from the scheme the stand-in proxy
            // claimed; the browser reaches it over plain HTTP.
            redirect = "http://" + redirect["https://".Length..];
        }

        var action = WebUtility.HtmlEncode(redirect);
        var state = WebUtility.HtmlEncode(query["state"].ToString());
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.WriteAsync(
            $"""
            <!DOCTYPE html>
            <html><head><link rel="icon" href="data:,"></head><body>
            <form method="post" action="{action}">
              <input type="hidden" name="code" value="{code}">
              <input type="hidden" name="state" value="{state}">
            </form>
            <script>document.forms[0].submit();</script>
            </body></html>
            """);
    }

    public async ValueTask DisposeAsync()
    {
        Saves.Release();
        await _app.DisposeAsync();
        Factory.Dispose();
        _certificate.Dispose();
    }

    /// <summary>Puts the fake Google's page in front of the app; on
    /// the look-around host, also a stand-in for Fly's proxy, which
    /// ends TLS and tells the app the request came in over HTTPS.
    /// </summary>
    private sealed class SignInPage(BrowserHost host) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(
            Action<IApplicationBuilder> next)
        {
            return app =>
            {
                if (host._look is not null)
                {
                    app.Use(
                        (http, proceed) =>
                        {
                            http.Request.Headers["X-Forwarded-Proto"] =
                                "https";
                            http.Response.OnStarting(
                                () =>
                                {
                                    PlainRedirect(http);
                                    return Task.CompletedTask;
                                });
                            return proceed(http);
                        });
                }

                app.Map(
                    SignInPagePath,
                    page => page.Run(host.SignInPageAsync));
                next(app);
            };
        }

        /// <summary>A redirect the app made absolute, with the scheme
        /// the stand-in proxy claimed, sent back to plain HTTP, as a
        /// proxy that ends TLS rewrites it.</summary>
        private static void PlainRedirect(HttpContext http)
        {
            var secure = $"https://{http.Request.Host}";
            var location = http.Response.Headers.Location.ToString();
            if (location.StartsWith(secure, StringComparison.Ordinal))
            {
                http.Response.Headers.Location =
                    $"http://{http.Request.Host}{location[secure.Length..]}";
            }
        }
    }

    /// <summary>A self-signed certificate for localhost, valid for
    /// a day either side of now.</summary>
    private static X509Certificate2 Certificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=localhost",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                [new Oid("1.3.6.1.5.5.7.3.1")],
                critical: false));
        using var made = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(1));

        // Loaded again from PKCS #12, so that Kestrel on Windows can
        // use the private key.
        return X509CertificateLoader.LoadPkcs12(
            made.Export(X509ContentType.Pkcs12),
            null);
    }

    /// <summary>Invented items for the lists only looked over.
    /// </summary>
    private async Task SeedAsync()
    {
        using var scope = _app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NudgeDbContext>();
        db.Source = "seed";
        db.Description = "Seed for the smoke test";
        db.Items.Add(
            new Item("Hear back from the landlord")
            {
                State = ItemState.WaitingFor,
            });
        db.Items.Add(new Item("Learn to sail") { State = ItemState.Someday });
        db.Projects.Add(new Project("House"));
        await db.SaveChangesAsync();
    }
}
