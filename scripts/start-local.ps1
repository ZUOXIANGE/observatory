param(
    [switch]$DemoTelemetry
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$env:Auth__SigningKey = if ($env:AUTH_SIGNING_KEY) { $env:AUTH_SIGNING_KEY } else {
    "local-dev-signing-key-change-before-sharing"
}
$env:Seed__Enabled = "true"
$env:Seed__AdminPassword = if ($env:SEED_ADMIN_PASSWORD) { $env:SEED_ADMIN_PASSWORD } else {
    "ChangeMe!12345"
}
$env:Telemetry__Driver = if ($DemoTelemetry) { "Demo" } else { "GreptimeHttp" }
$env:Telemetry__Endpoint = if ($env:TELEMETRY_ENDPOINT) {
    $env:TELEMETRY_ENDPOINT
} else {
    "http://localhost:14000"
}
$env:Telemetry__ConnectionString = if ($env:TELEMETRY_CONNECTION_STRING) {
    $env:TELEMETRY_CONNECTION_STRING
} else {
    "Host=localhost;Port=14003;Database=postgres;Username=greptime"
}

if ($DemoTelemetry) {
    docker compose -f (Join-Path $root "deploy/local/docker-compose.yml") up -d postgres
}
else {
    & (Join-Path $PSScriptRoot "render-collector.ps1")
    docker compose -f (Join-Path $root "deploy/local/docker-compose.yml") up -d
}

Push-Location (Join-Path $root "src/ObservePlatform.Web")
try {
    if (-not (Test-Path "node_modules")) {
        npm install
    }
    npm run build
}
finally {
    Pop-Location
}

dotnet run --project (Join-Path $root "src/ObservePlatform.Api") --urls http://localhost:5080

