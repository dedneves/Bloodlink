param([string]$GameDirectory = 'C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL')
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$gamePath = [IO.Path]::GetFullPath($GameDirectory)
if (Get-Process -Name 'ULTRAKILL' -ErrorAction SilentlyContinue) { throw 'Close ULTRAKILL before installing Bloodlink.' }
foreach ($relative in @('ULTRAKILL.exe','BepInEx/core/BepInEx.dll','ULTRAKILL_Data/Managed/Facepunch.Steamworks.Win64.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $gamePath $relative))) { throw "Required game file missing: $relative" }
}
$source = Join-Path $projectRoot 'release/BepInEx/plugins/ULTRAKILL.Bloodlink.dll'
if (-not (Test-Path -LiteralPath $source)) { throw 'Build Bloodlink first.' }
$plugins = Join-Path $gamePath 'BepInEx/plugins'
$backup = Join-Path $gamePath ('BepInEx/BloodlinkBackups/Steam-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $backup -Force | Out-Null
New-Item -ItemType Directory -Path $plugins -Force | Out-Null
$installed = Join-Path $plugins 'ULTRAKILL.Bloodlink.dll'
if (Test-Path -LiteralPath $installed) { Copy-Item -LiteralPath $installed -Destination (Join-Path $backup 'ULTRAKILL.Bloodlink.dll') -Force }
# Preserve and remove duplicate Bloodlink plugins from nested folders.
$duplicates = @(Get-ChildItem -LiteralPath $plugins -Recurse -File -Filter 'ULTRAKILL.Bloodlink.dll' | Where-Object { $_.FullName -ne $installed })
foreach ($file in $duplicates) {
    $full = [IO.Path]::GetFullPath($file.FullName)
    if (-not $full.StartsWith($plugins + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw 'Duplicate plugin is outside the plugins directory.' }
    $relative = $full.Substring($plugins.Length).TrimStart([char[]]@('\','/'))
    $saved = Join-Path $backup ('Duplicates/' + $relative)
    New-Item -ItemType Directory -Path (Split-Path $saved -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $full -Destination $saved -Force
    Remove-Item -LiteralPath $full -Force
}
$config = Join-Path $gamePath 'BepInEx/config/BepInEx.cfg'
if (Test-Path -LiteralPath $config) {
    $text = [IO.File]::ReadAllText($config)
    $updated = [regex]::Replace($text,'(?m)^(\s*HideManagerGameObject\s*=\s*)false\s*$','${1}true')
    if ($updated -ne $text) { Copy-Item -LiteralPath $config -Destination (Join-Path $backup 'BepInEx.cfg'); [IO.File]::WriteAllText($config,$updated,(New-Object Text.UTF8Encoding($false))) }
}
Copy-Item -LiteralPath $source -Destination $installed -Force
Write-Output "Installed Steam Edition: $installed"
Write-Output "Backup: $backup"
Write-Output ('SHA256: ' + (Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash)
