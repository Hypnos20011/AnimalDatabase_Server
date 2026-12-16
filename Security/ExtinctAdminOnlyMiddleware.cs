namespace AnimalDatabase.Api.Security;

public sealed class ExtinctAdminOnlyMiddleware(RequestDelegate next)
{
    private const string ExtinctPath = "/api/extinct";

    public async Task InvokeAsync(HttpContext context, IConfiguration configuration)
    {
        if (!configuration.GetValue("Extinct:AdminOnly", true) || !IsExtinctPath(context.Request.Path))
        {
            await next(context);
            return;
        }

        context.Response.OnStarting(static state =>
        {
            var response = (HttpResponse)state;
            response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        }, context.Response);

        var failure = RequireRoleAttribute.CheckAuthorization(context, Role.Admin);
        if (failure is { } result)
        {
            context.Response.StatusCode = result.StatusCode;
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(result.Message);
            return;
        }

        await next(context);
    }

    private static bool IsExtinctPath(PathString path)
    {
        var value = path.Value;
        return value is not null && (value.Equals(ExtinctPath, StringComparison.OrdinalIgnoreCase) ||
                                     value.StartsWith(ExtinctPath + "/", StringComparison.OrdinalIgnoreCase));
    }
}