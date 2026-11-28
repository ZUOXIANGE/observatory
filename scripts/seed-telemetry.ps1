param(
    [string]$Endpoint = "http://localhost:4318",
    [string]$TenantId = "10000000-0000-0000-0000-000000000001"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

dotnet run --project (Join-Path $root "tools/ObservePlatform.TelemetrySeeder") -- $Endpoint $TenantId

