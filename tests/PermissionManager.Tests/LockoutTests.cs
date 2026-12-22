using System.Net;
using System.Net.Http.Json;

using static PermissionManager.Tests.TestCancellation;

namespace PermissionManager.Tests;

public class LockoutTests
{
    private static Task<HttpResponseMessage> TryLogin(TestApp app, string userName, string password) =>
        app.LoginRawAsync(new { userName, password });

    [Fact]
    public async Task Ust_uste_hatali_denemeden_sonra_hesap_kilitlenir()
    {
        await using var app = await TestApp.StartAsync(o => o.UseLockout(maxFailedAttempts: 3, duration: TimeSpan.FromMinutes(10)));
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");

        Assert.Equal(HttpStatusCode.Unauthorized, (await TryLogin(app, "veli", "yanlis")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await TryLogin(app, "veli", "yanlis")).StatusCode);
        var third = await TryLogin(app, "veli", "yanlis");

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.True(third.Headers.RetryAfter?.Delta > TimeSpan.FromMinutes(9));

        // Kilitliyken doğru şifre de kabul edilmez
        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryLogin(app, "veli", "Veli1234")).StatusCode);
    }

    [Fact]
    public async Task Basarili_giris_hatali_deneme_sayacini_sifirlar()
    {
        await using var app = await TestApp.StartAsync(o => o.UseLockout(maxFailedAttempts: 3));
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");

        await TryLogin(app, "veli", "yanlis");
        await TryLogin(app, "veli", "yanlis");
        Assert.Equal(HttpStatusCode.OK, (await TryLogin(app, "veli", "Veli1234")).StatusCode);

        await TryLogin(app, "veli", "yanlis");
        await TryLogin(app, "veli", "yanlis");
        Assert.Equal(HttpStatusCode.OK, (await TryLogin(app, "veli", "Veli1234")).StatusCode);
    }

    [Fact]
    public async Task Admin_kilidi_acabilir_ve_kilit_kullanici_listesinde_gorunur()
    {
        await using var app = await TestApp.StartAsync(o => o.UseLockout(maxFailedAttempts: 2));
        var admin = await app.LoginAsAdminAsync();
        var id = await admin.CreateUserAsync("veli", "Veli1234");

        await TryLogin(app, "veli", "yanlis");
        await TryLogin(app, "veli", "yanlis");

        var locked = await admin.GetFromJsonAsync<LockedUserResult>($"/api/pm/users/{id}", Ct);
        Assert.NotNull(locked!.LockoutEnd);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/pm/users/{id}/unlock", null, Ct)).StatusCode);

        var unlocked = await admin.GetFromJsonAsync<LockedUserResult>($"/api/pm/users/{id}", Ct);
        Assert.Null(unlocked!.LockoutEnd);
        Assert.Equal(HttpStatusCode.OK, (await TryLogin(app, "veli", "Veli1234")).StatusCode);
    }

    [Fact]
    public async Task Admin_sifre_sifirlayinca_kilit_kalkar()
    {
        await using var app = await TestApp.StartAsync(o => o.UseLockout(maxFailedAttempts: 2));
        var admin = await app.LoginAsAdminAsync();
        var id = await admin.CreateUserAsync("veli", "Veli1234");
        await TryLogin(app, "veli", "yanlis");
        await TryLogin(app, "veli", "yanlis");

        await admin.PutAsJsonAsync($"/api/pm/users/{id}/password", new { newPassword = "YeniSifre1" }, Ct);

        Assert.Equal(HttpStatusCode.OK, (await TryLogin(app, "veli", "YeniSifre1")).StatusCode);
    }

    [Fact]
    public async Task Kilitleme_kapatilabilir()
    {
        await using var app = await TestApp.StartAsync(o => o.DisableLockout());
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");

        for (var i = 0; i < 10; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await TryLogin(app, "veli", "yanlis")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await TryLogin(app, "veli", "Veli1234")).StatusCode);
    }

    [Fact]
    public async Task Kilit_suresi_dolunca_giris_yapilabilir()
    {
        await using var app = await TestApp.StartAsync(o => o.UseLockout(maxFailedAttempts: 1, duration: TimeSpan.FromSeconds(1)));
        var admin = await app.LoginAsAdminAsync();
        await admin.CreateUserAsync("veli", "Veli1234");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await TryLogin(app, "veli", "yanlis")).StatusCode);
        await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);

        Assert.Equal(HttpStatusCode.OK, (await TryLogin(app, "veli", "Veli1234")).StatusCode);
    }
}

public sealed record LockedUserResult(int Id, string UserName, DateTime? LockoutEnd);
