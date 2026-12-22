using System.Net;
using System.Net.Http.Json;

using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class StartupTests
{
    [Fact]
    public async Task Ilk_acilista_UseAdmin_ile_verilen_admin_olusur()
    {
        await using var app = await TestApp.StartAsync(o => o.UseAdmin("yonetici", "Yonetici123"));

        var admin = await app.LoginAsync("yonetici", "Yonetici123");
        var me = await admin.GetFromJsonAsync<MeResult>("/api/pm/auth/me", Ct);

        Assert.True(me!.IsSuperAdmin);
    }

    [Fact]
    public async Task Admin_bilgisi_verilmezse_uygulama_aciklayici_hatayla_durur()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => TestApp.StartAsync(o =>
        {
            o.SeedAdmin.UserName = "";
            o.SeedAdmin.Password = "";
        }));

        Assert.Contains("UseAdmin", ex.Message);
    }

    [Fact]
    public async Task Kisa_admin_sifresi_reddedilir()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestApp.StartAsync(o => o.UseAdmin("admin", "123")));
    }

    [Fact]
    public async Task Restart_sonrasi_kullanicilar_roller_ve_izinler_korunur()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pm-restart-{Guid.NewGuid():N}.db");
        try
        {
            // 1. açılış: rol + kullanıcı oluştur
            await using (var first = await TestApp.StartAsync(databasePath: dbPath, keepDatabase: true))
            {
                var admin = await first.LoginAsAdminAsync();
                var roleId = await admin.CreateRoleAsync("Satış", "Products.GetAll");
                await admin.CreateUserAsync("ali", "Ali12345", roleIds: new[] { roleId });
            }

            // 2. açılış: aynı veritabanı, farklı admin bilgisiyle (kullanıcı olduğu için yok sayılmalı)
            await using var second = await TestApp.StartAsync(o => o.UseAdmin("baska", "Baska12345"), databasePath: dbPath);

            var ali = await second.LoginAsync("ali", "Ali12345");
            Assert.Equal(HttpStatusCode.OK, (await ali.GetAsync("/api/test/products", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await ali.DeleteAsync("/api/test/products/1", Ct)).StatusCode);

            var admin2 = await second.LoginAsAdminAsync();
            var users = await admin2.GetFromJsonAsync<List<UserResult>>("/api/pm/users", Ct);
            Assert.Equal(new[] { "admin", "ali" }, users!.Select(u => u.UserName).OrderBy(n => n).ToArray());

            var baska = await second.LoginRawAsync(new { userName = "baska", password = "Baska12345" });
            Assert.Equal(HttpStatusCode.Unauthorized, baska.StatusCode);
        }
        finally
        {
            TestApp.DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task Yonetim_ekrani_varsayilan_adreste_sunulur()
    {
        await using var app = await TestApp.StartAsync(o => o.LoginWithEmail().UseAdmin("admin@firma.com", TestApp.AdminPassword));

        var response = await app.CreateClient().GetAsync("/pm-admin", Ct);
        var html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("const API = \"/api/pm\"", html);
        Assert.Contains("const LOGIN_MODE = \"Email\"", html);
        Assert.DoesNotContain("__PM_", html);
        Assert.Contains("\"tr\":{", html.Replace(" ", "").Replace("\n", "").Replace("\r", ""));
        Assert.Contains("\"en\":{", html.Replace(" ", "").Replace("\n", "").Replace("\r", ""));
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Fact]
    public async Task Yonetim_ekrani_kapatilabilir_ve_adresi_degistirilebilir()
    {
        await using (var off = await TestApp.StartAsync(o => o.EnableAdminUi = false))
        {
            Assert.Equal(HttpStatusCode.NotFound, (await off.CreateClient().GetAsync("/pm-admin", Ct)).StatusCode);
        }

        await using var custom = await TestApp.StartAsync(o => o.AdminUiPath = "/yonetim");
        Assert.Equal(HttpStatusCode.OK, (await custom.CreateClient().GetAsync("/yonetim", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await custom.CreateClient().GetAsync("/pm-admin", Ct)).StatusCode);
    }
}
