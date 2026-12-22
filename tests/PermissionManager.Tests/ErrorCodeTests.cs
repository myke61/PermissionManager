using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

/// <summary>Hata cevapları, arayüzlerin kendi dillerine çevirebilmesi için sabit bir "code" taşır.</summary>
public class ErrorCodeTests
{
    private static async Task<(HttpStatusCode Status, string? Code, JsonElement Root)> ReadAsync(HttpResponseMessage response)
    {
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.Clone();
        var code = json.TryGetProperty("code", out var c) ? c.GetString() : null;
        return (response.StatusCode, code, json);
    }

    [Fact]
    public async Task Hatali_giris_invalid_credentials_kodu_doner()
    {
        await using var app = await TestApp.StartAsync();

        var (status, code, _) = await ReadAsync(await app.LoginRawAsync(new { userName = "admin", password = "yanlis" }));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("invalid_credentials", code);
    }

    [Fact]
    public async Task Kilitlenen_hesap_account_locked_kodu_ve_dakika_doner()
    {
        await using var app = await TestApp.StartAsync(o => o.UseLockout(maxFailedAttempts: 1, duration: TimeSpan.FromMinutes(5)));

        var (status, code, root) = await ReadAsync(await app.LoginRawAsync(new { userName = "admin", password = "yanlis" }));

        Assert.Equal(HttpStatusCode.TooManyRequests, status);
        Assert.Equal("account_locked", code);
        Assert.Equal(5, root.GetProperty("details")[0].GetInt32());
    }

    [Fact]
    public async Task Ayni_kullanici_adi_username_taken_kodu_doner()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");

        var (status, code, _) = await ReadAsync(await admin.CreateUserRawAsync("veli", "Veli1234"));

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("username_taken", code);
    }

    [Fact]
    public async Task Kisa_sifre_password_too_short_kodu_ve_min_uzunluk_doner()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var (status, code, root) = await ReadAsync(await admin.CreateUserRawAsync("veli", "123"));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("password_too_short", code);
        Assert.Equal(6, root.GetProperty("details")[0].GetInt32());
    }

    [Fact]
    public async Task SuperAdmin_rolu_atanamaz_kodu_doner()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var roles = await admin.GetFromJsonAsync<List<RoleResult>>("/api/pm/roles", Ct);
        var superAdminRoleId = roles!.Single(r => r.Name == "SuperAdmin").Id;

        var (_, code, _) = await ReadAsync(await admin.CreateUserRawAsync("veli", "Veli1234", roleIds: new[] { superAdminRoleId }));

        Assert.Equal("superadmin_role_not_assignable", code);
    }

    [Fact]
    public async Task Izni_olmayan_istek_forbidden_kodu_doner()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");
        var veli = await app.LoginAsync("veli", "Veli1234");

        var (status, code, _) = await ReadAsync(await veli.GetAsync("/api/test/products", Ct));
        var (adminStatus, adminCode, _) = await ReadAsync(await veli.GetAsync("/api/pm/users", Ct));

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("forbidden", code);
        Assert.Equal(HttpStatusCode.Forbidden, adminStatus);
        Assert.Equal("superadmin_only", adminCode);
    }
}
