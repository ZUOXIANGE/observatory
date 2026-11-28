$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root "deploy/local/otel-collector.generated.yaml"

dotnet run --project (Join-Path $root "tools/ObservePlatform.ConfigTool") -- $output

