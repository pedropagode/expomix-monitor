# EXPOMIX BAMBU

Monitor de impressoras Bambu Lab A1 para **Windows x64**. Acompanhe a produção pela rede local, confira o consumo de cada rolo e consulte o custo e o percurso de cada impressão.

[**Baixar a versão publicada mais recente**](https://github.com/pedropagode/expomix-monitor/releases/latest) · [Todas as versões](https://github.com/pedropagode/expomix-monitor/releases)

## Primeiros passos

1. Abra a release e baixe o arquivo `EXPOMIX_BAMBUvX.Y.Z.exe` em **Assets**. O executável já inclui o runtime do .NET.
2. Para uso em um único computador, abra o programa com a opção `--local`. Para trabalhar em equipe, configure a central conforme a seção abaixo.
3. Em **Impressoras**, expanda **Adicionar impressora ou buscar na rede local**. Informe nome, IP, número de série e código de acesso LAN. Você também pode buscar o IP na rede.
4. Abra o painel da impressora e confira os indicadores. **LAN** mostra a comunicação com a máquina. **FTPS** indica o acesso aos arquivos. Uma falha de acesso ao arquivo pode impedir a prévia sem interromper a impressão.

## O que mudou na 3.0.22

- **Impressoras** ganhou cartões com largura adaptável, nome do trabalho, progresso e miniatura do 3MF. Quando falta uma imagem, o cartão mostra um ícone de modelo.
- **Histórico** exige nova confirmação de falha pela impressora. Um pacote parcial, um contador antigo ou a passagem do tempo não bastam para registrar uma falha.
- **Velocidade de impressão** aparece somente para consulta. O ventilador da peça continua com controle separado durante a impressão, conforme as permissões da máquina.
- **Câmera** prioriza a imagem mais recente e exibe a taxa de quadros recebida. A câmera integrada da A1 tem baixa taxa de quadros. A fluidez depende do fluxo fornecido pela impressora e da rede.
- **Personalização** combina a paleta de cores com os estilos Aurora, Técnico e Suave. Use **Painéis** na visão geral para organizar os gráficos e cartões.

### Corrigir uma impressão marcada como falha

Se a máquina continua imprimindo o mesmo arquivo, abra **Histórico**, escolha o dia, confira a impressora e o horário e expanda o registro. Selecione **Marcar como em andamento**. O aplicativo retoma o acompanhamento na mesma entrada e reconhece o alerta associado. Essa ação corrige o histórico, sem enviar um comando de impressão à máquina.

## Produção e estoque

- Acompanhe várias máquinas no modo parede, com câmeras, temperaturas, progresso e tempos decorrido e restante. O símbolo **≈** indica tempo estimado.
- Revise arquivos 3MF e G-code, consulte o modelo em 3D e acompanhe o download e a análise.
- Confira o consumo por filamento, o custo de energia e a manutenção baseada no percurso. Se faltar uma associação de filamento, identifique o rolo usado pelo histórico antes de conferir a baixa.
- Consulte o catálogo Voolt3D, monte uma lista de reposição e exporte o estoque ou o carrinho em PDF.

## Central e armazenamento

Para compartilhar dados, use uma pasta de rede restrita à equipe. Configure `EXPOMIX_ARCHIVE_PATH` em cada PC com o mesmo caminho UNC, por exemplo `\\servidor\compartilhamento\EXPOMIX\Historico3MF`. A pasta pai recebe o cadastro da central e o registro compartilhado. Abra primeiro o computador com o histórico original e mantenha a central em execução enquanto os demais clientes estiverem conectados.

O banco de dados, os backups e os logs locais ficam em `%LOCALAPPDATA%\BambuMonitor`. As cópias dos projetos baixados ficam em `%LOCALAPPDATA%\EXPOMIX BAMBU\Jobs`. Não publique códigos de acesso LAN, bancos de dados, backups ou registros de produção.

## Atualizações e verificação

O aplicativo consulta o GitHub Releases ao iniciar. Quando há uma impressão em andamento, a instalação automática é adiada. Para conferir o arquivo da versão 3.0.22 no PowerShell, execute na pasta do download.

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\EXPOMIX_BAMBUv3.0.22.exe
```

SHA-256 do executável 3.0.22

```text
F4D4815047DC7EDC5407EED82E84053922EAC02C14E7D5CC0683BB287B0FCC4A
```

<details>
<summary>Compilar a edição pública do repositório</summary>

O código público pode estar em uma versão anterior à do executável distribuído. Para compilar a edição pública, use o SDK .NET 10 no Windows x64 e execute na raiz do repositório.

```powershell
dotnet publish .\BambuMonitorDesktop\BambuMonitor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\publish
```

Na edição pública que exige senha inicial, antes do primeiro login em uma base vazia, defina `EXPOMIX_INITIAL_PASSWORD` com pelo menos 12 caracteres para a conta EXPOMIX. Remova a variável após criar o administrador e crie as demais contas pelo aplicativo.

</details>
