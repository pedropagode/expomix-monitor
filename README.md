# EXPOMIX BAMBU — Auto Update (v2.6.1)

Projeto WPF/.NET 10 com verificação de atualizações pelo GitHub Releases.

## Repositório configurado

`https://github.com/pedropagode/expomix-monitor`

O arquivo `BambuMonitorDesktop/Update/UpdateConfig.json` já aponta para `pedropagode/expomix-monitor`.

## Publicar no GitHub pela primeira vez

1. Extraia este pacote.
2. Envie **todo o conteúdo desta pasta** para a raiz do repositório `expomix-monitor` (a pasta `.github` precisa ficar na raiz, ao lado de `BambuMonitorDesktop`).
3. No GitHub, abra **Actions** e habilite workflows, se solicitado.
4. Crie e envie uma tag `v2.6.1` para disparar a compilação e publicação automática.
5. Aguarde o workflow `Build and publish EXPOMIX BAMBU` concluir e confirme que a Release contém `EXPOMIX-BAMBU-win-x64.exe`.

Depois disso, o aplicativo consulta `/releases/latest` ao iniciar. Para lançar uma nova versão, altere `<Version>` em `BambuMonitorDesktop/BambuMonitor.csproj`, atualize a versão do User-Agent se desejar, envie as alterações e crie uma tag `vX.Y.Z` correspondente. O controle local compila em Windows e publica somente `EXPOMIX-BAMBU-win-x64.exe` na Release; configuração e instalador auxiliar do atualizador ficam incorporados ao executável.

## Dados e segurança

O banco e os dados de usuário ficam em `%LOCALAPPDATA%\BambuMonitor`, fora da pasta do executável. O atualizador baixa por HTTPS, exige o digest SHA-256 do EXE, valida o arquivo, prepara a troca em staging, cria backup da pasta do aplicativo e tenta rollback se a instalação falhar. Não publique dados pessoais, banco de dados, tokens ou segredos no repositório.

## Requisitos de publicação

- Repositório público ou releases acessíveis sem autenticação para os clientes.
- GitHub Actions habilitado com permissão de escrita em Contents (o workflow declara `contents: write`).
- Releases devem usar tags semânticas no formato `vMAJOR.MINOR.PATCH`.


## Build e publicação de versões

Execute `EXPOMIX-CONTROLE.bat` na raiz. Consulte `README-CONTROLE-RELEASES.md` para requisitos, publicação e reupload.
