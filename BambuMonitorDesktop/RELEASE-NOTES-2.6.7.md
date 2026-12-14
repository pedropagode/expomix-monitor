# EXPOMIX BAMBU v2.6.7

## Correções e melhorias
- A leitura de consumo em gramas do G-code/3MF preserva o valor extraído do cabeçalho quando o `slice_info.config` não possui o atributo `used_g`; o resumo dos arquivos analisados agora também exibe o consumo.
- O detalhe de cada impressão no histórico prioriza o consumo medido pelo G-code quando disponível.
- A importação manual de G-code/3MF associa o arquivo à impressora selecionada em Manutenção.
- O percurso X/Y/Z dos trabalhos concluídos é sincronizado mesmo quando já existem observações no histórico; tokens persistentes evitam somar o mesmo trabalho novamente após reiniciar o aplicativo.
- A lubrificação dos eixos X/Y/Z ignora dias e horas e utiliza somente o percurso acumulado. A edição dos itens de lubrificação mostra apenas o limite em metros.
- A janela maximizada respeita a área útil do monitor ativo (incluindo a área reservada à barra de tarefas), corrigindo o corte inferior em configurações com janela sem bordas.
- Nomes dos temas predefinidos e do tema personalizado foram localizados para português.

## Validação
- Alterações aplicadas ao código-fonte do pacote v2.6.6-buildfix2.
- Não foi possível executar `dotnet build` neste ambiente: o SDK .NET não está instalado. A compilação final deve ser validada no Windows com .NET 10 SDK.
