using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MillPulse.Api.Data;
using MillPulse.Api.Maintenance;
using MillPulse.Api.Users;
using MillPulse.Api.Web;
using MillPulse.Core.Users;

namespace MillPulse.Api.Tests;

/// <summary>What a deployment adds: the API serving the built web app, a TLS proxy in front, and the public demo.</summary>
[Collection(ApiCollection.Name)]
public sealed class DeploymentTests(ApiFactory factory) : IDisposable
{
    private const string Password = "loom-shed-4500-rpm";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _webRoot = CreateWebRoot();

    /// <summary>A stand-in for the Angular build: the page, a bundle with a content hash in its name, the worker manifest.</summary>
    private static string CreateWebRoot()
    {
        var root = Directory.CreateTempSubdirectory("millpulse-web-").FullName;
        File.WriteAllText(Path.Combine(root, "index.html"), "<!doctype html><title>MillPulse</title><mp-root></mp-root>");
        File.WriteAllText(Path.Combine(root, "main-ABCD12_x.js"), "console.log('app');");
        File.WriteAllText(Path.Combine(root, "ngsw.json"), "{}");
        return root;
    }

    public void Dispose() => Directory.Delete(_webRoot, recursive: true);

    private WebApplicationFactory<Program> WithWebApp() =>
        factory.WithWebHostBuilder(builder => builder.UseSetting(WebHostDefaults.WebRootKey, _webRoot));

    private static HttpClient Anonymous(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Remove(TestAuthHandler.Header);
        return client;
    }

