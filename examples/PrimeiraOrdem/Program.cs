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
gestao.Avancar(ordem.Id, StatusOrdem.Entregue);
Console.Write(gestao.ExportarCsv(StatusOrdem.Entregue));
