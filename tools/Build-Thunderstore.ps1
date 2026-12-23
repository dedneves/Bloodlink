param(
    [string]$Version,
    [string]$Namespace = 'dedneves',
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$assets = Join-Path $projectRoot 'thunderstore'
$releasePlugins = Join-Path $projectRoot 'release\BepInEx\plugins'
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) { $OutputDirectory = Join-Path $projectRoot 'dist\Thunderstore' }

$manifestPath = Join-Path $assets 'manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = [string]$manifest.version_number }
if ([string]$manifest.version_number -ne $Version) { throw "Manifest version '$($manifest.version_number)' does not match requested version '$Version'." }

$allowedProperties = @('name', 'version_number', 'website_url', 'description', 'dependencies')
$unexpected = @($manifest.PSObject.Properties.Name | Where-Object { $allowedProperties -notcontains $_ })
if ($unexpected.Count -gt 0) { throw "manifest.json contains unsupported properties: $($unexpected -join ', ')" }
if ([string]::IsNullOrWhiteSpace([string]$manifest.name)) { throw 'manifest.json is missing name.' }
if ([string]::IsNullOrWhiteSpace([string]$manifest.description)) { throw 'manifest.json is missing description.' }
if (([string]$manifest.description).Length -gt 250) { throw 'manifest.json description exceeds 250 characters.' }
if ([string]::IsNullOrWhiteSpace([string]$manifest.website_url)) { throw 'manifest.json is missing website_url.' }
if ($manifest.dependencies -notcontains 'BepInEx-BepInExPack-5.4.2305') { throw 'manifest.json is missing the BepInEx dependency.' }

$requiredAssets = @(
    'icon.png',
    'README.md',
    'CHANGELOG.md',
    'THIRD-PARTY-NOTICES.txt',
    'BepInEx\config\BepInEx.cfg'
)
foreach ($relative in $requiredAssets) {
    $path = Join-Path $assets $relative
    if (-not (Test-Path -LiteralPath $path)) { throw "Required package asset is missing: $path" }
}
$pluginFiles = @('ULTRAKILL.Bloodlink.dll')
foreach ($relative in @('README.md', 'CHANGELOG.md', 'manifest.json')) {
    $bytes = [IO.File]::ReadAllBytes((Join-Path $assets $relative))
    if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) {
        throw "$relative starts with a UTF-8 BOM. Save it as UTF-8 without BOM before packaging."
    }
    $utf8 = New-Object System.Text.UTF8Encoding($false, $true)
    try { [void]$utf8.GetString($bytes) } catch { throw "$relative is not valid UTF-8." }
}
foreach ($file in $pluginFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $releasePlugins $file))) { throw "Release plugin is missing: $file" }
}

Add-Type -AssemblyName System.Drawing
$icon = [System.Drawing.Image]::FromFile((Join-Path $assets 'icon.png'))
try {
    if ($icon.Width -ne 256 -or $icon.Height -ne 256) { throw "icon.png must be 256x256, got $($icon.Width)x$($icon.Height)." }
} finally {
    $icon.Dispose()
}

