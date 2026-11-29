param(
    [switch]$SkipClone,
    [switch]$Wait
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
$demoRoot = Join-Path $repoRoot ".artifacts\opentelemetry-demo"
$docker = "C:\Users\zuoxi\AppData\Local\Programs\DockerDesktop\resources\bin\docker.exe"

if (-not (Test-Path (Join-Path $demoRoot "compose.yaml"))) {
    if ($SkipClone) {
        throw "OpenTelemetry Demo is not present at $demoRoot."
    }
    git clone --depth 1 https://github.com/open-telemetry/opentelemetry-demo.git $demoRoot
}

$composeArgs = @(
    "compose",
    "--project-name", "observatory-otel-demo",
    "--env-file", (Join-Path $demoRoot ".env"),
    "-f", (Join-Path $demoRoot "compose.yaml"),
    "-f", (Join-Path $demoRoot "compose.full.yaml"),
    "-f", (Join-Path $PSScriptRoot "compose.observatory.yaml"),
    "up",
    "--detach",
    "--remove-orphans"
)

& $docker @composeArgs
if ($LASTEXITCODE -ne 0) {
    throw "OpenTelemetry Demo failed to start."
}

if ($Wait) {
    & (Join-Path $PSScriptRoot "verify-demo.ps1") -WaitMinutes 15
}

Write-Host "Demo UI: http://localhost:8080"
Write-Host "Observatory: http://localhost:5080"
