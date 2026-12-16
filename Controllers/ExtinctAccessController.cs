using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.Mvc;

namespace AnimalDatabase.Api.Controllers;

[ApiController]
[Route("api/extinct-access")]
public sealed class ExtinctAccessController(IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public IActionResult Get()
    {
        Response.Headers.CacheControl = "no-store";
        var adminOnly = configuration.GetValue("Extinct:AdminOnly", true);
        var role = RoleResolver.Resolve(configuration, Request.Headers[AdminKey.HeaderName].ToString());
        return Ok(new { adminOnly, allowed = !adminOnly || role == Role.Admin });
    }
}