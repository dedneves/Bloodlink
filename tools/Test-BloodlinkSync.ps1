$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
& dotnet run --project (Join-Path $projectRoot 'Tests/Bloodlink.ProtocolChecks.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Steam offline protocol checks failed.' }