$stage = Join-Path ([IO.Path]::GetTempPath()) ('bloodlink-thunderstore-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
try {
    foreach ($relative in @('manifest.json', 'icon.png', 'README.md', 'CHANGELOG.md', 'THIRD-PARTY-NOTICES.txt')) {
        Copy-Item -LiteralPath (Join-Path $assets $relative) -Destination (Join-Path $stage $relative) -Force
    }
    # Thunderstore refuses very long markdown (100,000 characters). Ship the most
    # recent versions; the complete history stays in thunderstore/CHANGELOG.md.
    $stagedChangelog = Join-Path $stage 'CHANGELOG.md'
    $strictUtf8 = New-Object System.Text.UTF8Encoding($false, $true)
    $history = [IO.File]::ReadAllText($stagedChangelog, $strictUtf8)
    if ($history.Length -gt 90000) {
        $cut = $history.LastIndexOf("`n## ", 60000)
        if ($cut -le 0) { throw 'CHANGELOG.md is too long and has no version heading to cut at.' }
        $history = $history.Substring(0, $cut).TrimEnd() + "`n`nOlder versions are listed in the project repository.`n"
        [IO.File]::WriteAllText($stagedChangelog, $history, $strictUtf8)
    }
    New-Item -ItemType Directory -Path (Join-Path $stage 'BepInEx\config') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $stage 'BepInEx\plugins') -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $assets 'BepInEx\config\BepInEx.cfg') -Destination (Join-Path $stage 'BepInEx\config\BepInEx.cfg') -Force
    foreach ($file in $pluginFiles) {
        Copy-Item -LiteralPath (Join-Path $releasePlugins $file) -Destination (Join-Path $stage ('BepInEx\plugins\' + $file)) -Force
    }

    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $zipPath = Join-Path $OutputDirectory ($Namespace + '-BLOODLINK-' + $Version + '.zip')
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in (Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName)) {
            $relative = $file.FullName.Substring($stage.Length).TrimStart([char[]]@('\', '/')).Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $relative, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally {
        $zip.Dispose()
    }

    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $names = @($zip.Entries | ForEach-Object { $_.FullName })
        foreach ($required in @('manifest.json', 'icon.png', 'README.md', 'CHANGELOG.md', 'THIRD-PARTY-NOTICES.txt', 'BepInEx/config/BepInEx.cfg')) {
            if ($names -notcontains $required) { throw "Built package is missing $required." }
        }
        foreach ($file in $pluginFiles) {
            $entryName = 'BepInEx/plugins/' + $file
            if ($names -notcontains $entryName) { throw "Built package is missing $entryName." }
            $entry = $zip.GetEntry($entryName)
            $stream = $entry.Open()
            $sha = [System.Security.Cryptography.SHA256]::Create()
            try {
                $actual = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '')
            } finally {
                $sha.Dispose()
                $stream.Dispose()
            }
            $expected = (Get-FileHash -LiteralPath (Join-Path $releasePlugins $file) -Algorithm SHA256).Hash
            if ($actual -ne $expected) { throw "Built package hash mismatch for $entryName." }
        }
        foreach ($forbidden in @('winhttp.dll', 'doorstop_config.ini', 'release/README.txt')) {
            if ($names -contains $forbidden) { throw "Built package contains forbidden file $forbidden." }
        }
        $manifestEntry = $zip.GetEntry('manifest.json')
        $reader = New-Object System.IO.StreamReader($manifestEntry.Open())
        try { $packedManifest = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
        $packedUnexpected = @($packedManifest.PSObject.Properties.Name | Where-Object { $allowedProperties -notcontains $_ })
        if ($packedUnexpected.Count -gt 0) { throw "Built manifest contains unsupported properties: $($packedUnexpected -join ', ')" }
        if ([string]$packedManifest.version_number -ne $Version) { throw 'Built manifest version does not match requested version.' }
        $iconEntry = $zip.GetEntry('icon.png')
        $iconStream = $iconEntry.Open()
        try {
            $packedIcon = [System.Drawing.Image]::FromStream($iconStream)
            try {
                if ($packedIcon.Width -ne 256 -or $packedIcon.Height -ne 256) { throw 'Built icon is not 256x256.' }
            } finally {
                $packedIcon.Dispose()
            }
        } finally {
            $iconStream.Dispose()
        }
    } finally {
        $zip.Dispose()
    }

    $result = Get-Item -LiteralPath $zipPath
    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    Write-Output "Thunderstore package ready: $($result.FullName)"
    Write-Output ("Size: {0} bytes" -f $result.Length)
    Write-Output "SHA256: $hash"
} finally {
    $resolvedStage = [IO.Path]::GetFullPath($stage)
    $allowedStagePrefix = Join-Path ([IO.Path]::GetTempPath()) 'bloodlink-thunderstore-'
    if (-not $resolvedStage.StartsWith($allowedStagePrefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected package staging path; cleanup aborted.' }
    if (Test-Path -LiteralPath $resolvedStage) { Remove-Item -LiteralPath $resolvedStage -Recurse -Force }
}
