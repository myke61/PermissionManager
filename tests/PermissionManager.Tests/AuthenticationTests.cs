using System.Net;
using System.Net.Http.Headers;

using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class AuthenticationTests
{
    [Fact]
    public async Task Token_olmadan_korunan_endpoint_401_doner()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.CreateClient().GetAsync("/api/test/products", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Gecersiz_token_401_doner()
    {
        await using var app = await TestApp.StartAsync();
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "gecersiz.token.degeri");

        var response = await client.GetAsync("/api/test/products", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AllowAnonymous_endpoint_tokensiz_calisir()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.CreateClient().GetAsync("/api/test/open/public", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task SkipPermissionCheck_sadece_giris_ister()
    {
        await using var app = await TestApp.StartAsync();
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");   // hiç izni yok

        var anonymous = await app.CreateClient().GetAsync("/api/test/open/any-user", Ct);
        var veli = await app.LoginAsync("veli", "Veli1234");
        var loggedIn = await veli.GetAsync("/api/test/open/any-user", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.OK, loggedIn.StatusCode);
    }

    [Fact]
    public async Task Yanlis_sifre_ile_giris_401_doner()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.LoginRawAsync(new { userName = TestApp.AdminUserName, password = "yanlis-sifre" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Olmayan_kullanici_ile_giris_401_doner()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.LoginRawAsync(new { userName = "kimse", password = "Admin123!" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
