using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.Sqlite;

using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class SchemaUpgradeTests
{
    [Fact]
    public async Task Eski_veritabanina_yeni_tablolar_veri_kaybetmeden_eklenir()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pm-upgrade-{Guid.NewGuid():N}.db");
        try
        {
            // 1) Uygulamayı kur, bir kullanıcı oluştur
            await using (var first = await TestApp.StartAsync(databasePath: dbPath, keepDatabase: true))
            {
                var admin = await first.LoginAsAdminAsync();
                await admin.CreateUserWithPermissionsAsync("ali", "Ali12345", "Products.GetAll");
            }

            // 2) Paketin eski sürümünü taklit et: yeni eklenen tabloları sil
            TestApp.DeleteDatabaseConnectionsOnly();
            await using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                await connection.OpenAsync(Ct);
                await using var command = connection.CreateCommand();
                command.CommandText = "DROP TABLE \"Pm_RefreshTokens\"; DROP TABLE \"Pm_UserLockouts\";";
                await command.ExecuteNonQueryAsync(Ct);
            }

            // 3) Yeniden aç: eksik tablolar eklenmeli, eski veri durmalı
            await using var second = await TestApp.StartAsync(databasePath: dbPath);

            var login = await second.LoginRawAsync(new { userName = "ali", password = "Ali12345" });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);

            var result = await login.Content.ReadFromJsonAsync<LoginResult>(Ct);
            Assert.False(string.IsNullOrEmpty(result!.RefreshToken));

            var ali = await second.LoginAsync("ali", "Ali12345");
            Assert.Equal(HttpStatusCode.OK, (await ali.GetAsync("/api/test/products", Ct)).StatusCode);
        }
        finally
        {
            TestApp.DeleteDatabase(dbPath);
        }
    }

    [Fact]
    public async Task Eksik_kolonlar_veri_kaybetmeden_eklenir()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"pm-upgrade-{Guid.NewGuid():N}.db");
        try
        {
            await using (var first = await TestApp.StartAsync(databasePath: dbPath, keepDatabase: true))
            {
                var admin = await first.LoginAsAdminAsync();
                await admin.CreateUserWithPermissionsAsync("ali", "Ali12345", "Products.GetAll");
            }

            // Simulate an older package version: the table exists but newer columns don't (one nullable, one required)
            TestApp.DeleteDatabaseConnectionsOnly();
            await using (var connection = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                await connection.OpenAsync(Ct);
                await using var command = connection.CreateCommand();
                command.CommandText = "ALTER TABLE \"Pm_Sessions\" DROP COLUMN \"DeviceName\"; ALTER TABLE \"Pm_Sessions\" DROP COLUMN \"LastSeenAt\";";
                await command.ExecuteNonQueryAsync(Ct);
            }

            await using var second = await TestApp.StartAsync(databasePath: dbPath);

            // Old data is still there and new rows can be written into the restored columns
            var ali = await second.LoginAsync("ali", "Ali12345");
            Assert.Equal(HttpStatusCode.OK, (await ali.GetAsync("/api/test/products", Ct)).StatusCode);
            using var sessions = System.Text.Json.JsonDocument.Parse(await ali.GetStringAsync("/api/pm/auth/sessions", Ct));
            Assert.True(sessions.RootElement.GetArrayLength() >= 1);
        }
        finally
        {
            TestApp.DeleteDatabase(dbPath);
        }
    }
}
