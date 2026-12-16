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

    [HttpPost]
    public IActionResult Open()
    {
        Response.Headers.CacheControl = "no-store";
        var failure = RequireRoleAttribute.CheckAuthorization(HttpContext, Role.Admin);
        if (failure is { } result)
        {
            return StatusCode(result.StatusCode, result.Message);
        }

        var adminKey = configuration[AdminKey.ConfigurationKey]!;
        var expiry = DateTimeOffset.UtcNow.AddDays(SectionAccessCookie.LifetimeDays).ToUnixTimeSeconds();
        Response.Cookies.Append(SectionAccessCookie.ExtinctName,
            SectionAccessCookie.CreateToken(adminKey, SectionAccessCookie.ExtinctSection, expiry),
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                MaxAge = TimeSpan.FromDays(SectionAccessCookie.LifetimeDays),
                Path = SectionAccessCookie.ExtinctPath
            });
        return NoContent();
    }

    [HttpDelete]
    public IActionResult Close()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Cookies.Delete(SectionAccessCookie.ExtinctName, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = SectionAccessCookie.ExtinctPath
        });
        return NoContent();
    }
}