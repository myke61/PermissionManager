using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using PermissionManager.Services;
using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public sealed record AuditItemResult(long Id, DateTime Timestamp, string Action, int? ActorUserId, string? ActorUserName,
    string? TargetType, string? TargetId, string? TargetName, string? Details, string? IpAddress);
public sealed record AuditPageResult(int Total, List<AuditItemResult> Items);

public class AuditLogTests
{
    private static async Task<AuditPageResult> GetAuditAsync(HttpClient admin, string? action = null) =>
        (await admin.GetFromJsonAsync<AuditPageResult>("/api/pm/audit?take=200" + (action is null ? "" : "&action=" + action), Ct))!;

    [Fact]
    public async Task Onemli_islemler_kaydedilir()
    {
        await using var app = await TestApp.StartAsync();
        await app.LoginRawAsync(new { userName = "admin", password = "yanlis" });
        var admin = await app.LoginAsAdminAsync();

        var roleId = await admin.CreateRoleAsync("Satış", "Products.GetAll");
        var userId = await admin.CreateUserAsync("veli", "Veli1234");
        await admin.PutAsJsonAsync($"/api/pm/users/{userId}/roles", new { roleIds = new[] { roleId } }, Ct);
        await admin.SetRolePermissionsAsync(roleId, "Products.GetAll", "Products.Delete");
        await admin.DeleteAsync($"/api/pm/users/{userId}", Ct);

        var actions = (await GetAuditAsync(admin)).Items.Select(i => i.Action).ToList();

        Assert.Contains("login_failed", actions);
        Assert.Contains("login_succeeded", actions);
        Assert.Contains("role_created", actions);
        Assert.Contains("user_created", actions);
        Assert.Contains("user_roles_changed", actions);
        Assert.Contains("role_permissions_changed", actions);
        Assert.Contains("user_deleted", actions);
    }

    [Fact]
    public async Task Kim_ve_ne_degisti_kaydedilir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var roleId = await admin.CreateRoleAsync("Depo");
        var userId = await admin.CreateUserAsync("ayse", "Ayse1234");

        await admin.PutAsJsonAsync($"/api/pm/users/{userId}/roles", new { roleIds = new[] { roleId } }, Ct);

        var entry = (await GetAuditAsync(admin, "user_roles_changed")).Items.Single();
        Assert.Equal("admin", entry.ActorUserName);
        Assert.Equal("ayse", entry.TargetName);
        Assert.Contains("Depo", entry.Details);
    }

    [Fact]
    public async Task Islem_filtresi_calisir_ve_en_yeni_once_gelir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateRoleAsync("A");
        await admin.CreateRoleAsync("B");

        var page = await GetAuditAsync(admin, "role_created");

        Assert.Equal(2, page.Total);
        Assert.Equal(new[] { "B", "A" }, page.Items.Select(i => i.TargetName).ToArray());
    }

    [Fact]
    public async Task Denetim_kaydini_sadece_SuperAdmin_gorur()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");
        var veli = await app.LoginAsync("veli", "Veli1234");

        Assert.Equal(HttpStatusCode.Forbidden, (await veli.GetAsync("/api/pm/audit", Ct)).StatusCode);
    }

    [Fact]
    public async Task Denetim_kaydi_kapatilabilir()
    {
        await using var app = await TestApp.StartAsync(o => o.DisableAuditLog());
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateRoleAsync("A");

        Assert.Equal(0, (await GetAuditAsync(admin)).Total);
    }

    [Fact]
    public async Task Uygulama_kendi_olaylarini_da_yazabilir()
    {
        await using var app = await TestApp.StartAsync();
        using (var scope = app.Services.CreateScope())
        {
            var audit = scope.ServiceProvider.GetRequiredService<IPmAuditLog>();
            await audit.WriteAsync("order_cancelled", "order", "42", "Sipariş #42", new { reason = "test" }, ct: Ct);
        }
        var admin = await app.LoginAsAdminAsync();

        var entry = (await GetAuditAsync(admin, "order_cancelled")).Items.Single();

        Assert.Equal("Sipariş #42", entry.TargetName);
    }
}
