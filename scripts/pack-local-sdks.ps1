#Requires -Version 5.1
param(
    [string] $Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$outputDir = Join-Path $repoRoot 'artifacts\packages'
New-Item -ItemType Directory -Force -Path $outputDir | Out-Null

Write-Host "Packing .NET SDKs ($Configuration) -> $outputDir" -ForegroundColor Cyan
$dotnetProjects = @(
    (Join-Path $repoRoot 'Packages\dotnet\Lenser.Protocol\Lenser.Protocol.csproj'),
    (Join-Path $repoRoot 'Packages\dotnet\Lenser.AspNetCore\Lenser.AspNetCore.csproj'),
    (Join-Path $repoRoot 'Packages\dotnet\Lenser.Agent\Lenser.Agent.csproj')
)

foreach ($proj in $dotnetProjects) {
    dotnet pack $proj -c $Configuration -o $outputDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet pack failed for $proj"
    }
}

Write-Host 'Building and packing @tylersmart/lenser-angular...' -ForegroundColor Cyan
Push-Location (Join-Path $repoRoot 'Client')
try {
    npm run build:sdk
    if ($LASTEXITCODE -ne 0) {
        throw 'npm run build:sdk failed.'
    }
}
finally {
    Pop-Location
}

$distDir = Join-Path $repoRoot 'Packages\angular\lenser-angular\dist'
Push-Location $distDir
try {
    npm pack --pack-destination $outputDir
    if ($LASTEXITCODE -ne 0) {
        throw 'npm pack failed for @tylersmart/lenser-angular.'
    }
}
finally {
    Pop-Location
}

Write-Host ''
Write-Host 'Generated SDK artifacts:' -ForegroundColor Green
Get-ChildItem $outputDir | ForEach-Object {
    Write-Host ("  - {0} ({1:N0} bytes)" -f $_.Name, $_.Length) -ForegroundColor White
}
