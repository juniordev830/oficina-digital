using OficinaDigital;

var gestao = new GestaoOficina();
var cliente = gestao.Cadastro.CadastrarCliente("Cliente Exemplo", "exemplo@dominio.com");
var equipamento = gestao.Cadastro.CadastrarEquipamento(
    cliente.Id, "Notebook", "Marca Exemplo", "Modelo X", "SN-0001");
var ordem = gestao.Abrir(cliente.Id, equipamento.Id, "Substituir bateria");

var hoje = new DateOnly(2026, 6, 1);
var orcamento = gestao.CriarOrcamento(ordem.Id, hoje.AddDays(7), hoje);
gestao.Orcamentos.AdicionarItem(orcamento.Id, TipoItem.Peca, "Bateria", 1, 180m);
gestao.Orcamentos.AdicionarItem(orcamento.Id, TipoItem.MaoDeObra, "Instalação", 1, 70m);
gestao.Orcamentos.Enviar(orcamento.Id, hoje);
gestao.Orcamentos.Decidir(orcamento.Id, true, hoje);
gestao.Avancar(ordem.Id, StatusOrdem.EmExecucao);
gestao.Avancar(ordem.Id, StatusOrdem.Pronta);
// A ordem pronta ainda compõe a carga de trabalho, sem expor o cliente.
var referencia = DateTimeOffset.UtcNow;
var carga = gestao.PlanejarCarga(referencia, referencia.AddDays(7));
if (carga.Single(p => p.Prioridade == PrioridadeOrdem.Normal).Total != 1)
    throw new InvalidOperationException("Carga operacional inesperada.");
gestao.Avancar(ordem.Id, StatusOrdem.Entregue);
var encerramentos = gestao.ResumoEncerramentos(referencia, DateTimeOffset.UtcNow);
if (encerramentos != new EncerramentosOficina(1, 1, 0, 0, 0, 1))
    throw new InvalidOperationException("Resumo de encerramentos inesperado.");
var tempoEntrega = gestao.ResumoTempoEntrega(referencia, DateTimeOffset.UtcNow);
if (tempoEntrega.Total != 1 || tempoEntrega.Menor is null ||
    tempoEntrega.Menor != tempoEntrega.Maior || tempoEntrega.Menor != tempoEntrega.Media)
    throw new InvalidOperationException("Tempo de entrega inesperado.");
Console.Write(gestao.ExportarCsv(StatusOrdem.Entregue));
