# Controle de build e publicação - EXPOMIX BAMBU

## Uso rápido

Execute `EXPOMIX-CONTROLE.bat` na raiz do projeto.

- **Build local:** escolhe a versão e gera `EXPOMIX_BAMBUvX.Y.Z.exe`.
- **Publicar:** escolhe a versão, informa título e changelog, compila e cria a GitHub Release.
- **Reupload:** recompila e substitui uma release/tag existente. Exige digitar `EXCLUIR vX.Y.Z` para confirmar.

## Requisitos no computador de publicação

- Windows 10/11
- .NET SDK 10
- GitHub CLI (`gh`) instalado
- Login feito com `gh auth login`
- Permissão de escrita no repositório `pedropagode/expomix-monitor`

## Convenções

Informe versões `MAJOR.MINOR.PATCH` (ex.: `2.6.5`). A tag é gerada como `v2.6.5`.
As notas da release são solicitadas em várias linhas; uma linha vazia encerra a entrada.
O pacote publicado usa o nome versionado `EXPOMIX_BAMBUvX.Y.Z.exe`, calculado a partir da tag da release e esperado pelo atualizador dentro do EXE.

## Reupload

O reupload remove a release e a tag remota existentes usando o GitHub CLI e recria a release com o EXE único recém-compilado. Essa ação substitui o histórico/asset da tag indicada; só prossiga se realmente deseja republicar aquele número de versão.

## Atualização automática no aplicativo

Na inicialização, o `UpdateService` consulta a API `/releases/latest`, compara a versão de assembly instalada com `tag_name` (normalizado para três componentes) e só baixa quando a versão publicada é maior. O asset precisa ter digest SHA-256 fornecido pelo GitHub; sem digest válido a instalação é recusada. O EXE é baixado diretamente para staging e o atualizador auxiliar cria backup antes de substituir o executável.

Os dados do usuário devem permanecer em `%LOCALAPPDATA%\\BambuMonitor`, fora da pasta de instalação.

## Observação de segurança

O GitHub CLI usa as credenciais locais do seu Windows. Nunca coloque token pessoal dentro do EXE, `.bat`, script ou repositório.
