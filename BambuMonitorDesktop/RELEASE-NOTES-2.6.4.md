# EXPOMIX BAMBU v2.6.4 — recuperação e atualização incremental

Base: EXPOMIX BAMBU v2.6.3 (arquivo enviado pelo usuário).

## Alterações
- A descoberta FTPS aceita explicitamente `.gcode.3mf` e `.3mf` em `/`, `/cache` e `/model`.
- A extensão não é tratada como prova de que o arquivo está fatiado: o ZIP precisa conter `Metadata/plate_N.gcode`.
- A análise do pacote procura especificamente `Metadata/plate_N.gcode`.
- Ao usar **Abrir no Bambu Studio** no histórico, o app reutiliza a cópia local válida ou baixa novamente o projeto via FTPS, salva em `%LOCALAPPDATA%\\EXPOMIX BAMBU\\Jobs\\<PrinterId>` e abre a cópia local.
- O gráfico térmico no detalhe da impressora mantém as séries e acrescenta apenas pontos novos, com janela deslizante de 120 pontos.
- Logs incluem nível DEBUG/AUDIT, fuso horário, PID/TID e detalhes de exceção (tipo, HRESULT e stack trace); rotação de até 10 arquivos de 4 MB.
- Versão do projeto atualizada para 2.6.4.

## Validação
A inspeção estática foi realizada. A compilação .NET/WPF não pôde ser executada neste ambiente, pois o SDK `dotnet` não está instalado. Compile no Windows 11 com o SDK .NET 10 instalado antes de publicar.
