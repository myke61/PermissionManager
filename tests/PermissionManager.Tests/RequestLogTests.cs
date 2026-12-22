using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PermissionManager.RequestLogs;
using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public sealed record ReqSummary(long Id, DateTime Timestamp, string Method, string Path, string? QueryString, int StatusCode,
    int DurationMs, string? Endpoint, string? IpAddress, int? UserId, string? UserName, bool HasError);
public sealed record ReqPage(int Total, List<ReqSummary> Items);
public sealed record ReqDetail(long Id, string Method, string Path, string? QueryString, int StatusCode, string? Endpoint,
    string? UserName, string? RequestHeaders, string? RequestBody, string? ResponseBody, string? Exception, string? IpAddress);

/// <summary>Kayıtları bellekte toplayan sink (Elastic vb. yerine).</summary>
public sealed class CollectingSink : IPmRequestLogSink
{
    public ConcurrentQueue<PmRequestLog> Entries { get; } = new();

    public Task WriteAsync(IReadOnlyList<PmRequestLog> batch, CancellationToken ct)
    {
        foreach (var e in batch) Entries.Enqueue(e);
        return Task.CompletedTask;
    }
}

public class RequestLogTests
{
    private static Task<TestApp> StartAsync(Action<RequestLoggingOptions>? configure = null, Action<IServiceCollection>? services = null) =>
        TestApp.StartAsync(o => o.UseRequestLogging(log =>
        {
            log.FlushInterval = TimeSpan.FromMilliseconds(50);
            configure?.Invoke(log);
        }), services);

    /// <summary>Kayıtlar arka planda yazıldığı için koşul sağlanana kadar bekler.</summary>
    private static async Task<List<ReqSummary>> WaitForAsync(HttpClient admin, Func<List<ReqSummary>, bool> until, string query = "")
    {
        List<ReqSummary> items = new();
        for (var i = 0; i < 100; i++)
        {
            items = (await admin.GetFromJsonAsync<ReqPage>("/api/pm/request-logs?take=200" + query, Ct))!.Items;
            if (until(items)) return items;
            await Task.Delay(50, Ct);
        }
        Assert.Fail("Beklenen istek kaydı oluşmadı. Mevcut: " + string.Join(", ", items.Select(x => $"{x.Method} {x.Path} {x.StatusCode}")));
        return items;
    }

    private static async Task<ReqDetail> DetailAsync(HttpClient admin, long id) =>
        (await admin.GetFromJsonAsync<ReqDetail>($"/api/pm/request-logs/{id}", Ct))!;

