# EXPOMIX BAMBU v2.6.8

## Correções e melhorias
- Reconstrução do percurso X/Y/Z a partir de todas as impressões concluídas carregadas do histórico e de seus G-codes associados; cada registro é somado uma única vez por ID de impressão, sem multiplicar um único trabalho por contadores antigos.
- Histórico completo deixa de carregar somente as 500 impressões mais recentes. A leitura padrão agora inclui todos os registros persistidos; o limite continua disponível quando uma chamada solicitar paginação.
- Novo comando **Recalcular histórico** em Manutenção para reconstruir manualmente os totais por impressora usando os arquivos G-code já analisados.
- Limites iniciais de percurso para a Bambu Lab A1: X 10.000 m, Y 10.000 m e Z 5.000 m. São referências heurísticas configuráveis do EXPOMIX, não limites oficiais da Bambu Lab. Os eixos não consideram dias nem horas.
- O peso do G-code/3MF agora atualiza o campo de gramas no registro normal do histórico, recalcula o custo do filamento e atualiza os totais e gráficos da tela Custos.
- Parser de peso aceita decimais com ponto ou vírgula em metadados e comentários.
- Central de atividades redesenhada com níveis coloridos, pesquisa, filtro por severidade e cópia dos registros filtrados.
- Novas paletas: Sakura, Ártico e Cobre; preservado o valor numérico anterior do tema personalizado para compatibilidade com configurações existentes.
- Reforço de atualização do layout WPF após maximizar/restaurar e redimensionar a janela.

## Limitações e validação
- O percurso é calculado pelos deslocamentos absolutos de G0/G1 em X/Y/Z nos G-codes disponíveis. Homing, arcos G2/G3 e impressões sem G-code associado não podem ser contabilizados com precisão.
- Quando um mesmo nome de trabalho foi usado para modelos diferentes, o histórico só pode usar o arquivo analisado que melhor corresponde ao nome e à impressora; para precisão por impressão, importe cada arquivo correspondente e mantenha nomes identificáveis.
- A Bambu Lab publica orientações de manutenção por periodicidade, não um limite oficial em metros para cada eixo. Os valores de 10.000/10.000/5.000 m são pontos de partida configuráveis, não especificações do fabricante.
- XAML validado como XML. Não foi possível executar `dotnet build` neste ambiente porque o SDK .NET não está instalado; compile no Windows com .NET 10 SDK antes de publicar.
