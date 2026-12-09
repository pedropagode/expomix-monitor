param(
    [Parameter(Mandatory=$true)][int]$WaitPid,
    [Parameter(Mandatory=$true)][string]$AppDir,
    [Parameter(Mandatory=$true)][string]$StageDir,
    [Parameter(Mandatory=$true)][string]$BackupRoot,
    [Parameter(Mandatory=$true)][string]$Version
)
$ErrorActionPreference = 'Stop'
$AppDir = [IO.Path]::GetFullPath($AppDir).TrimEnd('\')
$StageDir = [IO.Path]::GetFullPath($StageDir)
$BackupDir = Join-Path $BackupRoot ("backup-{0}-{1}" -f $Version, (Get-Date -Format 'yyyyMMdd-HHmmss'))
$LogPath = Join-Path $BackupRoot 'updater.log'
function Write-Log([string]$Message) {
    Add-Content -LiteralPath $LogPath -Value ("[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message) -Encoding UTF8
}
function Copy-Tree([string]$Source, [string]$Destination) {
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Get-ChildItem -LiteralPath $Source -Force | ForEach-Object {
        $target = Join-Path $Destination $_.Name
        if ($_.PSIsContainer) { Copy-Tree $_.FullName $target }
        else { Copy-Item -LiteralPath $_.FullName -Destination $target -Force }
    }
}
function Clear-Directory([string]$Path) {
    Get-ChildItem -LiteralPath $Path -Force | ForEach-Object {
        Remove-Item -LiteralPath $_.FullName -Recurse -Force
    }
}
try {
    Write-Log "Preparando instalação $Version em $AppDir"
    try { Wait-Process -Id $WaitPid -Timeout 90 -ErrorAction Stop } catch { Start-Sleep -Seconds 3 }
    if (-not (Test-Path -LiteralPath (Join-Path $StageDir 'BambuMonitor.exe'))) { throw 'Executável ausente no pacote extraído.' }
    if (-not (Test-Path -LiteralPath $AppDir)) { throw 'Pasta de instalação não encontrada.' }

    # Backup completo do diretório do aplicativo antes de tocar em qualquer arquivo.
    Copy-Tree $AppDir $BackupDir
    Write-Log "Backup criado em $BackupDir"
    try {
        Copy-Tree $StageDir $AppDir
        if (-not (Test-Path -LiteralPath (Join-Path $AppDir 'BambuMonitor.exe'))) { throw 'Validação pós-cópia falhou: executável não encontrado.' }
        Write-Log "Atualização $Version instalada com sucesso."
        Start-Process -FilePath (Join-Path $AppDir 'BambuMonitor.exe') -WorkingDirectory $AppDir
        exit 0
    }
    catch {
        $installError = $_
        Write-Log "ERRO na instalação: $installError. Iniciando rollback."
        # Restaura os arquivos anteriores sem apagar configurações ou dados fora da pasta do app.
        Clear-Directory $AppDir
        Copy-Tree $BackupDir $AppDir
        Write-Log 'Rollback concluído; iniciando a versão anterior.'
        Start-Process -FilePath (Join-Path $AppDir 'BambuMonitor.exe') -WorkingDirectory $AppDir
        exit 2
    }
}
catch {
    Write-Log "Falha crítica no atualizador: $_"
    try { if (Test-Path -LiteralPath (Join-Path $BackupDir 'BambuMonitor.exe')) { Clear-Directory $AppDir; Copy-Tree $BackupDir $AppDir; Start-Process (Join-Path $AppDir 'BambuMonitor.exe') -WorkingDirectory $AppDir } } catch { Write-Log "Falha adicional no rollback: $_" }
    exit 1
}
