# Corrigir um item sem recriá-lo

A oficina pode corrigir um item de orçamento antes do envio sem perder o
identificador usado no histórico e sem mudar sua posição na lista.

## Critérios de aceitação

- `OrcamentosService.AlterarItem` usa as regras existentes de tipo, descrição,
  quantidade e preço. Mantém o ID do item e o total usa os novos valores.
- Uma alteração válida registra exatamente um evento com o ID do item; uma
  repetição com os mesmos dados normalizados não registra outro evento.
- Itens ausentes, dados inválidos e orçamentos fora do rascunho são rejeitados
  sem modificar o orçamento. Retratos anteriores permanecem imutáveis.
- A alteração não envia orçamento nem muda seu fluxo de aprovação.
