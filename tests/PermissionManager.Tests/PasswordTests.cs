using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PermissionManager.Services;
using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class PasswordPolicyTests
{
    private static async Task<string?> CodeOf(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        if (string.IsNullOrEmpty(body)) return null;
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.TryGetProperty("code", out var c) ? c.GetString() : null;
    }

    [Fact]
    public async Task Sifre_kurallari_uygulanir()
    {
        await using var app = await TestApp.StartAsync(o => o.UsePasswordPolicy(
            minLength: 8, requireUppercase: true, requireDigit: true, requireNonAlphanumeric: true));
        var admin = await app.LoginAsAdminAsync();

        Assert.Equal("password_too_short", await CodeOf(await admin.CreateUserRawAsync("u1", "Ab1!")));
        Assert.Equal("password_requires_uppercase", await CodeOf(await admin.CreateUserRawAsync("u2", "uzunsifre1!")));
        Assert.Equal("password_requires_digit", await CodeOf(await admin.CreateUserRawAsync("u3", "Uzunsifre!!")));
        Assert.Equal("password_requires_symbol", await CodeOf(await admin.CreateUserRawAsync("u4", "Uzunsifre12")));
        Assert.Equal(HttpStatusCode.Created, (await admin.CreateUserRawAsync("u5", "Uzunsifre1!")).StatusCode);
    }

    [Fact]
    public async Task UseAdmin_sifresi_kurallara_uymazsa_uygulama_acilmaz()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => TestApp.StartAsync(o =>
        {
            o.UsePasswordPolicy(minLength: 8, requireDigit: true);
            o.UseAdmin("admin", "SadeceHarf");
        }));

        Assert.Contains("digit", ex.Message);
    }
}

public class ChangeOwnPasswordTests
{
    private static Task<HttpResponseMessage> Change(HttpClient client, string current, string next) =>
        client.PostAsJsonAsync("/api/pm/auth/change-password", new { currentPassword = current, newPassword = next }, Ct);

