using System.Net;
using System.Net.Http.Json;

using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class DiscoveryTests
{
    [Fact]
    public async Task Controller_methodlari_otomatik_olarak_izin_listesine_eklenir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var groups = await admin.GetFromJsonAsync<List<PermissionGroupResult>>("/api/pm/permissions", Ct);
        var keys = groups!.SelectMany(g => g.Actions).Select(a => a.Key).ToList();

        Assert.Contains("Products.GetAll", keys);
        Assert.Contains("Products.GetById", keys);
        Assert.Contains("Products.Delete", keys);

        var delete = groups!.SelectMany(g => g.Actions).Single(a => a.Key == "Products.Delete");
        Assert.Equal("DELETE", delete.HttpMethods);
        Assert.False(delete.IsStale);
    }

    [Fact]
    public async Task AllowAnonymous_ve_SkipPermissionCheck_izin_listesinde_gorunmez()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var groups = await admin.GetFromJsonAsync<List<PermissionGroupResult>>("/api/pm/permissions", Ct);
        var keys = groups!.SelectMany(g => g.Actions).Select(a => a.Key).ToList();

        Assert.DoesNotContain("Open.Public", keys);
        Assert.DoesNotContain("Open.AnyUser", keys);
        Assert.DoesNotContain("PmAuth.Login", keys);
        Assert.DoesNotContain("PmAuth.Me", keys);
    }

    [Fact]
    public async Task Yonetim_ve_SuperAdminOnly_endpointleri_izin_listesinde_gorunmez()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var groups = await admin.GetFromJsonAsync<List<PermissionGroupResult>>("/api/pm/permissions", Ct);
        var keys = groups!.SelectMany(g => g.Actions).Select(a => a.Key).ToList();

        Assert.DoesNotContain(keys, k => k.StartsWith("PmUsers.") || k.StartsWith("PmRoles.") || k.StartsWith("PmPermissions."));
        Assert.DoesNotContain("System.ResetCache", keys);
    }

    [Fact]
    public async Task Olmayan_izin_atanmaya_calisilirsa_400_doner()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var response = await admin.PostAsJsonAsync("/api/pm/roles",
            new { name = "Hatalı", permissionKeys = new[] { "Products.Yok" } }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
