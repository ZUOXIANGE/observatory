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
}
else {
    & (Join-Path $PSScriptRoot "render-collector.ps1")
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

    $publish = Join-Path $root ".artifacts/control-plane"
    if (Test-Path $publish) {
        Remove-Item -LiteralPath $publish -Recurse -Force
    }
    dotnet publish (Join-Path $root "src/ObservePlatform.Api") `
        -c Release `
        -o $publish `
        /p:UseAppHost=false
    Copy-Item `
        -LiteralPath (Join-Path $root "src/ObservePlatform.Web/dist") `
        -Destination (Join-Path $publish "wwwroot") `
        -Recurse

    docker compose -f (Join-Path $root "deploy/local/docker-compose.yml") up -d --build

    $deadline = (Get-Date).AddMinutes(4)
    do {
        try {
            $health = Invoke-RestMethod -Uri "http://localhost:5080/health/live" `
                -TimeoutSec 3 `
                -ErrorAction Stop
            if ($health.status -eq "ok") {
                Write-Host "Observe Platform is ready: http://localhost:5080"
                return
            }
        }
        catch {
            Start-Sleep -Seconds 3
        }
    } while ((Get-Date) -lt $deadline)

    throw "Control plane did not become healthy. Run: docker compose -f deploy/local/docker-compose.yml logs control-plane"
}

