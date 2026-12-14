[CmdletBinding()]
param([ValidateSet('Build','Publish','Reupload')][string]$Mode = 'Build')
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjectDir = Join-Path $RepoRoot 'BambuMonitorDesktop'
$Project = Join-Path $ProjectDir 'BambuMonitor.csproj'
$PublishDir = Join-Path $ProjectDir 'publish'
$Owner = 'pedropagode'
$Repository = 'expomix-monitor'
$FullRepo = "$Owner/$Repository"

function Read-Required([string]$Prompt) {
    do { $v = (Read-Host $Prompt).Trim() } while ([string]::IsNullOrWhiteSpace($v))
    return $v
}
function Assert-Version([string]$Value) {
    if ($Value -notmatch '^\d+\.\d+\.\d+$') { throw "Versao invalida: '$Value'. Use MAJOR.MINOR.PATCH, por exemplo 2.6.2." }
}
function Invoke-Native {
    param([string]$Exe,[string[]]$NativeArgs,[string]$Label)
    Write-Host "`n>> $Label" -ForegroundColor Cyan
    & $Exe @NativeArgs
    if ($LASTEXITCODE -ne 0) { throw "$Label falhou (codigo $LASTEXITCODE)." }
}
function Build-Package([string]$Version) {
    Assert-Version $Version
    $script:AssetName = "EXPOMIX_BAMBUv$Version.exe"
    $script:AssetPath = Join-Path $RepoRoot $script:AssetName
    $dotnetCommand = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if (-not $dotnetCommand) { throw '.NET SDK nao encontrado no PATH. Instale o SDK .NET 10.' }
    $dotnetExe = $dotnetCommand.Source
    if ([string]::IsNullOrWhiteSpace($dotnetExe)) { $dotnetExe = $dotnetCommand.Path }
    if ([string]::IsNullOrWhiteSpace($dotnetExe)) { $dotnetExe = 'dotnet.exe' }
    $sdkList = & $dotnetExe --list-sdks 2>&1
    if ($LASTEXITCODE -ne 0 -or -not ($sdkList -match '^10\.')) { throw 'SDK .NET 10 nao encontrado. Verifique com: dotnet --list-sdks' }
    if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
    if (Test-Path $script:AssetPath) { Remove-Item $script:AssetPath -Force }
    Push-Location $ProjectDir
    try {
        Invoke-Native $dotnetExe @('restore','BambuMonitor.csproj','--runtime','win-x64','--configfile','NuGet.Config') 'Restore'
        Invoke-Native $dotnetExe @('publish','BambuMonitor.csproj','-c','Release','-r','win-x64','--self-contained','true','-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:EnableCompressionInSingleFile=true','-p:DebugType=None','-p:DebugSymbols=false','-p:UseAppHost=true',"-p:Version=$Version",'-o','publish') 'Build / Publish EXE unico Windows x64'
    } finally { Pop-Location }

    $exe = Join-Path $PublishDir 'BambuMonitor.exe'
    if (-not (Test-Path $exe)) { throw "Build terminou sem gerar $exe." }
    $exeFiles = @(Get-ChildItem -LiteralPath $PublishDir -File -Recurse | Where-Object { $_.FullName -ne $exe })
    if ($exeFiles.Count -gt 0) {
        $names = ($exeFiles | Select-Object -First 8 -ExpandProperty FullName) -join "`n - "
        throw "O publish nao ficou autocontido em um unico EXE. Arquivos externos encontrados:`n - $names`nVerifique os recursos e dependencias do projeto."
    }
    Copy-Item $exe $script:AssetPath -Force
    $hash = (Get-FileHash -LiteralPath $script:AssetPath -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host "`nExecutavel unico criado: $script:AssetPath" -ForegroundColor Green
    Write-Host "Tamanho: $([math]::Round((Get-Item $script:AssetPath).Length / 1MB, 2)) MB"
    Write-Host "SHA-256 local: $hash"
}
function Ensure-Gh {
    if (-not (Get-Command gh.exe -ErrorAction SilentlyContinue)) { throw 'GitHub CLI (gh) nao encontrado. Instale: https://cli.github.com/' }
    Invoke-Native 'gh.exe' @('auth','status') 'Verificar autenticacao GitHub'
}
function Test-ReleaseExists([string]$Tag) {
    $stdout = Join-Path $env:TEMP ("gh-release-out-" + [guid]::NewGuid().ToString('N') + '.txt')
    $stderr = Join-Path $env:TEMP ("gh-release-err-" + [guid]::NewGuid().ToString('N') + '.txt')
    try {
        $proc = Start-Process -FilePath 'gh.exe' -ArgumentList @('release','view',$Tag,'--repo',$FullRepo) -Wait -PassThru -NoNewWindow -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        if ($proc.ExitCode -eq 0) { return $true }
        $err = if (Test-Path $stderr) { Get-Content -LiteralPath $stderr -Raw } else { '' }
        if ($err -match '(?i)release not found|release .* not found') { return $false }
        throw "Nao foi possivel consultar a release $Tag no GitHub (codigo $($proc.ExitCode)): $err"
    } finally {
        Remove-Item $stdout,$stderr -Force -ErrorAction SilentlyContinue
    }
}
function Publish-Release([string]$Version,[string]$Tag,[string]$Title,[string]$Notes,[bool]$Replace) {
    Assert-Version $Version
    if ($Tag -notmatch '^v\d+\.\d+\.\d+$') { throw 'Tag deve seguir vMAJOR.MINOR.PATCH, por exemplo v2.6.2.' }
    if ($Tag.TrimStart('v') -ne $Version) { throw "A tag $Tag nao corresponde a versao $Version." }
    $script:AssetName = "EXPOMIX_BAMBUv$Version.exe"
    $script:AssetPath = Join-Path $RepoRoot $script:AssetName
    if (-not (Test-Path $script:AssetPath)) { throw "Executavel nao encontrado. Execute um build antes: $script:AssetPath" }
    Ensure-Gh
    $exists = Test-ReleaseExists $Tag
    if ($exists -and -not $Replace) { throw "A release $Tag ja existe. Use a opcao de reupload para substitui-la conscientemente." }
    if ($exists -and $Replace) {
        Write-Host "`nATENCAO: isso apagara a release existente e sua tag remota antes de recria-la." -ForegroundColor Yellow
        $confirm = Read-Host "Digite EXCLUIR $Tag para confirmar"
        if ($confirm -cne "EXCLUIR $Tag") { throw 'Reupload cancelado; nada foi publicado.' }
        Invoke-Native 'gh.exe' @('release','delete',$Tag,'--repo',$FullRepo,'--yes','--cleanup-tag') 'Remover release/tag anterior'
    }
    $notesFile = Join-Path $env:TEMP ("expomix-release-notes-" + [guid]::NewGuid().ToString('N') + '.md')
    try {
        Set-Content -LiteralPath $notesFile -Value $Notes -Encoding UTF8
        $ghArgs = @('release','create',$Tag,$script:AssetPath,'--repo',$FullRepo,'--title',$Title,'--notes-file',$notesFile,'--latest')
        Invoke-Native 'gh.exe' $ghArgs "Publicar $Tag no GitHub (EXE unico)"
    } finally { Remove-Item $notesFile -Force -ErrorAction SilentlyContinue }
    Write-Host "`nRelease publicada: https://github.com/$FullRepo/releases/tag/$Tag" -ForegroundColor Green
}
try {
    Write-Host '==========================================================' -ForegroundColor DarkCyan
    Write-Host ' EXPOMIX BAMBU - GERENCIADOR DE RELEASES' -ForegroundColor Cyan
    Write-Host " Repositorio: $FullRepo"
    Write-Host '==========================================================' -ForegroundColor DarkCyan
    $version = Read-Required 'Versao (ex.: 2.6.2)'
    Assert-Version $version
    $defaultTag = "v$version"
    if ($Mode -eq 'Build') { $tag = $defaultTag }
    else {
        $tag = Read-Host "Tag Git (padrao $defaultTag)"
        if ([string]::IsNullOrWhiteSpace($tag)) { $tag = $defaultTag }
        $tag = $tag.Trim()
    }
    if ($Mode -eq 'Build') { Build-Package $version; exit 0 }
    $title = Read-Host "Titulo da release (padrao EXPOMIX BAMBU $version)"
    if ([string]::IsNullOrWhiteSpace($title)) { $title = "EXPOMIX BAMBU $version" }
    $title = $title.Trim()
    Write-Host "`nDescreva o que mudou. Digite uma linha vazia para terminar:"
    $lines = New-Object System.Collections.Generic.List[string]
    while ($true) { $line = Read-Host; if ([string]::IsNullOrWhiteSpace($line)) { break }; $lines.Add($line) }
    if ($lines.Count -eq 0) { throw 'As notas da release nao podem ficar vazias.' }
    $notes = "# $title`r`n`r`n" + ($lines -join "`r`n")
    Build-Package $version
    Publish-Release $version $tag $title $notes ($Mode -eq 'Reupload')
} catch {
    Write-Host "`nERRO: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
