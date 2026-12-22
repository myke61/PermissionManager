using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PermissionManager.Authorization;

namespace PermissionManager.Tests.TestControllers;

/// <summary>İzin gerektiren endpoint'ler: Products.GetAll, Products.GetById, Products.Delete</summary>
[ApiController]
[Route("api/test/products")]
[PermissionGroup("Ürünler")]
public class ProductsController : ControllerBase
{
    [HttpGet]
    [PermissionDisplay("Ürünleri listele")]
    public IActionResult GetAll() => Ok(new[] { "Klavye", "Mouse" });

    [HttpGet("{id:int}")]
    public IActionResult GetById(int id) => Ok(id);

    [HttpDelete("{id:int}")]
    [PermissionDisplay("Ürün sil", Description = "Ürünü kalıcı olarak siler")]
    public IActionResult Delete(int id) => NoContent();
}

[ApiController]
[Route("api/test/system")]
[SuperAdminOnly]
public class SystemController : ControllerBase
{
    [HttpPost("reset-cache")]
    public IActionResult ResetCache() => Ok("ok");
}

[ApiController]
[Route("api/test/open")]
public class OpenController : ControllerBase
{
    [HttpGet("public")]
    [AllowAnonymous]
    public IActionResult Public() => Ok("herkese açık");

    [HttpGet("boom")]
    [AllowAnonymous]
    public IActionResult Boom() => throw new InvalidOperationException("Test hatası");

    [HttpGet("any-user")]
    [SkipPermissionCheck]
    public IActionResult AnyUser() => Ok("giriş yapan herkes");
}
