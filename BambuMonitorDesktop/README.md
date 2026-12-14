# EXPOMIX BAMBU Desktop — v2.6.6

Aplicativo desktop nativo em **C# / .NET 10 / WPF** para monitoramento, gerenciamento, estoque, custos e manutenção preventiva de impressoras 3D **Bambu Lab A1** no Windows 10/11 (64 bits).

---

## Novidades da v2.2

- **Ícones corrigidos:** todos os ícones (menu, barra de título, botões) agora são vetores próprios do app — não dependem mais de nenhuma fonte de ícones do Windows e herdam a cor do tema.
- **Controle de produção em tempo real (Projetos):** vincule uma impressora (e, opcionalmente, parte do nome do arquivo) a um lote do projeto. Quando a impressão termina **sem erros**, as peças são somadas ao lote automaticamente. Falhas e impressões interrompidas são registradas e **não** contam. Cada vínculo mostra status, progresso e arquivo ao vivo.
- **Ajuste manual por falhas:** botões −placa / − / + / +placa em cada lote e **Desfazer** em qualquer lançamento do histórico de contabilização (para aumentar ou diminuir quando parte das peças saiu boa ou ruim).
- **Somente Bambu Lab A1:** removidos os outros modelos das listas e dos dados de demonstração.
- **Espaçamentos:** campos, combos e botões com altura mínima uniforme (34 px) e texto centralizado; tabelas com cabeçalho e células mais respirados.
- Corrigidos os erros de compilação da v2.1 (`Thickness`, `Brushes` ambíguo e `Dispatcher.Yield`).

---

## Novidades da v2.1

- **Interface mais fluida:** hover suave (transições animadas) em botões, menu, cartões, listas, combos e linhas de tabela; caixas de seleção, interruptores (switch), tooltips, barras de rolagem e tabelas totalmente temáticos (acabou o visual padrão do Windows desalinhado dos temas). Datas agora são campos de texto temáticos (dd/mm/aaaa) e o app usa pt-BR em números e datas.
- **Menu lateral retrátil e dinâmico:** ícones + rótulos, animação de largura, `Ctrl+B`, recolhe sozinho em janelas estreitas (configurável) e lembra a preferência. Transição suave ao trocar de tela.
- **Configurações reorganizadas:** navegação vertical (Geral, Personalização, Conexões LAN, Windows e Inicialização, Notificações, Dados e Backup) com **salvamento automático** — sem botões "Salvar".
- **Inicialização com o Windows corrigida:** além da chave `Run`, grava `StartupApproved\Run` (sem isso o Windows ignorava a entrada se estivesse desativada em Aplicativos de inicialização), repara o caminho se a pasta do programa mudar, mostra o **status real** e oferece atalho para as configurações do Windows. Menu da bandeja agora em tema escuro.
- **Carregamento e salvamento:** conexões LAN iniciam em segundo plano (a janela abre sem esperar impressoras offline) e há **autosave a cada 30 s**, ao fechar e a cada alteração de configuração/projeto.
- **Gráficos:** fundo agora acompanha o tema (antes ficava branco), legenda/tooltip temáticos e rótulos do eixo sem sobreposição (rotação automática, truncamento e rótulos alternados).
- **Energia automática por tempo ligado:** o app mede as horas em que cada impressora esteve ligada e imprimindo e calcula kWh e R$ (potência de impressão + consumo em espera × tarifa). Painel em *Custos e Produção*. É estimativa por potência média, sem medidor.
- **Projetos e Orçamentos (novo):** reproduz a planilha *Arara CARREFOUR* — placas, tempo (início em velocidade padrão + restante acelerado), N impressoras, filamento com reserva, custo, energia, margem, preço por peça, andamento por lote e prazo. **Exporta o resumo gráfico em PNG** (ou copia para a área de transferência), por padrão sem custos internos nem margem, em tema claro ou escuro.
- **Saúde dos componentes (Manutenção):** por impressora — durabilidade do cortador (cortes estimados por trabalho), lubrificação dos eixos X, Y e Z e limpezas regulares, cada um com % de saúde, botões **Agendar** e **Realizada** e intervalos editáveis. Os intervalos padrão são estimativas e não valores oficiais da Bambu Lab.
- **Nova logo** aplicada ao ícone do executável, janela, bandeja, splash e interface.

---

## Principais Recursos Implementados

