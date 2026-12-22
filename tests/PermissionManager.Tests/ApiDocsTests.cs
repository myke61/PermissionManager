using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;

namespace PermissionManager.Tests;

/// <summary>Swagger / OpenAPI, endpoint listesini ApiExplorer'dan alır; burada görünmeyen dokümanda da görünmez.</summary>
public class ApiDocsTests
{
    private static List<string> DocumentedRoutes(TestApp app) =>
        app.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>()
            .ApiDescriptionGroups.Items
            .SelectMany(g => g.Items)
            .Select(d => $"{d.HttpMethod} {d.RelativePath}")
            .ToList();

    [Fact]
    public async Task SuperAdminOnly_endpointleri_API_dokumaninda_gorunmez()
    {
        await using var app = await TestApp.StartAsync();

        var routes = DocumentedRoutes(app);

        Assert.DoesNotContain(routes, r => r.Contains("api/pm/users"));
        Assert.DoesNotContain(routes, r => r.Contains("api/pm/roles"));
        Assert.DoesNotContain(routes, r => r.Contains("api/pm/permissions"));
        Assert.DoesNotContain(routes, r => r.Contains("api/test/system"));
    }

    [Fact]
    public async Task Login_logout_refresh_me_ve_uygulama_endpointleri_gorunur()
    {
        await using var app = await TestApp.StartAsync();

        var routes = DocumentedRoutes(app);

        Assert.Contains("POST api/pm/auth/login", routes);
        Assert.Contains("POST api/pm/auth/logout", routes);
        Assert.Contains("POST api/pm/auth/refresh", routes);
        Assert.Contains("GET api/pm/auth/me", routes);
        Assert.Contains("GET api/test/products", routes);
    }

    [Fact]
    public async Task Gizleme_kapatilabilir()
    {
        await using var app = await TestApp.StartAsync(o => o.HideSuperAdminOnlyFromApiDocs = false);

        var routes = DocumentedRoutes(app);

        Assert.Contains(routes, r => r.Contains("api/pm/users"));
    }

    [Fact]
    public async Task Gizlenen_endpointler_calismaya_devam_eder()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();

        var response = await admin.GetAsync("/api/pm/users", TestCancellation.Ct);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }
}
