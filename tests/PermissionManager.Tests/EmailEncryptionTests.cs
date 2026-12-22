using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class EmailEncryptionTests
{
    private const string Key = "test-email-encryption-key-0123456789abcdef";
    private const string OtherKey = "another-email-encryption-key-0123456789xyz";

    private static async Task<string?> RawEmailAsync(string dbPath, string userName)
    {
        TestApp.DeleteDatabaseConnectionsOnly();
        await using var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Email\" FROM \"Pm_Users\" WHERE \"UserName\" = $u";
        command.Parameters.AddWithValue("$u", userName);
        return await command.ExecuteScalarAsync(Ct) as string;
    }

    private static Action<PermissionManager.Options.PermissionManagerOptions> EmailLogin(Action<PermissionManager.Options.PermissionManagerOptions>? extra = null) => o =>
    {
        o.LoginWithEmail();
        o.UseAdmin("admin@firma.com", TestApp.AdminPassword);
        extra?.Invoke(o);
    };

    [Fact]
    public async Task Eposta_veritabaninda_sifreli_tutulur_giris_ve_api_calisir()
    {
        await using var app = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(Key)));
        var admin = await app.LoginAsync("admin@firma.com", TestApp.AdminPassword, useEmailField: true);
        var id = await admin.CreateUserAsync("veli", "Veli1234", email: "Veli@Firma.com");

        // Veritabanında açık e-posta yok
        var raw = await RawEmailAsync(app.DatabasePath, "veli");
        Assert.StartsWith("pm1:", raw);
        Assert.DoesNotContain("veli@firma.com", raw!, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("pm1:", await RawEmailAsync(app.DatabasePath, "admin@firma.com"));

        // API çözülmüş e-postayı döner
        using (var user = JsonDocument.Parse(await admin.GetStringAsync($"/api/pm/users/{id}", Ct)))
            Assert.Equal("veli@firma.com", user.RootElement.GetProperty("email").GetString());

        // E-posta ile giriş (büyük/küçük harf fark etmez)
        Assert.Equal(HttpStatusCode.OK, (await app.LoginRawAsync(new { email = "VELI@firma.com", password = "Veli1234" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.LoginRawAsync(new { email = "yok@firma.com", password = "Veli1234" })).StatusCode);

        // Aynı e-posta ikinci kez kullanılamaz
        var duplicate = await admin.CreateUserRawAsync("ayse", "Ayse1234", email: "veli@firma.com");
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("email_taken", await duplicate.Content.ReadAsStringAsync(Ct));

        // Güncelleme sonrası da şifreli kalır, yeni e-postayla giriş olur
        var update = await admin.PutAsJsonAsync($"/api/pm/users/{id}", new { email = "yeni@firma.com", isActive = true }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        Assert.StartsWith("pm1:", await RawEmailAsync(app.DatabasePath, "veli"));
        Assert.Equal(HttpStatusCode.OK, (await app.LoginRawAsync(new { email = "yeni@firma.com", password = "Veli1234" })).StatusCode);
    }

    [Fact]
    public async Task Denetim_kaydinda_eposta_kisaltilir()
    {
        await using var app = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(Key)));
        var admin = await app.LoginAsync("admin@firma.com", TestApp.AdminPassword, useEmailField: true);
        await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");

        var audit = await admin.GetStringAsync("/api/pm/audit?take=50", Ct);
        Assert.DoesNotContain("veli@firma.com", audit);
        Assert.Contains("v***@firma.com", audit);
    }

    [Fact]
    public async Task Mevcut_eposta_acilista_sifrelenir_kapatinca_geri_acilir()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pm-email-{Guid.NewGuid():N}.db");
        try
        {
            // 1) Şifrelemesiz kur
            await using (var first = await TestApp.StartAsync(EmailLogin(), databasePath: dbPath, keepDatabase: true))
            {
                var admin = await first.LoginAsync("admin@firma.com", TestApp.AdminPassword, useEmailField: true);
                await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");
            }
            Assert.Equal("veli@firma.com", await RawEmailAsync(dbPath, "veli"));

            // 2) Şifrelemeyi aç: mevcut e-postalar şifrelenir, giriş çalışır
            await using (var second = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(Key)), databasePath: dbPath, keepDatabase: true))
            {
                Assert.StartsWith("pm1:", await RawEmailAsync(dbPath, "veli"));
                Assert.Equal(HttpStatusCode.OK, (await second.LoginRawAsync(new { email = "veli@firma.com", password = "Veli1234" })).StatusCode);
            }

            // 3) Şifrelemeyi kapat: e-postalar çözülüp açık hale gelir
            await using (var third = await TestApp.StartAsync(EmailLogin(o => o.DisableEmailEncryption(Key)), databasePath: dbPath, keepDatabase: true))
            {
                Assert.Equal("veli@firma.com", await RawEmailAsync(dbPath, "veli"));
                Assert.Equal(HttpStatusCode.OK, (await third.LoginRawAsync(new { email = "veli@firma.com", password = "Veli1234" })).StatusCode);
            }
        }
        finally
        {
            TestApp.DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task Yanlis_anahtar_ya_da_eksik_anahtar_acilista_hata_verir()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pm-email-{Guid.NewGuid():N}.db");
        try
        {
            await using (await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(Key)), databasePath: dbPath, keepDatabase: true))
            {
            }

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await using var app = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(OtherKey)), databasePath: dbPath, keepDatabase: true);
            });

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await using var app = await TestApp.StartAsync(EmailLogin(), databasePath: dbPath, keepDatabase: true);
            });

            // Veri bozulmadı: doğru anahtarla açılıyor
            await using var ok = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(Key)), databasePath: dbPath, keepDatabase: true);
            Assert.Equal(HttpStatusCode.OK, (await ok.LoginRawAsync(new { email = "admin@firma.com", password = TestApp.AdminPassword })).StatusCode);
        }
        finally
        {
            TestApp.DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task Anahtar_degisimi_eski_anahtarla_sifrelileri_yeni_anahtara_tasir()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pm-email-{Guid.NewGuid():N}.db");
        try
        {
            // 1) Eski anahtarla kur
            await using (var first = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(Key)), databasePath: dbPath, keepDatabase: true))
            {
                var admin = await first.LoginAsync("admin@firma.com", TestApp.AdminPassword, useEmailField: true);
                await admin.CreateUserAsync("veli", "Veli1234", email: "veli@firma.com");
            }
            var before = await RawEmailAsync(dbPath, "veli");

            // 2) Yeni anahtar + eski anahtar: açılışta yeniden şifrelenir, giriş çalışır
            await using (var second = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(OtherKey, oldKeys: Key)), databasePath: dbPath, keepDatabase: true))
            {
                var after = await RawEmailAsync(dbPath, "veli");
                Assert.StartsWith("pm1:", after);
                Assert.NotEqual(before, after);
                Assert.Equal(HttpStatusCode.OK, (await second.LoginRawAsync(new { email = "veli@firma.com", password = "Veli1234" })).StatusCode);
            }

            // 3) Artık sadece yeni anahtar yeterli; eski anahtar tek başına açamaz
            await using (var third = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(OtherKey)), databasePath: dbPath, keepDatabase: true))
            {
                Assert.Equal(HttpStatusCode.OK, (await third.LoginRawAsync(new { email = "veli@firma.com", password = "Veli1234" })).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await third.LoginRawAsync(new { email = "admin@firma.com", password = TestApp.AdminPassword })).StatusCode);
            }

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await using var app = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(Key)), databasePath: dbPath, keepDatabase: true);
            });
        }
        finally
        {
            TestApp.DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task Anahtar_degisiminde_ikisi_de_yanlissa_acilmaz()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pm-email-{Guid.NewGuid():N}.db");
        const string ThirdKey = "third-email-encryption-key-0123456789qwerty";
        try
        {
            await using (await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(Key)), databasePath: dbPath, keepDatabase: true))
            {
            }

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await using var app = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(OtherKey, oldKeys: ThirdKey)),
                    databasePath: dbPath, keepDatabase: true);
            });

            // Veri bozulmadı
            await using var ok = await TestApp.StartAsync(EmailLogin(o => o.UseEmailEncryption(Key)), databasePath: dbPath, keepDatabase: true);
            Assert.Equal(HttpStatusCode.OK, (await ok.LoginRawAsync(new { email = "admin@firma.com", password = TestApp.AdminPassword })).StatusCode);
        }
        finally
        {
            TestApp.DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task Kisa_anahtar_kabul_edilmez()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var app = await TestApp.StartAsync(o => o.UseEmailEncryption("kisa"));
        });
    }
}

