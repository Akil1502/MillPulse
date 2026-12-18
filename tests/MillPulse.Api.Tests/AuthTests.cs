using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MillPulse.Api.Data;
using MillPulse.Api.Users;
using MillPulse.Core.Users;

namespace MillPulse.Api.Tests;

/// <summary>Sign-in, sessions, roles and who may do what, through real cookies.</summary>
[Collection(ApiCollection.Name)]
public sealed class AuthTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Password = "spindle-speed-19000";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private string _userName = "";

    public async ValueTask InitializeAsync()
    {
        // A fresh real account for each test, created by the demo manager.
        _userName = $"ravi.{Guid.NewGuid():N}"[..16];
        using var manager = factory.CreateClient();
        var created = await manager.PostAsJsonAsync("/api/users",
            new { userName = _userName, displayName = "Ravi", role = "operator", password = Password }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<HttpResponseMessage> SignInAsync(HttpClient client, string userName, string password) =>
        await client.PostAsJsonAsync("/api/auth/sign-in", new { userName, password }, Ct);

    private Task<List<AuditEntryDto>> AuditAsync(AuditAction action) => factory.Services.CreateScope().ServiceProvider
        .GetRequiredService<MillDbContext>().AuditEntries.AsNoTracking()
        .Where(e => e.Action == action && e.Target == _userName)
        .Select(e => new AuditEntryDto(e.Id, e.At, e.UserId, null, e.Action, e.Target, e.Details))
        .ToListAsync(Ct);

    [Fact]
    public void Every_endpoint_needs_a_signed_in_user_except_the_few_that_say_so()
    {
        var open = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText)
            .Order()
            .ToList();

        // Health checks for the container platform's probes, and the four sign-in endpoints.
        Assert.Equal(["/alive", "/api/auth/config", "/api/auth/demo", "/api/auth/sign-in", "/api/auth/sign-out", "/health"], open);
    }

    [Theory]
    [InlineData("/api/floor")]
    [InlineData("/api/reports/shifts")]
    [InlineData("/api/alerts")]
    [InlineData("/api/auth/me")]
    public async Task Anonymous_requests_are_refused(string path)
    {
        using var anonymous = factory.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path, Ct)).StatusCode);
    }

    [Fact]
    public async Task Signing_in_sets_a_session_cookie_scripts_cannot_read_and_other_sites_cannot_send()
    {
        using var client = factory.CreateAnonymousClient();

        var response = await SignInAsync(client, _userName, Password);
        var me = await response.Content.ReadFromJsonAsync<MeDto>(FloorEndpointTests.Json, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("millpulse.auth=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expires=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(("Ravi", Role.Operator), (me!.DisplayName, me.Role));
        Assert.Equal([Permission.ConfirmStops, Permission.HandleAlerts], me.Permissions);
        Assert.Equal(_userName, (await client.GetFromJsonAsync<MeDto>("/api/auth/me", FloorEndpointTests.Json, Ct))!.UserName);
        Assert.Single(await AuditAsync(AuditAction.SignedIn));
    }

    [Fact]
    public async Task Wrong_passwords_and_unknown_users_get_the_same_answer()
    {
        using var client = factory.CreateAnonymousClient();

        var wrong = await SignInAsync(client, _userName, "not-the-password");
        var unknown = await SignInAsync(client, "nobody-here", "not-the-password");

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        var wrongProblem = await wrong.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(Ct);
        var unknownProblem = await unknown.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(Ct);
        Assert.Equal((wrongProblem!.Title, wrongProblem.Detail), (unknownProblem!.Title, unknownProblem.Detail));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_against_the_right_one()
    {
        using var client = factory.CreateAnonymousClient();
        for (var i = 0; i < 5; i++)
        {
            await SignInAsync(client, _userName, "not-the-password");
        }

        var right = await SignInAsync(client, _userName, Password);

        Assert.Equal(HttpStatusCode.Unauthorized, right.StatusCode);
        Assert.Contains(await AuditAsync(AuditAction.SignInFailed), e => e.Details == "Locked out after repeated failures");
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        using var client = factory.CreateAnonymousClient();
        await SignInAsync(client, _userName, Password);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/sign-out", null, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task Demo_accounts_sign_in_with_the_button_only()
    {
        using var client = factory.CreateAnonymousClient();

        var config = await client.GetFromJsonAsync<AuthConfigDto>("/api/auth/config", FloorEndpointTests.Json, Ct);
        var demo = await client.PostAsJsonAsync("/api/auth/demo", new { role = "maintenance" }, Ct);
        var me = await demo.Content.ReadFromJsonAsync<MeDto>(FloorEndpointTests.Json, Ct);

        Assert.True(config!.Demo);
        Assert.Equal([Role.Operator, Role.Maintenance, Role.Supervisor, Role.Manager], config.DemoAccounts.Select(a => a.Role));
        Assert.Equal(("Murugan", Role.Maintenance, true), (me!.DisplayName, me.Role, me.IsDemo));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(factory.CreateAnonymousClient(), "demo-manager", "anything-at-all")).StatusCode);
    }

    [Fact]
    public async Task A_session_from_one_instance_works_on_another()
    {
        using var other = factory.WithWebHostBuilder(_ => { });
        using var first = factory.CreateAnonymousClient();
        var signIn = await SignInAsync(first, _userName, Password);
        var cookie = signIn.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("millpulse.auth=", StringComparison.Ordinal)).Split(';')[0];

        using var second = other.CreateClient();
        second.DefaultRequestHeaders.Remove(TestAuthHandler.Header);
        second.DefaultRequestHeaders.Add("Cookie", cookie);

        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync("/api/auth/me", Ct)).StatusCode);
    }

    [Theory]
    [InlineData(Role.Operator, "POST", "/api/scenarios/restore", HttpStatusCode.Forbidden)]
    [InlineData(Role.Maintenance, "PUT", "/api/downtime/1/reason", HttpStatusCode.Forbidden)]
    [InlineData(Role.Operator, "POST", "/api/work-orders/1/start", HttpStatusCode.Forbidden)]
    [InlineData(Role.Supervisor, "GET", "/api/users", HttpStatusCode.Forbidden)]
    [InlineData(Role.Maintenance, "GET", "/api/audit", HttpStatusCode.Forbidden)]
    [InlineData(Role.Supervisor, "GET", "/api/diagnostics", HttpStatusCode.Forbidden)]
    [InlineData(Role.Supervisor, "GET", "/api/audit", HttpStatusCode.OK)]
    [InlineData(Role.Manager, "GET", "/api/users", HttpStatusCode.OK)]
    [InlineData(Role.Operator, "GET", "/api/floor", HttpStatusCode.OK)]
    public async Task Each_role_may_do_only_what_its_permissions_allow(Role role, string method, string path, HttpStatusCode expected)
    {
        using var client = factory.CreateClient(role);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "GET" ? null : JsonContent.Create(new { code = "electrical" }),
        }, Ct);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Deactivating_someone_ends_their_session_and_stops_them_signing_in()
    {
        using var ravi = factory.CreateAnonymousClient();
        await SignInAsync(ravi, _userName, Password);
        using var manager = factory.CreateClient();
        var id = (await manager.GetFromJsonAsync<List<UserDto>>("/api/users", FloorEndpointTests.Json, Ct))!.Single(u => u.UserName == _userName).Id;

        var deactivated = await manager.PostAsync($"/api/users/{id}/deactivate", null, Ct);

        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ravi.GetAsync("/api/auth/me", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(factory.CreateAnonymousClient(), _userName, Password)).StatusCode);
        Assert.Single(await AuditAsync(AuditAction.UserDeactivated));

        await manager.PostAsync($"/api/users/{id}/reactivate", null, Ct);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(factory.CreateAnonymousClient(), _userName, Password)).StatusCode);
    }

    [Fact]
    public async Task Changing_a_role_is_recorded_and_ends_the_old_session()
    {
        using var ravi = factory.CreateAnonymousClient();
        await SignInAsync(ravi, _userName, Password);
        using var manager = factory.CreateClient();
        var id = (await manager.GetFromJsonAsync<List<UserDto>>("/api/users", FloorEndpointTests.Json, Ct))!.Single(u => u.UserName == _userName).Id;

        var changed = await manager.PutAsJsonAsync($"/api/users/{id}/role", new { role = "supervisor" }, Ct);

        Assert.Equal(Role.Supervisor, (await changed.Content.ReadFromJsonAsync<UserDto>(FloorEndpointTests.Json, Ct))!.Role);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ravi.GetAsync("/api/auth/me", Ct)).StatusCode);
        Assert.Equal("Operator to Supervisor", Assert.Single(await AuditAsync(AuditAction.UserRoleChanged)).Details);
    }

    [Fact]
    public async Task Demo_accounts_and_your_own_account_cannot_be_changed()
    {
        using var manager = factory.CreateClient();
        var users = (await manager.GetFromJsonAsync<List<UserDto>>("/api/users", FloorEndpointTests.Json, Ct))!;

        var demo = await manager.PostAsync($"/api/users/{users.First(u => u.IsDemo && u.Role == Role.Operator).Id}/deactivate", null, Ct);
        var self = await manager.PutAsJsonAsync($"/api/users/{users.First(u => u.UserName == "demo-manager").Id}/role", new { role = "operator" }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, demo.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
    }

    [Theory]
    [InlineData("ravi", "Ravi", "short", "password")]
    [InlineData("Not Valid", "Ravi", "long-enough-password", "UserName")]
    [InlineData("demo-operator", "Ravi", "long-enough-password", "userName")]
    public async Task Invalid_accounts_are_rejected_with_the_field_at_fault(string userName, string displayName, string password, string field)
    {
        using var manager = factory.CreateClient();

        var response = await manager.PostAsJsonAsync("/api/users", new { userName, displayName, role = "operator", password }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>(Ct);
        Assert.Contains(problem!.Errors.Keys, k => k.Equals(field, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_machine_gateway_needs_its_key()
    {
        using var noKey = factory.CreateAnonymousClient();
        using var wrongKey = factory.CreateAnonymousClient();
        wrongKey.DefaultRequestHeaders.Add(GatewayKeyHandler.Header, "guess");
        using var manager = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await noKey.GetAsync("/api/machines", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrongKey.GetAsync("/api/machines", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync("/api/machines", Ct)).StatusCode);
    }

    [Fact]
    public async Task The_live_floor_hub_refuses_anonymous_connections()
    {
        var server = factory.Server;
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "/hubs/floor"), options =>
            {
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync(Ct));

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task Sign_in_is_rate_limited_per_address()
    {
        using var limited = factory.WithWebHostBuilder(builder => builder.UseSetting("Auth:SignInsPerMinute", "3"));
        using var client = limited.CreateClient();
        client.DefaultRequestHeaders.Remove(TestAuthHandler.Header);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            statuses.Add((await client.PostAsJsonAsync("/api/auth/sign-in", new { userName = "nobody-here", password = "x" }, Ct)).StatusCode);
        }

        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], statuses);
    }
}
