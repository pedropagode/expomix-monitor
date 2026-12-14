param(
    [Parameter(Mandatory=$true)][int]$WaitPid,
    [Parameter(Mandatory=$true)][string]$AppDir,
    [Parameter(Mandatory=$true)][string]$CurrentExePath,
    [Parameter(Mandatory=$true)][string]$StageDir,
    [Parameter(Mandatory=$true)][string]$BackupRoot,
    [Parameter(Mandatory=$true)][ValidatePattern('^EXPOMIX_BAMBUv\d+\.\d+\.\d+\.exe$')][string]$NewExeName,
    [Parameter(Mandatory=$true)][string]$Version,
    [Parameter(Mandatory=$true)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedHash
)

$ErrorActionPreference = 'Stop'
$AppDir = [IO.Path]::GetFullPath($AppDir).TrimEnd('\')
$CurrentExePath = [IO.Path]::GetFullPath($CurrentExePath)
$StageDir = [IO.Path]::GetFullPath($StageDir)
$NewExePath = Join-Path $AppDir $NewExeName
$StagedExe = Join-Path $StageDir $NewExeName
$receipt = Join-Path $StageDir 'ready.txt'
$logPath = Join-Path $BackupRoot 'updater.log'
$installedNew = $false
$newProcess = $null
$tempTarget = $null

function Write-Log([string]$Message) {
    Add-Content -LiteralPath $logPath -Value ("[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message) -Encoding UTF8
}

function Update-ApplicationShortcuts {
    $shell = New-Object -ComObject WScript.Shell
    $shortcutRoots = @(
        [Environment]::GetFolderPath('DesktopDirectory'),
        [Environment]::GetFolderPath('CommonDesktopDirectory'),
        [Environment]::GetFolderPath('Programs'),
        [Environment]::GetFolderPath('CommonPrograms'),
        (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar')
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique

    foreach ($shortcutRoot in $shortcutRoots) {
        foreach ($item in (Get-ChildItem -LiteralPath $shortcutRoot -Filter '*.lnk' -File -Recurse -ErrorAction SilentlyContinue)) {
            $shortcut = $shell.CreateShortcut($item.FullName)
            if ($shortcut.TargetPath -and
                [string]::Equals($shortcut.TargetPath, $CurrentExePath, [StringComparison]::OrdinalIgnoreCase)) {
                $shortcut.TargetPath = $NewExePath
                $shortcut.WorkingDirectory = $AppDir
                $shortcut.Save()
            }
        }
    }
}

New-Item -ItemType Directory -Force -Path $BackupRoot | Out-Null
try {
    Write-Log "Preparing update $Version."
    if (Get-Process -Id $WaitPid -ErrorAction SilentlyContinue) {
        Wait-Process -Id $WaitPid -Timeout 120
    }
    if ([IO.Path]::GetDirectoryName($CurrentExePath) -ne $AppDir -or
        [string]::Equals($NewExePath, $CurrentExePath, [StringComparison]::OrdinalIgnoreCase) -or
        !(Test-Path -LiteralPath $CurrentExePath -PathType Leaf)) {
        throw 'Invalid installation destination.'
    }
    if ((Get-FileHash -LiteralPath $StagedExe -Algorithm SHA256).Hash -ne $ExpectedHash) {
        throw 'Staged executable failed SHA-256 verification.'
    }
    if (Test-Path -LiteralPath $NewExePath) {
        if ((Get-FileHash -LiteralPath $NewExePath -Algorithm SHA256).Hash -ne $ExpectedHash) {
            throw 'An executable with a different hash already exists at the destination.'
        }
    } else {
        $tempTarget = Join-Path $AppDir ($NewExeName + '.' + [Guid]::NewGuid().ToString('N') + '.installing')
        Copy-Item -LiteralPath $StagedExe -Destination $tempTarget
        if ((Get-FileHash -LiteralPath $tempTarget -Algorithm SHA256).Hash -ne $ExpectedHash) {
            throw 'Installed copy failed SHA-256 verification.'
        }
        Move-Item -LiteralPath $tempTarget -Destination $NewExePath
        $installedNew = $true
    }

    $env:EXPOMIX_UPDATE_RECEIPT = $receipt
    try {
        $newProcess = Start-Process -FilePath $NewExePath -WorkingDirectory $AppDir -PassThru
    } finally {
        Remove-Item Env:EXPOMIX_UPDATE_RECEIPT -ErrorAction SilentlyContinue
    }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $ready = $false
    while (!$newProcess.HasExited -and $timer.Elapsed.TotalSeconds -lt 90) {
        if ((Test-Path -LiteralPath $receipt -PathType Leaf) -and
            [IO.File]::ReadAllText($receipt) -eq [string]$newProcess.Id) {
            $ready = $true
            break
        }
        Start-Sleep -Milliseconds 250
        $newProcess.Refresh()
    }
    if (!$ready -or $newProcess.HasExited) { throw 'The new application did not confirm startup.' }
}
catch {
    Write-Log "Update failed: $($_.Exception.Message)"
    try {
        if ($newProcess -and !$newProcess.HasExited) {
            Stop-Process -InputObject $newProcess -Force
            $newProcess.WaitForExit(5000) | Out-Null
        }
        if ($installedNew) { Remove-Item -LiteralPath $NewExePath -Force -ErrorAction SilentlyContinue }
        if (!(Get-Process -Id $WaitPid -ErrorAction SilentlyContinue) -and
            (Test-Path -LiteralPath $CurrentExePath -PathType Leaf)) {
            Start-Process -FilePath $CurrentExePath -WorkingDirectory $AppDir -ArgumentList '--skip-update'
            Write-Log 'Started the previous version.'
        }
    } catch {
        Write-Log "Rollback failed: $($_.Exception.Message)"
    }
    exit 1
}
finally {
    if ($tempTarget -and (Test-Path -LiteralPath $tempTarget -PathType Leaf)) {
        Remove-Item -LiteralPath $tempTarget -Force -ErrorAction SilentlyContinue
    }
    foreach ($stagedFile in @($StagedExe, $receipt, $PSCommandPath)) {
        if ($stagedFile -and [IO.Path]::GetDirectoryName($stagedFile) -eq $StageDir) {
            Remove-Item -LiteralPath $stagedFile -Force -ErrorAction SilentlyContinue
        }
    }
    if ((Test-Path -LiteralPath $StageDir -PathType Container) -and
        !(Get-ChildItem -LiteralPath $StageDir -Force | Select-Object -First 1)) {
        Remove-Item -LiteralPath $StageDir -ErrorAction SilentlyContinue
    }
}

try {
    Update-ApplicationShortcuts
} catch {
    Write-Log "Shortcut update failed: $($_.Exception.Message)"
}
try {
    Remove-Item -LiteralPath $CurrentExePath -Force
    Write-Log "Update $Version confirmed and previous executable removed."
} catch {
    Write-Log "Update $Version confirmed. Cleanup failed: $($_.Exception.Message)"
}
exit 0