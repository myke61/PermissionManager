using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public sealed record PermActionView(int Id, string Key, string Action, string? HttpMethods, string? Route, bool IsStale,
    string? DisplayName, string? Description, int RoleCount);
public sealed record PermGroupView(string? Area, string Controller, List<PermActionView> Actions, string? DisplayName);

public class PermissionDisplayTests
{
    private static async Task<List<PermGroupView>> GetPermissionsAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<List<PermGroupView>>("/api/pm/permissions", Ct))!;

    [Fact]
    public async Task Anlasilir_adlar_ve_grup_adi_doner()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var products = (await GetPermissionsAsync(admin)).Single(g => g.Controller == "Products");

        Assert.Equal("Ürünler", products.DisplayName);
        Assert.Equal("Ürünleri listele", products.Actions.Single(a => a.Key == "Products.GetAll").DisplayName);
        var delete = products.Actions.Single(a => a.Key == "Products.Delete");
        Assert.Equal("Ürün sil", delete.DisplayName);
        Assert.Equal("Ürünü kalıcı olarak siler", delete.Description);
        Assert.Null(products.Actions.Single(a => a.Key == "Products.GetById").DisplayName);
    }

    [Fact]
    public async Task Rol_sayisi_hicbir_role_verilmemis_izinleri_gosterir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var before = (await GetPermissionsAsync(admin)).SelectMany(g => g.Actions).Single(a => a.Key == "Products.GetAll");
        Assert.Equal(0, before.RoleCount);

        await admin.CreateRoleAsync("A", "Products.GetAll");
        await admin.CreateRoleAsync("B", "Products.GetAll");

        var after = (await GetPermissionsAsync(admin)).SelectMany(g => g.Actions).Single(a => a.Key == "Products.GetAll");
        Assert.Equal(2, after.RoleCount);
    }
}

public class MinimalApiTests
{
    private static void Map(WebApplication app)
    {
        var orders = app.MapGroup("/api/min/orders")
            .RequirePermission("Orders")
            .WithPermissionGroup("Siparişler");

        orders.MapGet("/", () => Results.Ok(new[] { 1, 2 })).WithName("GetAll").WithPermissionDisplay("Siparişleri listele");
        orders.MapPost("/{id:int}/cancel", (int id) => Results.Ok(id)).WithName("Cancel");
        orders.MapGet("/public", () => "açık").AllowAnonymous();
        orders.MapGet("/mine", () => "benim").SkipPermissionCheck();

        app.MapGet("/api/min/reports/daily", () => "rapor").RequirePermission("Reports.Daily");
        app.MapGet("/api/min/unnamed", () => "isimsiz").RequirePermission();
        app.MapGet("/api/min/admin", () => "admin").SuperAdminOnly();
        app.MapGet("/api/min/free", () => "serbest");
    }

    private static Task<TestApp> StartAsync() => TestApp.StartAsync(mapEndpoints: Map);

    private static async Task<List<string>> KeysAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<List<PermGroupView>>("/api/pm/permissions", Ct))!
            .SelectMany(g => g.Actions).Select(a => a.Key).ToList();

    [Fact]
    public async Task RequirePermission_ile_korunan_endpointler_izin_listesine_eklenir()
    {
        await using var app = await StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var keys = await KeysAsync(admin);

        Assert.Contains("Orders.GetAll", keys);
        Assert.Contains("Orders.Cancel", keys);
        Assert.Contains("Reports.Daily", keys);
        Assert.Contains("Minimal.GET /api/min/unnamed", keys);
        Assert.DoesNotContain(keys, k => k.Contains("public") || k.Contains("mine") || k.Contains("admin") || k.Contains("free"));

        var groups = (await admin.GetFromJsonAsync<List<PermGroupView>>("/api/pm/permissions", Ct))!;
        var orders = groups.Single(g => g.Controller == "Orders");
        Assert.Equal("Siparişler", orders.DisplayName);
        Assert.Equal("Siparişleri listele", orders.Actions.Single(a => a.Key == "Orders.GetAll").DisplayName);
        Assert.Equal("GET", orders.Actions.Single(a => a.Key == "Orders.GetAll").HttpMethods);
    }

    [Fact]
    public async Task Izin_kontrolu_controllerlarla_ayni_calisir()
    {
        await using var app = await StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var roleId = await admin.CreateRoleAsync("Sipariş görüntüleme", "Orders.GetAll");
        await admin.CreateUserAsync("veli", "Veli1234", roleIds: new[] { roleId });
        await admin.CreateUserAsync("bos", "Bos12345");
        var veli = await app.LoginAsync("veli", "Veli1234");
        var bos = await app.LoginAsync("bos", "Bos12345");

        // Girişsiz → 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/api/min/orders", Ct)).StatusCode);

        // İzni olmayan → 403 + eksik izin adı
        var forbidden = await bos.GetAsync("/api/min/orders", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using (var body = JsonDocument.Parse(await forbidden.Content.ReadAsStringAsync(Ct)))
            Assert.Equal("Orders.GetAll", body.RootElement.GetProperty("permission").GetString());

        // Rolden gelen izin → 200, başka method → 403
        Assert.Equal(HttpStatusCode.OK, (await veli.GetAsync("/api/min/orders", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await veli.PostAsync("/api/min/orders/5/cancel", null, Ct)).StatusCode);

        // SuperAdmin her yere
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/min/orders/5/cancel", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/min/reports/daily", Ct)).StatusCode);
    }

    [Fact]
    public async Task AllowAnonymous_SkipPermissionCheck_ve_korumasiz_endpointler()
    {
        await using var app = await StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("bos", "Bos12345");
        var bos = await app.LoginAsync("bos", "Bos12345");
        var anonymous = app.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/min/orders/public", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/min/orders/mine", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bos.GetAsync("/api/min/orders/mine", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/api/min/free", Ct)).StatusCode);
    }

    [Fact]
    public async Task SuperAdminOnly_minimal_endpointte_calisir()
    {
        await using var app = await StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("bos", "Bos12345");
        var bos = await app.LoginAsync("bos", "Bos12345");

        var denied = await bos.GetAsync("/api/min/admin", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Contains("superadmin_only", await denied.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/min/admin", Ct)).StatusCode);
    }

    [Fact]
    public async Task Yetki_degisikligi_minimal_endpointte_aninda_uygulanir()
    {
        await using var app = await StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var roleId = await admin.CreateRoleAsync("Rapor");
        await admin.CreateUserAsync("veli", "Veli1234", roleIds: new[] { roleId });
        var veli = await app.LoginAsync("veli", "Veli1234");

        Assert.Equal(HttpStatusCode.Forbidden, (await veli.GetAsync("/api/min/reports/daily", Ct)).StatusCode);
        await admin.SetRolePermissionsAsync(roleId, "Reports.Daily");
        Assert.Equal(HttpStatusCode.OK, (await veli.GetAsync("/api/min/reports/daily", Ct)).StatusCode);
    }
}
