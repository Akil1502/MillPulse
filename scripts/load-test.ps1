<#
.SYNOPSIS
  Load test: a scaled-up floor, several API instances and hundreds of dashboards, all on this machine.

.DESCRIPTION
  Builds in Release, starts the MQTT broker, the cache, N API instances (ports 5180, 5181, ...) on a database of
  their own ("millpulse_load_<scale>") and the simulator, waits for the floor to warm up, then runs
  tools/MillPulse.LoadTest against every instance. Everything it starts is stopped at the end.

  -Mode Start leaves the system running (for failure drills) and -Mode Stop stops it again. During a drill,
  -Mode StopPart -Part broker stops one part and -Mode StartPart -Part broker starts it again.

.EXAMPLE
  ./scripts/load-test.ps1 -Clients 500 -Scale 10 -Instances 2 -Duration 120 -Report docs/load-test-run.md
#>
param(
    [ValidateSet('Run', 'Start', 'Stop', 'StopPart', 'StartPart')] [string] $Mode = 'Run',
    [string] $Part = '',
    [int] $Clients = 500,
    [int] $Scale = 10,
    [int] $Instances = 2,
    [int] $Duration = 120,
    [int] $SlowClients = 0,
    [int] $Warmup = 45,
    [string] $Title = 'Load test',
    [string] $Report = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$logs = Join-Path ([System.IO.Path]::GetTempPath()) 'millpulse-load-test'
$pidFile = Join-Path $logs 'pids.txt'
New-Item -ItemType Directory -Force $logs | Out-Null

$database = "Host=localhost;Port=5434;Database=millpulse_load_$Scale;Username=postgres;Password=postgres"
# Local load testing only: demo accounts on, so the load tool can sign in as the demo manager.
$gatewayKey = 'load-test-gateway-key'
$parts = [ordered]@{
    broker = @{ Project = 'MillPulse.Broker'; Environment = @{ DOTNET_ENVIRONMENT = 'Production' } }
    cache = @{ Project = 'MillPulse.Cache'; Environment = @{ DOTNET_ENVIRONMENT = 'Production' } }
}
$apis = @()
for ($i = 1; $i -le $Instances; $i++) {
    $url = "http://localhost:$(5179 + $i)"
    $parts["api-$i"] = @{ Project = 'MillPulse.Api'; Environment = @{
        ASPNETCORE_ENVIRONMENT = 'Production'
        ASPNETCORE_URLS = $url
        ConnectionStrings__millpulse = $database
        ConnectionStrings__redis = 'localhost:6380'
        Plant__Scale = "$Scale"
        Instance__Name = "api-$i"
        Auth__Demo = 'true'
        Auth__SignInsPerMinute = '1000'
        Gateway__Key = $gatewayKey
    } }
    $apis += $url
}
$parts['simulator'] = @{ Project = 'MillPulse.Simulator'; Environment = @{
    DOTNET_ENVIRONMENT = 'Production'; Simulator__ApiBaseAddress = $apis[0]; Simulator__GatewayKey = $gatewayKey } }

function Stop-Started([string] $Only = '') {
    if (-not (Test-Path $pidFile)) { return }
    $kept = @()
    foreach ($line in Get-Content $pidFile) {
        $name, $id = $line -split '='
        if ($Only -and $name -ne $Only) { $kept += $line; continue }
        $process = Get-Process -Id $id -ErrorAction SilentlyContinue
        if ($process) { Stop-Process -Id $id -Force; Write-Host "Stopped $name (process $id)" }
    }
    if ($kept.Count -gt 0) { Set-Content $pidFile $kept } else { Remove-Item $pidFile }
}

function Start-Part([string] $Name) {
    $Project = $parts[$Name].Project
    $Environment = $parts[$Name].Environment
    foreach ($key in $Environment.Keys) { Set-Item "env:$key" $Environment[$key] }
    try {
        $bin = Join-Path $root "src/$Project/bin/Release/net10.0"
        $process = Start-Process dotnet -ArgumentList "$Project.dll" -WorkingDirectory $bin -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput (Join-Path $logs "$Name.log") -RedirectStandardError (Join-Path $logs "$Name.err.log")
        Add-Content $pidFile "$Name=$($process.Id)"
        Write-Host "Started $Name (process $($process.Id))"
    }
    finally {
        foreach ($key in $Environment.Keys) { Remove-Item "env:$key" -ErrorAction SilentlyContinue }
    }
}

if ($Mode -eq 'Stop') { Stop-Started; return }
if ($Mode -eq 'StopPart') { Stop-Started -Only $Part; return }
if ($Mode -eq 'StartPart') { Start-Part $Part; return }

Stop-Started
node (Join-Path $root 'tools/devdb/devdb.mjs') start | Out-Host
dotnet build (Join-Path $root 'MillPulse.slnx') -c Release --nologo -v quiet | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

try {
    foreach ($name in @($parts.Keys)) {
        if ($name -ne 'simulator') { Start-Part $name }
    }

    foreach ($api in $apis) {
        $ready = $false
        for ($attempt = 0; $attempt -lt 120 -and -not $ready; $attempt++) {
            try { Invoke-RestMethod "$api/api/auth/config" -TimeoutSec 2 | Out-Null; $ready = $true } catch { Start-Sleep -Seconds 1 }
        }
        if (-not $ready) { throw "$api did not start; see $logs" }
    }

    Start-Part 'simulator'
    Write-Host "Warming up for $Warmup s (logs in $logs)"
    Start-Sleep -Seconds $Warmup

    if ($Mode -eq 'Start') {
        Write-Host "Running. API instances: $($apis -join ', '). Stop with: ./scripts/load-test.ps1 -Mode Stop"
        return
    }

    $arguments = @('--api', ($apis -join ','), '--clients', $Clients, '--duration', $Duration, '--slow', $SlowClients, '--title', $Title)
    if ($Report) { $arguments += @('--report', $Report) }
    dotnet (Join-Path $root 'tools/MillPulse.LoadTest/bin/Release/net10.0/MillPulse.LoadTest.dll') @arguments
}
finally {
    if ($Mode -eq 'Run') { Stop-Started }
}
