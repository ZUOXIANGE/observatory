using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using ObservePlatform.Api.Contracts;

namespace ObservePlatform.Api.Modules.Query;

public sealed partial class NpgsqlTelemetryQueryDriver(
    TelemetryDataSourcePool dataSources,
    TelemetryOptions options,
    ILogger<NpgsqlTelemetryQueryDriver> logger) : ITelemetryQueryDriver
{
    public async Task<OperationResult<TelemetryQueryResult>> ExecuteAsync(
        string storageDatabase,
        string templateId,
        string sql,
        IReadOnlyDictionary<string, object?> parameters,
        int rowLimit,
        CancellationToken cancellationToken)
    {
        if (!DatabaseNamePattern().IsMatch(storageDatabase))
        {
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                "租户库名无效。");
        }

        try
        {
            await using var lease = dataSources.Acquire(storageDatabase);
            await using var connection = await lease.DataSource.OpenConnectionAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.CommandTimeoutSeconds));

            var dynamicParameters = new DynamicParameters();
            foreach (var item in parameters)
            {
                dynamicParameters.Add(item.Key, item.Value);
            }

            var rawRows = await connection.QueryAsync(
                new CommandDefinition(
                    sql,
                    dynamicParameters,
                    commandTimeout: options.CommandTimeoutSeconds,
                    cancellationToken: timeout.Token));
            var rows = rawRows
                .Take(rowLimit + 1)
                .Select(MapRow)
                .ToList();
            var truncated = rows.Count > rowLimit;
            if (truncated)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            var columns = rows.Count == 0
                ? Array.Empty<string>()
                : rows[0].Keys.ToArray();
            return OperationResult<TelemetryQueryResult>.Success(
                new TelemetryQueryResult(
                    templateId,
                    columns,
                    rows,
                    truncated,
                    truncated ? "结果已按行数上限截断。" : null));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                "查询超过执行时限。");
        }
        catch (PostgresException exception)
        {
            logger.LogWarning(
                exception,
                "GreptimeDB rejected query {TemplateId}: {Sql}",
                templateId,
                sql);
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                $"遥测数据库拒绝查询：{exception.SqlState}");
        }
        catch (NpgsqlException)
        {
            return OperationResult<TelemetryQueryResult>.Failure(
                BusinessCodes.QueryRejected,
                "遥测数据库不可用。");
        }
    }

    private static IReadOnlyDictionary<string, object?> MapRow(object row)
    {
        var source = (IDictionary<string, object>)row;
        return source.ToDictionary(item => item.Key, item => (object?)item.Value);
    }

    [GeneratedRegex("^t_[a-z0-9_]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex DatabaseNamePattern();
}

public sealed class TelemetryDataSourcePool(TelemetryOptions options) : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private long _sequence;

    public Lease Acquire(string database)
    {
        Entry? evicted = null;
        Entry entry;
        lock (_gate)
        {
            if (!_entries.TryGetValue(database, out entry!))
            {
                var builder = new NpgsqlConnectionStringBuilder(options.ConnectionString)
                {
                    Database = database,
                    Timeout = options.CommandTimeoutSeconds,
                    CommandTimeout = options.CommandTimeoutSeconds,
                };
                entry = new Entry(NpgsqlDataSource.Create(builder.ConnectionString));
                _entries[database] = entry;
            }

            entry.References++;
            entry.LastUsed = Interlocked.Increment(ref _sequence);

            if (_entries.Count > options.MaxPooledDatabases)
            {
                evicted = _entries.Values
                    .Where(item => item.References == 0 && !ReferenceEquals(item, entry))
                    .OrderBy(item => item.LastUsed)
                    .FirstOrDefault();
                if (evicted is not null)
                {
                    _entries.Remove(_entries.First(item => ReferenceEquals(item.Value, evicted)).Key);
                }
            }
        }

        if (evicted is not null)
        {
            evicted.DataSource.Dispose();
        }

        return new Lease(this, database, entry);
    }

    public async ValueTask DisposeAsync()
    {
        Entry[] entries;
        lock (_gate)
        {
            entries = _entries.Values.ToArray();
            _entries.Clear();
        }

        foreach (var entry in entries)
        {
            await entry.DataSource.DisposeAsync();
        }
    }

    private void Release(string database, Entry entry)
    {
        Entry? removed = null;
        lock (_gate)
        {
            entry.References--;
            entry.LastUsed = Interlocked.Increment(ref _sequence);
            if (_entries.TryGetValue(database, out var current) &&
                ReferenceEquals(current, entry) &&
                entry.References == 0 &&
                _entries.Count > options.MaxPooledDatabases)
            {
                _entries.Remove(database);
                removed = entry;
            }
        }

        removed?.DataSource.Dispose();
    }

    internal sealed class Entry(NpgsqlDataSource dataSource)
    {
        public NpgsqlDataSource DataSource { get; } = dataSource;
        public int References { get; set; }
        public long LastUsed { get; set; }
    }

    public sealed class Lease : IAsyncDisposable
    {
        private readonly TelemetryDataSourcePool _owner;
        private readonly string _database;
        private readonly Entry _entry;
        private bool _released;

        internal Lease(TelemetryDataSourcePool owner, string database, Entry entry)
        {
            _owner = owner;
            _database = database;
            _entry = entry;
        }

        public NpgsqlDataSource DataSource => _entry.DataSource;

        public ValueTask DisposeAsync()
        {
            if (!_released)
            {
                _released = true;
                _owner.Release(_database, _entry);
            }

            return ValueTask.CompletedTask;
        }
    }
}

