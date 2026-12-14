# EXPOMIX BAMBU v2.6.5

## Correções e melhorias

- FTPS: canal de controle UTF-8, negociação `OPTS UTF8 ON`, limpeza de nomes listados e logs do caminho remoto exato para `RETR`, incluindo nomes acentuados.
- Manutenção: recalcula e persiste os cortes assim que uma análise G-code é registrada; novas instalações consideram o histórico já existente ao criar o contador do cortador.
- Versão: o indicador da janela principal agora é obtido dinamicamente da versão do assembly.
- Combos de impressora/projeto: `ToString()` retorna o nome amigável como fallback, evitando exibir `BambuMonitor.Models.*`.
- Custos: removido o custo operacional dos cálculos e da interface; os totais passam a considerar filamento e energia.
- Energia: identificação da tarifa para SBC / Enel Distribuição São Paulo; o valor por kWh permanece editável para corresponder à fatura real.
- PDF: registra o provedor de codificação Windows-1252 antes de calcular comprimentos dos streams; exportação agora trata exceções e informa falhas sem derrubar a tela.
- Logs: janela ampliada, melhor espaçamento, tipografia monoespaçada legível e quebra de linha.

## Validação

- XML de todos os XAML e do projeto `.csproj` validado.
- Compilação .NET não executada neste ambiente porque o SDK `dotnet` não está instalado.
- Recomenda-se executar `BUILD.bat` no Windows 11 antes de substituir a versão de produção.