    [Fact]
    public async Task Mevcut_sifre_yanlissa_400_doner()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var response = await Change(admin, "yanlis", "YeniSifre1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("current_password_invalid", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Sifre_degisir_yeni_tokenlar_doner_eski_oturumlar_kapanir()
    {
        await using var app = await TestApp.StartAsync();
        var oldLogin = await (await app.LoginRawAsync(new { userName = "admin", password = TestApp.AdminPassword }))
            .Content.ReadFromJsonAsync<LoginResult>(Ct);
        var admin = await app.LoginAsAdminAsync();

        var response = await Change(admin, TestApp.AdminPassword, "YeniSifre1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fresh = await response.Content.ReadFromJsonAsync<LoginResult>(Ct);
        Assert.False(string.IsNullOrEmpty(fresh!.RefreshToken));

        // Başka cihazdaki eski refresh token artık geçersiz
        var oldRefresh = await app.CreateClient().PostAsJsonAsync("/api/pm/auth/refresh", new { refreshToken = oldLogin!.RefreshToken }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, oldRefresh.StatusCode);

        // Yeni şifre çalışır, eskisi çalışmaz
        Assert.Equal(HttpStatusCode.OK, (await app.LoginRawAsync(new { userName = "admin", password = "YeniSifre1" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.LoginRawAsync(new { userName = "admin", password = TestApp.AdminPassword })).StatusCode);
    }

    [Fact]
    public async Task Yeni_sifre_kurallara_uymalidir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var response = await Change(admin, TestApp.AdminPassword, "123");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("password_too_short", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Rolu_olmayan_kullanici_da_kendi_sifresini_degistirebilir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");
        var veli = await app.LoginAsync("veli", "Veli1234");

        Assert.Equal(HttpStatusCode.OK, (await Change(veli, "Veli1234", "YeniVeli1")).StatusCode);
    }
}

public class ForgotPasswordTests
{
    private static async Task<(TestApp App, FakeEmailSender Mail)> StartWithMailAsync(Action<PermissionManager.Options.PermissionManagerOptions>? configure = null)
    {
        var mail = new FakeEmailSender();
        var app = await TestApp.StartAsync(configure, s => s.AddSingleton<IPmEmailSender>(mail));
        return (app, mail);
    }

    private static Task<HttpResponseMessage> Forgot(TestApp app, string userName, string? language = null) =>
        app.CreateClient().PostAsJsonAsync("/api/pm/auth/forgot-password", new { userName, language }, Ct);

    private static Task<HttpResponseMessage> Reset(TestApp app, string token, string newPassword) =>
        app.CreateClient().PostAsJsonAsync("/api/pm/auth/reset-password", new { token, newPassword }, Ct);

    [Fact]
    public async Task E_posta_gonderici_yoksa_sifre_sifirlama_kapalidir()
    {
        await using var app = await TestApp.StartAsync();

        var response = await Forgot(app, "admin");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("password_reset_disabled", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Bastan_sona_sifre_sifirlama()
    {
        var (app, mail) = await StartWithMailAsync();
        await using var _ = app;
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        Assert.Equal(HttpStatusCode.NoContent, (await Forgot(app, "veli")).StatusCode);

        var message = Assert.Single(mail.Messages);
        Assert.Equal("veli@firma.com", message.To);
        Assert.Contains("/pm-admin?reset=", FakeEmailSender.ExtractLink(message));
        var token = FakeEmailSender.ExtractToken(message);

        Assert.Equal(HttpStatusCode.NoContent, (await Reset(app, token, "YeniVeli1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.LoginRawAsync(new { userName = "veli", password = "YeniVeli1" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.LoginRawAsync(new { userName = "veli", password = "Veli1234" })).StatusCode);

        // Bağlantı tek kullanımlık
        var again = await Reset(app, token, "BaskaSifre1");
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("reset_token_invalid", await again.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Olmayan_ya_da_e_postasiz_kullanici_icin_de_204_doner_ama_e_posta_gitmez()
    {
        var (app, mail) = await StartWithMailAsync();
        await using var _ = app;
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("epostasiz", "Veli1234");

        Assert.Equal(HttpStatusCode.NoContent, (await Forgot(app, "kimse")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Forgot(app, "epostasiz")).StatusCode);
        Assert.Empty(mail.Messages);
    }

    [Fact]
    public async Task E_posta_istenen_dilde_gonderilir()
    {
        var (app, mail) = await StartWithMailAsync();
        await using var _ = app;
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        await Forgot(app, "veli", "tr");

        Assert.Contains("Şifre sıfırlama", Assert.Single(mail.Messages).Subject);
    }

    [Fact]
    public async Task Ozel_ResetUrl_verilirse_baglanti_oraya_gider()
    {
        var (app, mail) = await StartWithMailAsync(o => o.UsePasswordReset("https://app.test/reset-password"));
        await using var _ = app;
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        await Forgot(app, "veli");

        Assert.StartsWith("https://app.test/reset-password?token=", FakeEmailSender.ExtractLink(Assert.Single(mail.Messages)));
    }

    [Fact]
    public async Task Suresi_dolan_baglanti_reddedilir()
    {
        var (app, mail) = await StartWithMailAsync(o => o.UsePasswordReset(tokenLifetime: TimeSpan.FromSeconds(1)));
        await using var _ = app;
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");
        await Forgot(app, "veli");
        var token = FakeEmailSender.ExtractToken(Assert.Single(mail.Messages));

        await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, (await Reset(app, token, "YeniVeli1")).StatusCode);
    }

    [Fact]
    public async Task Ayni_kullaniciya_dakikada_bir_e_posta_gider()
    {
        var (app, mail) = await StartWithMailAsync();
        await using var _ = app;
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        await Forgot(app, "veli");
        await Forgot(app, "veli");
        await Forgot(app, "veli");

        Assert.Single(mail.Messages);
    }

    [Fact]
    public async Task Sifirlama_kilidi_kaldirir()
    {
        var (app, mail) = await StartWithMailAsync(o => o.UseLockout(maxFailedAttempts: 1));
        await using var _ = app;
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await app.LoginRawAsync(new { userName = "veli", password = "yanlis" })).StatusCode);

        await Forgot(app, "veli");
        await Reset(app, FakeEmailSender.ExtractToken(Assert.Single(mail.Messages)), "YeniVeli1");

        Assert.Equal(HttpStatusCode.OK, (await app.LoginRawAsync(new { userName = "veli", password = "YeniVeli1" })).StatusCode);
    }

    [Fact]
    public async Task Yonetim_ekrani_sifremi_unuttum_ozelligini_bilir()
    {
        var (app, _) = await StartWithMailAsync();
        await using var __ = app;
        await using var without = await TestApp.StartAsync();

        var withHtml = await app.CreateClient().GetStringAsync("/pm-admin", Ct);
        var withoutHtml = await without.CreateClient().GetStringAsync("/pm-admin", Ct);

        Assert.Contains("\"passwordReset\":true", withHtml);
        Assert.Contains("\"passwordReset\":false", withoutHtml);
    }
}
