using System.Diagnostics;

namespace Observatory.Api.Infrastructure.Observability;

public static class PlatformActivitySource
{
    public const string Name = "Observatory.Platform";

    private static readonly ActivitySource Source = new(Name, "0.1.0");

    public static Activity? Start(
        string name,
        string operation,
        string? tenantId = null,
        ActivityKind kind = ActivityKind.Internal)
    {
        var activity = Source.StartActivity(name, kind);
        if (activity is null)
        {
            return null;
        }

        activity.SetTag("observatory.operation", operation);
        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            activity.SetTag("tenant_id", tenantId);
        }

        return activity;
    }

    public static void Complete(Activity? activity, string outcome)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetTag("outcome", outcome);
        if (string.Equals(outcome, "failed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(outcome, "error", StringComparison.OrdinalIgnoreCase))
        {
            activity.SetStatus(ActivityStatusCode.Error);
        }
    }

    public static void Fail(Activity? activity, Exception exception)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error, exception.Message);
        activity.AddException(exception);
    }
}
