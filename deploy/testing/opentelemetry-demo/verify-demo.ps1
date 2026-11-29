param(
    [int]$WaitMinutes = 5,
    [int]$MinimumLogs = 25,
    [int]$MinimumTraces = 25,
    [int]$MinimumMetrics = 10
)

$ErrorActionPreference = "Stop"
$deadline = (Get-Date).AddMinutes($WaitMinutes)
$database = "t_demo_commerce"
$endpoint = "http://localhost:14000/v1/sql?db=$database"
$lastError = $null

function Invoke-Query {
    param([string]$Sql)
    $response = Invoke-RestMethod `
        -Uri $endpoint `
        -Method Post `
        -ContentType "application/x-www-form-urlencoded" `
        -Body @{ sql = $Sql } `
        -TimeoutSec 15
    return $response.output[0].records
}

function Read-Count {
    param([string]$Sql)
    $records = Invoke-Query $Sql
    if ($records.total_rows -lt 1) {
        return 0
    }
    return [int64]$records.rows[0][0]
}

do {
    try {
        $logs = Read-Count "SELECT COUNT(*) AS value FROM opentelemetry_logs WHERE timestamp >= now() - INTERVAL '30 minute'"
        $traces = Read-Count "SELECT COUNT(*) AS value FROM opentelemetry_traces WHERE timestamp >= now() - INTERVAL '30 minute'"
        $metrics = Read-Count "SELECT COUNT(*) AS value FROM traces_span_metrics_calls_total WHERE greptime_timestamp >= now() - INTERVAL '30 minute'"
        if ($logs -ge $MinimumLogs -and $traces -ge $MinimumTraces -and $metrics -ge $MinimumMetrics) {
            $summary = [ordered]@{
                verifiedAt = (Get-Date).ToUniversalTime().ToString("o")
                database = $database
                logsLast30Minutes = $logs
                tracesLast30Minutes = $traces
                traceMetricRowsLast30Minutes = $metrics
            }
            $summary | ConvertTo-Json | Write-Output
            exit 0
        }
    } catch {
        $lastError = $_.Exception.Message
    }

    if ((Get-Date) -ge $deadline) {
        throw "Demo telemetry did not reach GreptimeDB before the deadline. logs=$logs traces=$traces metrics=$metrics error=$lastError"
    }
    Start-Sleep -Seconds 15
} while ($true)
