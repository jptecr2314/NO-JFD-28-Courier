param(
    [Parameter(Mandatory)][string]$GamePath,
    [string]$BackupRoot = (Join-Path $env:LOCALAPPDATA 'JFD28Courier\Backups')
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GamePath).Path
$exe = Join-Path $game 'NuclearOption.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'NuclearOption.exe is missing from GamePath.' }
if (Get-Process NuclearOption -ErrorAction SilentlyContinue | Where-Object { !$_.Path -or $_.Path -eq $exe }) {
    throw 'Close this installation of Nuclear Option before updating.'
}

$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VALIDATION.json') -Raw | ConvertFrom-Json
$gameAssembly = Join-Path $game 'NuclearOption_Data/Managed/Assembly-CSharp.dll'
if ((Get-FileHash -LiteralPath $gameAssembly).Hash -ne $manifest.gameAssemblySha256) {
    throw "Wrong game build. This package targets Nuclear Option $($manifest.gameVersion). No changes made."
}
$folder = 'br.japensou.nuclearoption.superheavygroundtest'
$plugins = Join-Path $game 'BepInEx\plugins'
$destination = Join-Path $plugins $folder
foreach ($path in $plugins, $destination) {
    if (!(Test-Path -LiteralPath $path -PathType Container) -or
        ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "The existing Courier plugin folder is required at $destination."
    }
}
$source = Join-Path $PSScriptRoot "BepInEx\plugins\$folder"
foreach ($asset in $manifest.requiredAssets) {
    if ((Get-FileHash -LiteralPath (Join-Path $destination $asset.name)).Hash -ne $asset.sha256) {
        throw "The installed base asset does not match this update: $($asset.name)"
    }
}
$names = @('CurrentAirframeDamage.dll', 'SuperheavyGroundPhysics.dll', 'meta.json', 'README.txt', 'Type12RetroKit.dll')
if (@(Compare-Object $names @($manifest.files | ForEach-Object { $_.name })).Count) {
    throw 'Unexpected file list in update manifest.'
}
foreach ($file in $manifest.files) {
    if ((Get-FileHash -LiteralPath (Join-Path $source $file.name)).Hash -ne $file.sha256) {
        throw "Invalid update file: $($file.name)"
    }
}
$installedMeta = Get-Content -LiteralPath (Join-Path $destination 'meta.json') -Raw | ConvertFrom-Json
if ($installedMeta.id -ne $folder -or $installedMeta.artifact.version -notin (@($manifest.baseVersions) + $manifest.version)) {
    throw "Unsupported installed version: $($installedMeta.artifact.version)"
}

$backup = Join-Path ([IO.Path]::GetFullPath($BackupRoot)) ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $backup | Out-Null
$staged = @{}
$previous = @{}
$changed = @()
$created = @()
try {
    foreach ($file in $manifest.files) {
        $path = Join-Path $destination $file.name
        $staged[$file.name] = Join-Path $destination ('.courier-' + [guid]::NewGuid().ToString('N') + '.tmp')
        $previous[$file.name] = $staged[$file.name] + '.old'
        if (Test-Path -LiteralPath $path) {
            if (!(Test-Path -LiteralPath $path -PathType Leaf) -or
                ((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Unsupported destination for $($file.name)"
            }
            Copy-Item -LiteralPath $path -Destination $backup
        }
        elseif ($file.name -ne 'Type12RetroKit.dll') {
            throw "Missing existing file $($file.name)"
        }
        Copy-Item -LiteralPath (Join-Path $source $file.name) -Destination $staged[$file.name]
    }
    foreach ($file in $manifest.files) {
        $path = Join-Path $destination $file.name
        if (Test-Path -LiteralPath $path) {
            [IO.File]::Replace($staged[$file.name], $path, $previous[$file.name])
            $changed += $file.name
        }
        else {
            [IO.File]::Move($staged[$file.name], $path)
            $created += $file.name
        }
    }
    foreach ($file in $manifest.files) {
        if ((Get-FileHash -LiteralPath (Join-Path $destination $file.name)).Hash -ne $file.sha256) {
            throw "Installed file mismatch: $($file.name)"
        }
    }
    @{ version = $manifest.version; target = $destination; backup = $backup; files = $manifest.files; created = $created } |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $backup 'installation.json') -Encoding UTF8
}
catch {
    foreach ($name in $created) {
        [IO.File]::Move((Join-Path $destination $name), $staged[$name])
    }
    foreach ($name in $changed) {
        [IO.File]::Replace($previous[$name], (Join-Path $destination $name), $staged[$name])
    }
    throw
}
finally {
    foreach ($temp in @($staged.Values) + @($previous.Values)) {
        if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
    }
}
Write-Output "Courier $($manifest.version) installed. Backup: $backup"
