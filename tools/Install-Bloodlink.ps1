param([string]$GameDirectory = 'C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL')
& (Join-Path $PSScriptRoot 'Install-SteamBuild.ps1') -GameDirectory $GameDirectory
