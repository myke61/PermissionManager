# PermissionManager.AspNetCore

[English](README.md) | **Türkçe**

ASP.NET Core için **global authentication + controller/method bazlı yetkilendirme** paketi.

**.NET 10** (LTS) ve **.NET 11** desteklenir.

```bash
dotnet add package PermissionManager.AspNetCore --prerelease
```

- Kullanıcılar **kullanıcı adı**, **e-posta** ya da **ikisinden biri** ile giriş yapar (seçim `Program.cs`'te), JWT alır.
- **Refresh token**: kısa ömürlü access token + uzun ömürlü, her kullanımda yenilenen refresh token. Çalınmış token tekrar kullanılırsa tüm oturumlar kapanır.
- **Hesap kilitleme**: art arda hatalı şifrede hesap geçici olarak kilitlenir, yönetim ekranından açılabilir.
- **Şifremi unuttum**: e-posta ile tek kullanımlık sıfırlama bağlantısı; e-postalar **sizin SMTP sunucunuzdan** (ya da kendi göndericinizden) gider. Ayarlanabilir **şifre kuralları** ve kullanıcının **kendi şifresini değiştirmesi**.
- **Denetim kaydı**: kim, ne zaman, kime hangi rolü verdi; girişler, başarısız denemeler, şifre işlemleri. Yönetim ekranında ayrı sayfa.
- **İstek kaydı (request logging)**: her HTTP isteği method, yol, durum, süre, IP, kullanıcı, başlıklar, istek ve yanıt gövdesiyle; şifre/token alanları maskelenir. Veritabanına, ILogger'a (Serilog → Elastic) ya da kendi hedefinize yazılır.
- Uygulamadaki **tüm controller ve action'lar açılışta otomatik keşfedilir** ve izin olarak veritabanına yazılır (`Products.Delete`, `Orders.GetAll` ...).
- Tek bir **global filtre** her isteği kontrol eder; controller'lara `[Authorize]` yazmanız gerekmez.
- **Minimal API** desteği: `.RequirePermission("Reports")` ile korunan endpoint'ler de izin listesine girer.
- İzinlere **anlaşılır isimler** (`[PermissionDisplay("Ürün sil")]`); hiçbir role verilmemiş izinler ekranda "Yeni" etiketiyle görünür.
- **Aktif oturumlar**: hangi cihazda açık oturum var, tek tıkla kapatma; kapatılan oturumun token'ı hemen geçersiz olur.
- **E-posta şifreleme**: e-postalar veritabanında AES-256-GCM ile şifreli; giriş ve arama çalışmaya devam eder.
- **Frontend yardımcısı** (`/pm-client.js`): giriş, otomatik token yenileme, `pm.can("Products.Delete")` ve `data-pm-permission` ile buton/menü gizleme.
- **Hız sınırı (rate limiting)**: kullanıcı/IP başına istek sınırı, giriş endpoint'lerinde şifre denemeye karşı sıkı sınır; aşan 429 alır.
- Akış: **kullanıcı → rol(ler) → controller/method**. İzinler sadece rollere verilir; bir kullanıcı birden fazla role sahip olabilir ve tüm rollerinin izinleri birleşir. Kullanıcıya doğrudan izin verilmez.
- **Tek yetkili SuperAdmin**: her yere erişir; kullanıcı, rol ve izin yönetimini sadece o yapar. Adını ve şifresini projeyi kuran kişi `Program.cs` içinde `UseAdmin(...)` ile verir. SuperAdmin başka bir kullanıcıyı SuperAdmin yapamaz.
- Pakete gömülü **yönetim ekranı**: `/pm-admin` adresinde kullanıcı, rol ve controller → method izinlerini checkbox'larla yönetirsiniz. Ek kurulum gerekmez.
- Kullanıcı / rol / izin yönetimi için hazır REST API (`api/pm/...`) gelir.
- Veritabanından bağımsızdır (SQL Server, PostgreSQL, SQLite, MySQL... EF Core destekleyen her şey).
- İzin önbelleği bellekte ya da **Redis**'te, tercih sizin.

## Klasör yapısı

```
PermissionManager/
├── src/PermissionManager/        ← NuGet paketi (class library)
│   ├── AdminUi/                  ← Gömülü yönetim ekranı (paketin içine gömülür)
│   ├── Client/                   ← Frontend yardımcısı: pm-client.js + pm-client.d.ts
│   ├── Authorization/            ← Global filtre, attribute'lar, izin key'i, keşif
│   ├── Controllers/              ← Yönetim API'si (auth, users, roles, permissions)
│   ├── Data/                     ← EF Core DbContext
│   ├── Entities/                 ← User, Role, Permission ve ara tablolar
│   ├── Extensions/               ← AddPermissionManager / InitializePermissionManagerAsync / yönetim ekranı middleware
│   ├── Models/                   ← Request/response DTO'ları
│   ├── Options/                  ← Ayarlar
│   ├── RateLimiting/             ← Hız sınırı (rate limiting)
│   ├── RequestLogs/              ← İstek kaydı (request logging)
│   ├── Security/                 ← E-posta şifreleme
│   └── Services/                 ← İzin servisi, önbellek (Memory/Redis), token, açılış senkronizasyonu
├── samples/SampleApi/            ← PostgreSQL + Swagger UI ile çalışan örnek proje
└── tests/PermissionManager.Tests ← xUnit entegrasyon testleri
```

## Hızlı deneme (örnek proje)

Örnek proje PostgreSQL kullanır. Docker ile başlatın:

```bash
docker run -d --name pm-postgres \
  -e POSTGRES_USER=admin -e POSTGRES_PASSWORD=admin -e POSTGRES_DB=permissionmanager \
  -p 5432:5432 postgres:18

cd samples/SampleApi
dotnet run
```

Docker kullanmak istemezseniz `Program.cs` içinde `UseNpgsql` satırı yerine yorumdaki `UseSqlite` satırını açın; SQLite hiçbir kurulum gerektirmez.

**Yönetim ekranıyla:** `http://localhost:5080/pm-admin` adresini açın, `admin` / `Admin123!` ile giriş yapın. Rolleri ve kullanıcıları buradan tanımlayın.

**Swagger ile (API'yi elle denemek için):**

1. Tarayıcıda `http://localhost:5080/swagger` açın.
2. `POST /api/pm/auth/login` → `{ "userName": "admin", "password": "Admin123!" }`
3. Token'ı bir yere yapıştırmanız gerekmez: Swagger UI login cevabındaki token'ı saklar ve sonraki tüm isteklere otomatik ekler. Başka kullanıcıya geçmek için tekrar login olmanız yeterli.
4. `GET /api/pm/permissions` → tüm controller → method ağacını görürsünüz.
5. Bir rol oluşturun ve izin verin:
   ```json
   POST /api/pm/roles
   { "name": "Satış", "description": "Ürünleri görebilir", "permissionKeys": ["Products.GetAll", "Products.GetById"] }
   ```
6. Kullanıcı oluşturun:
   ```json
   POST /api/pm/users
   { "userName": "ali", "password": "Ali12345", "roleIds": [2] }
   ```
7. `ali` ile giriş yapın: `GET /api/products` → **200**, `DELETE /api/products/1` → **403**.

## Yönetim ekranı

Uygulamanız çalışırken `http://localhost:PORT/pm-admin` adresini açın ve admin ile giriş yapın.

- **Kullanıcılar:** kullanıcı ekleme, aktif/pasif yapma, şifre değiştirme ve bir ya da birden fazla rol atama. Altında kullanıcının rolleri sayesinde sahip olduğu izinler salt okunur olarak, hangi rolden geldiği yazılı şekilde görünür.
- **Roller:** rol ekleme, silme ve controller → method ağacından izin seçme. Başlığa tıklayarak bir controller'ın tüm method'larını tek seferde seçebilirsiniz.
- **Ekrana sadece SuperAdmin girebilir.** Başka bir kullanıcı giriş yaparsa "Bu ekrana sadece SuperAdmin girebilir" uyarısı alır.
- SuperAdmin rolü kullanıcı formunda seçilemez; SuperAdmin tek kişidir ve kendi rolünü kaldıramaz, hesabını silemez veya pasif yapamaz.

- Sol menüden **Kullanıcılar** ve **Roller** sayfalarına geçilir. Kullanıcı/rol oluşturma, kaydetme, rol atama, silme ve kilit açma işlemlerinden sonra "İşlem başarılı" penceresi çıkar; silmeden önce onay sorulur.
- **Çok dilli:** sağ üst köşeden ve giriş ekranından dil seçilir (şimdilik Türkçe ve İngilizce). Seçim tarayıcıda hatırlanır; ilk açılışta tarayıcının dili kullanılır.

Adresi değiştirmek için `"AdminUiPath": "/yonetim"` yazın, kapatmak için `"EnableAdminUi": false`.

### Dil ekleme / çıkarma

Çeviriler `src/PermissionManager/AdminUi/i18n/` klasöründe, her dil için ayrı bir **key-value JSON** dosyasıdır:

```json
// tr.json
{
  "_name": "Türkçe",        // dil seçicide görünen ad
  "_locale": "tr-TR",       // tarih/saat biçimi
  "nav.users": "Kullanıcılar",
  "users.create": "Kullanıcıyı oluştur",
  "roles.userCount": "{n} kullanıcı",
  ...
}
```

- **Yeni dil:** `en.json`'u kopyalayıp örneğin `de.json` yapın, değerleri çevirin. Paket yeniden derlendiğinde dil seçicide otomatik görünür; kod değişikliği gerekmez.
- **Dil çıkarma:** dosyayı silin.
- Eksik bir anahtar İngilizceye düşer. `{n}`, `{name}` gibi alanlar çeviride aynen kalmalıdır.
- Sunucunun hata cevapları sabit bir `code` taşır (ör. `"code": "username_taken"`); ekran bunu `errors.username_taken` anahtarıyla seçili dile çevirir. Kendi arayüzünüzde de aynı kodları kullanabilirsiniz.

## Kendi projenize ekleme

### 1) Paketi kurun

```bash
dotnet add package PermissionManager.AspNetCore --prerelease
```

Kaynaktan derlemek isterseniz:

```bash
dotnet pack src/PermissionManager -c Release -o ./artifacts
dotnet nuget add source /tam/yol/PermissionManager/artifacts --name LocalPackages
dotnet add package PermissionManager.AspNetCore --prerelease
```

### 2) Program.cs

```csharp
builder.Services.AddControllers();

builder.Services.AddPermissionManager(o =>
{
    builder.Configuration.GetSection("PermissionManager").Bind(o);
    o.ConfigureDbContext = db => db.UseSqlServer(builder.Configuration.GetConnectionString("Default"));
    o.UseAdmin("admin", builder.Configuration["AdminPassword"]!);   // ilk admin
});

var app = builder.Build();

await app.InitializePermissionManagerAsync();

app.UseAuthentication();
app.UsePermissionManagerRateLimiting();   // hız sınırı (o.UseRateLimiting() açıksa)
app.UseAuthorization();
app.MapControllers();
app.Run();
```

Seçtiğiniz veritabanının EF Core provider paketini (.NET sürümünüzle aynı ana sürüm) (ör. `Microsoft.EntityFrameworkCore.SqlServer`, `Npgsql.EntityFrameworkCore.PostgreSQL`) kendi projenize eklersiniz.

`UseAdmin` sadece veritabanında **hiç kullanıcı yokken**, yani ilk açılışta çalışır. Admin oluştuktan sonra uygulama her açıldığında yeniden oluşturmaz ve şifresini değiştirmez; şifre yönetim ekranından değiştirilir. Hiç kullanıcı yokken admin bilgisi verilmezse uygulama açıklayıcı bir hatayla durur.

Şifreyi koda yazmak yerine user-secrets veya ortam değişkeninden okuyun:

```bash
dotnet user-secrets init
dotnet user-secrets set "AdminPassword" "GucluBirSifre!"
```

### 3) appsettings.json

```json
"PermissionManager": {
  "Jwt": {
    "Issuer": "MyApp",
    "Audience": "MyApp",
    "SigningKey": "en-az-32-karakterlik-gizli-bir-anahtar-buraya",
    "ExpiryMinutes": 15
  }
}
```

Bu kadar. Yeni bir controller veya method eklediğinizde, uygulama bir sonraki açılışta onu izin listesine ekler.

## Attribute'lar

| Attribute | Davranış |
|---|---|
| *(hiçbiri)* | Giriş + `Controller.Action` izni gerekir |
| `[SkipPermissionCheck]` | Sadece giriş gerekir, izin listesinde görünmez |
| `[SuperAdminOnly]` | Sadece SuperAdmin erişir, izin listesinde ve Swagger'da görünmez, kimseye verilemez |
| `[AllowAnonymous]` | Herkese açık |
| `[PermissionDisplay("Ürün sil", Description = "...")]` | Yönetim ekranında izin için anlaşılır ad (ve ipucu olarak açıklama) |
| `[PermissionGroup("Ürünler")]` | Controller'ın yönetim ekranındaki grup adı |

İzin key formatı: `Controller.Action`, area varsa `Area.Controller.Action`.
Aynı isimli overload'lar (`Get()` ve `Get(int id)`) aynı izni paylaşır; ayrı izin istiyorsanız method adlarını farklı verin.

### İzinlere anlaşılır isimler

```csharp
[PermissionGroup("Ürünler")]
public class ProductsController : ControllerBase
{
    [HttpDelete("{id:int}")]
    [PermissionDisplay("Ürün sil", Description = "Ürünü kalıcı olarak siler")]
    public IActionResult Delete(int id) => NoContent();
}
```

Yönetim ekranı rol düzenlerken "Ürünler › Ürün sil" gösterir, teknik anahtarı (`Products.Delete`) altında küçük yazar.
Arama kutusu anlaşılır adda, açıklamada ve anahtarda arar. Adlar koddan okunur; veritabanında ek kolon yoktur,
attribute'u değiştirip uygulamayı yeniden başlatmanız yeterli. Attribute vermezseniz method adı görünür.

Henüz **hiçbir role verilmemiş** izinler "Yeni" etiketiyle işaretlenir (grup başlığında "3 yeni" gibi).
Yeni bir endpoint eklediğinizde hangi rollere vereceğinizi kolayca görürsünüz; "Sadece yeni" kutusu yalnızca bunları listeler.

### Minimal API

Minimal API endpoint'leri de aynı izin sistemine bağlanır. Korumak istediğiniz endpoint'e (ya da gruba) `RequirePermission` ekleyin:

```csharp
// Gruptaki her endpoint'in izni: "Reports." + WithName  →  Reports.Daily, Reports.Monthly
var reports = app.MapGroup("/api/reports")
    .RequirePermission("Reports")
    .WithPermissionGroup("Raporlar");

reports.MapGet("/daily", () => ...).WithName("Daily").WithPermissionDisplay("Günlük raporu gör");
reports.MapGet("/monthly", () => ...).WithName("Monthly");
reports.MapGet("/ping", () => "pong").SkipPermissionCheck();   // sadece giriş yeterli
reports.MapGet("/info", () => "...").AllowAnonymous();         // herkese açık

// Tek endpoint'e tam anahtar
app.MapPost("/api/reports/export", () => ...).RequirePermission("Reports.Export");

// Sadece SuperAdmin (izin listesinde ve Swagger'da görünmez)
app.MapPost("/api/maintenance/reindex", () => ...).SuperAdminOnly();
```

| Kullanım | İzin anahtarı |
|---|---|
| `.RequirePermission("Reports.Export")` (nokta içeren tam anahtar) | `Reports.Export` |
| Grupta `.RequirePermission("Reports")` + `.WithName("Daily")` | `Reports.Daily` |
| Grupta `.RequirePermission("Reports")`, isim yok | `Reports.GET /api/reports/daily` |
| `.RequirePermission()` (parametresiz) | `Minimal.<WithName>` ya da `Minimal.GET /yol` |

Notlar:
- `RequirePermission` eklenmeyen minimal endpoint'lere paket karışmaz (yetki kontrolü yapılmaz, listede görünmez).
  Controller'lardan farkı budur: controller'lar varsayılan olarak korunur, minimal API'ler bilerek korunur.
- Yanıtlar controller'larla aynıdır: girişsiz 401, izinsiz 403 (`{ "code": "forbidden", "permission": "Reports.Daily" }`).
- Minimal endpoint'ler genelde `InitializePermissionManagerAsync`'ten sonra eşlendiği için izin listesi
  uygulama başladıktan hemen sonra (arka planda) güncellenir; ek bir şey yapmanız gerekmez.
- İzin anahtarını kalıcı tutmak için `WithName` kullanın; ismi olmayan endpoint'lerde yol değişirse anahtar da değişir
  (eski izin "Kodda yok" olarak işaretlenir).

## Yönetim API'si

| Method | Endpoint | Açıklama |
|---|---|---|
| POST | `/api/pm/auth/login` | Giriş, JWT döner (herkese açık). Gövde giriş yöntemine göre `userName` ya da `email` + `password` |
| GET | `/api/pm/auth/me` | Giriş yapan kullanıcının rolleri ve izinleri |
| GET | `/api/pm/permissions` | Tüm izinler (controller/minimal grup → method ağacı); her izinde `displayName`, `description`, `roleCount` (0 = yeni), `isStale` |
| POST | `/api/pm/auth/refresh` | Refresh token ile yeni token al (herkese açık) |
| POST | `/api/pm/auth/logout` | Refresh token'ı iptal et (herkese açık) |
| GET / POST | `/api/pm/users` | Kullanıcıları listele / oluştur |
| GET / PUT / DELETE | `/api/pm/users/{id}` | Getir / güncelle (email, aktiflik) / sil |
| PUT | `/api/pm/users/{id}/password` | Şifre değiştir (kilidi kaldırır, oturumları kapatır) |
| POST | `/api/pm/users/{id}/unlock` | Kilitli hesabı aç |
| POST | `/api/pm/auth/change-password` | Kendi şifresini değiştir (giriş yapmış herkes) |
| POST | `/api/pm/auth/forgot-password` | Sıfırlama e-postası gönder (herkese açık) |
| POST | `/api/pm/auth/reset-password` | E-postadaki token ile yeni şifre belirle (herkese açık) |
| GET | `/api/pm/auth/sessions` | Kendi aktif oturumları |
| DELETE | `/api/pm/auth/sessions/{id}` | Kendi bir oturumunu kapat |
| POST | `/api/pm/auth/sessions/revoke-others` | Bu cihaz dışındaki oturumları kapat |
| GET / DELETE | `/api/pm/users/{id}/sessions` | Kullanıcının oturumları / hepsini kapat |
| DELETE | `/api/pm/users/{id}/sessions/{sessionId}` | Kullanıcının bir oturumunu kapat |
| GET | `/api/pm/audit` | Denetim kaydı (`skip`, `take`, `action`, `search`) |
| GET | `/api/pm/request-logs` | İstek kayıtları, gövdeler hariç (`skip`, `take`, `method`, `status` = `2xx`/`4xx`/`404`…, `path`, `user`, `ip`) |
| GET | `/api/pm/request-logs/{id}` | Tek isteğin tüm ayrıntısı (başlıklar, gövdeler, hata) |
| PUT | `/api/pm/users/{id}/roles` | Rolleri ata (`{ "roleIds": [..] }`) |
| GET / POST | `/api/pm/roles` | Rolleri listele / oluştur |
| GET / PUT / DELETE | `/api/pm/roles/{id}` | Getir / güncelle / sil |
| PUT | `/api/pm/roles/{id}/permissions` | Rolün izinlerini ata |

**Swagger / OpenAPI:** `[SuperAdminOnly]` endpoint'ler (kullanıcı, rol ve izin yönetimi dahil) API dokümanında **görünmez**; Swagger'da sadece `login`, `logout`, `refresh`, `me` ve uygulamanızın kendi endpoint'leri listelenir. Endpoint'ler çalışmaya devam eder (yönetim ekranı onları kullanır). Göstermek isterseniz: `"HideSuperAdminOnlyFromApiDocs": false`.

`auth` dışındaki yönetim endpoint'lerine **sadece SuperAdmin** erişir (`[SuperAdminOnly]`). Bunlar izin listesinde görünmez ve hiçbir role ya da kullanıcıya verilemez; başka herkes 403 alır. `SuperAdmin` rolü API üzerinden de hiçbir kullanıcıya atanamaz (400).

## Ayarlar

| Ayar | Varsayılan | Açıklama |
|---|---|---|
| `ConfigureDbContext` | — (zorunlu) | EF Core provider'ı |
| `TablePrefix` | `Pm_` | Tablo adı öneki |
| `Schema` | `null` | Veritabanı şeması |
| `SuperAdminRoleName` | `SuperAdmin` | Her yere erişen rol |
| `CreateTablesIfMissing` | `true` | Tablolar yoksa açılışta oluştur |
| `RemoveStalePermissions` | `false` | Koddan silinen action'ların izinlerini açılışta sil |
| `ConfigureJwtAuthentication` | `true` | JWT auth'u paket kursun |
| `EnableManagementApi` | `true` | `api/pm/...` controller'larını aç |
| `EnableAdminUi` | `true` | Gömülü yönetim ekranını aç |
| `HideSuperAdminOnlyFromApiDocs` | `true` | `[SuperAdminOnly]` endpoint'leri Swagger / OpenAPI'de gizle |
| `AdminUiPath` | `/pm-admin` | Yönetim ekranının adresi |
| `EnableClientScript` | `true` | Frontend yardımcısını (`/pm-client.js`) sun |
| `ClientScriptPath` | `/pm-client.js` | Frontend yardımcısının adresi (tipler: aynı ad + `.d.ts`) |
| `EmailEncryption.Enabled` / `Key` | `false` / — | E-posta şifreleme (`o.UseEmailEncryption(anahtar)` açar) |
| `EmailEncryption.OldKeys` | — | Anahtar değişiminde eski anahtar(lar); açılışta yeni anahtara taşınır |
| `LoginWith` | `UserName` | `UserName`, `Email` ya da `UserNameOrEmail` |
| `Jwt.ExpiryMinutes` | `15` | Access token süresi (dakika) |
| `Jwt.EnableRefreshTokens` | `true` | Refresh token verilsin mi |
| `Jwt.RefreshTokenExpiryDays` | `14` | Refresh token süresi (gün) |
| `Lockout.Enabled` | `true` | Hesap kilitleme |
| `Lockout.MaxFailedAttempts` | `5` | Kaç hatalı denemede kilitlensin |
| `Lockout.Duration` | `00:15:00` | Kilit süresi |
| `CacheMode` | `Memory` | `Memory`, `Redis` ya da `Distributed` |
| `RedisConnectionString` | — | Redis bağlantısı (`CacheMode = Redis` iken zorunlu) |
| `RedisInstanceName` | `PermissionManager:` | Redis anahtar öneki |
| `PermissionCacheDuration` | `00:10:00` | İzin önbellek süresi |
| `Password.MinLength` | `6` | En kısa şifre |
| `Password.RequireUppercase` / `RequireLowercase` / `RequireDigit` / `RequireNonAlphanumeric` | `false` | Şifre kuralları |
| `Smtp.Host`, `Port`, `UserName`, `Password`, `EnableSsl`, `FromAddress`, `FromName` | — | E-posta için SMTP sunucusu |
| `PasswordReset.Enabled` | `true` | Şifremi unuttum (e-posta gönderici gerekir) |
| `PasswordReset.TokenLifetime` | `00:30:00` | Sıfırlama bağlantısının süresi |
| `PasswordReset.ResetUrl` | — | Bağlantının gideceği kendi sayfanız; boşsa yönetim ekranı |
| `PasswordReset.AppName` | `PermissionManager` | E-postadaki uygulama adı |
| `AuditLog.Enabled` | `true` | Denetim kaydı |
| `AuditLog.RetentionDays` | `90` | Bu günden eski kayıtlar silinir (0 = hiç) |
| `RequestLogging.Enabled` | `false` | İstek kaydı (`o.UseRequestLogging()` açar) |
| `RateLimiting.Enabled` | `false` | Hız sınırı (`o.UseRateLimiting()` açar) |
| `RateLimiting.Global` | 100 / dakika, kullanıcı ya da IP | Tüm isteklere genel sınır (`null` = yok) |
| `RateLimiting.Auth` | 10 / dakika, IP | Giriş ve şifre endpoint'lerine sıkı sınır (`null` = yok) |
| `RateLimiting.Policies` / `ExcludedPaths` | — | Adlandırılmış kurallar / sınır dışı yollar |
| `RequestLogging.WriteToDatabase` / `WriteToLogger` | `true` / `false` | Hedefler |
| `RequestLogging.CaptureHeaders` / `CaptureRequestBody` / `CaptureResponseBody` | `true` | Neler kaydedilsin |
| `RequestLogging.MaxBodyBytes` | `32768` | Gövdelerin saklanan en fazla boyutu |
| `RequestLogging.ExcludePaths` | `/swagger`, `/openapi`, `/favicon.ico`, `/health` | Kaydedilmeyen yollar |
| `RequestLogging.MaskedFields` | `password`, `accessToken`, `refreshToken`, `token`… | `***` yapılan alanlar |
| `RequestLogging.RetentionDays` | `30` | Bu günden eski kayıtlar silinir |

## Giriş yöntemi: kullanıcı adı mı e-posta mı?

Kullanıcıların neyle giriş yapacağına `Program.cs` içinde siz karar verirsiniz:

```csharp
builder.Services.AddPermissionManager(o =>
{
    // ...
    o.LoginWithUserName();              // kullanıcı adı + şifre (varsayılan, yazmasanız da bu)
    // o.LoginWithEmail();              // e-posta + şifre
    // o.LoginWithUserNameOrEmail();    // kullanıcı adı ya da e-posta + şifre

    o.UseAdmin("admin@firma.com", "GucluSifre123!");   // e-posta ile girişte ilk parametre e-posta olabilir
});
```

| | `LoginWithUserName` | `LoginWithEmail` | `LoginWithUserNameOrEmail` |
|---|---|---|---|
| Login isteği | `{ "userName": "ali", "password": "..." }` | `{ "email": "ali@firma.com", "password": "..." }` | `{ "userName": "ali" veya "ali@firma.com", "password": "..." }` |
| E-posta | İsteğe bağlı | **Zorunlu** | İsteğe bağlı |
| Kullanıcı adı | Zorunlu | Boş bırakılırsa e-posta kullanılır | Boş bırakılırsa e-posta kullanılır |

- E-postalar her modda **benzersizdir** ve küçük harfe çevrilerek saklanır; `Ali@Firma.com` ile `ali@firma.com` aynı kabul edilir.
- `LoginWithUserNameOrEmail` modunda bir kullanıcının adı başka birinin e-postasıyla aynı olamaz, böylece giriş hiçbir zaman belirsiz kalmaz.
- Yönetim ekranı seçilen yönteme göre kendini ayarlar: giriş ekranında "E-posta" ya da "Kullanıcı adı veya e-posta" yazar, e-posta modunda e-posta alanı zorunlu olur.
- appsettings'ten de seçilebilir: `"LoginWith": "Email"` (`UserName`, `Email`, `UserNameOrEmail`).
- Yöntemi sonradan değiştirebilirsiniz. Kullanıcı adından e-postaya geçerseniz, e-postası olmayan kullanıcıların giriş yapabilmesi için yönetim ekranından e-posta eklemeniz gerekir.

## Oturum: access token + refresh token

Login cevabı iki token döner:

```json
{
  "accessToken": "eyJ...",            // 15 dakika: her istekte Authorization: Bearer ...
  "expiresAt": "2026-12-18T20:15:00Z",
  "refreshToken": "Xk3...",           // 14 gün: sadece yeni token almak için
  "refreshTokenExpiresAt": "2027-01-01T20:00:00Z",
  "userName": "ali"
}
```

| Endpoint | Ne yapar |
|---|---|
| `POST /api/pm/auth/refresh` `{ "refreshToken": "..." }` | Yeni access + refresh token verir, eskisini iptal eder |
| `POST /api/pm/auth/logout` `{ "refreshToken": "..." }` | Refresh token'ı iptal eder |

- Frontend, bir istek **401** aldığında `refresh` çağırıp isteği tekrarlar; kullanıcı 14 gün boyunca tekrar giriş yapmaz. Yönetim ekranı bunu zaten yapıyor.
- Refresh token **her kullanımda yenilenir**. Eski bir token tekrar gelirse (çalınmış olabilir) o kullanıcının **tüm oturumları kapatılır**.
- Şifre değişince ya da kullanıcı pasif yapılınca tüm refresh token'ları iptal edilir.
- Veritabanında token'ın kendisi değil SHA-256 özeti saklanır.
- Süreler: `o.UseTokenLifetime(TimeSpan.FromMinutes(15), TimeSpan.FromDays(14))` ya da appsettings'te `Jwt.ExpiryMinutes`, `Jwt.RefreshTokenExpiryDays`. Kapatmak için `Jwt.EnableRefreshTokens: false`.

## Hesap kilitleme

Varsayılan olarak açıktır: **5 hatalı şifre** denemesinden sonra hesap **15 dakika** kilitlenir.

```csharp
o.UseLockout(maxFailedAttempts: 5, duration: TimeSpan.FromMinutes(15));
// o.DisableLockout();
```

- Kilitliyken doğru şifre de kabul edilmez. API **429** döner, `Retry-After` başlığında kalan süre (saniye) yazar.
- Başarılı giriş hatalı deneme sayacını sıfırlar.
- Yönetim ekranında kilitli kullanıcılar "Kilitli" etiketiyle görünür, **Kilidi aç** butonuyla açılır (`POST /api/pm/users/{id}/unlock`). Admin şifre sıfırlarsa da kilit kalkar.
- appsettings'ten: `"Lockout": { "Enabled": true, "MaxFailedAttempts": 5, "Duration": "00:15:00" }`.

## Şifre kuralları

```csharp
o.UsePasswordPolicy(minLength: 8, requireUppercase: true, requireLowercase: false, requireDigit: true, requireNonAlphanumeric: false);
```

Kurallar kullanıcı oluşturma, şifre değiştirme, şifre sıfırlama ve `UseAdmin` şifresine uygulanır. Uymayan şifre için API `password_too_short`, `password_requires_uppercase`, `password_requires_digit` gibi kodlarla 400 döner; yönetim ekranı bunları seçili dilde gösterir.

## Şifremi unuttum (e-posta)

E-postalar **sizin SMTP sunucunuzdan** gönderilir; veritabanında olduğu gibi bilgileri siz verirsiniz:

```csharp
o.UseSmtp(
    host: "smtp.firma.com", port: 587,
    userName: "noreply@firma.com", password: builder.Configuration["SmtpPassword"],
    fromAddress: "noreply@firma.com", fromName: "Firma Yönetim");
```

ya da appsettings:

```json
"PermissionManager": {
  "Smtp": { "Host": "smtp.firma.com", "Port": 587, "UserName": "noreply@firma.com", "Password": "...", "EnableSsl": true, "FromAddress": "noreply@firma.com", "FromName": "Firma Yönetim" }
}
```

SendGrid, Amazon SES, Mailgun gibi bir servis kullanıyorsanız `IPmEmailSender`'ı uygulayıp `o.UseEmailSender<BenimGondericim>()` deyin.

**Akış:**
1. Giriş ekranında **Şifremi unuttum** → kullanıcı adı / e-posta girilir (`POST /api/pm/auth/forgot-password`).
2. Kullanıcının kayıtlı e-postasına **tek kullanımlık**, 30 dakika geçerli bir bağlantı gider (Türkçe ya da İngilizce, ekranın diline göre).
3. Bağlantı yönetim ekranının **yeni şifre** sayfasını açar. Kendi frontend'iniz varsa `o.UsePasswordReset("https://app.firma.com/reset-password")` ile bağlantı oraya `?token=...` ile gider; sayfanız `POST /api/pm/auth/reset-password` çağırır.
4. Yeni şifre kaydedilince kullanıcının tüm oturumları kapanır, kilidi varsa kalkar.

- Hesabın var olup olmadığı belli edilmez: istek her zaman 204 döner.
- Aynı kullanıcıya dakikada en fazla bir e-posta gider.
- E-posta gönderici tanımlı değilse özellik kapalıdır; giriş ekranında bağlantı görünmez, API 404 (`password_reset_disabled`) döner.

## Kendi şifresini değiştirme

Yönetim ekranında **Güvenlik** sayfasındaki (sağ üstteki isminiz de oraya götürür) **Şifremi değiştir** düğmesiyle. API: `POST /api/pm/auth/change-password` `{ "currentPassword": "...", "newPassword": "..." }`; giriş yapmış her kullanıcı kullanabilir. Diğer cihazlardaki oturumlar kapanır, bu oturum için yeni token'lar döner.

## Denetim kaydı

Kim, ne zaman, ne yaptı. Yönetim ekranında **Denetim kaydı** sayfasında işlem türüne göre filtrelenir ve kişi/hedef adına göre aranır.

Kaydedilenler: başarılı / başarısız girişler (nedeniyle), hesap kilitlenmesi, çıkış, şüpheli token kullanımı, şifre değiştirme / sıfırlama, kullanıcı oluşturma / güncelleme / silme / kilit açma / şifresinin admin tarafından değiştirilmesi, rol atamaları (**eklenen / çıkarılan roller**), rol oluşturma / güncelleme / silme, rol izin değişiklikleri (**eklenen / çıkarılan izinler**). IP adresi de tutulur.

- 90 günden eski kayıtlar açılışta silinir: `o.UseAuditLog(retentionDays: 180)` (0 = hiç silme). Kapatmak için `o.DisableAuditLog()`.
- Kendi uygulamanızın olaylarını da yazabilirsiniz:
  ```csharp
  public class OrdersController(IPmAuditLog audit) : ControllerBase
  {
      [HttpPost("{id}/cancel")]
      public async Task<IActionResult> Cancel(int id)
      {
          // ...
          await audit.WriteAsync("order_cancelled", "order", id.ToString(), $"Sipariş #{id}");
          return Ok();
      }
  }
  ```

## İstek kaydı (request logging)

Her HTTP isteğini kaydeder: **method, yol, query, durum kodu, süre, IP, User-Agent, Referer, giriş yapan kullanıcı, düştüğü Controller.Method, istek başlıkları, istek gövdesi, yanıt gövdesi** ve varsa **hata**. Varsayılan kapalıdır:

```csharp
o.UseRequestLogging();                       // veritabanına yazar (Pm_RequestLogs)

o.UseRequestLogging(log =>
{
    log.ToLogger();                          // ILogger'a da yaz → Serilog ile Elastic, Seq, dosya...
    log.To<ElasticRequestLogSink>();         // kendi hedefiniz
    log.ToDatabase(db => db.UseNpgsql(logConn));   // kayıtları ayrı bir veritabanına yaz
    log.Exclude("/health", "/metrics");
    log.Mask("tcKimlikNo", "iban");          // ek maskelenecek alanlar
    log.CaptureResponseBody = false;
    log.RetentionDays = 14;
});
```

Yönetim ekranında **İstek kayıtları** sayfasında method, durum (2xx/4xx/5xx), yol, kullanıcı ve IP'ye göre filtrelenir; satıra tıklayınca başlıklar ve gövdeler biçimlendirilmiş olarak açılır.

**Güvenlik ve performans:**
- `password`, `currentPassword`, `newPassword`, `accessToken`, `refreshToken`, `token`, `secret`, `apiKey`, `cardNumber`, `cvv`… alanları JSON, form ve query'de `***` yapılır. `Authorization` başlığı `Bearer ***`, `Cookie` `***` olarak yazılır.
- Sadece metin içerikler (JSON, XML, form, text) kaydedilir; dosya/resim gövdeleri kaydedilmez. Gövdeler en fazla 32 KB saklanır, fazlası kesilir.
- Kayıtlar istek anında değil, **arka planda toplu** yazılır; API yavaşlamaz. Kuyruk dolarsa kayıt atlanır, istek etkilenmez.
- Yönetim ekranının sayfası, Swagger, `/openapi`, `/health` ve kayıtları okuyan API kaydedilmez.
- Uygulama bir proxy / load balancer arkasındaysa gerçek istemci IP'si için ASP.NET Core'un `UseForwardedHeaders()` middleware'ini ekleyin.

**Elasticsearch'e yazmak** için iki yol var:

1. **ILogger ile (önerilen):** `log.ToLogger()` + Serilog'un Elasticsearch sink'i. Tüm alanlar (`RequestPath`, `StatusCode`, `UserName`, `RequestBody`…) yapılandırılmış özellik olarak gider.
2. **Kendi sink'iniz:**
   ```csharp
   public class ElasticRequestLogSink(IHttpClientFactory http) : IPmRequestLogSink
   {
       public async Task WriteAsync(IReadOnlyList<PmRequestLog> batch, CancellationToken ct)
       {
           var body = new StringBuilder();
           foreach (var e in batch)
               body.Append("{\"index\":{}}\n").Append(JsonSerializer.Serialize(e)).Append('\n');
           using var content = new StringContent(body.ToString(), Encoding.UTF8, "application/x-ndjson");
           await http.CreateClient("elastic").PostAsync("/request-logs/_bulk", content, ct);
       }
   }
   ```
   Kayıtlar arka planda toplu halde (varsayılan 200'lük gruplar) gelir.

## Hız sınırı (rate limiting)

Çok fazla istek gönderen kullanıcı ya da IP **429 Too Many Requests** alır; sunucunuz yoğun trafikte
ya da kötü niyetli isteklerde ayakta kalır. İki adımda açılır:

```csharp
builder.Services.AddPermissionManager(o =>
{
    // ...
    o.UseRateLimiting();   // varsayılanlarla: kullanıcı/IP başına dakikada 100, girişte IP başına dakikada 10
});

var app = builder.Build();
await app.InitializePermissionManagerAsync();

app.UseAuthentication();
app.UsePermissionManagerRateLimiting();   // UseAuthentication'dan SONRA (kullanıcı başına sayabilmek için)
app.UseAuthorization();
```

> `app.UsePermissionManagerRateLimiting()` satırını unutursanız sınır çalışmaz; uygulama açılışta loga uyarı yazar.

### Ayarlar

```csharp
using PermissionManager.RateLimiting;   // RateLimitKey, RateLimitAlgorithm

o.UseRateLimiting(r =>
{
    // Genel sınır: tüm isteklere uygulanır
    r.GlobalLimit(200, TimeSpan.FromMinutes(1));                       // kullanıcı ya da IP başına
    // r.GlobalLimit(1000, TimeSpan.FromMinutes(1), RateLimitKey.Ip);  // sadece IP'ye göre
    // r.DisableGlobalLimit();

    // Giriş, refresh, şifremi unuttum, şifre sıfırlama, şifre değiştirme: şifre denemeye karşı sıkı sınır
    r.AuthLimit(5, TimeSpan.FromMinutes(1));
    // r.DisableAuthLimit();

    // Ağır endpoint'ler için adlandırılmış kural
    r.AddPolicy("reports", 10, TimeSpan.FromMinutes(1));
    r.AddPolicy("upload", 3, TimeSpan.FromMinutes(1), RateLimitKey.User, RateLimitAlgorithm.FixedWindow);

    // Genel sınırın dışında kalacak yollar
    r.Exclude("/health", "/metrics");
});
```

Adlandırılmış kuralı endpoint'e bağlama (.NET'in kendi attribute'ları):

```csharp
using Microsoft.AspNetCore.RateLimiting;

[EnableRateLimiting("reports")]           // controller ya da action
public class ReportsController : ControllerBase { ... }

[DisableRateLimiting]                     // bu endpoint'e hiç sınır uygulanmaz (genel sınır dahil)
public IActionResult Ping() => Ok();

app.MapGet("/api/reports/daily", ...).RequireRateLimiting("reports");   // minimal API
app.MapGroup("/api/reports").RequireRateLimiting("reports");             // grubun tamamı
```

Bir istek hem genel sınıra hem de adlandırılmış kurala takılır; ikisinden biri dolunca 429 döner.

| Seçenek | Anlamı |
|---|---|
| `RateLimitKey.UserOrIp` (varsayılan) | Giriş yapmışsa kullanıcı başına, yapmamışsa IP başına sayar |
| `RateLimitKey.Ip` | IP başına |
| `RateLimitKey.User` | Kullanıcı başına (girişsiz isteklerde IP) |
| `RateLimitKey.Everyone` | Tek ortak sayaç (endpoint'in toplam kapasitesi) |
| `RateLimitAlgorithm.SlidingWindow` (varsayılan) | Son 1 dakikayı sayar, pencere başında ani sıfırlanma olmaz |
| `RateLimitAlgorithm.FixedWindow` | Her pencere başında sayaç sıfırlanır |
| `RateLimitAlgorithm.TokenBucket` | Limit kadar ani isteğe izin verir, kapasite pencere boyunca parça parça dolar |

`appsettings.json` ile de ayarlanabilir (`GetSection("PermissionManager").Bind(o)` kullanıyorsanız):

```json
"PermissionManager": {
  "RateLimiting": {
    "Enabled": true,
    "Global": { "PermitLimit": 200, "Window": "00:01:00" },
    "Auth": { "PermitLimit": 5, "Window": "00:01:00", "PartitionBy": "Ip" },
    "Policies": { "reports": { "PermitLimit": 10, "Window": "00:01:00" } },
    "ExcludedPaths": [ "/health" ]
  }
}
```

### Yanıt

```http
HTTP/1.1 429 Too Many Requests
Retry-After: 42

{ "error": "Too many requests", "code": "rate_limited", "retryAfterSeconds": 42, "details": ["42"] }
```

Yönetim ekranı bunu "Çok fazla istek gönderildi. 42 saniye sonra tekrar deneyin." diye gösterir.
Reddedilen istekler loga uyarı olarak yazılır; istek kaydı açıksa "İstek kayıtları" sayfasında 429 olarak görünür.

### Notlar
- **Sunucu arkasında proxy / load balancer varsa** (Nginx, IIS, Azure, Cloudflare...) IP adresi proxy'nin adresi görünür
  ve herkes aynı sayaca düşer. `app.UseForwardedHeaders(...)` ile gerçek IP'yi alın (`UsePermissionManagerRateLimiting`'den önce).
- Sayaçlar **sunucu belleğinde** tutulur; birden fazla sunucu çalıştırıyorsanız her sunucu kendi sayacını tutar
  (2 sunucuda dakikada 100 → toplamda en fazla ~200).
- Genel sınırı açmasanız bile `PmRateLimitPolicies.Auth` (`"pm-auth"`) adı paket tarafından kullanılır; kendi kuralınıza bu adı vermeyin.
- Kendi `builder.Services.AddRateLimiter(...)` ayarınız varsa adlandırılmış kurallarınızı orada da ekleyebilirsiniz;
  ama `GlobalLimiter`'ı ayrıca ayarlamayın (paketinkinin yerine geçer).

## Aktif oturumlar

Her giriş bir **oturum** (cihaz) açar: hangi tarayıcı/cihaz, IP, giriş zamanı ve son etkinlik tutulur.
Refresh token yenilendikçe oturum devam eder; çıkış yapınca kapanır.

- **Güvenlik** sayfasında kendi oturumlarınızı görür, tek tek ya da "Diğer oturumları kapat" ile kapatırsınız.
- SuperAdmin, **Kullanıcılar → kullanıcı → Aktif oturumlar** bölümünde kullanıcının oturumlarını görür ve kapatır.
- Kapatılan oturumun **access token'ı da hemen geçersiz olur** (15 dakikalık süresinin dolmasını beklemez), refresh token'ı çalışmaz.
- Şifre değiştirince diğer cihazlardaki oturumlar kapanır, bu cihaz devam eder. Kullanıcı pasif yapılınca ya da
  admin şifresini değiştirince tüm oturumları kapanır.

```js
const list = await pm.sessions.list();   // [{ id, deviceName: "Chrome · macOS", ipAddress, createdAt, lastSeenAt, isCurrent }]
await pm.sessions.revoke(list[1].id);
await pm.sessions.revokeOthers();
```

Kendi kodunuzda: `IPmSessionService` enjekte edin (`ListAsync`, `RevokeAsync`, `RevokeAllAsync`).

> Oturum kontrolü paketin izin filtresinde yapılır: controller'lar ve `RequirePermission` ile korunan minimal API'ler.
> Paketin dışında kalan, sadece `[Authorize]` kullanan endpoint'lerde kapatılan oturumun token'ı süresi dolana kadar çalışır.

## E-posta şifreleme

Kullanıcı e-postaları veritabanında **şifreli** tutulabilir. Veritabanı yedeği ya da tablosu sızsa bile e-postalar okunamaz.
Giriş, "şifremi unuttum", benzersizlik kontrolü ve yönetim ekranı normal çalışmaya devam eder.

```csharp
builder.Services.AddPermissionManager(o =>
{
    // ...
    o.UseEmailEncryption(builder.Configuration["PmEmailKey"]!);
});
```

Anahtarı üretin ve **kodda değil** ortam değişkeninde / secret store'da tutun:

```bash
openssl rand -base64 32
export PmEmailKey="buraya-uretilen-anahtar"      # ya da: dotnet user-secrets set PmEmailKey "..."
```

Nasıl çalışır:

- E-posta **AES-256-GCM** ile şifrelenir (her kayıtta rastgele nonce; aynı e-posta iki kez aynı görünmez).
- Arama için e-postanın **HMAC-SHA256** özeti de saklanır; giriş ve "bu e-posta kullanılıyor mu?" kontrolü şifreyi çözmeden bu özetle yapılır.
- Şifreleme ve özet anahtarları verdiğiniz anahtardan (HKDF ile) ayrı ayrı türetilir.
- Veritabanında değer `pm1:...` diye başlar. Ek kolon ya da tablo yoktur, mevcut veritabanıyla çalışır.
- Yönetim API'si ve ekranı (sadece SuperAdmin) e-postaları **çözülmüş** gösterir.
- Denetim kaydında e-postalar kısaltılır (`v***@firma.com`); istek kaydında `email` alanı `***` olur.

**Mevcut veritabanı:** şifrelemeyi sonradan açarsanız, açık duran e-postalar uygulama açılırken otomatik şifrelenir.

**Kapatmak için:** anahtarı vererek `o.DisableEmailEncryption(anahtar)` yazın; açılışta e-postalar çözülüp açık hale getirilir.
Sonra bu satırı silebilirsiniz.

Güvenlik kontrolleri:

- Veritabanında şifreli e-posta varken anahtar verilmezse ya da **anahtar yanlışsa uygulama açılmaz** (veri bozulmasın diye açık bir hata verir).
- Anahtar en az 32 karakter (ya da 32 byte'lık base64) olmalı.
- Şifreleme açıkken e-posta en fazla 128 karakter olabilir (şifreli hali 256 karakterlik kolona sığmalı).

> ⚠️ **Anahtarı kaybederseniz e-postalar geri alınamaz.** Kullanıcılar kullanıcı adıyla girebilir ama e-postaları
> yeniden girilmesi gerekir. Anahtarı güvenli bir yerde yedekleyin.

### Anahtarı değiştirme

Anahtar sızdıysa ya da politika gereği yenilemek istiyorsanız yeni anahtarı verin, eskisini `oldKeys` olarak ekleyin:

```csharp
o.UseEmailEncryption(builder.Configuration["PmEmailKey"]!,
                     oldKeys: builder.Configuration["PmEmailKeyOld"]!);
```

1. Uygulama açılırken eski anahtarla şifreli e-postaları çözer ve **hemen yeni anahtarla yeniden şifreler**.
   E-postalar hiçbir an veritabanında açık kalmaz; giriş ve arama kesintisiz çalışır. Logda kaç kaydın taşındığı yazar.
2. Geçiş tek açılışta biter. Sonra `oldKeys`'i kaldırın ve eski anahtarı silin.

- Birden fazla eski anahtar verilebilir: `oldKeys: new[] { eski1, eski2 }`.
- Herhangi bir e-posta verilen anahtarların hiçbiriyle çözülemezse **uygulama açılmaz** ve hiçbir kayıt değiştirilmez.
- Birden fazla sunucu çalıştırıyorsanız hepsini aynı anda yeni ayarla güncelleyin: eski ayarla kalan sunucu yeni anahtarla şifrelenmiş e-postaları okuyamaz.
- Şifrelemeyi kapatırken de eski anahtarlar verilebilir: `o.DisableEmailEncryption(anahtar, oldKeys: eski)`.
- `appsettings.json` ile: `"EmailEncryption": { "Enabled": true, "Key": "...", "OldKeys": [ "..." ] }`.

## Frontend yardımcısı (pm-client.js)

Frontend'inizde (düz HTML, React, Vue, Angular...) giriş, token yenileme ve **izne göre buton/menü gösterme** için
hazır bir JavaScript dosyası gelir. Bağımlılığı yoktur; paket onu otomatik olarak sunar:

| Adres | İçerik |
|---|---|
| `/pm-client.js` | Kütüphane |
| `/pm-client.d.ts` | TypeScript tip tanımları |

> Frontend yardımcısı sadece arayüzü kolaylaştırır. **Asıl kontrol her zaman sunucudadır**: buton gizlense bile
> izni olmayan istek 403 alır.

### Düz HTML

```html
<script src="https://api.firmaniz.com/pm-client.js"></script>
<script>
  const pm = PermissionManagerClient.create();   // API adresi script'in adresinden bulunur (…/api/pm)
  pm.bindDom();                                  // data-pm-* özniteliklerini uygula ve güncel tut
  pm.init();                                     // kayıtlı oturum varsa izinleri yükle

  async function girisYap() {
    await pm.login("ali", "Sifre123");           // kullanıcı adı ya da e-posta (giriş moduna göre)
  }
</script>

<button data-pm-permission="Products.Delete">Sil</button>
<button data-pm-permission="Products.Create" data-pm-mode="disable">Ekle</button>
<nav data-pm-authenticated>…</nav>
<form data-pm-anonymous>…giriş formu…</form>
```

| Öznitelik | Görünür olduğu durum |
|---|---|
| `data-pm-permission="A.B"` | Kullanıcının izni varsa. Virgülle birden fazla: **herhangi biri** yeterli |
| `data-pm-permission-all="A.B,C.D"` | **Hepsi** varsa |
| `data-pm-role="Muhasebe"` | Rollerinden biri buysa (SuperAdmin her zaman) |
| `data-pm-authenticated` | Giriş yapmışsa |
| `data-pm-anonymous` | Giriş yapmamışsa |
| `data-pm-mode="disable"` | Gizlemek yerine **pasif** yapar (`disabled`) |

Elementler `hidden` ile gizlenir. CSS'inizde `display: flex` gibi kurallar varsa şunu ekleyin: `[hidden] { display: none !important; }`

Çalışan örnek: örnek projeyi çalıştırıp `http://localhost:5080/demo.html` adresini açın (`samples/SampleApi/wwwroot/demo.html`).

### JavaScript API

```js
const pm = PermissionManagerClient.create({
  baseUrl: "https://api.firmaniz.com/api/pm",   // PermissionManager API'si
  apiUrl: "https://api.firmaniz.com",           // api("GET", "/api/products") için taban adres
  storage: "local",                             // "local" | "session" | "memory" | kendi nesneniz
  onSessionExpired: () => location.href = "/login"
});

await pm.login("ali", "Sifre123");      // hata: err.code = invalid_credentials | account_locked | rate_limited
pm.can("Products.Delete");              // true / false (SuperAdmin her zaman true)
pm.canAny("Products.Create", "Products.Update");
pm.canAll(["Orders.GetAll", "Orders.Cancel"]);
pm.hasRole("Muhasebe");
pm.user;                                // { id, userName, isSuperAdmin, roles, permissions }

const products = await pm.api("GET", "/api/products");          // token eklenir, JSON döner
await pm.api("POST", "/api/products", { name: "Klavye" });
const res = await pm.fetch("https://api.firmaniz.com/api/files/1"); // normal fetch, token eklenmiş

await pm.changePassword("eski", "yeni");
await pm.forgotPassword("ali@firma.com", "tr");
await pm.resetPassword(tokenFromLink, "yeni");
await pm.loadUser();                    // izinleri yeniden yükle (admin rol değiştirdiyse)
await pm.logout();                      // refresh token sunucuda da iptal edilir

const stop = pm.subscribe((state, reason) => { /* login | logout | refresh | user | expired */ });
```

Hatalar `PmError` olarak gelir: `err.status`, `err.code` (`forbidden`, `rate_limited`, `session_expired`...),
`err.permission` (403'te eksik izin), `err.retryAfterSeconds` (429'da).

Otomatik yapılanlar:

- Access token süresi dolmadan (30 sn kala) refresh token ile **sessizce yenilenir**; sunucu 401 dönerse bir kez yenilenip istek tekrarlanır.
- Aynı anda giden istekler **tek bir** yenileme isteği paylaşır (refresh token rotation ile uyumlu).
- Refresh token da geçersizse oturum kapatılır ve `onSessionExpired` çağrılır.
- Bir sekmede çıkış yapılırsa diğer sekmeler de çıkış yapar (`storage: "local"` iken).

### React

```jsx
import PermissionManagerClient from "./pm-client";      // pm-client.js + pm-client.d.ts'i projenize kopyalayın
import { useSyncExternalStore } from "react";

export const pm = PermissionManagerClient.create({ baseUrl: "https://api.firmaniz.com/api/pm" });
pm.init();

export function usePm() {
  return useSyncExternalStore(pm.subscribe, pm.getState);   // { isAuthenticated, user }
}

export function Can({ permission, children }) {
  usePm();
  return pm.can(permission) ? children : null;
}

// <Can permission="Products.Delete"><button>Sil</button></Can>
```

### Vue

```js
import { reactive } from "vue";
import PermissionManagerClient from "./pm-client";

export const pm = PermissionManagerClient.create({ baseUrl: "https://api.firmaniz.com/api/pm" });
export const auth = reactive({ user: null });
pm.subscribe((state) => { auth.user = state.user; });
pm.init();

// Şablonda: <button v-if="auth.user && pm.can('Products.Delete')">Sil</button>
```

Dosyayı projenize kopyalamak için: `src/PermissionManager/Client/pm-client.js` ve `pm-client.d.ts`
(ya da çalışan uygulamadan `/pm-client.js` ve `/pm-client.d.ts` indirin).

Notlar:

- Frontend başka bir adresteyse (ör. `localhost:3000` → API `localhost:5080`) API'de **CORS** açmanız gerekir:
  `builder.Services.AddCors(...)` + `app.UseCors(...)` (`Authorization` başlığına izin verin).
- Token varsayılan olarak `localStorage`'da tutulur. Daha sıkı güvenlik için `storage: "memory"` (sayfa yenilenince çıkış) ya da
  `storage: "session"` (sekme kapanınca çıkış) kullanın. Her durumda sitenizi XSS'e karşı koruyun.
- Kapatmak için `"EnableClientScript": false`, adresini değiştirmek için `"ClientScriptPath": "/assets/pm.js"`.

## Önbellek: Memory mi Redis mi?

Her istekte veritabanına gitmemek için kullanıcı izinleri önbellekte tutulur. Hangisinin kullanılacağına `Program.cs` içinde siz karar verirsiniz:

```csharp
builder.Services.AddPermissionManager(o =>
{
    // ...
    o.UseMemoryCache();                     // varsayılan, yazmasanız da bu
    // o.UseRedisCache("localhost:6379");   // Redis
    // o.UseDistributedCache();             // uygulamada kayıtlı başka bir IDistributedCache
});
```

| | Memory (varsayılan) | Redis |
|---|---|---|
| Ne zaman | Tek sunucu | Birden fazla sunucu / container / load balancer |
| Kurulum | Yok | Çalışan bir Redis |
| Yetki değişince | Anında yansır | Tüm sunuculara anında yansır |

- Redis modunda paket **kendi Redis bağlantısını** kurar; uygulamanızın kendi cache ayarlarına dokunmaz. Anahtarlar `PermissionManager:` önekiyle yazılır (`UseRedisCache(conn, "Uygulamam:")` ile değiştirilebilir).
- Redis'e ulaşılamazsa uygulama çökmez: izinler veritabanından okunmaya devam eder, log'a uyarı yazılır.
- appsettings'ten de seçilebilir: `"CacheMode": "Redis", "RedisConnectionString": "localhost:6379"`.
- Önbellek süresi `PermissionCacheDuration` ile ayarlanır (varsayılan 10 dakika).

## Veriler güvende mi?

Evet. Paket açılışta **hiçbir tabloyu veya kaydı silmez**:

- Veritabanı yoksa oluşturur. Varsa dokunmaz; sadece **eksik `Pm_` tablolarını ve kolonlarını** ekler. Paketin yeni bir sürümü yeni tablo ya da kolon getirdiğinde mevcut veritabanı açılışta otomatik güncellenir. Var olan kolonlar asla silinmez ya da değiştirilmez. Aynı anda açılan birden fazla sunucu da sorun çıkarmaz.
- Kullanıcılar, roller ve atamalar her restart'ta olduğu gibi kalır.
- Şifreler tuzlu (salt) PBKDF2 ile hash'lenir. E-postalar istenirse şifreli tutulur (bkz. [E-posta şifreleme](#e-posta-şifreleme)).
- Yeni controller/method'lar izin listesine **eklenir**, mevcut izinler güncellenir.
- Koddan kaldırılan bir method'un izni ve atamaları **korunur**, yönetim ekranında "Kodda yok" diye işaretlenir. Method geri gelirse atamalar aynen geçerli olur. Bunları otomatik temizletmek isterseniz `"RemoveStalePermissions": true` yapın.

## Testler

```bash
dotnet test
```

`tests/PermissionManager.Tests` her testte uygulamayı bellekte (TestServer) ve ayrı bir SQLite veritabanıyla ayağa kaldırır, HTTP üzerinden dener. Kapsanan konular: istek kaydı (maskeleme, kullanıcı/endpoint/query, 4xx/5xx ve hatalar, hariç yollar, özel sink, ayrı veritabanı), şifre kuralları, kendi şifresini değiştirme, şifremi unuttum / sıfırlama (tek kullanım, süre, dil, özel bağlantı, dakikada bir e-posta), denetim kaydı, hata kodları, SuperAdmin endpoint'lerinin Swagger'da gizlenmesi, refresh token (yenileme, tekrar kullanım tespiti, çıkış, şifre değişimi), hesap kilitleme, eski veritabanına yeni tabloların eklenmesi, otomatik izin keşfi, 401/403 davranışları, rol izinleri ve birden fazla rolün birleşmesi, kullanıcıya doğrudan izin verilememesi, yetki değişikliğinin anında uygulanması (Memory ve Distributed cache), pasif/silinen kullanıcı, üç giriş yöntemi, e-posta benzersizliği, ilk admin oluşturma, restart sonrası verinin korunması ve yönetim ekranı.

## Notlar

- Eski bir sürümden yükseltiyorsanız: kullanıcıya doğrudan verilen izinler artık kullanılmaz. Veritabanınızda `Pm_UserPermissions` tablosu varsa hiçbir şey okumaz; isterseniz elle silebilirsiniz.
- Yönetim ekranı token'ı tarayıcı sekmesinin `sessionStorage`'ında tutar, sekme kapanınca silinir. Canlıda HTTPS kullanın.
- **Canlıya çıkmadan önce** `Jwt.SigningKey`'i ve örnekteki admin şifresini değiştirin. Anahtarı user-secrets veya ortam değişkeninde tutun.
- Varsayılan önbellek bellek içidir. Birden fazla sunucuda (load balancer) çalışıyorsanız `UseRedisCache(...)` kullanın; aksi halde bir sunucudaki yetki değişikliği diğerlerine `PermissionCacheDuration` kadar gecikmeyle yansır.
- Silinen veya pasif yapılan kullanıcının token'ı, süresi dolmasa bile hemen reddedilir.
- Hesap kilitleme var olan hesapları korur. Olmayan kullanıcı adlarıyla yapılan toplu denemelere karşı login endpoint'ine ASP.NET Core rate limiting de eklemeniz önerilir.
- Yeni tablolar otomatik eklenir; ancak paket ileride var olan bir tabloya **kolon** eklerse bu otomatik yapılmaz. Bu yüzden yeni bilgiler ayrı tablolarda tutulur.
- Eski SQL Server (2014 ve öncesi) kullanıyorsanız: `db.UseSqlServer(conn, o => o.UseCompatibilityLevel(120))`.
