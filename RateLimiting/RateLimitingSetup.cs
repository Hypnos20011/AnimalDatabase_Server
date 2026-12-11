using System.Globalization;
using System.Threading.RateLimiting;
using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.RateLimiting;

public static class RateLimitingSetup
{
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitSettings>().Bind(configuration.GetSection(RateLimitSettings.SectionName));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteRejection;

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                PerClient(context, settings => settings.GlobalPerWindow, false));

            options.AddPolicy(RateLimitPolicies.WikipediaImport, context =>
                PerClient(context, settings => settings.WikipediaImportPerWindow, false));
            options.AddPolicy(RateLimitPolicies.SearchLog, context =>
                PerClient(context, settings => settings.SearchLogPerWindow, true));
            options.AddPolicy(RateLimitPolicies.AdminCheck, context =>
                PerClient(context, settings => settings.AdminCheckPerWindow, false));
            options.AddPolicy(RateLimitPolicies.CommonsCandidates, context =>
                PerClient(context, settings => settings.CommonsCandidatesPerWindow, false));
            options.AddPolicy(RateLimitPolicies.AiTextDraft, context =>
                PerClient(context, settings => settings.AiTextDraftPerWindow, false,
                    settings => settings.AiTextDraftWindowSeconds));
        });

        return services;
    }

    private static RateLimitSettings Settings(HttpContext context)
    {
        return context.RequestServices.GetRequiredService<IOptions<RateLimitSettings>>().Value;
    }

    private static TimeSpan Window(RateLimitSettings settings)
    {
        return TimeSpan.FromSeconds(Math.Max(1, settings.WindowSeconds));
    }

    private static RateLimitPartition<string> PerClient(HttpContext context, Func<RateLimitSettings, int> permits,
        bool allowAdmin, Func<RateLimitSettings, int>? windowSeconds = null)
    {
        var settings = Settings(context);
        if (!settings.Enabled)
        {
            return RateLimitPartition.GetNoLimiter("off");
        }

        if (allowAdmin && HasValidAdminKey(context))
        {
            return RateLimitPartition.GetNoLimiter("admin");
        }

        var limit = Math.Max(1, permits(settings));
        var window = windowSeconds is null
            ? Window(settings)
            : TimeSpan.FromSeconds(Math.Max(1, windowSeconds(settings)));
        return RateLimitPartition.GetFixedWindowLimiter(ClientIp.PartitionKey(context), _ =>
            new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = window,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    }

    private static bool HasValidAdminKey(HttpContext context)
    {
        var configured = context.RequestServices.GetRequiredService<IConfiguration>()[AdminKey.ConfigurationKey];
        if (string.IsNullOrWhiteSpace(configured))
        {
            return false;
        }

        return AdminKey.Matches(configured, context.Request.Headers[AdminKey.HeaderName].ToString());
    }

    private static async ValueTask WriteRejection(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var settings = Settings(context.HttpContext);
        var policy = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        var policyWindow = policy == RateLimitPolicies.AiTextDraft
            ? TimeSpan.FromSeconds(Math.Max(1, settings.AiTextDraftWindowSeconds))
            : Window(settings);
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var value)
            ? value
            : policyWindow;
        var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        response.ContentType = "text/plain; charset=utf-8";
        var message = policy == RateLimitPolicies.CommonsCandidates
            ? "Too many photo searches. Wait a moment and try again."
            : policy == RateLimitPolicies.AiTextDraft
                ? "Too many AI drafts this hour. Wait a few minutes and try again."
                : $"Too many requests. Try again in {seconds} seconds.";
        await response.WriteAsync(message, cancellationToken);
    }
}