using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PermissionManager.Options;

using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

/// <summary>
/// Her test için PermissionManager'lı gerçek bir uygulamayı bellekte (TestServer) ve
/// kendine ait bir SQLite dosyasıyla ayağa kaldırır.
/// </summary>
public sealed class TestApp : IAsyncDisposable
{
    public const string AdminUserName = "admin";
    public const string AdminPassword = "Admin123!";

    private readonly WebApplication _app;
    private readonly bool _keepDatabase;

    public string DatabasePath { get; }

    private TestApp(WebApplication app, string databasePath, bool keepDatabase)
    {
        _app = app;
        DatabasePath = databasePath;
        _keepDatabase = keepDatabase;
    }

    public static async Task<TestApp> StartAsync(
        Action<PermissionManagerOptions>? configure = null,
        Action<IServiceCollection>? configureServices = null,
        string? databasePath = null,
        bool keepDatabase = false,
        Action<WebApplication>? mapEndpoints = null)
    {
        var dbPath = databasePath ?? Path.Combine(Path.GetTempPath(), $"pm-test-{Guid.NewGuid():N}.db");

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        builder.Services.AddControllers().AddApplicationPart(typeof(TestApp).Assembly);
        configureServices?.Invoke(builder.Services);

        builder.Services.AddPermissionManager(o =>
        {
            o.ConfigureDbContext = db => db.UseSqlite($"Data Source={dbPath};Pooling=False");
            o.Jwt.SigningKey = "test-signing-key-that-is-long-enough-1234567890";
            o.UseAdmin(AdminUserName, AdminPassword);
            configure?.Invoke(o);
        });

        var app = builder.Build();
        try
        {
            await app.InitializePermissionManagerAsync(Ct);
            app.UseAuthentication();
            app.UsePermissionManagerRateLimiting();
            app.UseAuthorization();
            app.MapControllers();
            mapEndpoints?.Invoke(app);
            await app.StartAsync(Ct);
        }
        catch
        {
            await app.DisposeAsync();
            if (!keepDatabase)
                DeleteDatabase(dbPath);
            throw;
        }

        return new TestApp(app, dbPath, keepDatabase);
    }

    public HttpClient CreateClient() => _app.GetTestClient();

    public IServiceProvider Services => _app.Services;

    public Task<HttpResponseMessage> LoginRawAsync(object body) =>
        CreateClient().PostAsJsonAsync("/api/pm/auth/login", body, Ct);

    /// <summary>Giriş yapar ve token'ı taşıyan bir HttpClient döner.</summary>
    public async Task<HttpClient> LoginAsync(string identifier, string password, bool useEmailField = false)
    {
        var response = await LoginRawAsync(useEmailField
            ? new { email = identifier, password }
            : new { userName = identifier, password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<LoginResult>(Ct);

        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result!.AccessToken);
        return client;
    }

    public Task<HttpClient> LoginAsAdminAsync() => LoginAsync(AdminUserName, AdminPassword);

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(Ct);
        await _app.DisposeAsync();
        if (!_keepDatabase)
            DeleteDatabase(DatabasePath);
    }

    public static void DeleteDatabaseConnectionsOnly() => SqliteConnection.ClearAllPools();

    public static void DeleteDatabase(string path)
    {
        SqliteConnection.ClearAllPools();
        try { File.Delete(path); } catch (IOException) { /* temp klasöründe kalabilir */ }
    }
}

public sealed record LoginResult(string AccessToken, DateTime ExpiresAt, string UserName, string? RefreshToken, DateTime? RefreshTokenExpiresAt);
public sealed record CreatedResult(int Id);
public sealed record PermissionGroupResult(string? Area, string Controller, List<PermissionActionResult> Actions);
public sealed record PermissionActionResult(int Id, string Key, string Action, string? HttpMethods, string? Route, bool IsStale);
public sealed record MeResult(int Id, string UserName, bool IsSuperAdmin, List<string> Roles, List<string> Permissions);

/// <summary>Yönetim API'si için kısa yardımcılar.</summary>
public static class AdminApi
{
    public static async Task<int> CreateRoleAsync(this HttpClient admin, string name, params string[] permissionKeys)
    {
        var response = await admin.PostAsJsonAsync("/api/pm/roles", new { name, permissionKeys }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedResult>(Ct))!.Id;
    }

    public static Task<HttpResponseMessage> CreateUserRawAsync(
        this HttpClient admin, string? userName, string password, string? email = null, int[]? roleIds = null) =>
        admin.PostAsJsonAsync("/api/pm/users", new { userName, password, email, roleIds }, Ct);

    public static async Task<int> CreateUserAsync(
        this HttpClient admin, string? userName, string password, string? email = null, int[]? roleIds = null)
    {
        var response = await admin.CreateUserRawAsync(userName, password, email, roleIds);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedResult>(Ct))!.Id;
    }

    /// <summary>Verilen izinlere sahip, kullanıcıya özel bir rol oluşturup kullanıcıyı o rolle ekler.</summary>
    public static async Task<int> CreateUserWithPermissionsAsync(
        this HttpClient admin, string userName, string password, params string[] permissionKeys)
    {
        var roleId = await admin.CreateRoleAsync($"{userName}-rol", permissionKeys);
        return await admin.CreateUserAsync(userName, password, roleIds: new[] { roleId });
    }

    public static async Task SetRolePermissionsAsync(this HttpClient admin, int roleId, params string[] permissionKeys)
    {
        var response = await admin.PutAsJsonAsync($"/api/pm/roles/{roleId}/permissions", new { permissionKeys }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}
