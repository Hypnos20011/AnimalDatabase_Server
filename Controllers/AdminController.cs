using AnimalDatabase.Api.RateLimiting;
using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/admin")]
public class AdminController : ControllerBase
{

    [HttpGet("check")]
    [EnableRateLimiting(RateLimitPolicies.AdminCheck)]
    [RequireRole(Role.Tester)]
    public IActionResult Check()
    {
        var role = (Role)HttpContext.Items[RequireRoleAttribute.RoleItemKey]!;
        return Ok(new { role = role.ToString().ToLowerInvariant() });
    }

}