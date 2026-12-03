param(
    [string]$Endpoint = "http://localhost:4318",
    [string]$TenantId = "2"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

dotnet run --project (Join-Path $root "tools/Observatory.TelemetrySeeder") -- $Endpoint $TenantId

