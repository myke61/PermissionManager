using System.Net;
using System.Net.Http.Json;

using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class LoginModeTests
{
    [Fact]
    public async Task UserName_modunda_e_posta_ile_giris_yapilamaz()
    {
        await using var app = await TestApp.StartAsync(o => o.LoginWithUserName());
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        var byUserName = await app.LoginRawAsync(new { userName = "veli", password = "Veli1234" });
        var byEmailField = await app.LoginRawAsync(new { email = "veli@firma.com", password = "Veli1234" });
        var byEmailInUserName = await app.LoginRawAsync(new { userName = "veli@firma.com", password = "Veli1234" });

        Assert.Equal(HttpStatusCode.OK, byUserName.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, byEmailField.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, byEmailInUserName.StatusCode);
    }

    [Fact]
    public async Task Email_modunda_e_posta_ile_giris_yapilir_kullanici_adi_ile_yapilamaz()
    {
        await using var app = await TestApp.StartAsync(o =>
        {
            o.LoginWithEmail();
            o.UseAdmin("admin@firma.com", TestApp.AdminPassword);
        });
        var admin = await app.LoginAsync("admin@firma.com", TestApp.AdminPassword, useEmailField: true);
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        var byEmail = await app.LoginRawAsync(new { email = "veli@firma.com", password = "Veli1234" });
        var byUserName = await app.LoginRawAsync(new { userName = "veli", password = "Veli1234" });

        Assert.Equal(HttpStatusCode.OK, byEmail.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, byUserName.StatusCode);
    }

    [Fact]
    public async Task Email_modunda_e_postasiz_kullanici_olusturulamaz()
    {
        await using var app = await TestApp.StartAsync(o =>
        {
            o.LoginWithEmail();
            o.UseAdmin("admin@firma.com", TestApp.AdminPassword);
        });
        var admin = await app.LoginAsync("admin@firma.com", TestApp.AdminPassword, useEmailField: true);

        var response = await admin.CreateUserRawAsync("veli", "Veli1234", email: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Email_modunda_kullanici_adi_bos_birakilirsa_e_posta_kullanilir()
    {
        await using var app = await TestApp.StartAsync(o =>
        {
            o.LoginWithEmail();
            o.UseAdmin("admin@firma.com", TestApp.AdminPassword);
        });
        var admin = await app.LoginAsync("admin@firma.com", TestApp.AdminPassword, useEmailField: true);

        var id = await admin.CreateUserAsync(null, "Veli1234", email: "Veli@Firma.com");
        var user = await admin.GetFromJsonAsync<UserResult>($"/api/pm/users/{id}", Ct);

        Assert.Equal("veli@firma.com", user!.UserName);
        Assert.Equal("veli@firma.com", user.Email);
    }

    [Fact]
    public async Task Email_modunda_admin_bilgisi_e_postasiz_verilirse_uygulama_acilmaz()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => TestApp.StartAsync(o =>
        {
            o.LoginWithEmail();
            o.UseAdmin("admin", TestApp.AdminPassword);
        }));
    }

    [Fact]
    public async Task UserNameOrEmail_modunda_ikisiyle_de_giris_yapilir()
    {
        await using var app = await TestApp.StartAsync(o => o.LoginWithUserNameOrEmail());
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        var byUserName = await app.LoginRawAsync(new { userName = "veli", password = "Veli1234" });
        var byEmail = await app.LoginRawAsync(new { userName = "veli@firma.com", password = "Veli1234" });
        var byEmailUpperCase = await app.LoginRawAsync(new { email = "VELI@Firma.com", password = "Veli1234" });

        Assert.Equal(HttpStatusCode.OK, byUserName.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byEmail.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byEmailUpperCase.StatusCode);
    }

    [Fact]
    public async Task UserNameOrEmail_modunda_kullanici_adi_baskasinin_e_postasi_olamaz()
    {
        await using var app = await TestApp.StartAsync(o => o.LoginWithUserNameOrEmail());
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        var response = await admin.CreateUserRawAsync("veli@firma.com", "Baska1234");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Ayni_e_posta_iki_kullaniciya_verilemez_buyuk_kucuk_harf_farketmez()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        var response = await admin.CreateUserRawAsync("veli2", "Veli1234", email: "VELI@FIRMA.COM");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Gecersiz_e_posta_reddedilir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var response = await admin.CreateUserRawAsync("veli", "Veli1234", email: "bu-bir-eposta-degil");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

public sealed record UserResult(int Id, string UserName, string? Email, bool IsActive);