    private static HttpClient As(WebApplicationFactory<Program> app, Role role)
    {
        var client = Anonymous(app);
        client.DefaultRequestHeaders.Add(TestAuthHandler.Header, role.ToString());
        return client;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/operator")]
    [InlineData("/maintenance")]
    public async Task App_addresses_get_the_page_without_signing_in_and_Angular_routes_from_there(string path)
    {
        using var app = WithWebApp();
        using var client = Anonymous(app);

        var response = await client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<mp-root>", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.Equal(WebApp.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task Bundles_are_cached_for_good_and_everything_else_is_checked_on_each_visit()
    {
        using var app = WithWebApp();
        using var client = Anonymous(app);

        var bundle = await client.GetAsync("/main-ABCD12_x.js", Ct);
        var manifest = await client.GetAsync("/ngsw.json", Ct);

        Assert.Equal(HttpStatusCode.OK, bundle.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", bundle.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.OK, manifest.StatusCode);
        Assert.True(manifest.Headers.CacheControl?.NoCache);
    }

    [Theory]
    [InlineData("/api/nothing-here")]
    [InlineData("/hubs/nothing-here")]
    public async Task Unknown_api_addresses_are_404s_not_the_page(string path)
    {
        using var app = WithWebApp();
        using var client = Anonymous(app);

        var response = await client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public void Serving_the_page_opens_no_other_endpoint()
    {
        using var app = WithWebApp();

        var open = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            ["/alive", "/api/auth/config", "/api/auth/demo", "/api/auth/sign-in", "/api/auth/sign-out", "/health", "{*path:nonfile}"],
            open);
    }

    [Fact]
    public async Task Every_response_forbids_framing_and_content_type_guessing()
    {
        using var client = factory.CreateAnonymousClient();

        var response = await client.GetAsync("/api/auth/config", Ct);

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("same-origin", response.Headers.GetValues("Referrer-Policy").Single());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Behind_a_trusted_TLS_proxy_the_session_cookie_is_marked_Secure(bool trustProxy, bool secure)
    {
        using var app = factory.WithWebHostBuilder(builder => builder.UseSetting("Proxy:TrustForwardedHeaders", trustProxy.ToString()));
        using var client = Anonymous(app);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/demo") { Content = JsonContent.Create(new { role = "operator" }) };
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-For", "203.0.113.7");

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("millpulse.auth=", StringComparison.Ordinal));
        Assert.Equal(secure, cookie.Contains("secure", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Behind_a_trusted_proxy_rate_limits_count_each_visitor_separately()
    {
        using var app = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Proxy:TrustForwardedHeaders", "true")
            .UseSetting("Auth:SignInsPerMinute", "2"));
        using var client = Anonymous(app);

        async Task<HttpStatusCode> SignInFrom(string address)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/sign-in")
            {
                Content = JsonContent.Create(new { userName = "nobody-here", password = "x" }),
            };
            request.Headers.Add("X-Forwarded-For", address);
            return (await client.SendAsync(request, Ct)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await SignInFrom("203.0.113.7"));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInFrom("203.0.113.7"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await SignInFrom("203.0.113.7"));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInFrom("198.51.100.20"));
    }

    private WebApplicationFactory<Program> PublicDemo() =>
        factory.WithWebHostBuilder(builder => builder.UseSetting("Auth:PublicDemo", "true"));

    [Fact]
    public async Task On_the_public_demo_demo_sessions_can_look_at_accounts_but_not_change_them()
    {
        using var app = PublicDemo();
        using var manager = As(app, Role.Manager);

        var me = await manager.GetFromJsonAsync<MeDto>("/api/auth/me", FloorEndpointTests.Json, Ct);
        var list = await manager.GetAsync("/api/users", Ct);
        var create = await manager.PostAsJsonAsync("/api/users",
            new { userName = "someone.new", displayName = "Someone", role = "manager", password = Password }, Ct);
        var demote = await manager.PutAsJsonAsync("/api/users/1/role", new { role = "operator" }, Ct);

        Assert.True(me!.PublicDemo);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal("Not on the public demo", (await create.Content.ReadFromJsonAsync<ProblemDetails>(Ct))!.Title);
        Assert.Equal(HttpStatusCode.Forbidden, demote.StatusCode);
    }

    [Fact]
    public async Task On_the_public_demo_a_real_manager_still_manages_accounts()
    {
        var userName = $"meena.{Guid.NewGuid():N}"[..16];
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var created = await users.CreateAsync(
                new User { UserName = userName, DisplayName = "Meena", Role = Role.Manager, CreatedAt = DateTimeOffset.UtcNow, LockoutEnabled = true },
                Password);
            Assert.True(created.Succeeded);
        }

        using var app = PublicDemo();
        using var client = Anonymous(app);
        var signIn = await client.PostAsJsonAsync("/api/auth/sign-in", new { userName, password = Password }, Ct);
        var me = await signIn.Content.ReadFromJsonAsync<MeDto>(FloorEndpointTests.Json, Ct);
        var create = await client.PostAsJsonAsync("/api/users",
            new { userName = $"kumar.{Guid.NewGuid():N}"[..16], displayName = "Kumar", role = "operator", password = Password }, Ct);

        Assert.False(me!.PublicDemo);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
    }

    [Fact]
    public async Task On_the_public_demo_work_orders_get_a_standard_title_and_keep_no_typed_text()
    {
        Machine machine;
        using (var scope = factory.Services.CreateScope())
        {
            machine = await scope.ServiceProvider.GetRequiredService<MillDbContext>().Machines.AsNoTracking()
                .OrderBy(m => m.Id).FirstAsync(Ct);
        }

        using var app = PublicDemo();
        using var supervisor = As(app, Role.Supervisor);

        var raised = await supervisor.PostAsJsonAsync("/api/work-orders",
            new { title = "Anything a visitor types", description = "More typed text", machineId = machine.Id }, Ct);
        var order = await raised.Content.ReadFromJsonAsync<WorkOrderDto>(FloorEndpointTests.Json, Ct);
        var completed = await supervisor.PostAsJsonAsync($"/api/work-orders/{order!.Id}/complete", new { notes = "Typed notes" }, Ct);
        var done = await completed.Content.ReadFromJsonAsync<WorkOrderDto>(FloorEndpointTests.Json, Ct);

        Assert.Equal(HttpStatusCode.Created, raised.StatusCode);
        Assert.Equal($"Check {machine.Code}", order.Title);
        Assert.Null(order.Description);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Null(done!.Notes);
    }
}
