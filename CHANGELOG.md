# Histórico de versões

## Próxima revisão

- Relatório agregado do tempo decorrido de entregas, com janela inclusiva, média em ticks e ausência de detalhes individuais.

- Resumo de encerramentos por período, com entregas no prazo, atrasadas e sem prazo, e cancelamentos separados.

- Distribuição local: ZIP temporário validado, publicação exclusiva por hardlink e recusa de alterações durante montagem.

- Planejamento operacional agregado por prioridade, com prazos antes, dentro ou após
  a janela inclusiva e contagem independente de falta de prazo ou técnico.

- Busca de ordens por equipamento rejeita termos sem conteúdo visível ou
  UTF-16 malformado, mantendo a pesquisa parcial e as ordens encerradas.

- O pacote fonte limita cada membro a 2 MiB e recusa alterações detectáveis
  antes, durante ou ao final da coleta, preservando as fontes e sem iniciar
  um ZIP misto. Regressões com fixtures fictícias validam os limites.

- CSV neutraliza controles de terminal antes da proteção de fórmulas, sem modificar dados originais. Tabulação e CR/LF mantêm o escape existente.

- Resumo operacional opcional devolve somente contagens de ordens, sem valores nem registros individuais; o resumo completo mantém sua API.

- CSV neutraliza controles de direção Unicode e separadores de linha/parágrafo antes da proteção de fórmulas, sem alterar os registros.

- CSV operacional opcional por estado, com ID, estado, prioridade e datas,
  sem nomes ou detalhes de cadastro; o CSV completo continua compatível.

- Ordens canceladas ou entregues não permitem edição, envio ou decisão de orçamento integrado; retirada e expiração continuam possíveis conforme as regras de validade.

- Buscas explícitas inválidas por clientes e equipamentos geram erro; omitir
  a busca ou usar `null` mantém a listagem sem filtro textual.

- Um filtro de técnico informado mas vazio/inválido em `GestaoOficina.Buscar`
  gera erro sem ampliar a consulta; `null` continua significando sem filtro.
- O pacote fonte é criado exclusivamente com permissões privadas em POSIX
  e recusa links físicos nos arquivos incluídos.

## 0.1.1

- O cadastro integrado protege equipamentos referenciados por ordens, abertas
  ou encerradas, inclusive quando uma exclusão disputa a abertura de uma ordem.
- A criação de orçamento pelo serviço público da gestão valida o vínculo com
  ordem existente e não encerrada; a API de serviços isolados é preservada.
- Relatórios CSV neutralizam também marcadores de fórmula após BOM e variantes
  de largura inteira.
- Inclui validação em CI do pacote fonte versionado e reproduzível.

## 0.1.0

- Biblioteca local de cadastro, ordens, acompanhamento de prazos, orçamentos e
  relatórios, sem persistência ou serviço de rede.
