# Escopo funcional — EXPOMIX BAMBU Desktop

## Manter no produto
- Estado da impressora: online, offline, imprimindo, pausada, ociosa, preparando e falha.
- Progresso, trabalho atual, tempo restante, temperaturas do bico/mesa.
- AMS Lite: slots, material, cor, bandeja ativa (somente quando a telemetria realmente fornecer esses campos).
- Alertas configuráveis por impressora: desconexão, falha, pausa longa e filamento baixo.
- Histórico de trabalhos e consumo/custo apenas quando a origem e a confiabilidade da medição forem identificadas.
- Cadastro individual de impressora: apelido, IP, serial, tipo de conexão, custo padrão de filamento, limites de alertas e preferências.
- Estoque global: material, cor, HEX, fabricante, peso disponível, quantidade de rolos, preço/kg e observações.
- Sugestão de troca rápida: filtrar estoque por material/cor e indicar rolo disponível; comparar com slots AMS livres/compatíveis quando a telemetria permitir.
- Aparência do aplicativo: tema claro/escuro, cor de destaque, atualização e notificações.

## Retirar da primeira versão
- Contador de lâmina/cortador e estimativas de corte.
- Plano complexo de manutenção preventiva.
- Auditoria detalhada e estatísticas de produção que não ajudem na operação imediata.
- Cloud não oficial sem validação e sem autenticação documentada.

## Arquitetura desejada
- C#/.NET 10 WPF, Windows 10/11 x64.
- Aplicação desktop nativa; sem browser, localhost, serviço web ou janela de console.
- Camada de conectores separada da interface; leitura LAN MQTT/TLS apenas, sem publicar comandos.
- Persistência local SQLite na versão operacional; migrações e backup.
- Executável self-contained win-x64, ícone eagle.ico, dados fora da pasta do executável.
- Credenciais protegidas por DPAPI do Windows.
- Cada impressora abre um dashboard individual; tela geral agrega apenas indicadores úteis.
- Modo demonstração explicitamente identificado, com opção de apagar os dados de teste.
