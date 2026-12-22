using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class RefreshTokenTests
{
    private static async Task<LoginResult> LoginAsync(TestApp app, string userName, string password)
    {
        var response = await app.LoginRawAsync(new { userName, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LoginResult>(Ct))!;
    }

    private static Task<HttpResponseMessage> RefreshAsync(TestApp app, string? refreshToken) =>
        app.CreateClient().PostAsJsonAsync("/api/pm/auth/refresh", new { refreshToken }, Ct);

    [Fact]
    public async Task Login_refresh_token_doner()
    {
        await using var app = await TestApp.StartAsync();

        var login = await LoginAsync(app, TestApp.AdminUserName, TestApp.AdminPassword);

        Assert.False(string.IsNullOrEmpty(login.RefreshToken));
        Assert.True(login.RefreshTokenExpiresAt > login.ExpiresAt);
    }

    [Fact]
    public async Task Refresh_yeni_tokenlar_verir_ve_yeni_access_token_calisir()
    {
        await using var app = await TestApp.StartAsync();
        var login = await LoginAsync(app, TestApp.AdminUserName, TestApp.AdminPassword);

        var response = await RefreshAsync(app, login.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var refreshed = (await response.Content.ReadFromJsonAsync<LoginResult>(Ct))!;

        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);

        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/test/products", Ct)).StatusCode);
    }

    [Fact]
    public async Task Kullanilmis_refresh_token_tekrar_denenirse_tum_oturumlar_kapanir()
    {
        await using var app = await TestApp.StartAsync();
        var login = await LoginAsync(app, TestApp.AdminUserName, TestApp.AdminPassword);

        var first = await (await RefreshAsync(app, login.RefreshToken)).Content.ReadFromJsonAsync<LoginResult>(Ct);

        // Eski token tekrar kullanılıyor (çalınmış olabilir) → reddedilir
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(app, login.RefreshToken)).StatusCode);

        // ...ve güvenlik için yeni verilen token da iptal edilmiş olur
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(app, first!.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_refresh_tokeni_iptal_eder()
    {
        await using var app = await TestApp.StartAsync();
        var login = await LoginAsync(app, TestApp.AdminUserName, TestApp.AdminPassword);

        var logout = await app.CreateClient().PostAsJsonAsync("/api/pm/auth/logout", new { refreshToken = login.RefreshToken }, Ct);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(app, login.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Gecersiz_refresh_token_401_doner()
    {
        await using var app = await TestApp.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(app, "uydurma-token")).StatusCode);
    }

    [Fact]
    public async Task Sifre_degisince_tum_refresh_tokenlar_iptal_olur()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var id = await admin.CreateUserAsync("veli", "Veli1234");
        var login = await LoginAsync(app, "veli", "Veli1234");

        var change = await admin.PutAsJsonAsync($"/api/pm/users/{id}/password", new { newPassword = "YeniSifre1" }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(app, login.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Pasif_kullanici_refresh_yapamaz()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var id = await admin.CreateUserAsync("veli", "Veli1234");
        var login = await LoginAsync(app, "veli", "Veli1234");

        await admin.PutAsJsonAsync($"/api/pm/users/{id}", new { email = (string?)null, isActive = false }, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(app, login.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_token_kapatilabilir()
    {
        await using var app = await TestApp.StartAsync(o => o.Jwt.EnableRefreshTokens = false);

        var login = await LoginAsync(app, TestApp.AdminUserName, TestApp.AdminPassword);

        Assert.Null(login.RefreshToken);
        Assert.Equal(HttpStatusCode.NotFound, (await RefreshAsync(app, "herhangi")).StatusCode);
    }
}
