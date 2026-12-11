param(
    [string]$RevitApiDir = 'D:\Programs\Revit 2024',
    [string]$MSBuildPath = 'C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe'
)
$ErrorActionPreference = 'Stop'
$watch = [Diagnostics.Stopwatch]::StartNew()
& $MSBuildPath (Join-Path $PSScriptRoot 'RevitNamingAudit.sln') /p:Configuration=Release "/p:RevitApiDir=$RevitApiDir" /nologo /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed' }
& $MSBuildPath (Join-Path $PSScriptRoot 'tests\RulesTests.csproj') /nologo /v:minimal
if ($LASTEXITCODE -ne 0) { throw 'Test build failed' }
& (Join-Path $PSScriptRoot 'tests\bin\RulesTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Rule tests failed' }
$watch.Stop()
Write-Output ('Build and tests: {0:0.00} s' -f $watch.Elapsed.TotalSeconds)
