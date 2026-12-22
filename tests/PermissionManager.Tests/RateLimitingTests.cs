using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class RateLimitingTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private static void MapEndpoints(WebApplication app)
    {
        app.MapGet("/api/rl/free", () => "ok");
        app.MapGet("/health", () => "healthy");
        app.MapGet("/api/rl/reports", () => "rapor").RequireRateLimiting("reports");
    }

    private static Task<TestApp> StartAsync(Action<PermissionManager.RateLimiting.RateLimitingOptions> configure) =>
        TestApp.StartAsync(o => o.UseRateLimiting(configure), mapEndpoints: MapEndpoints);

    [Fact]
    public async Task Genel_sinir_asilinca_429_ve_retry_after_doner()
    {
        await using var app = await StartAsync(r => r.GlobalLimit(3, Minute).DisableAuthLimit());
        var client = app.CreateClient();

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/rl/free", Ct)).StatusCode);

        var rejected = await client.GetAsync("/api/rl/free", Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.True(rejected.Headers.RetryAfter is not null);

        using var body = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync(Ct));
        Assert.Equal("rate_limited", body.RootElement.GetProperty("code").GetString());
        Assert.True(body.RootElement.GetProperty("retryAfterSeconds").GetInt32() >= 1);
    }

    [Fact]
    public async Task Sinir_kullanici_basina_sayilir()
    {
        await using var app = await StartAsync(r => r.GlobalLimit(5, Minute).DisableAuthLimit());
        var admin = await app.LoginAsAdminAsync();                       // 1 istek (girişsiz → IP sayacı)
        await admin.CreateUserAsync("veli", "Veli1234");                 // admin: 1
        var veli = await app.LoginAsync("veli", "Veli1234");             // IP sayacı: 2

        for (var i = 0; i < 4; i++)                                      // veli: 1..4
            Assert.Equal(HttpStatusCode.OK, (await veli.GetAsync("/api/rl/free", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await veli.GetAsync("/api/rl/free", Ct)).StatusCode);       // veli: 5
        Assert.Equal(HttpStatusCode.TooManyRequests, (await veli.GetAsync("/api/rl/free", Ct)).StatusCode);

        // Başka kullanıcının sayacı ayrı
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/rl/free", Ct)).StatusCode);
    }

    [Fact]
    public async Task Giris_endpointleri_ayri_ve_siki_sinirlanir()
    {
        await using var app = await StartAsync(r => r.DisableGlobalLimit().AuthLimit(2, Minute));

        var first = await app.LoginRawAsync(new { userName = "yok", password = "yanlis1" });
        var second = await app.LoginRawAsync(new { userName = "yok", password = "yanlis2" });
        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);

        // Doğru şifre bile olsa sınır dolduysa 429
        var third = await app.LoginRawAsync(new { userName = TestApp.AdminUserName, password = TestApp.AdminPassword });
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);

        // Giriş sınırı diğer endpoint'leri etkilemez
        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync("/api/rl/free", Ct)).StatusCode);
    }

    [Fact]
    public async Task Adlandirilmis_kural_minimal_endpointte_calisir()
    {
        await using var app = await StartAsync(r => r.DisableGlobalLimit().DisableAuthLimit().AddPolicy("reports", 2, Minute));
        var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/rl/reports", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/rl/reports", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/rl/reports", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/rl/free", Ct)).StatusCode);
    }

    [Fact]
    public async Task Haric_tutulan_yollar_sinirlanmaz()
    {
        await using var app = await StartAsync(r => r.GlobalLimit(1, Minute).DisableAuthLimit().Exclude("/health"));
        var client = app.CreateClient();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/rl/free", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/rl/free", Ct)).StatusCode);
    }

    [Fact]
    public async Task Kapaliyken_hicbir_sinir_uygulanmaz()
    {
        await using var app = await TestApp.StartAsync(mapEndpoints: MapEndpoints);
        var client = app.CreateClient();

        for (var i = 0; i < 15; i++)
        {
            var login = await app.LoginRawAsync(new { userName = "yok" + i, password = "yanlis" });
            Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        }
        for (var i = 0; i < 150; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/rl/free", Ct)).StatusCode);
    }

    [Fact]
    public async Task Gecersiz_ayar_baslangicta_hata_verir()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var app = await TestApp.StartAsync(o => o.UseRateLimiting(r => r.GlobalLimit(0, Minute)));
        });
    }
}
