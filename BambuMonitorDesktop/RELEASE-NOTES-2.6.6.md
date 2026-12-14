# EXPOMIX BAMBU v2.6.6

## Alterações desta preparação
- Desativada a criação automática e a execução do modo DEMO.
- Removidos da interface os controles de ativação/restauração de dados DEMO.
- Removido o botão redundante "+ Nova Real" da aba de conexões.
- Ícone de Manutenção atualizado para uma chave de fenda.
- Janela principal abre centralizada e em primeiro plano (exceto quando iniciada explicitamente na bandeja).
- Modo Parede passa a exibir uma tabela com as oito impressões mais recentes.
- Custos e Produção recebeu simulador individual com importação de `.3mf`/`.gcode` e cálculo de filamento + energia.
- Detalhamento por impressora passou a usar colunas proporcionais e rolagem vertical.
- Histórico concluído passa a priorizar o peso de filamento extraído dos metadados do G-code/3MF.
- Análise de G-code posterior à impressão atualiza o consumo medido e os custos no histórico.
- G-codes analisados depois do término também sincronizam os percursos X/Y/Z com a manutenção.

## Validação
- Código-fonte atualizado a partir do pacote fornecido.
- Validação de compilação WPF/Windows pendente: o ambiente de edição não dispõe de SDK .NET/MSBuild executável para `net10.0-windows`.
