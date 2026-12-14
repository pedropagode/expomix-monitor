# EXPOMIX BAMBU

Aplicativo Windows para acompanhar impressoras Bambu Lab na rede local, organizar a produção e relacionar cada impressão ao consumo de filamento, ao custo e à manutenção.

## Instalação

Baixe o executável Windows x64 na [release mais recente](https://github.com/pedropagode/expomix-monitor/releases/latest) e abra o arquivo. Cadastre sua impressora em **Configurações → Conexões LAN** e teste a conexão. O banco, os backups e os registros ficam em `%LOCALAPPDATA%\BambuMonitor`.

## Recursos

- Monitoramento LAN, modo parede, alertas e histórico de impressões.
- Leitura de G-code e 3MF para acompanhar o percurso dos eixos e o consumo por filamento.
- Custo baseado no preço cadastrado no estoque. A baixa automática ocorre quando o rolo é identificado com segurança.
- Catálogo Voolt3D para PLA e PETG e identificação local do filamento por slot.
- Projetos e lotes, contas locais e registro de alterações reversíveis.

O aplicativo consulta o GitHub Releases ao iniciar para verificar atualizações.

## Compilar

Em um Windows x64 com o SDK .NET 10, execute na raiz:

    dotnet publish .\BambuMonitorDesktop\BambuMonitor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\publish

O código fica em `BambuMonitorDesktop`. Os executáveis de distribuição ficam nas releases.