using System.Net.Http.Json;
using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class PaginationTests
{
    [Fact]
    public async Task Denetim_kaydi_50lik_sayfalanir_en_yeniler_ilk_sayfada()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        for (var i = 1; i <= 120; i++)
            await admin.CreateRoleAsync($"Rol{i:000}");

        var page1 = (await admin.GetFromJsonAsync<AuditPageResult>("/api/pm/audit?action=role_created&skip=0&take=50", Ct))!;
        var page3 = (await admin.GetFromJsonAsync<AuditPageResult>("/api/pm/audit?action=role_created&skip=100&take=50", Ct))!;

        Assert.Equal(120, page1.Total);
        Assert.Equal(50, page1.Items.Count);
        Assert.Equal("Rol120", page1.Items[0].TargetName);     // en yeni
        Assert.Equal("Rol071", page1.Items[^1].TargetName);
        Assert.Equal(20, page3.Items.Count);
        Assert.Equal("Rol001", page3.Items[^1].TargetName);    // en eski
        Assert.True(page1.Items.Zip(page1.Items.Skip(1)).All(p => p.First.Timestamp >= p.Second.Timestamp));
    }

    [Fact]
    public async Task Take_en_fazla_200dur()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        for (var i = 0; i < 3; i++) await admin.CreateRoleAsync($"R{i}");

        var page = (await admin.GetFromJsonAsync<AuditPageResult>("/api/pm/audit?take=100000", Ct))!;

        Assert.True(page.Items.Count <= 200);
    }
}
