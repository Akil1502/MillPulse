#Requires -Version 5.1
<#
.SYNOPSIS
  Installs everything MillPulse needs for local development. Safe to run again.

.DESCRIPTION
  Needs the .NET 10 SDK and Node.js 22 or later. No Docker: PostgreSQL runs from an npm package
  (tools/devdb), and the MQTT broker is a small .NET app in this repository.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Assert-Tool([string] $name, [string] $hint) {
  if (-not (Get-Command $name -ErrorAction SilentlyContinue)) {
    throw "$name was not found. $hint"
  }
}

Assert-Tool dotnet 'Install the .NET 10 SDK from https://dot.net.'
Assert-Tool node 'Install Node.js 22 or later from https://nodejs.org.'

Push-Location $root
try {
  Write-Host '> Restoring .NET tools and packages' -ForegroundColor Cyan
  dotnet tool restore
  dotnet build MillPulse.slnx --nologo -v quiet
  if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }

  Write-Host '> Installing the local PostgreSQL server (tools/devdb)' -ForegroundColor Cyan
  npm ci --prefix tools/devdb
  if ($LASTEXITCODE -ne 0) { throw 'npm ci failed in tools/devdb.' }

  Write-Host '> Installing the Angular app (web)' -ForegroundColor Cyan
  npm ci --prefix web
  if ($LASTEXITCODE -ne 0) { throw 'npm ci failed in web.' }

  Write-Host ''
  Write-Host 'Ready. Start everything with:' -ForegroundColor Green
  Write-Host '  dotnet run --project src/MillPulse.AppHost'
}
finally {
  Pop-Location
}
