namespace AnimalDatabase.Api.Security;

public sealed class SectionFilesAdminOnlyMiddleware(RequestDelegate next, TimeProvider timeProvider)
{
    private static readonly Section[] Sections =
    [
        new(SectionAccessCookie.GameSection, "/game", "Game:AdminOnly", SectionAccessCookie.GameName,
            "/admin?returnUrl=%2Fgame%2F"),
        new(SectionAccessCookie.ExtinctSection, "/extinct", "Extinct:AdminOnly", SectionAccessCookie.ExtinctName,
            "/admin?returnUrl=%2Fextinct%2F")
    ];

    public async Task InvokeAsync(HttpContext context, IConfiguration configuration)
    {
        var section = Sections.FirstOrDefault(candidate => IsSectionPath(context.Request.Path, candidate.Path));
        if (section is null || !configuration.GetValue(section.Setting, true))
        {
            await next(context);
            return;
        }

        context.Response.OnStarting(static state =>
        {
            var response = (HttpResponse)state;
            response.Headers.CacheControl = "private, no-store";
            return Task.CompletedTask;
        }, context.Response);

        var adminKey = configuration[AdminKey.ConfigurationKey];
        var providedKey = context.Request.Headers[AdminKey.HeaderName].ToString();
        var hasAdminKey = !string.IsNullOrWhiteSpace(adminKey) && AdminKey.Matches(adminKey, providedKey);
        var hasValidCookie = SectionAccessCookie.IsValid(adminKey, section.Name,
            context.Request.Cookies[section.CookieName], timeProvider.GetUtcNow().ToUnixTimeSeconds());
        if (hasAdminKey || hasValidCookie)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        if (IsBrowserNavigation(context.Request))
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync(
                $"<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Admin access required</title></head><body><p>This section is only available to the administrator right now.</p><p><a href=\"{section.ReturnUrl}\">Open the admin page</a></p></body></html>");
            return;
        }

        context.Response.ContentType = "text/plain; charset=utf-8";
        if (!HttpMethods.IsHead(context.Request.Method))
        {
            await context.Response.WriteAsync("Admin access is required.");
        }
    }

    private static bool IsSectionPath(PathString path, string prefix)
    {
        var value = path.Value;
        return value is not null && (value.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                                     value.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsBrowserNavigation(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method) ||
            !request.Headers["Accept"].ToString().Split(',').Any(value =>
                value.Split(';', 2)[0].Trim().Equals("text/html", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var path = request.Path.Value ?? string.Empty;
        var lastSegment = path.TrimEnd('/').Split('/').LastOrDefault();
        return path.EndsWith("/", StringComparison.Ordinal) || string.IsNullOrEmpty(Path.GetExtension(lastSegment));
    }

    private sealed record Section(string Name, string Path, string Setting, string CookieName, string ReturnUrl);
}