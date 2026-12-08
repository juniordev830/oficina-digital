# Retirar proposta de orçamento antes da decisão

- `OrcamentosService.Retirar(id, hoje, motivo, agora)` encerra uma proposta enviada ainda válida, incluindo o último dia de validade. O motivo é obrigatório, com até 500 caracteres.
- Registra `Retirado` com motivo no histórico, sem editar itens, tributos, data ou registros anteriores. Não confunde a retirada pelo emissor com a recusa do cliente.
- Uma retirada permite criar outra proposta para a mesma ordem; a retirada por si só não permite iniciar o serviço sem aprovação. Não aceita retirada de rascunho, aprovado, recusado, expirado ou já retirado. Para proposta vencida use a operação de expiração já existente.
- Os estados anteriores mantêm seus valores e seus fluxos. Toda a operação é em memória.