- **Interface Desktop Nativa (sem navegador ou localhost):** janela frameless com barra superior personalizada, redimensionamento, maximização, atalhos de teclado (`Ctrl+K`, `Ctrl+S`, `Ctrl+1..8`) e identidade visual discreta com o símbolo da águia.
- **8 Temas + Seletor HEX Visual:** `Dark Premium`, `OLED Black`, `Light`, `Graphite`, `Industrial Green`, `Midnight Blue`, `Purple Neon` e `Custom Theme` com seletor HSV + HEX em tempo real, paletas salvas e personalização individual de cada cor da interface.
- **Dashboard Modular + Gráficos Interativos (LiveCharts2):** 8 indicadores superiores configuráveis, cartões individuais de impressoras com barra de progresso, temperaturas e status, gráficos circulares, de linha e de barras com tooltips e atualização incremental de baixo consumo.
- **Modo Parede (Wall Mode):** janela dedicada em tela cheia para segundo monitor (`Modo Parede` no topo ou na bandeja).
- **Painel Individual por Impressora:** curva térmica ao vivo, slots do AMS Lite (quando reportados pela telemetria), linha do tempo de eventos, histórico próprio e configurações independentes.
- **Estoque de Filamentos + Assistente de Troca de Cor:** cartões com amostra visual da cor real, filtros, baixa manual, avisos de estoque baixo/fim de rolo e assistente que compara cor/material desejado com rolos disponíveis e slots AMS.
- **Custos e Produção:** cálculo automático de filamento, energia elétrica (`R$/kWh` e Watts) e custo operacional por hora, diferenciando valores **Estimados** de **Medidos**.
- **Histórico, Calendário de Produção e Exportação:** filtros combinados, calendário mensal interativo e exportação direta para **CSV**, **Excel (`.xlsx`)** e **PDF**.
- **Manutenção Preventiva:** tarefas com intervalos configuráveis em dias e horas de impressão, sem valores fixos presumidos.
- **Central de Alertas e Notificações Nativas:** deduplicação com cooldown configurável e notificações na bandeja do Windows.
- **Conexão LAN Bambu Lab A1 (Somente Leitura):** cliente modular MQTT sobre TLS (porta `8883`, tópico `device/{serial}/report`) sem envio de comandos de movimentação, aquecimento, início ou cancelamento. Código de acesso protegido por **DPAPI do Windows** (`ProtectedData`) e ocultado nos logs.
- **Banco de Dados SQLite:** persistência local em `%LOCALAPPDATA%\BambuMonitor\bambumonitor.db` com migrações versionadas, importação automática de `settings.json` legado, backup e restauração.
- **Integração com Windows:** bandeja do sistema com ícone da águia, minimizar para bandeja ao fechar, inicialização automática com Windows configurável e reversível (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`).
- **Modo Demonstração Isolado:** dados fictícios claramente identificados como `DEMO`, com botões para restaurar ou remover sem afetar impressoras reais.

---


## Atualização automática pelo GitHub Releases (v2.6.1)

O aplicativo verifica a release mais recente do GitHub na inicialização. Quando encontra uma versão superior, baixa somente o executável Windows x64, valida o SHA-256 publicado pela API de Releases e prepara a instalação auxiliar. A instalação só começa depois que o aplicativo encerra. Se houver impressão em andamento, preparando ou pausada, a atualização é adiada para a próxima inicialização.

### Configuração obrigatória do repositório

1. Crie um repositório GitHub para o projeto e envie a pasta do projeto mantendo `.github/workflows/release.yml`.
2. Edite `Update/UpdateConfig.json` e informe o proprietário e o nome exato do repositório em `GitHubOwner` e `GitHubRepository`. Esses valores são publicados junto com o executável.
3. Publique uma versão criando e enviando uma tag, por exemplo `v2.6.5`. O GitHub Actions compila o app em Windows x64, gera `EXPOMIX_BAMBUvX.Y.Z.exe` e anexa à Release.
4. O asset precisa aparecer na Release como arquivo `.exe` único. O atualizador exige que o GitHub forneça o digest `sha256:` do asset; se o digest estiver ausente ou não conferir, o pacote é recusado.

### Dados, backup e recuperação

- Banco SQLite, configurações e backups existentes permanecem em `%LOCALAPPDATA%\BambuMonitor`, fora da pasta do executável e não são substituídos pela atualização.
- Antes de copiar a nova versão, o auxiliar faz uma cópia integral da pasta atual do aplicativo em `%LOCALAPPDATA%\BambuMonitor\update-backups`.
- Se a cópia/validação falhar, o auxiliar restaura a cópia anterior e tenta iniciar a versão anterior. O log fica em `update-backups\updater.log`.
- O executável é validado por SHA-256 e pela assinatura PE antes de ser instalado.
- O download só é aceito via HTTPS e após comparação SHA-256 com o digest da release.

**Importante:** a distribuição é somente o arquivo `EXPOMIX_BAMBUvX.Y.Z.exe` correspondente à versão publicada. O `UpdateConfig.json` e o script auxiliar são incorporados ao executável durante a compilação; não é necessário distribuir a pasta `Update`. Configure o repositório no `UpdateConfig.json` antes de compilar.

## Como Compilar e Gerar o Executável (`win-x64` Self-Contained)

1. Extraia o projeto para uma pasta comum (ex.: `C:\BambuMonitor`).
2. Na primeira compilação, garanta acesso à internet para download de pacotes NuGet (e do SDK .NET 10, caso ainda não esteja em `.dotnet-sdk`).
3. Dê dois cliques em **`BUILD.bat`**.
4. O script verifica o SDK .NET 10, valida conectividade com `api.nuget.org`, executa `dotnet restore` e `dotnet publish` (`self-contained`, arquivo único `win-x64`), grava o log completo em **`build-log.txt`** e gera:
   - **`publish\BambuMonitor.exe`** (não requer instalação prévia de .NET, Python ou Node.js no computador de destino).

Em caso de falha, a janela permanece aberta exibindo o erro completo e os detalhes ficam registrados em `build-log.txt`.

---

## Como Parear Suas Impressoras Bambu Lab A1 Reais

1. Ative o **LAN Only Mode** na impressora Bambu Lab A1 e anote o **IP**, **Número de Série** e **Código de Acesso LAN**.
2. No EXPOMIX BAMBU, acesse **Configurações → Conexões e Pareamento**.
3. Preencha os dados e clique em **Testar Conexão LAN** para validar o handshake TLS/MQTT na porta `8883`.
4. Clique em **Salvar e Conectar**. O código de acesso é criptografado via DPAPI do Windows antes de ser gravado no SQLite.
5. Para remover os dados de teste quando desejar, vá em **Configurações → Configurações Gerais → Remover Todos Dados DEMO**.