    [Fact]
    public async Task Istek_kaydi_varsayilan_olarak_kapalidir()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var response = await admin.GetAsync("/api/pm/request-logs", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("request_logs_disabled", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Login_kaydedilir_sifre_ve_tokenlar_maskelenir()
    {
        await using var app = await StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var items = await WaitForAsync(admin, l => l.Any(x => x.Path == "/api/pm/auth/login"));
        var detail = await DetailAsync(admin, items.First(x => x.Path == "/api/pm/auth/login").Id);

        Assert.Equal("POST", detail.Method);
        Assert.Equal(200, detail.StatusCode);
        Assert.Equal("PmAuth.Login", detail.Endpoint);
        Assert.Contains("\"userName\":\"admin\"", detail.RequestBody);
        Assert.Contains("\"password\":\"***\"", detail.RequestBody);
        Assert.DoesNotContain(TestApp.AdminPassword, detail.RequestBody);
        Assert.Contains("\"accessToken\":\"***\"", detail.ResponseBody);
        Assert.Contains("\"refreshToken\":\"***\"", detail.ResponseBody);
    }

    [Fact]
    public async Task Kullanici_endpoint_query_baslik_ve_yanit_kaydedilir()
    {
        await using var app = await StartAsync();
        var admin = await app.LoginAsAdminAsync();
        var token = admin.DefaultRequestHeaders.Authorization!.Parameter!;

        await admin.GetAsync("/api/test/products?page=2&token=gizli", Ct);

        var items = await WaitForAsync(admin, l => l.Any(x => x.Path == "/api/test/products"));
        var row = items.First(x => x.Path == "/api/test/products");
        Assert.Equal("admin", row.UserName);
        Assert.Equal("Products.GetAll", row.Endpoint);
        Assert.Equal("?page=2&token=***", row.QueryString);
        Assert.Equal(200, row.StatusCode);

        var detail = await DetailAsync(admin, row.Id);
        Assert.Contains("Klavye", detail.ResponseBody);
        Assert.Contains("Bearer ***", detail.RequestHeaders);
        Assert.DoesNotContain(token, detail.RequestHeaders);
    }

    [Fact]
    public async Task Yetkisiz_ve_hatali_istekler_kaydedilir()
    {
        await using var app = await StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");
        var veli = await app.LoginAsync("veli", "Veli1234");

        await veli.GetAsync("/api/test/products", Ct);
        try { await app.CreateClient().GetAsync("/api/test/open/boom", Ct); }
        catch (Exception) { /* TestServer işlenmeyen hatayı istemciye fırlatır */ }

        var forbidden = await WaitForAsync(admin, l => l.Any(x => x.StatusCode == 403), "&status=4xx");
        Assert.All(forbidden, x => Assert.InRange(x.StatusCode, 400, 499));
        Assert.Contains(forbidden, x => x.UserName == "veli" && x.Path == "/api/test/products");

        var errors = await WaitForAsync(admin, l => l.Any(x => x.Path == "/api/test/open/boom"), "&status=5xx");
        var boom = errors.First(x => x.Path == "/api/test/open/boom");
        Assert.Equal(500, boom.StatusCode);
        Assert.True(boom.HasError);
        Assert.Contains("Test hatası", (await DetailAsync(admin, boom.Id)).Exception);
    }

    [Fact]
    public async Task Haric_tutulan_yollar_kaydedilmez()
    {
        await using var app = await StartAsync(log => log.Exclude("/api/test/open/public"));
        var admin = await app.LoginAsAdminAsync();

        await app.CreateClient().GetAsync("/pm-admin", Ct);
        await app.CreateClient().GetAsync("/api/test/open/public", Ct);
        await admin.GetAsync("/api/test/products", Ct);   // işaret: bu kaydedilmeli

        var items = await WaitForAsync(admin, l => l.Any(x => x.Path == "/api/test/products"));

        Assert.DoesNotContain(items, x => x.Path.StartsWith("/pm-admin"));
        Assert.DoesNotContain(items, x => x.Path.StartsWith("/api/pm/request-logs"));
        Assert.DoesNotContain(items, x => x.Path == "/api/test/open/public");
    }

    [Fact]
    public async Task Ozel_sink_kayitlari_alir_veritabani_kapatilabilir()
    {
        var sink = new CollectingSink();
        await using var app = await StartAsync(log => log.WriteToDatabase = false, s => s.AddSingleton<IPmRequestLogSink>(sink));

        await app.CreateClient().GetAsync("/api/test/open/public?q=1", Ct);

        for (var i = 0; i < 100 && !sink.Entries.Any(e => e.Path == "/api/test/open/public"); i++)
            await Task.Delay(50, Ct);

        var entry = Assert.Single(sink.Entries, e => e.Path == "/api/test/open/public");
        Assert.Equal("?q=1", entry.QueryString);
        Assert.Equal(200, entry.StatusCode);

        var admin = await app.LoginAsAdminAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/pm/request-logs", Ct)).StatusCode);
    }

    [Fact]
    public async Task Kayitlar_ayri_bir_veritabanina_yazilabilir()
    {
        var logDb = Path.Combine(Path.GetTempPath(), $"pm-logs-{Guid.NewGuid():N}.db");
        try
        {
            await using (var app = await StartAsync(log => log.ToDatabase(db => db.UseSqlite($"Data Source={logDb};Pooling=False"))))
            {
                var admin = await app.LoginAsAdminAsync();
                await admin.GetAsync("/api/test/products", Ct);
                await WaitForAsync(admin, l => l.Any(x => x.Path == "/api/test/products"));

                Assert.Equal(0, await CountTableAsync(app.DatabasePath, "Pm_RequestLogs"));
                Assert.Equal(1, await CountTableAsync(logDb, "Pm_RequestLogs"));
            }
        }
        finally
        {
            TestApp.DeleteDatabase(logDb);
        }
    }

    private static async Task<long> CountTableAsync(string dbPath, string table)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        command.Parameters.AddWithValue("$name", table);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
