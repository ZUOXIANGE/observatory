using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Observatory.Api.Contracts;
using Observatory.Api.Infrastructure.DependencyInjection;
using Observatory.Api.Infrastructure.Observability;
using Observatory.Api.Infrastructure.Persistence;
using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Alerting.Notifications;
using Observatory.Api.Modules.Query;

namespace Observatory.Api.Modules.Alerting;

public sealed record AlertEvaluationResult(
    Guid RuleId,
    string State,
    string PreviousState,
    double? Value,
    bool Silenced,
    DateTimeOffset EvaluatedAt,
    string? Message);

public sealed record AlertDryRunResult(
    double? Value,
    bool Condition,
    string Sql,
    DateTimeOffset EvaluatedAt);

[RegisterScoped]
public sealed class AlertEvaluationService(
    PlatformDbContext db,
    SqlGuard sqlGuard,
    TenantTableCatalogCache tableCatalog,
    TenantQueryGate queryGate,
    ITelemetryQueryDriver driver,
    NotificationChannelRegistry notificationChannels,
    PlatformMetrics metrics,
    TimeProvider clock,
    ILogger<AlertEvaluationService> logger)
{
    public async Task<OperationResult<AlertEvaluationResult>> EvaluateRuleAsync(
        Guid ruleId,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        using var activity = PlatformActivitySource.Start(
            "alert.evaluate",
            "alert.evaluate",
            tenantId.ToString());
        activity?.SetTag("alert.rule_id", ruleId);
        var rule = await db.AlertRules.SingleOrDefaultAsync(
            item => item.Id == ruleId && item.TenantId == tenantId,
            cancellationToken);
        if (rule is null)
        {
            PlatformActivitySource.Complete(activity, "not_found");
            return OperationResult<AlertEvaluationResult>.Failure(
                BusinessCodes.NotFound,
                "告警规则不存在。");
        }

        var tenant = await db.Tenants.SingleOrDefaultAsync(
            item => item.Id == tenantId && item.IsActive,
            cancellationToken);
        if (tenant is null)
        {
            PlatformActivitySource.Complete(activity, "tenant_forbidden");
            return OperationResult<AlertEvaluationResult>.Failure(
                BusinessCodes.TenantForbidden,
                "租户不存在或已停用。");
        }

        var result = await EvaluateRuleCoreAsync(rule, tenant, cancellationToken);
        PlatformActivitySource.Complete(
            activity,
            result.IsSuccess ? "succeeded" : "failed");
        return result;
    }

    public async Task EvaluateDueRulesAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var candidates = await db.AlertRules
            .Where(item => item.Enabled)
            .OrderBy(item => item.LastEvaluatedAt)
            .ToListAsync(cancellationToken);
        var due = candidates
            .Where(item =>
                item.LastEvaluatedAt is null ||
                item.LastEvaluatedAt <= now.AddSeconds(-item.PeriodSeconds))
            .ToList();
        if (due.Count == 0)
        {
            return;
        }

        var tenantIds = due.Select(item => item.TenantId).Distinct().ToList();
        var tenants = await db.Tenants
            .Where(item => tenantIds.Contains(item.Id) && item.IsActive)
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        foreach (var tenantGroup in due.GroupBy(item => item.TenantId))
        {
            if (!tenants.TryGetValue(tenantGroup.Key, out var tenant))
            {
                continue;
            }
            foreach (var rule in tenantGroup
                         .OrderBy(item => item.LastEvaluatedAt)
                         .ThenBy(item => item.Id))
            {
                using var activity = PlatformActivitySource.Start(
                    "alert.evaluate",
                    "alert.evaluate",
                    tenant.Id.ToString());
                activity?.SetTag("alert.rule_id", rule.Id);
                try
                {
                    var result = await EvaluateRuleCoreAsync(rule, tenant, cancellationToken);
                    PlatformActivitySource.Complete(
                        activity,
                        result.IsSuccess ? "succeeded" : "failed");
                    if (!result.IsSuccess)
                    {
                        logger.LogWarning(
                            "Alert rule {RuleId} evaluation failed: {Message}",
                            rule.Id,
                            result.Message);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    PlatformActivitySource.Fail(activity, exception);
                    logger.LogError(exception, "Alert rule {RuleId} evaluation failed.", rule.Id);
                }
            }
        }
    }

    public async Task<OperationResult<AlertDryRunResult>> DryRunAsync(
        AlertRule rule,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var tenant = await db.Tenants
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == tenantId && item.IsActive,
                cancellationToken);
        if (tenant is null)
        {
            return OperationResult<AlertDryRunResult>.Failure(
                BusinessCodes.TenantForbidden,
                "租户不存在或已停用。");
        }

        var query = BuildQuery(rule);
        var tables = await tableCatalog.GetTablesAsync(
            tenant.StorageDatabase,
            cancellationToken);
        if (!tables.IsSuccess)
        {
            return OperationResult<AlertDryRunResult>.Failure(tables.Code, tables.Message);
        }
        var validation = sqlGuard.Validate(
            query.Sql,
            tables.Value!,
            requireTimeConstraint: true);
        if (!validation.IsAllowed)
        {
            return OperationResult<AlertDryRunResult>.Failure(
                BusinessCodes.QueryRejected,
                validation.Reason);
        }
        var queryDecision = await queryGate.TryAcquireAsync(
            tenant.Id,
            tenant.MaxConcurrentQueries,
            tenant.QueryRequestsPerSecond);
        if (queryDecision.Lease is null)
        {
            return OperationResult<AlertDryRunResult>.Failure(
                BusinessCodes.RateLimited,
                queryDecision.Message ?? "当前租户查询已受限。");
        }
        using var lease = queryDecision.Lease;
        var result = await driver.ExecuteAsync(
            tenant.StorageDatabase,
            "alert.dry_run",
            query.Sql,
            query.Parameters,
            5,
            cancellationToken);
        if (!result.IsSuccess)
        {
            return OperationResult<AlertDryRunResult>.Failure(
                result.Code,
                result.Message);
        }
        var value = ExtractValue(result.Value!);
        if (value is null)
        {
            return OperationResult<AlertDryRunResult>.Failure(
                BusinessCodes.QueryRejected,
                "试运行查询没有返回可比较的数值列。");
        }
        return OperationResult<AlertDryRunResult>.Success(
            new AlertDryRunResult(
                value,
                Compare(value.Value, rule.Comparison, rule.Threshold),
                query.Sql,
                clock.GetUtcNow()));
    }

    private async Task<OperationResult<AlertEvaluationResult>> EvaluateRuleCoreAsync(
        AlertRule rule,
        Tenant tenant,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var started = clock.GetTimestamp();
        var previousState = rule.State;
        if (await IsSilencedAsync(rule, now, cancellationToken))
        {
            rule.LastEvaluatedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            metrics.AlertEvaluated("silenced", clock.GetElapsedTime(started).TotalMilliseconds);
            return OperationResult<AlertEvaluationResult>.Success(
                new AlertEvaluationResult(
                    rule.Id,
                    rule.State,
                    previousState,
                    rule.LastValue,
                    true,
                    now,
                    "规则处于静默时间窗。"));
        }

        var query = BuildQuery(rule);
        var tables = await tableCatalog.GetTablesAsync(
            tenant.StorageDatabase,
            cancellationToken);
        if (!tables.IsSuccess)
        {
            return await RecordEvaluationFailureAsync(
                rule,
                now,
                tables.Message,
                cancellationToken);
        }

        var validation = sqlGuard.Validate(
            query.Sql,
            tables.Value!,
            requireTimeConstraint: true);
        if (!validation.IsAllowed)
        {
            return await RecordEvaluationFailureAsync(
                rule,
                now,
                validation.Reason,
                cancellationToken);
        }

        var queryDecision = await queryGate.TryAcquireAsync(
            tenant.Id,
            tenant.MaxConcurrentQueries,
            tenant.QueryRequestsPerSecond);
        if (queryDecision.Lease is null)
        {
            return await RecordEvaluationFailureAsync(
                rule,
                now,
                queryDecision.Message ?? "当前租户查询已受限。",
                cancellationToken);
        }
        using var lease = queryDecision.Lease;

        var queryResult = await driver.ExecuteAsync(
            tenant.StorageDatabase,
            "alert.evaluate",
            query.Sql,
            query.Parameters,
            5,
            cancellationToken);
        if (!queryResult.IsSuccess)
        {
            return await RecordEvaluationFailureAsync(
                rule,
                now,
                queryResult.Message,
                cancellationToken);
        }

        var value = ExtractValue(queryResult.Value!);
        if (value is null)
        {
            return await RecordEvaluationFailureAsync(
                rule,
                now,
                "告警查询没有返回可比较的数值列。",
                cancellationToken);
        }

        var condition = Compare(value.Value, rule.Comparison, rule.Threshold);
        rule.LastValue = value;
        rule.LastError = null;
        rule.LastEvaluatedAt = now;

        if (condition)
        {
            if (rule.State == "firing")
            {
                rule.State = "firing";
                var active = await db.AlertInstances
                    .Where(item =>
                        item.RuleId == rule.Id &&
                        item.Status == "firing")
                    .OrderByDescending(item => item.StartedAt)
                    .FirstOrDefaultAsync(cancellationToken);
                if (active is not null &&
                    now - active.UpdatedAt >= TimeSpan.FromSeconds(rule.RepeatIntervalSeconds))
                {
                    active.UpdatedAt = now;
                    await db.SaveChangesAsync(cancellationToken);
                    await NotifyAsync(rule, active, false, cancellationToken);
                }
            }
            else if (rule.State != "pending")
            {
                rule.State = "pending";
                rule.StateChangedAt = now;
            }

            var pendingFor = rule.StateChangedAt is null
                ? TimeSpan.Zero
                : now - rule.StateChangedAt.Value;
            if (rule.State == "pending" &&
                (rule.ForSeconds <= 0 || pendingFor >= TimeSpan.FromSeconds(rule.ForSeconds)))
            {
                rule.State = "firing";
                rule.StateChangedAt = now;
                var instance = new AlertInstance
                {
                    Id = Guid.NewGuid(),
                    TenantId = rule.TenantId,
                    RuleId = rule.Id,
                    Status = "firing",
                    Value = value.Value,
                    Summary = $"{rule.Name} 触发：{value.Value:0.###} {ComparisonLabel(rule.Comparison)} {rule.Threshold:0.###}",
                    StartedAt = now,
                    UpdatedAt = now,
                };
                db.AlertInstances.Add(instance);
                await EnsureIncidentAsync(rule, instance, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await NotifyAsync(rule, instance, false, cancellationToken);
            }
        }
        else
        {
            if (rule.State == "firing")
            {
                var active = await db.AlertInstances
                    .Where(item =>
                        item.RuleId == rule.Id &&
                        item.Status == "firing")
                    .OrderByDescending(item => item.StartedAt)
                    .FirstOrDefaultAsync(cancellationToken);
                if (active is not null)
                {
                    active.Status = "resolved";
                    active.ResolvedAt = now;
                    active.UpdatedAt = now;
                    await ResolveIncidentAsync(rule, now, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                    if (rule.NotifyOnResolve)
                    {
                        await NotifyAsync(rule, active, true, cancellationToken);
                    }
                }
            }
            rule.State = "ok";
            rule.StateChangedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        metrics.AlertEvaluated(
            rule.State,
            clock.GetElapsedTime(started).TotalMilliseconds);
        return OperationResult<AlertEvaluationResult>.Success(
            new AlertEvaluationResult(
                rule.Id,
                rule.State,
                previousState,
                value,
                false,
                now,
                null));
    }

    private async Task<OperationResult<AlertEvaluationResult>> RecordEvaluationFailureAsync(
        AlertRule rule,
        DateTimeOffset now,
        string message,
        CancellationToken cancellationToken)
    {
        metrics.AlertEvaluated("failed", 0);
        var previousState = rule.State;
        var policy = string.IsNullOrWhiteSpace(rule.NoDataPolicy)
            ? "notify"
            : rule.NoDataPolicy;
        if (string.Equals(policy, "resolve", StringComparison.OrdinalIgnoreCase))
        {
            var active = await db.AlertInstances
                .Where(item => item.RuleId == rule.Id && item.Status == "firing")
                .OrderByDescending(item => item.StartedAt)
                .FirstOrDefaultAsync(cancellationToken);
            if (active is not null)
            {
                active.Status = "resolved";
                active.ResolvedAt = now;
                active.UpdatedAt = now;
                await ResolveIncidentAsync(rule, now, cancellationToken);
            }
            rule.State = "ok";
        }
        else
        {
            rule.State = "nodata";
            if (string.Equals(policy, "notify", StringComparison.OrdinalIgnoreCase) &&
                previousState != "nodata")
            {
                var instance = new AlertInstance
                {
                    Id = Guid.NewGuid(),
                    TenantId = rule.TenantId,
                    RuleId = rule.Id,
                    Status = "nodata",
                    Value = 0,
                    Summary = $"{rule.Name} 在评估窗口内没有返回数据。",
                    StartedAt = now,
                    UpdatedAt = now,
                };
                db.AlertInstances.Add(instance);
                await db.SaveChangesAsync(cancellationToken);
                await NotifyAsync(rule, instance, false, cancellationToken);
            }
        }
        rule.StateChangedAt = now;
        rule.LastEvaluatedAt = now;
        rule.LastError = message.Length > 1000 ? message[..1000] : message;
        await db.SaveChangesAsync(cancellationToken);
        return OperationResult<AlertEvaluationResult>.Failure(
            BusinessCodes.QueryRejected,
            message);
    }

    private async Task EnsureIncidentAsync(
        AlertRule rule,
        AlertInstance instance,
        CancellationToken cancellationToken)
    {
        var groupedByLabels =
            !string.IsNullOrWhiteSpace(rule.LabelsJson) &&
            rule.LabelsJson != "{}";
        var query = db.Incidents
            .Include(item => item.Events)
            .Where(item =>
                item.TenantId == rule.TenantId &&
                item.Source == "alert" &&
                item.Status != "resolved");
        query = groupedByLabels
            ? query.Where(item => item.LabelsJson == rule.LabelsJson)
            : query.Where(item => item.Title == rule.Name);
        var existing = await query
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            existing.UpdatedAt = instance.StartedAt;
            existing.Events.Add(new IncidentEvent
            {
                IncidentId = existing.Id,
                EventType = "alert.related",
                Message = $"{rule.Name}: {instance.Summary}",
                ActorUserId = Guid.Empty,
                CreatedAt = instance.StartedAt,
            });
            return;
        }

        var now = instance.StartedAt;
        var incident = new Incident
        {
            Id = Guid.NewGuid(),
            TenantId = rule.TenantId,
            Title = rule.Name,
            Description = instance.Summary,
            Severity = rule.Severity,
            Status = "open",
            Source = "alert",
            LabelsJson = rule.LabelsJson,
            CreatedByUserId = Guid.Empty,
            CreatedAt = now,
            UpdatedAt = now,
        };
        incident.Events.Add(new IncidentEvent
        {
            IncidentId = incident.Id,
            EventType = "created",
            Message = instance.Summary,
            ActorUserId = Guid.Empty,
            CreatedAt = now,
        });
        db.Incidents.Add(incident);
    }

    private async Task ResolveIncidentAsync(
        AlertRule rule,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var incident = await db.Incidents
            .Include(item => item.Events)
            .Where(item =>
                item.TenantId == rule.TenantId &&
                item.Source == "alert" &&
                item.Title == rule.Name &&
                item.Status != "resolved")
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (incident is null)
        {
            return;
        }

        incident.Status = "resolved";
        incident.ResolvedAt = now;
        incident.UpdatedAt = now;
        incident.Events.Add(new IncidentEvent
        {
            IncidentId = incident.Id,
            EventType = "status.resolved",
            Message = "告警条件已恢复，事件自动解决。",
            ActorUserId = Guid.Empty,
            CreatedAt = now,
        });
    }

    private async Task<bool> IsSilencedAsync(
        AlertRule rule,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        await db.AlertSilences.AnyAsync(
            item =>
                item.TenantId == rule.TenantId &&
                (item.RuleId == null || item.RuleId == rule.Id) &&
                item.StartsAt <= now &&
                item.EndsAt > now,
            cancellationToken);

    private async Task NotifyAsync(
        AlertRule rule,
        AlertInstance instance,
        bool recovery,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var channelIds = ParseChannelIds(rule.NotificationChannelsJson);
        var channels = channelIds.Count == 0
            ? []
            : await db.NotificationChannels
                .Where(item =>
                    item.TenantId == rule.TenantId &&
                    channelIds.Contains(item.Id) &&
                    item.Enabled)
                .ToListAsync(cancellationToken);
        var payload = JsonSerializer.Serialize(new
        {
            recovery,
            ruleId = rule.Id,
            ruleName = rule.Name,
            severity = rule.Severity,
            summary = instance.Summary,
            instanceId = instance.Id,
            labels = ParseJsonObject(rule.LabelsJson),
        });
        var minuteBucket = now.ToUnixTimeSeconds() / 60;
        var groupHash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{rule.TenantId}|{rule.Severity}|{rule.LabelsJson}|{recovery}")))[..16];
        if (channels.Count == 0)
        {
            db.NotificationDeliveries.Add(new NotificationDelivery
            {
                Id = Guid.NewGuid(),
                TenantId = rule.TenantId,
                AlertInstanceId = instance.Id,
                RuleId = rule.Id,
                Status = "skipped",
                Error = "规则未关联启用的通知渠道。",
                PayloadJson = payload,
                GroupKey = $"{rule.TenantId}:{groupHash}:{minuteBucket}",
                AttemptedAt = now,
                NextAttemptAt = null,
            });
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        foreach (var channel in channels)
        {
            var delivery = new NotificationDelivery
            {
                Id = Guid.NewGuid(),
                TenantId = rule.TenantId,
                AlertInstanceId = instance.Id,
                RuleId = rule.Id,
                ChannelId = channel.Id,
                Status = "pending",
                PayloadJson = payload,
                GroupKey = $"{rule.TenantId}:{groupHash}:{minuteBucket}",
                AttemptedAt = now,
                NextAttemptAt = now,
            };
            db.NotificationDeliveries.Add(delivery);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SendDeliveryAsync(
        Guid deliveryId,
        CancellationToken cancellationToken)
    {
        var delivery = await db.NotificationDeliveries
            .SingleOrDefaultAsync(item => item.Id == deliveryId, cancellationToken);
        if (delivery is null || delivery.ChannelId is null || delivery.RuleId is null)
        {
            throw new InvalidOperationException("通知投递记录缺少规则或渠道。");
        }
        var rule = await db.AlertRules
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == delivery.RuleId, cancellationToken)
            ?? throw new InvalidOperationException("告警规则已不存在。");
        var instance = await db.AlertInstances
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == delivery.AlertInstanceId,
                cancellationToken)
            ?? throw new InvalidOperationException("告警实例已不存在。");
        var channel = await db.NotificationChannels
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == delivery.ChannelId && item.Enabled,
                cancellationToken)
            ?? throw new InvalidOperationException("通知渠道已停用或不存在。");
        bool recovery;
        try
        {
            using var document = JsonDocument.Parse(delivery.PayloadJson);
            recovery = document.RootElement.TryGetProperty("recovery", out var value) &&
                       value.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            recovery = false;
        }
        await SendChannelAsync(rule, instance, recovery, channel, false, cancellationToken);
    }

    public async Task SendTestAsync(
        NotificationChannel channel,
        Guid tenantId,
        string? message,
        CancellationToken cancellationToken)
    {
        if (!channel.Enabled)
        {
            throw new InvalidOperationException("通知渠道已停用。");
        }

        var now = clock.GetUtcNow();
        var rule = new AlertRule
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = "Observatory 测试通知",
            QueryTemplateId = "test",
            VariablesJson = "{}",
            Severity = "info",
            Threshold = 0,
            Comparison = "gt",
            LabelsJson = "{}",
        };
        var instance = new AlertInstance
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            RuleId = rule.Id,
            Status = "test",
            Value = 0,
            Summary = string.IsNullOrWhiteSpace(message)
                ? $"{channel.Name} 测试消息：通知渠道连通性正常。"
                : message,
            StartedAt = now,
            UpdatedAt = now,
        };
        await SendChannelAsync(rule, instance, false, channel, true, cancellationToken);
    }

    private async Task SendChannelAsync(
        AlertRule rule,
        AlertInstance instance,
        bool recovery,
        NotificationChannel channel,
        bool test,
        CancellationToken cancellationToken)
    {
        if (!notificationChannels.TryResolve(channel.Type, out var notifier))
        {
            throw new InvalidOperationException($"不支持的通知渠道类型：{channel.Type}");
        }

        using var document = JsonDocument.Parse(channel.ConfigJson);
        var message = new NotificationMessage(
            channel.Id,
            rule.Id,
            rule.TenantId,
            rule.Name,
            rule.Severity,
            recovery ? $"{rule.Name} 已恢复" : instance.Summary,
            instance.Id,
            instance.Value,
            rule.Threshold,
            rule.Comparison,
            instance.StartedAt,
            instance.ResolvedAt,
            rule.LabelsJson,
            recovery,
            test,
            clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        await notifier.SendAsync(message, document.RootElement, cancellationToken);
    }

    private static (string Sql, IReadOnlyDictionary<string, object?> Parameters) BuildQuery(
        AlertRule rule)
    {
        if (!string.IsNullOrWhiteSpace(rule.QuerySql))
        {
            return (rule.QuerySql, new Dictionary<string, object?>());
        }

        var variables = ParseVariables(rule.VariablesJson);
        var service = variables.GetValueOrDefault("service")?.ToString();
        var severity = variables.GetValueOrDefault("severity")?.ToString();
        if (rule.QueryTemplateId == "traces.search")
        {
            return (
                """
                SELECT COUNT(*) AS value
                FROM opentelemetry_traces
                WHERE timestamp >= now() - INTERVAL '10 minute'
                  AND span_status_code IN ('ERROR', 'STATUS_CODE_ERROR')
                  AND (@Service IS NULL OR service_name = @Service)
                """,
                new Dictionary<string, object?>
                {
                    ["Service"] = string.IsNullOrWhiteSpace(service) ? null : service,
                });
        }

        return (
            """
            SELECT COUNT(*) AS value
            FROM opentelemetry_logs
            WHERE timestamp >= now() - INTERVAL '10 minute'
              AND (@Service IS NULL OR service_name = @Service)
              AND (@Severity IS NULL OR lower(severity_text) = lower(@Severity))
            """,
            new Dictionary<string, object?>
            {
                ["Service"] = string.IsNullOrWhiteSpace(service) ? null : service,
                ["Severity"] = string.IsNullOrWhiteSpace(severity) ? "error" : severity,
            });
    }

    private static double? ExtractValue(TelemetryQueryResult result)
    {
        if (result.Rows.Count == 0)
        {
            return null;
        }
        var row = result.Rows[0];
        var preferred = new[]
        {
            "value",
            "count",
            "error_count",
            "sum",
            "avg",
            "avg_duration_ms",
        };
        foreach (var name in preferred)
        {
            if (row.TryGetValue(name, out var value) &&
                TryNumber(value, out var parsed))
            {
                return parsed;
            }
        }
        foreach (var item in row)
        {
            if (item.Key.Contains("time", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (TryNumber(item.Value, out var parsed))
            {
                return parsed;
            }
        }
        return null;
    }

    private static bool TryNumber(object? value, out double parsed)
    {
        parsed = 0;
        if (value is null)
        {
            return false;
        }
        if (value is IConvertible convertible)
        {
            try
            {
                parsed = convertible.ToDouble(CultureInfo.InvariantCulture);
                return double.IsFinite(parsed);
            }
            catch (FormatException)
            {
                return false;
            }
            catch (InvalidCastException)
            {
                return false;
            }
        }
        return double.TryParse(
            value.ToString(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out parsed) &&
            double.IsFinite(parsed);
    }

    private static bool Compare(double value, string comparison, double threshold) =>
        comparison switch
        {
            "gt" => value > threshold,
            "gte" => value >= threshold,
            "lt" => value < threshold,
            "lte" => value <= threshold,
            "eq" => Math.Abs(value - threshold) < 0.000001,
            "neq" => Math.Abs(value - threshold) >= 0.000001,
            _ => false,
        };

    private static string ComparisonLabel(string comparison) =>
        comparison switch
        {
            "gt" => ">",
            "gte" => ">=",
            "lt" => "<",
            "lte" => "<=",
            "eq" => "=",
            "neq" => "!=",
            _ => comparison,
        };

    private static Dictionary<string, object?> ParseVariables(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, object?>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static Dictionary<string, object?> ParseJsonObject(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, object?>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static HashSet<Guid> ParseChannelIds(string json)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<Guid>>(json) ?? []).ToHashSet();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
