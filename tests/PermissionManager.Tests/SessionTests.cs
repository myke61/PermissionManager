using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

internal static class AuthHelpers
{
    public static HttpClient WithToken(this TestApp app, string accessToken)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public static async Task<JsonDocument> LoginJsonAsync(this TestApp app, string userName, string password, string? userAgent = null)
    {
        var client = app.CreateClient();
        if (userAgent is not null) client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
        var response = await client.PostAsJsonAsync("/api/pm/auth/login", new { userName, password }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    public static async Task<LoginResult> LoginTokensAsync(this TestApp app, string userName, string password, string? userAgent = null)
    {
        using var doc = await app.LoginJsonAsync(userName, password, userAgent);
        return doc.Deserialize<LoginResult>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    public static async Task<HttpResponseMessage> RefreshAsync(this TestApp app, string refreshToken) =>
        await app.CreateClient().PostAsJsonAsync("/api/pm/auth/refresh", new { refreshToken }, Ct);
}

public class SessionTests
{
    private static async Task<List<JsonElement>> SessionsAsync(HttpClient client, string path = "/api/pm/auth/sessions")
    {
        using var doc = JsonDocument.Parse(await client.GetStringAsync(path, Ct));
        return doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
    }

    [Fact]
    public async Task Oturumlar_listelenir_cihaz_adi_ve_bu_cihaz_isaretlenir()
    {
        await using var app = await TestApp.StartAsync();
        var mac = await app.LoginTokensAsync(TestApp.AdminUserName, TestApp.AdminPassword,
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_0) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        await app.LoginTokensAsync(TestApp.AdminUserName, TestApp.AdminPassword, "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0) Version/18.0 Mobile Safari/604.1");

        var sessions = await SessionsAsync(app.WithToken(mac.AccessToken));
        Assert.Equal(2, sessions.Count);
        var current = Assert.Single(sessions, s => s.GetProperty("isCurrent").GetBoolean());
        Assert.Equal("Chrome · macOS", current.GetProperty("deviceName").GetString());
        Assert.Contains(sessions, s => s.GetProperty("deviceName").GetString() == "Safari · iPhone");
    }

    [Fact]
    public async Task Kapatilan_oturumun_tokenlari_hemen_gecersiz_olur()
    {
        await using var app = await TestApp.StartAsync();
        var a = await app.LoginTokensAsync(TestApp.AdminUserName, TestApp.AdminPassword);
        var b = await app.LoginTokensAsync(TestApp.AdminUserName, TestApp.AdminPassword);
        var clientA = app.WithToken(a.AccessToken);
        var clientB = app.WithToken(b.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await clientB.GetAsync("/api/pm/auth/me", Ct)).StatusCode);

        var other = (await SessionsAsync(clientA)).Single(s => !s.GetProperty("isCurrent").GetBoolean()).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await clientA.DeleteAsync($"/api/pm/auth/sessions/{other}", Ct)).StatusCode);

        // B'nin access token'ı süresi dolmadan reddedilir, refresh de çalışmaz
        Assert.Equal(HttpStatusCode.Unauthorized, (await clientB.GetAsync("/api/pm/auth/me", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.RefreshAsync(b.RefreshToken!)).StatusCode);

        // A etkilenmez
        Assert.Equal(HttpStatusCode.OK, (await clientA.GetAsync("/api/pm/auth/me", Ct)).StatusCode);
        Assert.Single(await SessionsAsync(clientA));
    }

    [Fact]
    public async Task Refresh_ayni_oturumu_surdurur_cikis_oturumu_kapatir()
    {
        await using var app = await TestApp.StartAsync();
        var first = await app.LoginTokensAsync(TestApp.AdminUserName, TestApp.AdminPassword);
        var before = (await SessionsAsync(app.WithToken(first.AccessToken))).Single().GetProperty("id").GetString();

        var refreshed = (await (await app.RefreshAsync(first.RefreshToken!)).Content.ReadFromJsonAsync<LoginResult>(Ct))!;
        var after = await SessionsAsync(app.WithToken(refreshed.AccessToken));
        Assert.Equal(before, Assert.Single(after).GetProperty("id").GetString());
        Assert.True(after[0].GetProperty("isCurrent").GetBoolean());

        var other = await app.LoginTokensAsync(TestApp.AdminUserName, TestApp.AdminPassword);
        Assert.Equal(2, (await SessionsAsync(app.WithToken(other.AccessToken))).Count);

        await app.CreateClient().PostAsJsonAsync("/api/pm/auth/logout", new { refreshToken = refreshed.RefreshToken }, Ct);
        Assert.Single(await SessionsAsync(app.WithToken(other.AccessToken)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.WithToken(refreshed.AccessToken).GetAsync("/api/pm/auth/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task Diger_oturumlari_kapat_ve_sifre_degisimi()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");
        var s1 = await app.LoginTokensAsync("veli", "Veli1234");
        var s2 = await app.LoginTokensAsync("veli", "Veli1234");
        var s3 = await app.LoginTokensAsync("veli", "Veli1234");

        using (var r = JsonDocument.Parse(await (await app.WithToken(s1.AccessToken).PostAsync("/api/pm/auth/sessions/revoke-others", null, Ct)).Content.ReadAsStringAsync(Ct)))
            Assert.Equal(2, r.RootElement.GetProperty("revoked").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.WithToken(s2.AccessToken).GetAsync("/api/pm/auth/me", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.WithToken(s3.AccessToken).GetAsync("/api/pm/auth/me", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.WithToken(s1.AccessToken).GetAsync("/api/pm/auth/me", Ct)).StatusCode);

        // Şifre değişimi: diğer oturum kapanır, bu oturum yeni token'larla sürer
        var s4 = await app.LoginTokensAsync("veli", "Veli1234");
        var change = await app.WithToken(s1.AccessToken).PostAsJsonAsync("/api/pm/auth/change-password",
            new { currentPassword = "Veli1234", newPassword = "Yeni12345" }, Ct);
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        var renewed = (await change.Content.ReadFromJsonAsync<LoginResult>(Ct))!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.WithToken(s4.AccessToken).GetAsync("/api/pm/auth/me", Ct)).StatusCode);
        var remaining = await SessionsAsync(app.WithToken(renewed.AccessToken));
        Assert.True(Assert.Single(remaining).GetProperty("isCurrent").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await app.RefreshAsync(renewed.RefreshToken!)).StatusCode);
    }

    [Fact]
    public async Task SuperAdmin_kullanicinin_oturumlarini_gorup_kapatabilir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var id = await admin.CreateUserAsync("veli", "Veli1234");
        var v1 = await app.LoginTokensAsync("veli", "Veli1234");
        var v2 = await app.LoginTokensAsync("veli", "Veli1234");

        var list = await SessionsAsync(admin, $"/api/pm/users/{id}/sessions");
        Assert.Equal(2, list.Count);

        var one = list[0].GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/pm/users/{id}/sessions/{one}", Ct)).StatusCode);
        Assert.Single(await SessionsAsync(admin, $"/api/pm/users/{id}/sessions"));

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/pm/users/{id}/sessions", Ct)).StatusCode);
        Assert.Empty(await SessionsAsync(admin, $"/api/pm/users/{id}/sessions"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.WithToken(v1.AccessToken).GetAsync("/api/pm/auth/me", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.WithToken(v2.AccessToken).GetAsync("/api/pm/auth/me", Ct)).StatusCode);
    }
}