public class ClientScriptTests
{
    [Fact]
    public async Task Frontend_yardimcisi_ve_tip_tanimlari_sunulur()
    {
        await using var app = await TestApp.StartAsync();
        var client = app.CreateClient();

        var js = await client.GetAsync("/pm-client.js", Ct);
        Assert.Equal(HttpStatusCode.OK, js.StatusCode);
        Assert.StartsWith("text/javascript", js.Content.Headers.ContentType!.ToString());
        Assert.Contains("PermissionManagerClient", await js.Content.ReadAsStringAsync(Ct));

        var types = await client.GetAsync("/pm-client.d.ts", Ct);
        Assert.Equal(HttpStatusCode.OK, types.StatusCode);
        Assert.Contains("interface PmClient", await types.Content.ReadAsStringAsync(Ct));

        // ETag ile önbellek
        var request = new HttpRequestMessage(HttpMethod.Get, "/pm-client.js");
        request.Headers.TryAddWithoutValidation("If-None-Match", js.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.NotModified, (await client.SendAsync(request, Ct)).StatusCode);
    }

    [Fact]
    public async Task Kapatilabilir_ve_adresi_degistirilebilir()
    {
        await using var off = await TestApp.StartAsync(o => o.EnableClientScript = false);
        Assert.Equal(HttpStatusCode.NotFound, (await off.CreateClient().GetAsync("/pm-client.js", Ct)).StatusCode);

        await using var moved = await TestApp.StartAsync(o => o.ClientScriptPath = "/assets/auth.js");
        Assert.Equal(HttpStatusCode.OK, (await moved.CreateClient().GetAsync("/assets/auth.js", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await moved.CreateClient().GetAsync("/assets/auth.d.ts", Ct)).StatusCode);
    }
}
