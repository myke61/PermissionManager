using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public sealed record RoleResult(int Id, string Name);

public class AuthorizationTests
{
    [Fact]
    public async Task SuperAdmin_her_yere_erisir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/test/products", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/test/products/1", Ct)).StatusCode);
    }

    [Fact]
    public async Task Izni_olmayan_kullanici_403_ve_eksik_izin_adini_alir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");
        var veli = await app.LoginAsync("veli", "Veli1234");

        var response = await veli.GetAsync("/api/test/products", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("Products.GetAll", body.RootElement.GetProperty("permission").GetString());
    }

    [Fact]
    public async Task Rolden_gelen_izin_sadece_o_methoda_erisim_verir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var roleId = await admin.CreateRoleAsync("Satış", "Products.GetAll", "Products.GetById");
        await admin.CreateUserAsync("ali", "Ali12345", roleIds: new[] { roleId });
        var ali = await app.LoginAsync("ali", "Ali12345");

        Assert.Equal(HttpStatusCode.OK, (await ali.GetAsync("/api/test/products", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ali.GetAsync("/api/test/products/5", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ali.DeleteAsync("/api/test/products/5", Ct)).StatusCode);
    }

    [Fact]
    public async Task Birden_fazla_rolun_izinleri_birlesir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var satis = await admin.CreateRoleAsync("Satış", "Products.GetAll");
        var depo = await admin.CreateRoleAsync("Depo", "Products.Delete");
        await admin.CreateUserAsync("ayse", "Ayse1234", roleIds: new[] { satis, depo });
        var ayse = await app.LoginAsync("ayse", "Ayse1234");

        Assert.Equal(HttpStatusCode.OK, (await ayse.GetAsync("/api/test/products", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ayse.DeleteAsync("/api/test/products/1", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ayse.GetAsync("/api/test/products/1", Ct)).StatusCode);
    }

    [Fact]
    public async Task Kullaniciya_dogrudan_izin_verilemez_sadece_rol_uzerinden()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        // Oluştururken gönderilen izin alanı yok sayılır
        var create = await admin.PostAsJsonAsync("/api/pm/users",
            new { userName = "veli", password = "Veli1234", permissionKeys = new[] { "Products.GetAll" } }, Ct);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await create.Content.ReadFromJsonAsync<CreatedResult>(Ct))!.Id;

        var veli = await app.LoginAsync("veli", "Veli1234");
        Assert.Equal(HttpStatusCode.Forbidden, (await veli.GetAsync("/api/test/products", Ct)).StatusCode);

        // Doğrudan izin endpoint'i yok
        var setPermissions = await admin.PutAsJsonAsync($"/api/pm/users/{id}/permissions",
            new { permissionKeys = new[] { "Products.GetAll" } }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, setPermissions.StatusCode);
    }

    [Fact]
    public async Task Rolu_olmayan_kullanici_hicbir_yere_erisemez()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("bos", "Bos12345");
        var bos = await app.LoginAsync("bos", "Bos12345");

        Assert.Equal(HttpStatusCode.Forbidden, (await bos.GetAsync("/api/test/products", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bos.GetAsync("/api/test/open/any-user", Ct)).StatusCode);
    }

    [Theory]
    [InlineData(false)]   // Memory cache
    [InlineData(true)]    // Distributed cache (Redis ile aynı kod yolu)
    public async Task Yetki_degisikligi_yeniden_giris_gerektirmeden_aninda_uygulanir(bool distributedCache)
    {
        await using var app = await TestApp.StartAsync(
            configure: o => { if (distributedCache) o.UseDistributedCache(); },
            configureServices: s => { if (distributedCache) s.AddDistributedMemoryCache(); });

        var admin = await app.LoginAsAdminAsync();
        var roleId = await admin.CreateRoleAsync("Depo");
        await admin.CreateUserAsync("mehmet", "Mehmet123", roleIds: new[] { roleId });
        var mehmet = await app.LoginAsync("mehmet", "Mehmet123");

        // İzin yok → 403 (bu istek izin setini önbelleğe alır)
        Assert.Equal(HttpStatusCode.Forbidden, (await mehmet.GetAsync("/api/test/products", Ct)).StatusCode);

        // Role izin ver → aynı token ile hemen 200
        await admin.SetRolePermissionsAsync(roleId, "Products.GetAll");
        Assert.Equal(HttpStatusCode.OK, (await mehmet.GetAsync("/api/test/products", Ct)).StatusCode);

        // İzni geri al → hemen 403
        await admin.SetRolePermissionsAsync(roleId);
        Assert.Equal(HttpStatusCode.Forbidden, (await mehmet.GetAsync("/api/test/products", Ct)).StatusCode);
    }

    [Fact]
    public async Task Pasif_yapilan_kullanicinin_tokeni_hemen_reddedilir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var id = await admin.CreateUserWithPermissionsAsync("can", "Can12345", "Products.GetAll");
        var can = await app.LoginAsync("can", "Can12345");
        Assert.Equal(HttpStatusCode.OK, (await can.GetAsync("/api/test/products", Ct)).StatusCode);

        var deactivate = await admin.PutAsJsonAsync($"/api/pm/users/{id}", new { email = (string?)null, isActive = false }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await can.GetAsync("/api/test/products", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.LoginRawAsync(new { userName = "can", password = "Can12345" })).StatusCode);
    }

    [Fact]
    public async Task Silinen_kullanicinin_tokeni_hemen_reddedilir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var id = await admin.CreateUserWithPermissionsAsync("ece", "Ece12345", "Products.GetAll");
        var ece = await app.LoginAsync("ece", "Ece12345");

        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/pm/users/{id}", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await ece.GetAsync("/api/test/products", Ct)).StatusCode);
    }

    [Fact]
    public async Task Yonetim_API_sine_sadece_SuperAdmin_erisir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var roleId = await admin.CreateRoleAsync("Her şey", "Products.GetAll", "Products.GetById", "Products.Delete");
        await admin.CreateUserAsync("mudur", "Mudur1234", roleIds: new[] { roleId });
        var mudur = await app.LoginAsync("mudur", "Mudur1234");

        Assert.Equal(HttpStatusCode.Forbidden, (await mudur.GetAsync("/api/pm/users", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mudur.GetAsync("/api/pm/roles", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mudur.GetAsync("/api/pm/permissions", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await mudur.CreateUserRawAsync("yeni", "Yeni12345")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await mudur.PostAsJsonAsync("/api/pm/roles", new { name = "Yeni" }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Yonetim_izinleri_kimseye_verilemez()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var response = await admin.PostAsJsonAsync("/api/pm/roles",
            new { name = "İK", permissionKeys = new[] { "PmUsers.GetAll" } }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SuperAdminOnly_kendi_controllerlarimizda_da_calisir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserWithPermissionsAsync("veli", "Veli1234", "Products.GetAll");
        var veli = await app.LoginAsync("veli", "Veli1234");

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync("/api/test/system/reset-cache", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await veli.PostAsync("/api/test/system/reset-cache", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task SuperAdmin_yeni_kullaniciyi_SuperAdmin_yapamaz()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var roles = await admin.GetFromJsonAsync<List<RoleResult>>("/api/pm/roles", Ct);
        var superAdminRoleId = roles!.Single(r => r.Name == "SuperAdmin").Id;

        // Oluştururken
        var create = await admin.CreateUserRawAsync("ikinci", "Ikinci123", roleIds: new[] { superAdminRoleId });
        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);

        // Sonradan rol atayarak
        var id = await admin.CreateUserAsync("ikinci", "Ikinci123");
        var setRoles = await admin.PutAsJsonAsync($"/api/pm/users/{id}/roles", new { roleIds = new[] { superAdminRoleId } }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, setRoles.StatusCode);

        var ikinci = await app.LoginAsync("ikinci", "Ikinci123");
        var me = await ikinci.GetFromJsonAsync<MeResult>("/api/pm/auth/me", Ct);
        Assert.False(me!.IsSuperAdmin);
    }

    [Fact]
    public async Task SuperAdmin_kendi_SuperAdmin_rolunu_kaldiramaz()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var me = await admin.GetFromJsonAsync<MeResult>("/api/pm/auth/me", Ct);

        var response = await admin.PutAsJsonAsync($"/api/pm/users/{me!.Id}/roles", new { roleIds = Array.Empty<int>() }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Admin_kendi_hesabini_silemez()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var me = await admin.GetFromJsonAsync<MeResult>("/api/pm/auth/me", Ct);

        var response = await admin.DeleteAsync($"/api/pm/users/{me!.Id}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Me_endpointi_kullanicinin_rol_ve_izinlerini_doner()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var satis = await admin.CreateRoleAsync("Satış", "Products.GetAll");
        var depo = await admin.CreateRoleAsync("Depo", "Products.Delete");
        await admin.CreateUserAsync("zeynep", "Zeynep12", roleIds: new[] { satis, depo });
        var zeynep = await app.LoginAsync("zeynep", "Zeynep12");

        var me = await zeynep.GetFromJsonAsync<MeResult>("/api/pm/auth/me", Ct);

        Assert.False(me!.IsSuperAdmin);
        Assert.Equal(new[] { "Depo", "Satış" }, me.Roles.OrderBy(r => r, StringComparer.Ordinal).ToArray());
        Assert.Equal(new[] { "Products.Delete", "Products.GetAll" }, me.Permissions);
    }
}
