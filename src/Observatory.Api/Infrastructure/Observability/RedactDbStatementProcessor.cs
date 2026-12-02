using System.Diagnostics;
using OpenTelemetry;

namespace Observatory.Api.Infrastructure.Observability;

public sealed class RedactDbStatementProcessor(ObservabilityOptions options)
    : BaseProcessor<Activity>
{
    public override void OnEnd(Activity data)
    {
        if (options.RecordDbStatement)
        {
            return;
        }

        data.SetTag("db.statement", null);
        data.SetTag("db.query.text", null);
        data.SetTag("db.connection_string", null);
        data.SetTag("db.npgsql.data_source", null);
    }
}
