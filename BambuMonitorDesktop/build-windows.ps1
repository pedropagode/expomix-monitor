# EXPOMIX BAMBU - build Windows x64 self-contained com verificacao NuGet e log completo
param(
    [string]$Version,
    [switch]$NoExplorer
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Log = Join-Path $Root 'build-log.txt'

function Log([string]$Message) {
    $line = "[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message
    Write-Host $line
    Add-Content -LiteralPath $Log -Value $line -Encoding UTF8
}

function Log-Output($Item) {
    if ($null -ne $Item) {
        $line = [string]$Item
        Write-Host $line
        Add-Content -LiteralPath $Log -Value $line -Encoding UTF8
    }
}

function Invoke-Dotnet([string[]]$Arguments, [string]$Step) {
    Log "Iniciando: $Step"
    Log "Comando: dotnet $($Arguments -join ' ')"
    & $script:DotnetExe @Arguments *>&1 | ForEach-Object { Log-Output $_ }
    $code = $LASTEXITCODE
    Log "Codigo de saida ($Step): $code"
    if ($code -ne 0) {
        throw "$Step falhou (codigo $code). Consulte a saida acima em build-log.txt."
    }
}

try {
    Set-Location -LiteralPath $Root
    Set-Content -LiteralPath $Log -Value "EXPOMIX BAMBU v2.0 - build Windows x64 self-contained" -Encoding UTF8
    Log "Windows: $([Environment]::OSVersion.VersionString)"
    Log "PowerShell: $($PSVersionTable.PSVersion)"
    Log "Pasta do projeto: $Root"

    $SystemDotnet = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if (-not $SystemDotnet) { $SystemDotnet = Get-Command dotnet -ErrorAction SilentlyContinue }
    # Instale em um caminho curto fora da pasta do projeto para evitar
    # falhas de extracao por limite de comprimento de caminho no Windows PowerShell 5.1.
    # Caminho deliberadamente curto: evita DirectoryNotFoundException durante a extração
    # de arquivos profundos do SDK no Windows PowerShell 5.1.
    $InstallDir = Join-Path $env:TEMP 'dotnet10'
    $LocalDotnet = Join-Path $InstallDir 'dotnet.exe'
    $script:DotnetExe = $null

    if (Test-Path -LiteralPath $LocalDotnet) {
        $script:DotnetExe = $LocalDotnet
        Log "Usando SDK local: $script:DotnetExe"
    } elseif ($SystemDotnet) {
        $script:DotnetExe = $SystemDotnet.Source
        Log "Encontrado dotnet do sistema: $script:DotnetExe"
    }

    function Get-SdkList([string]$DotnetPath) {
        if ([string]::IsNullOrWhiteSpace($DotnetPath) -or -not (Test-Path -LiteralPath $DotnetPath -PathType Leaf)) { return '' }
        try {
            $output = @(& $DotnetPath --list-sdks 2>&1)
            $exitCode = $LASTEXITCODE
            if ($exitCode -ne 0) { return '' }
            return (($output | Out-String).Trim())
        } catch { return '' }
    }

    function Get-SdkVersion([string]$DotnetPath) {
        if ([string]::IsNullOrWhiteSpace($DotnetPath) -or -not (Test-Path -LiteralPath $DotnetPath -PathType Leaf)) { return '' }
        try {
            $output = @(& $DotnetPath --version 2>&1)
            $exitCode = $LASTEXITCODE
            if ($exitCode -ne 0) { return '' }
            $version = (($output | Out-String).Trim())
            if ($version -notmatch '^10\.\d+\.\d+') { return '' }
            return $version
        } catch { return '' }
    }

    $sdkText = Get-SdkList $script:DotnetExe
    Log "SDKs encontrados: $sdkText"

    if ($sdkText -notmatch '(?m)^10\.\d+\.\d+') {
        # Remove qualquer SDK local incompleto deixado por uma tentativa anterior.
        if (Test-Path -LiteralPath $InstallDir) {
            Log "Pasta .dotnet-sdk existe, mas nao contem um SDK .NET 10 valido. Removendo instalacao incompleta..."
            try { Remove-Item -LiteralPath $InstallDir -Recurse -Force -ErrorAction Stop }
            catch { throw "Nao foi possivel limpar a instalacao incompleta em $InstallDir. Feche processos dotnet e tente novamente. Detalhe: $($_.Exception.Message)" }
        }
        if ($SystemDotnet) {
            $script:DotnetExe = $SystemDotnet.Source
        } else {
            $script:DotnetExe = $null
        }
        Log "SDK .NET 10 nao encontrado. Preparando instalacao local em caminho curto: $InstallDir..."
        $Installer = Join-Path $env:TEMP 'dotnet-install-bambumonitor.ps1'
        try {
            Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $Installer -UseBasicParsing
        } catch {
            throw "Nao foi possivel baixar o instalador oficial do .NET: $($_.Exception.Message)"
        }

        # Tenta primeiro o canal GA nas duas origens oficiais. Se a metadata do
        # canal apontar para uma versao indisponivel, usa o primeiro SDK .NET 10 GA.
        # Use splatting de hashtable: splatting de array envia os itens como
        # argumentos posicionais no Windows PowerShell 5.1. Isso fazia o caminho
        # de -InstallDir ser interpretado como -Architecture.
        $installAttempts = @(
            @{ Label = 'canal 10.0 / builds.dotnet.microsoft.com'; Params = @{ Channel = '10.0'; Quality = 'GA'; InstallDir = $InstallDir; NoPath = $true; Architecture = 'x64' } },
            @{ Label = 'canal 10.0 / Azure CDN'; Params = @{ Channel = '10.0'; Quality = 'GA'; InstallDir = $InstallDir; NoPath = $true; Architecture = 'x64'; AzureFeed = 'https://dotnetcli.azureedge.net/dotnet' } },
            @{ Label = 'SDK 10.0.100 / Azure CDN (fallback)'; Params = @{ Version = '10.0.100'; InstallDir = $InstallDir; NoPath = $true; Architecture = 'x64'; AzureFeed = 'https://dotnetcli.azureedge.net/dotnet' } }
        )

        foreach ($attempt in $installAttempts) {
            Log "Tentando instalar: $($attempt.Label)"
            try {
                $installParams = $attempt.Params
                & $Installer @installParams *>&1 | ForEach-Object { Log-Output $_ }
            } catch {
                Log "AVISO: tentativa falhou: $($_.Exception.Message)"
            }
            $localSdkText = Get-SdkList $LocalDotnet
            $localVersion = Get-SdkVersion $LocalDotnet
            if ($localSdkText -match '(?m)^10\.\d+\.\d+' -and $localVersion) {
                $script:DotnetExe = $LocalDotnet
                $sdkText = $localSdkText
                Log "SDK .NET 10 instalado e validado: $localVersion [$LocalDotnet]"
                break
            }
            Log "A tentativa nao disponibilizou um SDK .NET 10 utilizavel."
        }

        # Uma instalacao global pode ter sido concluida por outra tentativa/processo.
        if ($sdkText -notmatch '(?m)^10\.\d+\.\d+') {
            $systemPath = if ($SystemDotnet) { $SystemDotnet.Source } else { $null }
            $systemSdkText = Get-SdkList $systemPath
            if ($systemSdkText -match '(?m)^10\.\d+\.\d+') {
                $script:DotnetExe = $systemPath
                $sdkText = $systemSdkText
            }
        }

        if ($sdkText -notmatch '(?m)^10\.\d+\.\d+') {
            throw "Nao foi possivel instalar um SDK .NET 10. Verifique a conexao e tente instalar o SDK x64 pelo site oficial https://dotnet.microsoft.com/download/dotnet/10.0. O instalador tentou o canal GA, a CDN oficial e o fallback 10.0.100."
        }
    }

    # A limpeza do script temporario e apenas manutencao; nunca deve invalidar o SDK instalado.
    if ($Installer) { try { Remove-Item -LiteralPath $Installer -Force -ErrorAction SilentlyContinue } catch { } }

    $env:DOTNET_ROOT = Split-Path -Parent $script:DotnetExe
    $env:PATH = "$(Split-Path -Parent $script:DotnetExe);$env:PATH"
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:NUGET_XMLDOC_MODE = 'skip'

    $verifiedSdkVersion = Get-SdkVersion $script:DotnetExe
    if (-not $verifiedSdkVersion) {
        throw "O executavel dotnet foi localizado, mas nao conseguiu iniciar um SDK .NET 10 valido. Caminho: $script:DotnetExe. Remova a pasta '$InstallDir' e execute novamente."
    }
    Log "Versao do SDK: $verifiedSdkVersion"
    $Project = Join-Path $Root 'BambuMonitor.csproj'
    if ([string]::IsNullOrWhiteSpace($Version)) {
        $projectText = Get-Content -LiteralPath $Project -Raw
        $versionMatch = [regex]::Match($projectText, '<Version>([^<]+)</Version>')
        $defaultVersion = if ($versionMatch.Success) { $versionMatch.Groups[1].Value.Trim() } else { '1.0.0' }
        $Version = Read-Host "Versao do EXPOMIX BAMBU (padrao $defaultVersion)"
        if ([string]::IsNullOrWhiteSpace($Version)) { $Version = $defaultVersion }
    }
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Versao invalida: $Version. Use MAJOR.MINOR.PATCH." }
    $NuGetConfig = Join-Path $Root 'NuGet.Config'
    if (-not (Test-Path -LiteralPath $Project)) { throw "Projeto nao encontrado: $Project" }
    if (-not (Test-Path -LiteralPath $NuGetConfig)) { throw "NuGet.Config nao encontrado: $NuGetConfig" }

    Log "Verificando conectividade com NuGet (https://api.nuget.org/v3/index.json)..."
    try {
        $resp = Invoke-WebRequest -Uri 'https://api.nuget.org/v3/index.json' -Method Head -TimeoutSec 10 -UseBasicParsing
        Log "NuGet acessivel (HTTP $([int]$resp.StatusCode))."
    } catch {
        Log "AVISO: Nao foi possivel alcancar api.nuget.org ($($_.Exception.Message)). Tentando restore com cache local..."
    }

    foreach ($dir in @((Join-Path $Root 'bin'), (Join-Path $Root 'obj'), (Join-Path $Root 'publish'))) {
        if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    }

    $restoreArgs = @(
        'restore', $Project,
        '--runtime', 'win-x64',
        '--configfile', $NuGetConfig,
        '--verbosity', 'normal'
    )
    Invoke-Dotnet $restoreArgs 'Restore NuGet (inclui runtime Windows x64 e pacotes WPF/SQLite/LiveCharts2/MQTTnet)'

    $buildArgs = @(
        'build', $Project,
        '--configuration', 'Release',
        '--runtime', 'win-x64',
        '--no-restore'
    )
    Invoke-Dotnet $buildArgs 'Compilacao Release win-x64'

    $PublishDir = Join-Path $Root 'publish'
    $publishArgs = @(
        'publish', $Project,
        '--configuration', 'Release',
        '--runtime', 'win-x64',
        '--self-contained', 'true',
        '--no-restore',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        '-p:DebugType=None',
        '-p:DebugSymbols=false',
        '-p:UseAppHost=true',
        "-p:Version=$Version",
        '--output', $PublishDir
    )
    Invoke-Dotnet $publishArgs 'Publish executavel self-contained Windows x64'

    $Exe = Join-Path $PublishDir 'BambuMonitor.exe'
    if (-not (Test-Path -LiteralPath $Exe)) { throw "Compilacao terminou sem criar $Exe" }
    $VersionedExe = Join-Path $PublishDir "EXPOMIX_BAMBUv$Version.exe"
    if (Test-Path -LiteralPath $VersionedExe) { Remove-Item -LiteralPath $VersionedExe -Force }
    Move-Item -LiteralPath $Exe -Destination $VersionedExe
    $sizeMB = [math]::Round((Get-Item -LiteralPath $VersionedExe).Length / 1MB, 1)
    Log "BUILD CONCLUIDO. Executavel: $VersionedExe ($sizeMB MB)"
    Write-Host "`nBUILD CONCLUIDO!" -ForegroundColor Green
    Write-Host "Executavel: $VersionedExe ($sizeMB MB)" -ForegroundColor Green
    if (-not $NoExplorer) {
        Start-Process explorer.exe -ArgumentList "`"$PublishDir`""
    }
}
catch {
    $err = $_
    Write-Host "`nFALHA NO BUILD" -ForegroundColor Red
    Write-Host $err.ToString() -ForegroundColor Red
    Add-Content -LiteralPath $Log -Value "`r`n===== ERRO DETALHADO =====" -Encoding UTF8
    Add-Content -LiteralPath $Log -Value ("Mensagem: " + $err.ToString()) -Encoding UTF8
    Add-Content -LiteralPath $Log -Value ("Categoria: " + $err.CategoryInfo.ToString()) -Encoding UTF8
    Add-Content -LiteralPath $Log -Value ("Identificador: " + $err.FullyQualifiedErrorId) -Encoding UTF8
    Add-Content -LiteralPath $Log -Value ("Local: " + $err.InvocationInfo.PositionMessage) -Encoding UTF8
    Add-Content -LiteralPath $Log -Value ("Stack: " + $err.ScriptStackTrace) -Encoding UTF8
    if ($err.Exception.InnerException) {
        Add-Content -LiteralPath $Log -Value ("InnerException: " + $err.Exception.InnerException.ToString()) -Encoding UTF8
    }
    Write-Host "`nLog completo: $Log" -ForegroundColor Yellow
    exit 1
}
