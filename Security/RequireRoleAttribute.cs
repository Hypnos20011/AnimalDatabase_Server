using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AnimalDatabase.Api.Security;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireRoleAttribute : Attribute, IAuthorizationFilter
{
    public const string RoleItemKey = "AnimalDatabase.Api.Security.Role";

    private readonly Role _requiredRole;

    public RequireRoleAttribute(Role requiredRole)
    {
        _requiredRole = requiredRole;
    }

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var failure = CheckAuthorization(context.HttpContext, _requiredRole);
        if (failure is { } result)
        {
            context.Result = new ObjectResult(result.Message)
            {
                StatusCode = result.StatusCode
            };
        }
    }

    internal static (int StatusCode, string Message)? CheckAuthorization(HttpContext httpContext, Role requiredRole)
    {
        var configuration = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var configuredAdminKey = configuration[AdminKey.ConfigurationKey];
        if (string.IsNullOrWhiteSpace(configuredAdminKey))
        {
            return (StatusCodes.Status503ServiceUnavailable,
                "Editing is turned off because no admin key is configured.");
        }

        var provided = httpContext.Request.Headers[AdminKey.HeaderName].ToString();
        var role = RoleResolver.Resolve(configuration, provided);

        if (role is null)
        {
            return (StatusCodes.Status401Unauthorized, "A valid admin key is required.");
        }

        httpContext.Items[RoleItemKey] = role.Value;
        if (requiredRole == Role.Admin && role != Role.Admin)
        {
            return (StatusCodes.Status403Forbidden, "Admin access is required.");
        }

        return null;
    }
}