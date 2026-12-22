using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PermissionManager.Authorization;

namespace SampleApi.Controllers;

[ApiController]
[Route("api/orders")]
[PermissionGroup("Orders")]
public class OrdersController : ControllerBase
{
    /// <summary>Needs the permission: Orders.GetAll</summary>
    [HttpGet]
    [PermissionDisplay("List orders")]
    public IActionResult GetAll() => Ok(new[] { new { Id = 1, Total = 1150m } });

    /// <summary>Needs the permission: Orders.Cancel</summary>
    [HttpPost("{id:int}/cancel")]
    [PermissionDisplay("Cancel order")]
    public IActionResult Cancel(int id) => Ok(new { Id = id, Status = "Cancelled" });

    /// <summary>Any signed-in user; not shown in the permission list.</summary>
    [HttpGet("my-summary")]
    [SkipPermissionCheck]
    public IActionResult MySummary() => Ok(new { User = User.Identity?.Name, OpenOrders = 0 });

    /// <summary>Public (no token needed).</summary>
    [HttpGet("public-info")]
    [AllowAnonymous]
    public IActionResult PublicInfo() => Ok(new { Message = "This endpoint is public." });
}
