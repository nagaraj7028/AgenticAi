using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using TravelPlanner.Api.Observability;

namespace TravelPlanner.Api.Http;

public static class RateLimiting
{
    // Applied to endpoints that call the AI model: each call costs quota and money.
    public const string AiPolicy = "ai";

    public static IServiceCollection AddAiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitsPerMinute = configuration.GetValue("RateLimiting:AiRequestsPerMinute", 20);
        if (permitsPerMinute < 1)
        {
            throw new InvalidOperationException("RateLimiting:AiRequestsPerMinute must be at least 1.");
        }

        services.AddRateLimiter(options =>
        {
            // Partitioned by client IP, not X-User-Id: clients choose their own user id, so it can't be trusted for limits.
            options.AddPolicy(AiPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = permitsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, _) =>
            {
                Telemetry.RateLimitRejections.Add(1, new KeyValuePair<string, object?>("path", context.HttpContext.Request.Path.Value));
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                await context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails =
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Too many requests",
                        Detail = "You're sending requests too quickly. Please wait a minute and try again.",
                    },
                });
            };
        });

        return services;
    }
}
