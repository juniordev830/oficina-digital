using OficinaDigital;

var executados = 0;
var falhas = new List<string>();

void Testar(string nome, Action teste)
{
    try
    {
        teste();
        executados++;
        Console.WriteLine($"OK {nome}");
    }
    catch (Exception ex)
    {
        falhas.Add($"{nome}: {ex.GetType().Name}: {ex.Message}");
        Console.Error.WriteLine($"FALHOU {nome}: {ex}");
    }
}

void Igual<T>(T esperado, T atual)
{
    if (!EqualityComparer<T>.Default.Equals(esperado, atual))
        throw new Exception($"Esperado {esperado}; recebido {atual}.");
}

void Verdadeiro(bool valor)
{
    if (!valor) throw new Exception("Condição deveria ser verdadeira.");
}

void Contem(string texto, string trecho)
{
    if (!texto.Contains(trecho, StringComparison.Ordinal))
        throw new Exception($"Texto não contém '{trecho}'.");
}

void Lanca<T>(Action acao) where T : Exception
{
    try { acao(); }
    catch (T) { return; }
    throw new Exception($"Esperada exceção {typeof(T).Name}.");
}

void SomenteLeitura<T>(IReadOnlyList<T> valores)
{
    Verdadeiro(valores is not T[]);
    Verdadeiro(valores is not IList<T> lista || lista.IsReadOnly);
}

var hoje = new DateOnly(2026, 11, 8);
var agora = new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);

Testar("orçamento rejeita movimentos retroativos sem consumir ID de item", () =>
{
    var service = new OrcamentosService();
    var rascunho = service.Criar(1, hoje, hoje, agora);
    Lanca<ArgumentException>(() => service.AdicionarItem(rascunho.Id, TipoItem.Peca,
        "Peça fictícia", 1m, 10m, agora.AddSeconds(-1)));
    Igual(rascunho, service.Obter(rascunho.Id));

    var comItem = service.AdicionarItem(rascunho.Id, TipoItem.Peca,
        "Peça fictícia", 1m, 10m, agora.AddMinutes(1));
    Igual(1, comItem.Itens.Single().Id);
    Lanca<ArgumentException>(() => service.Enviar(rascunho.Id, hoje, agora));
    Igual(comItem, service.Obter(rascunho.Id));

    var enviada = service.Enviar(rascunho.Id, hoje,
        agora.AddMinutes(1).ToOffset(TimeSpan.FromHours(-3)));
    Igual(EstadoOrcamento.Enviado, enviada.Estado);
    Igual(comItem.Historico[^1].Quando, enviada.Historico[^1].Quando);
});

Testar("movimentos não podem anteceder o histórico nem alterar uma ordem rejeitada", () =>
{
    var g = new GestaoOficina();
    var cliente = g.Cadastro.CadastrarCliente("Cliente Fictício", "cliente@example.test");
    var equipamento = g.Cadastro.CadastrarEquipamento(cliente.Id, "PC", "Marca", "Modelo");
    var ordem = g.Abrir(cliente.Id, equipamento.Id, "Serviço fictício", agora: agora);
    var aberta = g.ObterRegistro(ordem.Id);
    Lanca<ArgumentException>(() => g.Anotar(ordem.Id, "Técnico", "Nota", agora.AddSeconds(-1)));
    Igual(aberta, g.ObterRegistro(ordem.Id));

    var instante = agora.AddMinutes(10);
    var comTecnico = g.AtribuirTecnico(ordem.Id, "Técnico", instante);
    Lanca<ArgumentException>(() => g.RemoverTecnico(ordem.Id, instante.AddTicks(-1)));
    Lanca<ArgumentException>(() => g.Avancar(ordem.Id, StatusOrdem.EmExecucao, instante.AddTicks(-1)));
    Igual(comTecnico, g.ObterRegistro(ordem.Id));
    Igual(StatusOrdem.Aberta, g.ObterOrdem(ordem.Id).Status);

    Igual(StatusOrdem.EmExecucao,
        g.Avancar(ordem.Id, StatusOrdem.EmExecucao, instante.ToOffset(TimeSpan.FromHours(-3))).Status);
    Igual(instante, g.ObterRegistro(ordem.Id).Historico.Last().Quando);
});

Testar("consultas de clientes, equipamentos, ordens e propostas retornam retratos somente leitura", () =>
{
    var g = new GestaoOficina();
    var cliente = g.Cadastro.CadastrarCliente("Cliente Fictício", "cliente@example.test");
    var equipamento = g.Cadastro.CadastrarEquipamento(
        cliente.Id, "PC", "Marca", "Modelo A", garantiaAte: hoje);
    var ordem = g.Abrir(cliente.Id, equipamento.Id, "Serviço fictício", agora: agora);
    g.DefinirPrazo(ordem.Id, agora.AddDays(1), agora);
    var proposta = g.CriarOrcamento(ordem.Id, hoje.AddDays(2), hoje, agora);

    var clientes = g.Cadastro.ListarClientes("fictício");
    var equipamentos = g.Cadastro.ListarEquipamentos(cliente.Id);
    var garantias = g.Cadastro.GarantiasVencendo(hoje, 0);
    var ordens = g.Buscar(clienteId: cliente.Id, status: StatusOrdem.Aberta);
    var atrasadas = g.Atrasadas(agora.AddDays(2));
    var propostas = g.Orcamentos.Listar(ordemId: ordem.Id, estado: EstadoOrcamento.Rascunho);

    SomenteLeitura(clientes);
    SomenteLeitura(equipamentos);
    SomenteLeitura(garantias);
    SomenteLeitura(ordens);
    SomenteLeitura(atrasadas);
    SomenteLeitura(propostas);

    Igual(cliente, clientes.Single());
    Igual(equipamento, equipamentos.Single());
    Igual(equipamento, garantias.Single());
    Igual(ordem, ordens.Single());
    Igual(ordem, atrasadas.Single());
    Igual(proposta, propostas.Single());

    g.Orcamentos.AdicionarItem(proposta.Id, TipoItem.Peca, "Peça", 1, 10m, agora);
    g.Orcamentos.Enviar(proposta.Id, hoje, agora);
    Igual(1, propostas.Count);
    Igual(EstadoOrcamento.Rascunho, propostas[0].Estado);
    Igual(0, propostas[0].Itens.Count);
    var novosRascunhos = g.Orcamentos.Listar(estado: EstadoOrcamento.Rascunho);
    SomenteLeitura(novosRascunhos);
    Igual(0, novosRascunhos.Count);
});

Testar("retira proposta enviada, preserva revisão e permite nova decisão", () =>
{
    var gestao = new GestaoOficina();
    var cliente = gestao.Cadastro.CadastrarCliente("Cliente Fictício", "cliente@example.test");
    var equip = gestao.Cadastro.CadastrarEquipamento(cliente.Id, "Teste", "Marca", "Modelo");
    var ordem = gestao.Abrir(cliente.Id, equip.Id, "Serviço fictício");
    var proposta = gestao.CriarOrcamento(ordem.Id, hoje, hoje, agora);
    Lanca<InvalidOperationException>(() => gestao.Orcamentos.Retirar(proposta.Id, hoje, "É rascunho"));
    gestao.Orcamentos.AdicionarItem(proposta.Id, TipoItem.Peca, "Componente A", 2m, 40m, agora);
    var enviada = gestao.Orcamentos.Enviar(proposta.Id, hoje, agora);
    Lanca<ArgumentException>(() => gestao.Orcamentos.Retirar(enviada.Id, hoje, " ", agora));
    Lanca<ArgumentException>(() => gestao.Orcamentos.Retirar(enviada.Id, hoje, new string('x', 501), agora));
    Lanca<InvalidOperationException>(() => gestao.Orcamentos.Retirar(enviada.Id, hoje.AddDays(1), "Correção", agora));
    Igual(enviada, gestao.Orcamentos.Obter(enviada.Id));

    var retirada = gestao.Orcamentos.Retirar(enviada.Id, hoje, " Corrigir proposta ", agora);
    Igual(EstadoOrcamento.Retirado, retirada.Estado);
    Igual(enviada.Id, retirada.Id);
    Igual(enviada.Itens[0], retirada.Itens[0]);
    Igual(enviada.Calcular(), retirada.Calcular());
    Igual(enviada.ValidoAte, retirada.ValidoAte);
    Verdadeiro(enviada.Historico.SequenceEqual(retirada.Historico.SkipLast(1)));
    Igual("Retirado", retirada.Historico[^1].Acao);
    Igual("Corrigir proposta", retirada.Historico[^1].Observacao);
    Igual<DateTimeOffset>(agora, retirada.Historico[^1].Quando);
    Igual(EstadoOrcamento.Enviado, enviada.Estado);
    Lanca<InvalidOperationException>(() => gestao.Orcamentos.Retirar(retirada.Id, hoje, "Repetição"));
    Lanca<InvalidOperationException>(() => gestao.Orcamentos.Decidir(retirada.Id, true, hoje));
    Lanca<InvalidOperationException>(() => gestao.Avancar(ordem.Id, StatusOrdem.EmExecucao));

    var substituta = gestao.CriarOrcamento(ordem.Id, hoje.AddDays(2), hoje);
    Verdadeiro(substituta.Id != retirada.Id);
    gestao.Orcamentos.AdicionarItem(substituta.Id, TipoItem.Peca, "Componente B", 1m, 60m);
    gestao.Orcamentos.Enviar(substituta.Id, hoje);
    var recusada = gestao.Orcamentos.Decidir(substituta.Id, false, hoje);
    Igual(EstadoOrcamento.Recusado, recusada.Estado);
    Igual("Recusado", recusada.Historico[^1].Acao);
    Lanca<InvalidOperationException>(() => gestao.Orcamentos.Retirar(recusada.Id, hoje, "Já recusada"));
    Igual(recusada, gestao.Orcamentos.Obter(recusada.Id));
    Igual(retirada, gestao.Orcamentos.Obter(retirada.Id));

    var ultima = gestao.CriarOrcamento(ordem.Id, hoje.AddDays(3), hoje);
    gestao.Orcamentos.AdicionarItem(ultima.Id, TipoItem.Peca, "Componente C", 1m, 70m);
    gestao.Orcamentos.Enviar(ultima.Id, hoje);
    var aprovada = gestao.Orcamentos.Decidir(ultima.Id, true, hoje);
    Lanca<InvalidOperationException>(() => gestao.Orcamentos.Retirar(aprovada.Id, hoje, "Não retirar"));
    Igual(aprovada, gestao.Orcamentos.Obter(aprovada.Id));
    Igual(StatusOrdem.EmExecucao, gestao.Avancar(ordem.Id, StatusOrdem.EmExecucao).Status);
});

Testar("fluxo original preservado", () =>
{
    var s = new OficinaService();
    var o = s.AbrirOrdem("Ana", "Notebook", "Trocar tela");
    Igual(1, o.Id);
    Igual(StatusOrdem.Aberta, o.Status);
    Igual(StatusOrdem.EmExecucao, s.AtualizarStatus(o.Id, StatusOrdem.EmExecucao).Status);
    Igual(StatusOrdem.Pronta, s.AtualizarStatus(o.Id, StatusOrdem.Pronta).Status);
    Igual(StatusOrdem.Entregue, s.AtualizarStatus(o.Id, StatusOrdem.Entregue).Status);
    Lanca<InvalidOperationException>(() => s.AtualizarStatus(o.Id, StatusOrdem.Aberta));
});

Testar("índice preserva a ordem da lista e ignora IDs não cadastrados", () =>
{
    var service = new OficinaService();
    var primeira = service.AbrirOrdem("Ana", "Notebook", "Trocar tela");
    Lanca<ArgumentException>(() => service.AbrirOrdem("", "Notebook", "Erro"));
    var ultima = service.AbrirOrdem("Rui", "Desktop", "Trocar fonte");

    Igual(3, ultima.Id);
    service.AtualizarStatus(ultima.Id, StatusOrdem.EmExecucao);
    Lanca<KeyNotFoundException>(() => service.AtualizarStatus(2, StatusOrdem.EmExecucao));
    var lista = service.Listar();
    Igual(2, lista.Count);
    Igual(primeira, lista[0]);
    Igual(ultima.Id, lista[1].Id);
    Igual(StatusOrdem.EmExecucao, lista[1].Status);
});

Testar("a lista de ordens preserva o estado no momento da consulta", () =>
{
    var service = new OficinaService();
    var primeira = service.AbrirOrdem("Ana", "Notebook", "Trocar tela");
    var retrato = service.Listar();
    service.AtualizarStatus(primeira.Id, StatusOrdem.EmExecucao);
    service.AbrirOrdem("Rui", "Desktop", "Trocar fonte");
    SomenteLeitura(retrato);
    Igual(1, retrato.Count);
    Igual(StatusOrdem.Aberta, retrato[0].Status);
    Igual(2, service.Listar().Count);
});

Testar("aberturas simultâneas preservam IDs e índice das ordens", () =>
{
    var service = new OficinaService();
    Parallel.For(0, 200, i => service.AbrirOrdem($"Pessoa {i}", "Desktop", "Diagnóstico"));
    var lista = service.Listar();
    Igual(200, lista.Count);
    Igual(200, lista.Select(o => o.Id).Distinct().Count());
    Parallel.ForEach(lista, ordem =>
        Igual(ordem.Cliente, service.AtualizarStatus(ordem.Id, StatusOrdem.EmExecucao).Cliente));
    Verdadeiro(service.Listar().All(o => o.Status == StatusOrdem.EmExecucao));
});

Testar("consulta da gestão devolve a ordem atualizada pelo seu ID", () =>
{
    var gestao = new GestaoOficina();
    var cliente = gestao.Cadastro.CadastrarCliente("Exemplo", "exemplo@example.com");
    var equipamento = gestao.Cadastro.CadastrarEquipamento(
        cliente.Id, "Desktop", "Marca", "Modelo", "OF-INDEX-1");
    var primeira = gestao.Abrir(cliente.Id, equipamento.Id, "Trocar fonte");
    var outra = gestao.Abrir(cliente.Id, equipamento.Id, "Trocar cabo");
    var atualizada = gestao.Avancar(outra.Id, StatusOrdem.EmExecucao);

    Igual(primeira, gestao.ObterOrdem(primeira.Id));
    Igual(atualizada, gestao.ObterOrdem(outra.Id));
    Lanca<KeyNotFoundException>(() => gestao.ObterOrdem(0));
});

Testar("ordem original rejeita campos vazios", () =>
{
    Lanca<ArgumentException>(() => OrdemServico.Abrir(1, "", "PC", "Problema"));
    Lanca<ArgumentException>(() => OrdemServico.Abrir(1, "Ana", "", "Problema"));
    Lanca<ArgumentException>(() => OrdemServico.Abrir(1, "Ana", "PC", ""));
    Lanca<ArgumentOutOfRangeException>(() => OrdemServico.Abrir(0, "Ana", "PC", "Erro"));
});

Testar("texto obrigatório invisível ou UTF-16 inválido não altera cadastro ou histórico", () =>
{
    var g = new GestaoOficina();
    var c = g.Cadastro.CadastrarCliente("Pessoa fictícia", "pessoa@example.test");
    var e = g.Cadastro.CadastrarEquipamento(c.Id, "Tipo", "Marca", "Modelo 👩‍🔧");
    var o = g.Abrir(c.Id, e.Id, "Descrição fictícia", agora: agora);
    var antes = g.ObterRegistro(o.Id);
    var proposta = g.CriarOrcamento(o.Id, hoje, hoje, agora);
    foreach (var invalido in new[] { "\u200B\u2060", "\u0001\u007F", "\u0301", "Nome\uD800" })
    {
        Lanca<ArgumentException>(() => g.Cadastro.CadastrarCliente(invalido, "outro@example.test"));
        Lanca<ArgumentException>(() => g.Cadastro.AtualizarCliente(c.Id, invalido, c.Email));
        Lanca<ArgumentException>(() => g.AtribuirTecnico(o.Id, invalido, agora));
        Lanca<ArgumentException>(() => g.Anotar(o.Id, invalido, "Nota fictícia", agora));
        Lanca<ArgumentException>(() => g.Abrir(c.Id, e.Id, invalido, agora: agora));
        Lanca<ArgumentException>(() => OrdemServico.Abrir(1, invalido, "Equipamento", "Descrição"));
        Lanca<ArgumentException>(() => g.Orcamentos.AdicionarItem(proposta.Id, TipoItem.Peca, invalido, 1m, 1m, agora));
        Igual(proposta, g.Orcamentos.Obter(proposta.Id));
        Igual(antes, g.ObterRegistro(o.Id));
        Igual(c, g.Cadastro.ObterCliente(c.Id));
        Igual(o, g.Buscar().Single());
    }
    Igual(2, g.Cadastro.CadastrarCliente("Outra pessoa", "outro@example.test").Id);
    Igual("Equipe 👩‍🔧", g.AtribuirTecnico(o.Id, "Equipe 👩‍🔧", agora).Tecnico);
    Igual("A\u0301 العربية", g.Anotar(o.Id, "Pessoa fictícia", "A\u0301 العربية", agora).Notas.Single().Texto);
    Igual(1, g.Orcamentos.AdicionarItem(proposta.Id, TipoItem.Peca, "Item fictício", 1m, 1m, agora).Itens.Single().Id);
});

Testar("ordem original permite cancelamento", () =>
{
    var s = new OficinaService();
    var o = s.AbrirOrdem("Ana", "PC", "Erro");
    Igual(StatusOrdem.Cancelada, s.AtualizarStatus(o.Id, StatusOrdem.Cancelada).Status);
    Lanca<InvalidOperationException>(() => s.AtualizarStatus(o.Id, StatusOrdem.EmExecucao));
});

Testar("cliente normaliza campos", () =>
{
    var s = new CadastroOficina();
    var c = s.CadastrarCliente(" Ana ", " ANA@EXEMPLO.COM ", " 999 ", agora);
    Igual(1, c.Id);
    Igual("Ana", c.Nome);
    Igual("ana@exemplo.com", c.Email);
    Igual("999", c.Telefone);
    Igual(agora, c.CriadoEm);
});

Testar("cliente valida nome e email", () =>
{
    var s = new CadastroOficina();
    Lanca<ArgumentException>(() => s.CadastrarCliente("", "a@b.com"));
    Lanca<ArgumentException>(() => s.CadastrarCliente("Ana", "sem-arroba"));
    Lanca<ArgumentException>(() => s.CadastrarCliente("Ana", "@exemplo.com"));
    Lanca<ArgumentException>(() => s.CadastrarCliente("Ana", "a@dominio"));
    Lanca<ArgumentException>(() => s.CadastrarCliente(new string('x', 201), "a@b.com"));
});

Testar("cadastro e edição rejeitam emails com separador repetido ou espaços internos", () =>
{
    var cadastro = new CadastroOficina();
    var cliente = cadastro.CadastrarCliente("Cliente fictício", "  CONTATO@exemplo.com  ");
    foreach (var email in new[] { "a@@exemplo.com", "a\tb@exemplo.com", "a@exemplo\n.com" })
    {
        Lanca<ArgumentException>(() => cadastro.CadastrarCliente("Outro", email));
        Lanca<ArgumentException>(() => cadastro.AtualizarCliente(cliente.Id, "Outro", email));
    }
    Igual("contato@exemplo.com", cadastro.ObterCliente(cliente.Id).Email);
    Igual(1, cadastro.ListarClientes().Count);
});

Testar("email rejeita caracteres invisíveis sem alterar cadastro", () =>
{
    var cadastro = new CadastroOficina();
    var original = cadastro.CadastrarCliente("Cliente fictício", "contato@example.test");
    foreach (var email in new[] { "conta\u200Bto@example.test", "contato@exa\u202Emple.test",
        "contato@ex\u2060ample.test", "contato@exa\U000E0001mple.test" })
    {
        Lanca<ArgumentException>(() => cadastro.CadastrarCliente("Outro fictício", email));
        Lanca<ArgumentException>(() => cadastro.AtualizarCliente(original.Id, "Outro fictício", email));
        Igual(original, cadastro.ObterCliente(original.Id));
        Igual(1, cadastro.ListarClientes().Count);
    }
    Igual(2, cadastro.CadastrarCliente("Outro fictício", "outro@example.test").Id);
});

Testar("email duplicado não consome identificador", () =>
{
    var s = new CadastroOficina();
    s.CadastrarCliente("Ana", "a@b.com");
    Lanca<InvalidOperationException>(() => s.CadastrarCliente("Bia", "A@B.COM"));
    Igual(2, s.CadastrarCliente("Bia", "b@b.com").Id);
});

Testar("cliente atualiza sem perder criação", () =>
{
    var s = new CadastroOficina();
    var c = s.CadastrarCliente("Ana", "a@b.com", agora: agora);
    var atualizado = s.AtualizarCliente(c.Id, "Beatriz", "b@b.com");
    Igual("Beatriz", atualizado.Nome);
    Igual("b@b.com", s.ObterCliente(c.Id).Email);
    Igual(agora, atualizado.CriadoEm);
});

Testar("atualização rejeita email de outro cliente", () =>
{
    var s = new CadastroOficina();
    var a = s.CadastrarCliente("Ana", "a@b.com");
    var b = s.CadastrarCliente("Bia", "b@b.com");
    Lanca<InvalidOperationException>(() => s.AtualizarCliente(b.Id, "Bia", a.Email));
    Igual("b@b.com", s.ObterCliente(b.Id).Email);
});

Testar("clientes podem ser pesquisados", () =>
{
    var s = new CadastroOficina();
    s.CadastrarCliente("Zelda", "z@b.com");
    s.CadastrarCliente("Ana", "a@b.com");
    Igual("Ana", s.ListarClientes()[0].Nome);
    Igual(1, s.ListarClientes("ZEL").Count);
    Igual(2, s.ListarClientes("@b.com").Count);
});

Testar("cliente inexistente falha", () =>
{
    var s = new CadastroOficina();
    Lanca<KeyNotFoundException>(() => s.ObterCliente(8));
    Lanca<KeyNotFoundException>(() => s.ExcluirCliente(8));
});

Testar("equipamento exige cliente existente", () =>
{
    var s = new CadastroOficina();
    Lanca<KeyNotFoundException>(() => s.CadastrarEquipamento(5, "PC", "Dell", "A"));
});

Testar("equipamento registra garantia", () =>
{
    var s = new CadastroOficina();
    var c = s.CadastrarCliente("Ana", "a@b.com");
    var e = s.CadastrarEquipamento(c.Id, " Notebook ", " Dell ", " XPS ",
        " SER-1 ", hoje.AddDays(30), agora);
    Igual(1, e.Id);
    Igual("Dell", e.Marca);
    Igual("SER-1", e.NumeroSerie);
    Verdadeiro(s.EstaNaGarantia(e.Id, hoje));
    Verdadeiro(s.EstaNaGarantia(e.Id, hoje.AddDays(30)));
    Verdadeiro(!s.EstaNaGarantia(e.Id, hoje.AddDays(31)));
});

Testar("número de série duplicado é rejeitado", () =>
{
    var s = new CadastroOficina();
    var c = s.CadastrarCliente("Ana", "a@b.com");
    s.CadastrarEquipamento(c.Id, "PC", "Dell", "A", "SN-1");
    Lanca<InvalidOperationException>(() =>
        s.CadastrarEquipamento(c.Id, "PC", "Dell", "B", "sn-1"));
    Igual(2, s.CadastrarEquipamento(c.Id, "PC", "Dell", "B", "SN-2").Id);
});

Testar("equipamentos filtram por cliente e modelo", () =>
{
    var s = new CadastroOficina();
    var a = s.CadastrarCliente("Ana", "a@b.com");
    var b = s.CadastrarCliente("Bia", "b@b.com");
    s.CadastrarEquipamento(a.Id, "PC", "Dell", "Latitude");
    s.CadastrarEquipamento(b.Id, "Celular", "Samsung", "Galaxy");
    Igual(1, s.ListarEquipamentos(a.Id).Count);
    Igual(1, s.ListarEquipamentos(busca: "GALAXY").Count);
    Igual(0, s.ListarEquipamentos(a.Id, "Galaxy").Count);
});

Testar("cliente com equipamento não pode ser excluído", () =>
{
    var s = new CadastroOficina();
    var c = s.CadastrarCliente("Ana", "a@b.com");
    var e = s.CadastrarEquipamento(c.Id, "PC", "Dell", "A");
    Lanca<InvalidOperationException>(() => s.ExcluirCliente(c.Id));
    s.ExcluirEquipamento(e.Id);
    s.ExcluirCliente(c.Id);
    Igual(0, s.ListarClientes().Count);
});

Testar("garantias vencendo aceitam intervalo além da maior data representável", () =>
{
    var s = new CadastroOficina();
    var c = s.CadastrarCliente("Cliente Fictício", "cliente@example.test");
    var fim = DateOnly.MaxValue;
    var inicial = s.CadastrarEquipamento(c.Id, "PC", "Marca", "A", garantiaAte: fim.AddDays(-1));
    var final = s.CadastrarEquipamento(c.Id, "PC", "Marca", "B", garantiaAte: fim);
    s.CadastrarEquipamento(c.Id, "PC", "Marca", "C", garantiaAte: fim.AddDays(-2));
    s.CadastrarEquipamento(c.Id, "PC", "Marca", "D");

    Verdadeiro(s.GarantiasVencendo(fim.AddDays(-1), 7).Select(e => e.Id)
        .SequenceEqual(new[] { inicial.Id, final.Id }));
    Igual(inicial.Id, s.GarantiasVencendo(fim.AddDays(-1), 0).Single().Id);
    Igual(final.Id, s.GarantiasVencendo(fim, 3650).Single().Id);
    Lanca<ArgumentOutOfRangeException>(() => s.GarantiasVencendo(fim, 3651));
});

Testar("garantias vencendo respeitam intervalo", () =>
{
    var s = new CadastroOficina();
    var c = s.CadastrarCliente("Ana", "a@b.com");
    s.CadastrarEquipamento(c.Id, "PC", "Dell", "A", garantiaAte: hoje.AddDays(5));
    s.CadastrarEquipamento(c.Id, "PC", "Dell", "B", garantiaAte: hoje.AddDays(40));
    s.CadastrarEquipamento(c.Id, "PC", "Dell", "C", garantiaAte: hoje.AddDays(-1));
    Igual(1, s.GarantiasVencendo(hoje, 7).Count);
    Lanca<ArgumentOutOfRangeException>(() => s.GarantiasVencendo(hoje, -1));
});

Testar("item calcula valores decimais", () =>
{
    var item = ItemOrcamento.Criar(1, TipoItem.Peca, "Bateria", 2.5m, 10.01m);
    Igual(25.03m, item.Total);
});

Testar("item valida preço, quantidade e tipo", () =>
{
    Lanca<ArgumentOutOfRangeException>(() => ItemOrcamento.Criar(1, TipoItem.Peca, "X", 0, 1));
    Lanca<ArgumentOutOfRangeException>(() => ItemOrcamento.Criar(1, TipoItem.Peca, "X", 1, -1));
    Lanca<ArgumentException>(() => ItemOrcamento.Criar(1, TipoItem.Peca, "X", 1.1234m, 1));
    Lanca<ArgumentOutOfRangeException>(() => ItemOrcamento.Criar(1, (TipoItem)99, "X", 1, 1));
});

Testar("orçamento começa como rascunho", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje, agora);
    Igual(1, o.Id);
    Igual(EstadoOrcamento.Rascunho, o.Estado);
    Igual(1, o.Historico.Count);
    Igual(0m, o.Calcular().Total);
});

Testar("orçamento não aceita validade retroativa", () =>
{
    var s = new OrcamentosService();
    Lanca<ArgumentException>(() => s.Criar(1, hoje.AddDays(-1), hoje));
    Lanca<ArgumentOutOfRangeException>(() => s.Criar(0, hoje, hoje));
});

Testar("orçamento ativo não pode duplicar ordem", () =>
{
    var s = new OrcamentosService();
    s.Criar(1, hoje.AddDays(1), hoje);
    Lanca<InvalidOperationException>(() => s.Criar(1, hoje.AddDays(2), hoje));
});

Testar("orçamento soma peças e mão de obra", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje);
    s.AdicionarItem(o.Id, TipoItem.Peca, "Tela", 1, 200m);
    var novo = s.AdicionarItem(o.Id, TipoItem.MaoDeObra, "Troca", 2, 50m);
    Igual(200m, novo.Calcular().Pecas);
    Igual(100m, novo.Calcular().MaoDeObra);
    Igual(300m, novo.Calcular().Total);
});

Testar("orçamento aplica desconto antes do imposto", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje);
    s.AdicionarItem(o.Id, TipoItem.Peca, "Tela", 1, 100m);
    var novo = s.ConfigurarTributos(o.Id, 10m, 20m);
    Igual(10m, novo.Calcular().Desconto);
    Igual(18m, novo.Calcular().Impostos);
    Igual(108m, novo.Calcular().Total);
});

Testar("desconto de 100 por cento zera total", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje);
    s.AdicionarItem(o.Id, TipoItem.Peca, "Tela", 1, 100m);
    Igual(0m, s.ConfigurarTributos(o.Id, 100m, 30m).Calcular().Total);
});

Testar("tributos fora do intervalo são rejeitados", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje);
    Lanca<ArgumentOutOfRangeException>(() => s.ConfigurarTributos(o.Id, -1, 0));
    Lanca<ArgumentOutOfRangeException>(() => s.ConfigurarTributos(o.Id, 0, 101));
});

Testar("item removido altera total e histórico", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje);
    var comItem = s.AdicionarItem(o.Id, TipoItem.Peca, "Tela", 1, 100m);
    var semItem = s.RemoverItem(o.Id, comItem.Itens[0].Id);
    Igual(0, semItem.Itens.Count);
    Igual(3, semItem.Historico.Count);
    Lanca<KeyNotFoundException>(() => s.RemoverItem(o.Id, 999));
});

Testar("corrigir item de rascunho preserva ID, posição e revisão anterior", () =>
{
    var g = Preparar();
    var ordem = g.Abrir(1, 1, "Diagnóstico fictício", agora: agora);
    var s = g.Orcamentos;
    var o = g.CriarOrcamento(ordem.Id, hoje.AddDays(2), hoje, agora);
    var primeiro = s.AdicionarItem(o.Id, TipoItem.Peca, "Peça de teste", 1, 25m, agora);
    var antes = s.AdicionarItem(o.Id, TipoItem.MaoDeObra, "Serviço de teste", 1, 20m, agora);
    var itemId = primeiro.Itens[0].Id;

    var depois = s.AlterarItem(o.Id, itemId, TipoItem.Peca, " Peça corrigida ", 2, 30m, agora);
    Igual(itemId, depois.Itens[0].Id);
    Igual(antes.Itens[1], depois.Itens[1]);
    Igual("Peça corrigida", depois.Itens[0].Descricao);
    Igual(45m, antes.Calcular().Total);
    Igual(80m, depois.Calcular().Total);
    Igual(antes.Historico.Count + 1, depois.Historico.Count);
    Igual("ItemAlterado", depois.Historico[^1].Acao);
    Igual(itemId.ToString(), depois.Historico[^1].Observacao);
    SomenteLeitura(depois.Itens);
    Igual(depois, s.AlterarItem(o.Id, itemId, TipoItem.Peca, "Peça corrigida", 2, 30m));

    s.Enviar(o.Id, hoje, agora);
    s.Decidir(o.Id, true, hoje, agora: agora);
    Igual(80m, s.TotalAprovado());
    Lanca<InvalidOperationException>(() =>
        s.AlterarItem(o.Id, itemId, TipoItem.Peca, "Outra peça", 1, 10m));
});

Testar("edições inválidas no rascunho não alteram o histórico nem os itens", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(1), hoje, agora);
    var antes = s.AdicionarItem(o.Id, TipoItem.Peca, "Peça fictícia", 1, 25m, agora);
    var item = antes.Itens.Single();
    Lanca<KeyNotFoundException>(() => s.AlterarItem(o.Id, 999, TipoItem.Peca, "Peça", 1, 10m));
    Lanca<ArgumentOutOfRangeException>(() => s.AlterarItem(o.Id, item.Id, item.Tipo, item.Descricao, 0, 10m));
    Lanca<ArgumentException>(() => s.AlterarItem(o.Id, item.Id, item.Tipo, "", 1, 10m));
    Igual(antes, s.Obter(o.Id));
});

Testar("orçamento sem itens não pode ser enviado", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje);
    Lanca<InvalidOperationException>(() => s.Enviar(o.Id, hoje));
});

Testar("orçamento enviado pode ser aprovado", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje);
    s.AdicionarItem(o.Id, TipoItem.Peca, "Tela", 1, 120m);
    s.Enviar(o.Id, hoje);
    Igual(EstadoOrcamento.Aprovado, s.Decidir(o.Id, true, hoje).Estado);
    Igual(120m, s.TotalAprovado());
});

Testar("orçamento aprovado fica imutável", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje);
    s.AdicionarItem(o.Id, TipoItem.Peca, "Tela", 1, 100m);
    s.Enviar(o.Id, hoje);
    s.Decidir(o.Id, true, hoje);
    Lanca<InvalidOperationException>(() => s.AdicionarItem(o.Id, TipoItem.Peca, "X", 1, 1));
    Lanca<InvalidOperationException>(() => s.ConfigurarTributos(o.Id, 1, 1));
    Lanca<InvalidOperationException>(() => s.Decidir(o.Id, false, hoje));
});

Testar("orçamentos preservam itens, totais e históricos de cada revisão", () =>
{
    var s = new OrcamentosService();
    var inicial = s.Criar(1, hoje.AddDays(2), hoje, agora);
    var peca = s.AdicionarItem(inicial.Id, TipoItem.Peca, "Tela", 1, 300m, agora);
    var dois = s.AdicionarItem(inicial.Id, TipoItem.MaoDeObra, "Reparo", 1, 40m, agora);
    var revisado = s.RemoverItem(inicial.Id, peca.Itens[0].Id, agora);
    s.Enviar(inicial.Id, hoje, agora);
    s.Decidir(inicial.Id, true, hoje, agora: agora);
    var final = s.Listar(1).Single();

    SomenteLeitura(inicial.Itens);
    SomenteLeitura(inicial.Historico);
    SomenteLeitura(dois.Itens);
    SomenteLeitura(revisado.Itens);
    SomenteLeitura(final.Itens);
    SomenteLeitura(final.Historico);
    Igual(1, inicial.Historico.Count);
    Igual(0, inicial.Itens.Count);
    Igual(340m, dois.Calcular().Total);
    Igual(40m, s.TotalAprovado());
    Igual("Aprovado", final.Historico[^1].Acao);
});

Testar("orçamento recusado permite nova proposta", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(5), hoje);
    s.AdicionarItem(o.Id, TipoItem.Peca, "Tela", 1, 100m);
    s.Enviar(o.Id, hoje);
    s.Decidir(o.Id, false, hoje, "Muito caro");
    Igual(2, s.Criar(1, hoje.AddDays(10), hoje).Id);
    Igual(0m, s.TotalAprovado());
});

Testar("orçamento expirado permite nova proposta", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(1), hoje);
    Lanca<InvalidOperationException>(() => s.Expirar(o.Id, hoje));
    Igual(EstadoOrcamento.Expirado, s.Expirar(o.Id, hoje.AddDays(2)).Estado);
    Igual(2, s.Criar(1, hoje.AddDays(3), hoje).Id);
});

Testar("orçamento vencido não pode ser decidido", () =>
{
    var s = new OrcamentosService();
    var o = s.Criar(1, hoje.AddDays(1), hoje);
    s.AdicionarItem(o.Id, TipoItem.Peca, "Tela", 1, 100m);
    s.Enviar(o.Id, hoje);
    Lanca<InvalidOperationException>(() => s.Decidir(o.Id, true, hoje.AddDays(2)));
});

Testar("orçamentos filtram por ordem e estado", () =>
{
    var s = new OrcamentosService();
    var a = s.Criar(1, hoje.AddDays(5), hoje);
    s.Criar(2, hoje.AddDays(5), hoje);
    s.AdicionarItem(a.Id, TipoItem.Peca, "Tela", 1, 100m);
    s.Enviar(a.Id, hoje);
    Igual(1, s.Listar(ordemId: 1).Count);
    Igual(1, s.Listar(estado: EstadoOrcamento.Enviado).Count);
});

GestaoOficina Preparar()
{
    var g = new GestaoOficina();
    var c = g.Cadastro.CadastrarCliente("Ana", "ana@exemplo.com");
    g.Cadastro.CadastrarEquipamento(c.Id, "Notebook", "Dell", "Latitude");
    return g;
}

Testar("gestão abre ordem vinculada", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Trocar teclado", agora: agora);
    Igual(1, o.Id);
    Igual("Ana", o.Cliente);
    Igual(1, g.ObterRegistro(o.Id).ClienteId);
    Igual(1, g.ObterRegistro(o.Id).Historico.Count);
});

Testar("gestão rejeita equipamento de outro cliente", () =>
{
    var g = Preparar();
    var c = g.Cadastro.CadastrarCliente("Bia", "bia@exemplo.com");
    Lanca<InvalidOperationException>(() => g.Abrir(c.Id, 1, "Problema"));
});

Testar("gestão rejeita prazo anterior à abertura", () =>
{
    var g = Preparar();
    Lanca<ArgumentException>(() =>
        g.Abrir(1, 1, "Problema", prazo: agora.AddDays(-1), agora: agora));
});

Testar("gestão atribui técnico e prioridade", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Problema", agora: agora);
    Igual("João", g.AtribuirTecnico(o.Id, " João ").Tecnico);
    Igual(PrioridadeOrdem.Urgente, g.AlterarPrioridade(o.Id, PrioridadeOrdem.Urgente).Prioridade);
    Igual(3, g.ObterRegistro(o.Id).Historico.Count);
});

Testar("gestão remove a atribuição de técnico sem mudar a ordem", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Problema", prazo: agora.AddDays(1), agora: agora);
    var anterior = g.AtribuirTecnico(o.Id, "Técnica Exemplo", agora);
    g.Avancar(o.Id, StatusOrdem.EmExecucao, agora);
    var retirada = g.RemoverTecnico(o.Id, agora.AddHours(1));
    Igual<string?>(null, retirada.Tecnico);
    Igual(anterior.Prazo, retirada.Prazo);
    Igual("Técnica Exemplo", anterior.Tecnico);
    Igual(new MovimentoOrdem(agora.AddHours(1), "TecnicoRemovido", "Técnica Exemplo"), retirada.Historico[^1]);
    Igual(StatusOrdem.EmExecucao, g.ObterOrdem(o.Id).Status);
    Igual(0, g.Buscar(tecnico: "Técnica Exemplo").Count);
    Igual(retirada, g.RemoverTecnico(o.Id, agora.AddHours(2)));
    Igual("Outra Técnica", g.AtribuirTecnico(o.Id, "Outra Técnica", agora.AddHours(3)).Tecnico);
});

Testar("gestão não remove técnico de ordem encerrada ou inexistente", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Problema", agora: agora);
    g.AtribuirTecnico(o.Id, "Técnica Exemplo", agora);
    g.Avancar(o.Id, StatusOrdem.Cancelada, agora);
    var antes = g.ObterRegistro(o.Id);
    Lanca<InvalidOperationException>(() => g.RemoverTecnico(o.Id, agora));
    Igual(antes, g.ObterRegistro(o.Id));
    Lanca<KeyNotFoundException>(() => g.RemoverTecnico(99, agora));
});

Testar("gestão registra notas com autor", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Problema", agora: agora);
    var r = g.Anotar(o.Id, "Técnico", "Peça solicitada", agora);
    Igual(1, r.Notas.Count);
    Igual("Peça solicitada", r.Notas[0].Texto);
    Igual(agora, r.Notas[0].Quando);
});

Testar("gestão mantém notas e histórico como retratos somente leitura", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Problema", agora: agora);
    var inicial = g.ObterRegistro(o.Id);
    var nota = g.Anotar(o.Id, "Técnico", "Peça solicitada", agora);
    var atualizado = g.Anotar(o.Id, "Técnico", "Peça chegou", agora.AddHours(1));

    SomenteLeitura(inicial.Historico);
    SomenteLeitura(atualizado.Notas);
    SomenteLeitura(atualizado.Historico);
    Igual(1, inicial.Historico.Count);
    Igual(1, nota.Notas.Count);
    Igual(2, nota.Historico.Count);
    Igual(2, atualizado.Notas.Count);
    Igual("Peça solicitada", atualizado.Notas[0].Texto);
    Igual("Peça chegou", atualizado.Notas[1].Texto);
});

Testar("gestão valida notas e técnico", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Problema");
    Lanca<ArgumentException>(() => g.Anotar(o.Id, "", "Nota"));
    Lanca<ArgumentException>(() => g.Anotar(o.Id, "Técnico", ""));
    Lanca<ArgumentException>(() => g.AtribuirTecnico(o.Id, ""));
});

Testar("gestão exige orçamento aprovado quando existe", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Problema");
    var p = g.CriarOrcamento(o.Id, hoje.AddDays(3), hoje);
    g.Orcamentos.AdicionarItem(p.Id, TipoItem.Peca, "Tela", 1, 300m);
    g.Orcamentos.Enviar(p.Id, hoje);
    Lanca<InvalidOperationException>(() => g.Avancar(o.Id, StatusOrdem.EmExecucao));
    g.Orcamentos.Decidir(p.Id, true, hoje);
    Igual(StatusOrdem.EmExecucao, g.Avancar(o.Id, StatusOrdem.EmExecucao).Status);
});

Testar("gestão mantém fluxo sem orçamento", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Problema");
    g.Avancar(o.Id, StatusOrdem.EmExecucao);
    g.Avancar(o.Id, StatusOrdem.Pronta);
    Igual(StatusOrdem.Entregue, g.Avancar(o.Id, StatusOrdem.Entregue).Status);
    Lanca<InvalidOperationException>(() => g.AtribuirTecnico(o.Id, "Técnico"));
});

Testar("gestão permite cancelamento", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "Problema");
    Igual(StatusOrdem.Cancelada, g.Avancar(o.Id, StatusOrdem.Cancelada).Status);
    Lanca<InvalidOperationException>(() => g.CriarOrcamento(o.Id, hoje, hoje));
});

Testar("gestão encontra ordens atrasadas", () =>
{
    var g = Preparar();
    var a = g.Abrir(1, 1, "A", prazo: agora.AddDays(1), agora: agora);
    g.Abrir(1, 1, "B", prazo: agora.AddDays(10), agora: agora);
    Igual(0, g.Atrasadas(agora).Count);
    Igual(a.Id, g.Atrasadas(agora.AddDays(2))[0].Id);
});

Testar("gestão lista próximos vencimentos por prazo e ID, com limites inclusivos", () =>
{
    var g = new GestaoOficina();
    var cliente = g.Cadastro.CadastrarCliente("Cliente Fictício", "cliente@example.test");
    var equip = g.Cadastro.CadastrarEquipamento(cliente.Id, "Teste", "Marca", "Modelo");
    OrdemServico Abrir(DateTimeOffset? prazo) =>
        g.Abrir(cliente.Id, equip.Id, "Serviço fictício", prazo: prazo, agora: agora);
    var inicio = agora.AddDays(1);
    var fim = inicio.AddDays(2);
    var ultimo = Abrir(fim);
    g.AtribuirTecnico(ultimo.Id, "Ana Castro", agora);
    var primeiro = Abrir(inicio.ToOffset(TimeSpan.FromHours(-3)));
    g.AtribuirTecnico(primeiro.Id, "Ana Castro", agora);
    var empate = Abrir(inicio);
    g.AtribuirTecnico(empate.Id, "Ana Pessoa", agora);
    var emExecucao = Abrir(inicio.AddHours(2));
    g.Avancar(emExecucao.Id, StatusOrdem.EmExecucao);
    var pronta = Abrir(fim.AddHours(-1));
    g.Avancar(pronta.Id, StatusOrdem.EmExecucao);
    g.Avancar(pronta.Id, StatusOrdem.Pronta);
    var entregue = Abrir(inicio);
    g.Avancar(entregue.Id, StatusOrdem.EmExecucao);
    g.Avancar(entregue.Id, StatusOrdem.Pronta);
    g.Avancar(entregue.Id, StatusOrdem.Entregue);
    var cancelada = Abrir(fim);
    g.Avancar(cancelada.Id, StatusOrdem.Cancelada);
    Abrir(inicio.AddTicks(-1));
    Abrir(fim.AddTicks(1));
    Abrir(null);

    var pessoal = g.ProximosVencimentos(inicio, fim, "  ana castro  ");
    SomenteLeitura(pessoal);
    Verdadeiro(pessoal.Select(o => o.Id).SequenceEqual(new[] { primeiro.Id, ultimo.Id }));
    Igual(0, g.ProximosVencimentos(inicio, fim, "Ana").Count);
    Lanca<ArgumentException>(() => g.ProximosVencimentos(inicio, fim, " "));
    var lista = g.ProximosVencimentos(inicio, fim);
    SomenteLeitura(lista);
    Verdadeiro(lista.Select(o => o.Id).SequenceEqual(
        new[] { primeiro.Id, empate.Id, emExecucao.Id, pronta.Id, ultimo.Id }));
    Igual(2, g.ProximosVencimentos(inicio, inicio).Count);
    Igual(0, g.ProximosVencimentos(fim.AddDays(1), fim.AddDays(2)).Count);
    Lanca<ArgumentException>(() => g.ProximosVencimentos(fim, inicio));
    g.Avancar(primeiro.Id, StatusOrdem.Cancelada);
    Igual(StatusOrdem.Aberta, pessoal[0].Status);
    Igual(ultimo.Id, g.ProximosVencimentos(inicio, fim, "Ana Castro").Single().Id);
    Igual(StatusOrdem.Aberta, lista[0].Status);
    Igual(4, g.ProximosVencimentos(inicio, fim).Count);
});

Testar("ordem entregue deixa de estar atrasada", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "A", prazo: agora.AddDays(1), agora: agora);
    g.Avancar(o.Id, StatusOrdem.EmExecucao);
    g.Avancar(o.Id, StatusOrdem.Pronta);
    g.Avancar(o.Id, StatusOrdem.Entregue);
    Igual(0, g.Atrasadas(agora.AddDays(10)).Count);
});

Testar("gestão filtra status, prioridade e técnico", () =>
{
    var g = Preparar();
    var a = g.Abrir(1, 1, "A", PrioridadeOrdem.Alta);
    g.Abrir(1, 1, "B");
    g.AtribuirTecnico(a.Id, "João");
    g.Avancar(a.Id, StatusOrdem.EmExecucao);
    Igual(1, g.Buscar(status: StatusOrdem.EmExecucao).Count);
    Igual(1, g.Buscar(prioridade: PrioridadeOrdem.Alta).Count);
    Igual(1, g.Buscar(tecnico: "JOÃO").Count);
    Igual(2, g.Buscar(clienteId: 1).Count);
});

Testar("fila prioriza ordens prontas, em execução e depois abertas", () =>
{
    var g = Preparar();
    var aberta = g.Abrir(1, 1, "Aberta");
    var emExecucao = g.Abrir(1, 1, "Em execução");
    var prontaA = g.Abrir(1, 1, "Pronta A");
    var prontaB = g.Abrir(1, 1, "Pronta B");
    var entregue = g.Abrir(1, 1, "Entregue");
    var cancelada = g.Abrir(1, 1, "Cancelada");
    foreach (var id in new[] { emExecucao.Id, prontaA.Id, prontaB.Id, entregue.Id })
        g.Avancar(id, StatusOrdem.EmExecucao);
    foreach (var id in new[] { prontaA.Id, prontaB.Id, entregue.Id })
        g.Avancar(id, StatusOrdem.Pronta);
    g.Avancar(entregue.Id, StatusOrdem.Entregue);
    g.Avancar(cancelada.Id, StatusOrdem.Cancelada);

    var fila = g.ListarPendentes();
    Verdadeiro(fila.Select(o => o.Id).SequenceEqual(
        new[] { prontaA.Id, prontaB.Id, emExecucao.Id, aberta.Id }));
    SomenteLeitura(fila);
    g.Avancar(prontaA.Id, StatusOrdem.Entregue);
    Igual(StatusOrdem.Pronta, fila[0].Status);
    Igual(3, g.ListarPendentes().Count);
});

Testar("busca parcial por equipamento inclui ordens encerradas e preserva o retrato", () =>
{
    var g = Preparar();
    var outro = g.Cadastro.CadastrarEquipamento(1, "PC", "Dell", "OptiPlex");
    var primeira = g.Abrir(1, 1, "Ordem anterior");
    g.Avancar(primeira.Id, StatusOrdem.Cancelada);
    var segunda = g.Abrir(1, 1, "Ordem nova");
    g.Abrir(1, outro.Id, "Ordem de outro modelo");

    var resultado = g.BuscarPorEquipamento("  laTItu  ");
    Verdadeiro(resultado.Select(o => o.Id).SequenceEqual(new[] { primeira.Id, segunda.Id }));
    Igual(StatusOrdem.Cancelada, resultado[0].Status);
    SomenteLeitura(resultado);
    g.Abrir(1, 1, "Outra ordem do mesmo equipamento");
    Igual(2, resultado.Count);
    Igual(0, g.BuscarPorEquipamento("inexistente").Count);
    Lanca<ArgumentException>(() => g.BuscarPorEquipamento("  "));
});

Testar("busca de ordens por equipamento rejeita termos sem conteúdo visível ou Unicode inválido", () =>
{
    var g = new GestaoOficina();
    var cliente = g.Cadastro.CadastrarCliente("Cliente Fictício", "pesquisa@example.test");
    var equipamento = g.Cadastro.CadastrarEquipamento(
        cliente.Id, "PC", "Marca\u202E", "Modelo Á 👩‍🔧");
    var ordem = g.Abrir(cliente.Id, equipamento.Id, "Descrição fictícia", agora: agora);
    g.Avancar(ordem.Id, StatusOrdem.Cancelada, agora);
    var registro = g.ObterRegistro(ordem.Id);
    var ordemAntes = g.ObterOrdem(ordem.Id);

    foreach (var invalido in new[] { "", "  ", "\t\r\n", "\u202E", "\u200D",
        "\u0301", "\u0000", "\uD800", "Modelo\uD800", "Modelo\uDC00" })
        Lanca<ArgumentException>(() => g.BuscarPorEquipamento(invalido));

    Igual(ordem.Id, g.BuscarPorEquipamento("  modelo á  ").Single().Id);
    Igual(ordem.Id, g.BuscarPorEquipamento("👩‍🔧").Single().Id);
    Igual(0, g.BuscarPorEquipamento(new string('X', 202)).Count);
    Igual(registro, g.ObterRegistro(ordem.Id));
    Igual(ordemAntes, g.ObterOrdem(ordem.Id));
    Igual(equipamento, g.Cadastro.ObterEquipamento(equipamento.Id));
});

Testar("gestão resume estados e valores", () =>
{
    var g = Preparar();
    var a = g.Abrir(1, 1, "A", prazo: agora.AddDays(1), agora: agora);
    g.Abrir(1, 1, "B", agora: agora);
    var p = g.CriarOrcamento(a.Id, hoje.AddDays(5), hoje);
    g.Orcamentos.AdicionarItem(p.Id, TipoItem.Peca, "Tela", 1, 100m);
    g.Orcamentos.Enviar(p.Id, hoje);
    g.Orcamentos.Decidir(p.Id, true, hoje);
    g.Avancar(a.Id, StatusOrdem.EmExecucao);
    var resumo = g.Resumo(agora.AddDays(2));
    Igual(2, resumo.Total);
    Igual(1, resumo.Abertas);
    Igual(1, resumo.EmExecucao);
    Igual(1, resumo.Atrasadas);
    Igual(100m, resumo.ValorAprovado);
});

Testar("resumo operacional contém somente contagens e preserva a oficina", () =>
{
    var g = Preparar();
    Igual(new ContagensOficina(0, 0, 0, 0, 0, 0, 0), g.ResumoOperacional(agora));
    var a = g.Abrir(1, 1, "Serviço reservado fictício", prazo: agora.AddDays(1), agora: agora);
    var b = g.Abrir(1, 1, "Entrega fictícia", prazo: agora, agora: agora);
    var c = g.Abrir(1, 1, "Cancelada fictícia", prazo: agora, agora: agora);
    var p = g.CriarOrcamento(a.Id, hoje, hoje, agora);
    g.Orcamentos.AdicionarItem(p.Id, TipoItem.Peca, "Item fictício", 1, 100m, agora);
    g.Orcamentos.Enviar(p.Id, hoje, agora);
    g.Orcamentos.Decidir(p.Id, true, hoje, agora: agora);
    g.Avancar(b.Id, StatusOrdem.EmExecucao, agora);
    g.Avancar(b.Id, StatusOrdem.Pronta, agora);
    g.Avancar(b.Id, StatusOrdem.Entregue, agora);
    g.Avancar(c.Id, StatusOrdem.Cancelada, agora);
    var snapshot = g.ObterRegistro(a.Id);

    var resumo = g.ResumoOperacional(agora.AddDays(2));
    Igual(new ContagensOficina(3, 1, 0, 0, 1, 1, 1), resumo);
    Igual(0, g.ResumoOperacional(agora.AddDays(1)).Atrasadas);
    Igual(snapshot, g.ObterRegistro(a.Id));
    Igual(100m, g.Resumo(agora.AddDays(2)).ValorAprovado);
    using var json = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(resumo));
    Verdadeiro(json.RootElement.EnumerateObject().Select(prop => prop.Name).ToHashSet()
        .SetEquals(new[] { "Total", "Abertas", "EmExecucao", "Prontas", "Entregues", "Canceladas", "Atrasadas" }));
    g.Avancar(a.Id, StatusOrdem.EmExecucao, agora);
    Igual(1, resumo.Abertas);
    Igual(1, g.ResumoOperacional(agora).EmExecucao);
});

Testar("CSV exporta dados e cabeçalho", () =>
{
    var g = Preparar();
    g.Abrir(1, 1, "A", agora: agora);
    var csv = g.ExportarCsv();
    Contem(csv, "id;cliente;equipamento;status");
    Contem(csv, "\"Ana\"");
    Contem(csv, "\"Dell Latitude\"");
    Contem(csv, "2026-11-08T12:00:00");
});

Testar("CSV por estado inclui somente as ordens selecionadas sem alterar a oficina", () =>
{
    var g = Preparar();
    var aberta = g.Abrir(1, 1, "Em fila", agora: agora);
    var prontaA = g.Abrir(1, 1, "Para retirada A", agora: agora);
    var prontaB = g.Abrir(1, 1, "Para retirada B", agora: agora);
    foreach (var id in new[] { prontaA.Id, prontaB.Id })
    {
        g.Avancar(id, StatusOrdem.EmExecucao);
        g.Avancar(id, StatusOrdem.Pronta);
    }

    var completo = g.ExportarCsv();
    var linhas = completo.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    var filtrado = g.ExportarCsv(StatusOrdem.Pronta)
        .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    Verdadeiro(filtrado.SequenceEqual(new[] { linhas[0], linhas[2], linhas[3] }));
    Igual(linhas[0] + Environment.NewLine, g.ExportarCsv(StatusOrdem.Cancelada));
    Lanca<ArgumentOutOfRangeException>(() => g.ExportarCsv((StatusOrdem)999));
    Igual(StatusOrdem.Aberta, g.ObterOrdem(aberta.Id).Status);
    Igual(completo, g.ExportarCsv());
});

Testar("CSV operacional omite dados identificáveis e conserva ordem e filtros", () =>
{
    var g = new GestaoOficina();
    var c = g.Cadastro.CadastrarCliente("CLIENTE_FICTICIO", "interno@example.test");
    var e = g.Cadastro.CadastrarEquipamento(c.Id, "PC", "MARCA_FICTICIA", "MODELO_FICTICIO");
    var aberta = g.Abrir(c.Id, e.Id, "DESCRICAO_INTERNA", PrioridadeOrdem.Alta,
        agora.AddDays(1), agora);
    var cancelada = g.Abrir(c.Id, e.Id, "OUTRA_DESCRICAO", agora: agora);
    g.AtribuirTecnico(aberta.Id, "TECNICO_FICTICIO", agora);
    g.Anotar(aberta.Id, "AUTOR_FICTICIO", "NOTA_INTERNA", agora);
    g.Avancar(cancelada.Id, StatusOrdem.Cancelada, agora);
    var antes = g.ExportarCsv();
    var registro = g.ObterRegistro(aberta.Id);
    var csv = g.ExportarCsvOperacional();
    var linhas = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    Igual(3, linhas.Length);
    Igual("id;status;prioridade;aberta_em;prazo", linhas[0]);
    Igual($"{aberta.Id};Aberta;Alta;{agora:O};{agora.AddDays(1):O}", linhas[1]);
    Igual($"{cancelada.Id};Cancelada;Normal;{agora:O};", linhas[2]);
    foreach (var privado in new[] { "CLIENTE_FICTICIO", "MARCA_FICTICIA", "MODELO_FICTICIO",
        "TECNICO_FICTICIO", "DESCRICAO_INTERNA", "NOTA_INTERNA", "AUTOR_FICTICIO", "interno@example.test" })
        Verdadeiro(!csv.Contains(privado, StringComparison.Ordinal));
    Igual(string.Join(Environment.NewLine, linhas[0], linhas[1]) + Environment.NewLine,
        g.ExportarCsvOperacional(StatusOrdem.Aberta));
    Igual(linhas[0] + Environment.NewLine, g.ExportarCsvOperacional(StatusOrdem.Pronta));
    Lanca<ArgumentOutOfRangeException>(() => g.ExportarCsvOperacional((StatusOrdem)999));
    Igual(antes, g.ExportarCsv());
    Igual(registro, g.ObterRegistro(aberta.Id));
});

Testar("CSV protege fórmulas", () =>
{
    var g = new GestaoOficina();
    var c = g.Cadastro.CadastrarCliente("=2+2", "a@b.com");
    var e = g.Cadastro.CadastrarEquipamento(c.Id, "PC", "Dell", "A");
    g.Abrir(c.Id, e.Id, "Problema");
    Contem(g.ExportarCsv(), "\"'=2+2\"");
});

Testar("gestão não retorna estado mutável", () =>
{
    var g = Preparar();
    var o = g.Abrir(1, 1, "A");
    var r = g.ObterRegistro(o.Id);
    var novo = g.Anotar(o.Id, "Técnico", "Nota");
    Igual(0, r.Notas.Count);
    Igual(1, novo.Notas.Count);
});

Testar("gestão falha em ordem inexistente", () =>
{
    var g = Preparar();
    Lanca<KeyNotFoundException>(() => g.ObterOrdem(99));
    Lanca<KeyNotFoundException>(() => g.ObterRegistro(99));
    Lanca<KeyNotFoundException>(() => g.Avancar(99, StatusOrdem.Pronta));
});

Testar("consulta de ordens sem técnico ignora encerradas e não altera retratos", () =>
{
    var g = Preparar();
    var aberta = g.Abrir(1, 1, "Aberta fictícia", agora: agora);
    var emExecucao = g.Abrir(1, 1, "Em execução fictícia", agora: agora);
    var atribuida = g.Abrir(1, 1, "Atribuída fictícia", agora: agora);
    var cancelada = g.Abrir(1, 1, "Cancelada fictícia", agora: agora);
    var pronta = g.Abrir(1, 1, "Pronta fictícia", agora: agora);
    var entregue = g.Abrir(1, 1, "Entregue fictícia", agora: agora);
    g.Avancar(emExecucao.Id, StatusOrdem.EmExecucao, agora);
    foreach (var ordem in new[] { pronta, entregue })
    {
        g.Avancar(ordem.Id, StatusOrdem.EmExecucao, agora);
        g.Avancar(ordem.Id, StatusOrdem.Pronta, agora);
    }
    g.Avancar(entregue.Id, StatusOrdem.Entregue, agora);
    g.AtribuirTecnico(atribuida.Id, "Técnico fictício", agora);
    g.Avancar(cancelada.Id, StatusOrdem.Cancelada, agora);
    var retrato = g.ListarSemTecnico();
    SomenteLeitura(retrato);
    Verdadeiro(retrato.Select(o => o.Id).SequenceEqual(new[] { aberta.Id, emExecucao.Id, pronta.Id }));
    Igual(1, g.ObterRegistro(aberta.Id).Historico.Count);
    g.AtribuirTecnico(aberta.Id, "Outra pessoa fictícia", agora);
    Verdadeiro(g.ListarSemTecnico().Select(o => o.Id).SequenceEqual(new[] { emExecucao.Id, pronta.Id }));
    Verdadeiro(retrato.Select(o => o.Id).SequenceEqual(new[] { aberta.Id, emExecucao.Id, pronta.Id }));
});

Testar("remover prazo corrige consultas sem apagar o histórico", () =>
{
    var g = Preparar();
    var prazo = agora.AddHours(1);
    var ordem = g.Abrir(1, 1, "Serviço fictício", prazo: prazo, agora: agora);
    var original = g.ObterRegistro(ordem.Id);
    Lanca<ArgumentException>(() => g.RemoverPrazo(ordem.Id, agora.AddTicks(-1)));
    Igual(original, g.ObterRegistro(ordem.Id));

    var semPrazo = g.RemoverPrazo(ordem.Id, agora.AddMinutes(30));
    Igual<DateTimeOffset?>(null, semPrazo.Prazo);
    Igual<DateTimeOffset?>(prazo, original.Prazo);
    Igual("PrazoRemovido", semPrazo.Historico[^1].Evento);
    Igual(prazo.ToString("O"), semPrazo.Historico[^1].Detalhe);
    Igual(semPrazo, g.RemoverPrazo(ordem.Id, agora.AddHours(1)));
    Igual(StatusOrdem.Aberta, g.ObterOrdem(ordem.Id).Status);
    Igual(0, g.Atrasadas(agora.AddHours(2)).Count);
    Igual(0, g.ProximosVencimentos(agora, prazo).Count);
    g.Avancar(ordem.Id, StatusOrdem.Cancelada, agora.AddHours(1));
    Lanca<InvalidOperationException>(() => g.RemoverPrazo(ordem.Id, agora.AddHours(2)));
});

Testar("lista ordens ativas sem prazo", () =>
{
    var g = Preparar();
    var aberta = g.Abrir(1, 1, "Aberta fictícia", agora: agora);
    var agendada = g.Abrir(1, 1, "Agendada fictícia", prazo: agora.AddHours(1), agora: agora);
    var fechada = g.Abrir(1, 1, "Cancelada fictícia", agora: agora);
    g.Avancar(fechada.Id, StatusOrdem.Cancelada, agora);
    var retrato = g.ListarSemPrazo();
    SomenteLeitura(retrato);
    Verdadeiro(retrato.Select(o => o.Id).SequenceEqual(new[] { aberta.Id }));
    g.RemoverPrazo(agendada.Id, agora);
    Verdadeiro(g.ListarSemPrazo().Select(o => o.Id).SequenceEqual(new[] { aberta.Id, agendada.Id }));
    Igual(1, retrato.Count);
});

Testar("filtra ordens sem prazo pelo nome inteiro do técnico", () =>
{
    var g = Preparar();
    var aberta = g.Abrir(1, 1, "Aberta fictícia", agora: agora);
    var agendada = g.Abrir(1, 1, "Agendada fictícia", prazo: agora.AddHours(1), agora: agora);
    var fechada = g.Abrir(1, 1, "Cancelada fictícia", agora: agora);
    var outra = g.Abrir(1, 1, "Outro técnico", agora: agora);
    foreach (var ordem in new[] { aberta, agendada, fechada })
        g.AtribuirTecnico(ordem.Id, "Ana Castro", agora);
    g.AtribuirTecnico(outra.Id, "Ana Castro Silva", agora);
    g.Avancar(fechada.Id, StatusOrdem.Cancelada, agora);
    var retrato = g.ListarSemPrazo(" ana castro ");
    SomenteLeitura(retrato);
    Verdadeiro(retrato.Select(o => o.Id).SequenceEqual(new[] { aberta.Id }));
    Igual(0, g.ListarSemPrazo("Ana").Count);
    Lanca<ArgumentException>(() => g.ListarSemPrazo(" "));
    g.RemoverPrazo(agendada.Id, agora);
    Verdadeiro(g.ListarSemPrazo("ANA CASTRO").Select(o => o.Id).SequenceEqual(new[] { aberta.Id, agendada.Id }));
    Igual(1, retrato.Count);
    Igual(3, g.ListarSemPrazo().Count);
});

Testar("consulta atrasos do técnico, sem alterar ordens nem o resumo geral", () =>
{
    var g = Preparar();
    OrdemServico Abrir(string descricao, int horas) =>
        g.Abrir(1, 1, descricao, prazo: agora.AddHours(horas), agora: agora);

    var mesma = Abrir("Mesmo prazo", 2);
    var anterior = Abrir("Prazo anterior", 1);
    var empate = Abrir("Mesmo prazo, ID maior", 2);
    var outra = Abrir("Outro técnico", 1);
    var semTecnico = Abrir("Sem técnico", 1);
    var cancelada = Abrir("Cancelada", 1);
    var noLimite = Abrir("Vence agora", 3);
    var semPrazo = g.Abrir(1, 1, "Sem prazo", agora: agora);
    foreach (var ordem in new[] { mesma, anterior, empate, cancelada, noLimite, semPrazo })
        g.AtribuirTecnico(ordem.Id, "Ana Castro", agora);
    g.AtribuirTecnico(outra.Id, "Ana Castro Silva", agora);
    g.Avancar(cancelada.Id, StatusOrdem.Cancelada, agora);

    var referencia = agora.AddHours(3);
    var registro = g.ObterRegistro(anterior.Id);
    var retrato = g.Atrasadas(referencia, "  ana castro  ");
    SomenteLeitura(retrato);
    Verdadeiro(retrato.Select(o => o.Id).SequenceEqual(new[] { anterior.Id, mesma.Id, empate.Id }));
    Igual(5, g.Atrasadas(referencia).Count);
    Igual(5, g.Resumo(referencia).Atrasadas);
    Igual(registro, g.ObterRegistro(anterior.Id));
    Igual(0, g.Atrasadas(referencia, "Ana").Count);
    Lanca<ArgumentException>(() => g.Atrasadas(referencia, "  "));
    Lanca<ArgumentException>(() => g.Atrasadas(referencia, new string('a', 121)));

    g.RemoverTecnico(anterior.Id, agora);
    Igual(2, g.Atrasadas(referencia, "Ana Castro").Count);
    Igual(3, retrato.Count);
    Igual(semTecnico.Id, g.Atrasadas(referencia).Single(o => o.Id == semTecnico.Id).Id);
});

Testar("alterar validade apenas no rascunho com histórico íntegro", () =>
{
    var s = new OrcamentosService();
    var hoje = new DateOnly(2026, 12, 1);
    var instante = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    var o = s.Criar(1, hoje, hoje, instante);
    Lanca<ArgumentException>(() => s.AlterarValidade(o.Id, hoje.AddDays(-1), hoje, instante));
    Lanca<ArgumentException>(() => s.AlterarValidade(o.Id, hoje.AddDays(1), hoje, instante.AddSeconds(-1)));
    Igual(o, s.Obter(o.Id));
    var atualizado = s.AlterarValidade(o.Id, hoje.AddDays(2), hoje, instante);
    Igual(hoje.AddDays(2), atualizado.ValidoAte);
    Igual("ValidadeAlterada", atualizado.Historico.Last().Acao);
    Igual(hoje, o.ValidoAte);
    s.AdicionarItem(o.Id, TipoItem.Peca, "Item fictício", 1, 1m, instante);
    var enviado = s.Enviar(o.Id, hoje.AddDays(2), instante);
    Lanca<InvalidOperationException>(() => s.AlterarValidade(o.Id, hoje.AddDays(3), hoje, instante));
    Igual(enviado, s.Obter(o.Id));
});

Testar("cadastro integrado preserva cliente e equipamento referenciados mesmo após entrega", () =>
{
    var g = Preparar();
    var ordem = g.Abrir(1, 1, "Serviço fictício", agora: agora);
    var registro = g.ObterRegistro(ordem.Id);
    Lanca<InvalidOperationException>(() => g.Cadastro.ExcluirEquipamento(1));
    Igual(1, g.Cadastro.ObterEquipamento(registro.EquipamentoId).Id);
    g.Avancar(ordem.Id, StatusOrdem.EmExecucao, agora);
    g.Avancar(ordem.Id, StatusOrdem.Pronta, agora);
    g.Avancar(ordem.Id, StatusOrdem.Entregue, agora);
    Lanca<InvalidOperationException>(() => g.Cadastro.ExcluirEquipamento(1));
    Lanca<InvalidOperationException>(() => g.Cadastro.ExcluirCliente(1));
    Igual(1, g.Cadastro.ObterCliente(registro.ClienteId).Id);

    var cliente = g.Cadastro.CadastrarCliente("Outro fictício", "outro@example.test");
    var livre = g.Cadastro.CadastrarEquipamento(cliente.Id, "PC", "Marca", "Livre");
    g.Cadastro.ExcluirEquipamento(livre.Id);
    g.Cadastro.ExcluirCliente(cliente.Id);
    Igual(1, g.Cadastro.ListarClientes().Count);
});

Testar("abertura e exclusão concorrentes não deixam ordem órfã", () =>
{
    for (var i = 0; i < 50; i++)
    {
        var g = Preparar();
        OrdemServico? ordem = null;
        var excluido = false;
        using var inicio = new Barrier(2);
        Parallel.Invoke(
            () =>
            {
                inicio.SignalAndWait();
                try { ordem = g.Abrir(1, 1, "Fictícia", agora: agora); }
                catch (KeyNotFoundException) { }
            },
            () =>
            {
                inicio.SignalAndWait();
                try { g.Cadastro.ExcluirEquipamento(1); excluido = true; }
                catch (InvalidOperationException) { }
            });
        Verdadeiro((ordem is not null) != excluido);
        if (ordem is not null)
        {
            Igual(1, g.Cadastro.ObterEquipamento(g.ObterRegistro(ordem.Id).EquipamentoId).Id);
            Igual(1, g.Buscar().Count);
        }
        else Igual(0, g.Buscar().Count);
    }
});

Testar("orçamentos integrados validam vínculo também pelo serviço público", () =>
{
    var g = Preparar();
    Lanca<KeyNotFoundException>(() => g.Orcamentos.Criar(99, hoje, hoje, agora));
    Igual(0, g.Orcamentos.Listar().Count);
    var encerrada = g.Abrir(1, 1, "Fictícia", agora: agora);
    g.Avancar(encerrada.Id, StatusOrdem.Cancelada, agora);
    Lanca<InvalidOperationException>(() => g.Orcamentos.Criar(encerrada.Id, hoje, hoje, agora));
    var ativa = g.Abrir(1, 1, "Fictícia", agora: agora);
    var proposta = g.Orcamentos.Criar(ativa.Id, hoje, hoje, agora);
    Igual(1, proposta.Id);
    Igual(ativa.Id, proposta.OrdemId);
    Lanca<InvalidOperationException>(() => g.Avancar(ativa.Id, StatusOrdem.EmExecucao, agora));
});

Testar("ordem cancelada não permite editar ou enviar orçamento pendente", () =>
{
    var g = Preparar();
    var ordem = g.Abrir(1, 1, "Fictícia", agora: agora);
    var proposta = g.Orcamentos.Criar(ordem.Id, hoje, hoje, agora);
    proposta = g.Orcamentos.AdicionarItem(proposta.Id, TipoItem.Peca, "Peça fictícia", 1, 10, agora);
    var item = proposta.Itens.Single();
    g.Avancar(ordem.Id, StatusOrdem.Cancelada, agora);
    Lanca<InvalidOperationException>(() => g.Orcamentos.AdicionarItem(proposta.Id, TipoItem.Peca, "Outra", 1, 5, agora));
    Lanca<InvalidOperationException>(() => g.Orcamentos.AlterarItem(proposta.Id, item.Id, TipoItem.Peca, "Corrigida", 2, 10, agora));
    Lanca<InvalidOperationException>(() => g.Orcamentos.RemoverItem(proposta.Id, item.Id, agora));
    Lanca<InvalidOperationException>(() => g.Orcamentos.ConfigurarTributos(proposta.Id, 5, 10, agora));
    Lanca<InvalidOperationException>(() => g.Orcamentos.AlterarValidade(proposta.Id, hoje.AddDays(1), hoje, agora));
    Lanca<InvalidOperationException>(() => g.Orcamentos.Enviar(proposta.Id, hoje, agora));
    Igual(proposta, g.Orcamentos.Obter(proposta.Id));
    Igual(EstadoOrcamento.Expirado, g.Orcamentos.Expirar(proposta.Id, hoje.AddDays(1), agora.AddDays(1)).Estado);
});

Testar("ordem encerrada impede decisão tardia de orçamento enviado", () =>
{
    foreach (var destino in new[] { StatusOrdem.Cancelada, StatusOrdem.Entregue })
    {
        var g = Preparar();
        var ordem = g.Abrir(1, 1, "Fictícia", agora: agora);
        if (destino == StatusOrdem.Entregue)
            g.Avancar(ordem.Id, StatusOrdem.EmExecucao, agora);
        var proposta = g.Orcamentos.Criar(ordem.Id, hoje, hoje, agora);
        g.Orcamentos.AdicionarItem(proposta.Id, TipoItem.Peca, "Peça fictícia", 1, 10, agora);
        proposta = g.Orcamentos.Enviar(proposta.Id, hoje, agora);
        if (destino == StatusOrdem.Entregue)
            g.Avancar(ordem.Id, StatusOrdem.Pronta, agora);
        g.Avancar(ordem.Id, destino, agora);
        Lanca<InvalidOperationException>(() => g.Orcamentos.Decidir(proposta.Id, true, hoje, agora: agora));
        Lanca<InvalidOperationException>(() => g.Orcamentos.Decidir(proposta.Id, false, hoje, agora: agora));
        Igual(proposta, g.Orcamentos.Obter(proposta.Id));
        Igual(0m, g.Resumo(agora).ValorAprovado);
        Igual(EstadoOrcamento.Retirado, g.Orcamentos.Retirar(proposta.Id, hoje, "Encerrada", agora).Estado);
    }
});

Testar("CSV protege marcadores após BOM e variantes de largura inteira", () =>
{
    var g = new GestaoOficina();
    var cliente = g.Cadastro.CadastrarCliente("\uFEFF =1+1", "ficticio@example.test");
    var equip = g.Cadastro.CadastrarEquipamento(cliente.Id, "PC", "＝1+1", "Marca");
    var ordem = g.Abrir(cliente.Id, equip.Id, "Fictícia", agora: agora);
    g.AtribuirTecnico(ordem.Id, "\uFEFF @SUM(A1)", agora);
    var csv = g.ExportarCsv();
    Contem(csv, "\"'\uFEFF =1+1\"");
    Contem(csv, "\"'＝1+1 Marca\"");
    Contem(csv, "\"'\uFEFF @SUM(A1)\"");
    Igual("\uFEFF @SUM(A1)", g.ObterRegistro(ordem.Id).Tecnico);
});

Testar("CSV neutraliza controles bidi antes de detectar fórmulas", () =>
{
    var g = new GestaoOficina();
    const string nome = "\u202E=1+1\u202C";
    const string marca = "\u2066＋1\u2069";
    const string modelo = "Modelo 👩‍🔧\u2028Fictício";
    const string tecnico = "\u061C@SUM(A1)\u2029Técnico";
    var cliente = g.Cadastro.CadastrarCliente(nome, "fixture@example.test");
    var equip = g.Cadastro.CadastrarEquipamento(cliente.Id, "PC", marca, modelo);
    var ordem = g.Abrir(cliente.Id, equip.Id, "Descrição fictícia", agora: agora);
    g.AtribuirTecnico(ordem.Id, tecnico, agora);
    var csv = g.ExportarCsv(StatusOrdem.Aberta);
    Contem(csv, "\"' =1+1 \"");
    Contem(csv, "\"' ＋1  Modelo 👩‍🔧 Fictício\"");
    Contem(csv, "\"' @SUM(A1) Técnico\"");
    foreach (var controle in new[] { '\u202E', '\u202C', '\u2066', '\u2069', '\u061C', '\u2028', '\u2029' })
        Verdadeiro(!csv.Contains(controle));
    Igual(nome, g.Cadastro.ObterCliente(cliente.Id).Nome);
    Igual(marca, g.Cadastro.ObterEquipamento(equip.Id).Marca);
    Igual(modelo, g.Cadastro.ObterEquipamento(equip.Id).Modelo);
    Igual(tecnico, g.ObterRegistro(ordem.Id).Tecnico);
    Igual(ordem, g.ObterOrdem(ordem.Id));
});

Testar("CSV neutraliza controles de terminal antes de proteger fórmulas", () =>
{
    var g = new GestaoOficina();
    const string nome = "\u001B=1+1\u007F";
    const string marca = "\u0000＋1";
    const string modelo = "Modelo\u0085Fictício";
    const string tecnico = "Equipe\u0007 👩‍🔧";
    var cliente = g.Cadastro.CadastrarCliente(nome, "controle@example.test");
    var equip = g.Cadastro.CadastrarEquipamento(cliente.Id, "PC", marca, modelo);
    var ordem = g.Abrir(cliente.Id, equip.Id, "Descrição fictícia", agora: agora);
    g.AtribuirTecnico(ordem.Id, tecnico, agora);
    var csv = g.ExportarCsv();
    Contem(csv, "\"' =1+1 \"");
    Contem(csv, "\"' ＋1 Modelo Fictício\"");
    Contem(csv, "\"Equipe  👩‍🔧\"");
    foreach (var controle in new[] { '\u001B', '\u007F', '\u0000', '\u0085', '\u0007' })
        Verdadeiro(!csv.Contains(controle));
    Igual(nome, g.Cadastro.ObterCliente(cliente.Id).Nome);
    Igual(marca, g.Cadastro.ObterEquipamento(equip.Id).Marca);
    Igual(modelo, g.Cadastro.ObterEquipamento(equip.Id).Modelo);
    Igual(tecnico, g.ObterRegistro(ordem.Id).Tecnico);
    Igual(ordem, g.ObterOrdem(ordem.Id));
});

Testar("busca por técnico explícito vazio falha em vez de devolver toda a oficina", () =>
{
    var g = new GestaoOficina();
    var cliente = g.Cadastro.CadastrarCliente("Cliente Fictício", "filtro@example.test");
    var equipamento = g.Cadastro.CadastrarEquipamento(cliente.Id, "PC", "Marca", "Modelo");
    var a = g.Abrir(cliente.Id, equipamento.Id, "Ordem A", agora: agora);
    var b = g.Abrir(cliente.Id, equipamento.Id, "Ordem B", agora: agora);
    g.AtribuirTecnico(a.Id, "Técnico A", agora);
    g.AtribuirTecnico(b.Id, "Técnico B", agora);

    Igual(2, g.Buscar().Count);
    Igual(a.Id, g.Buscar(tecnico: "  TÉCNICO a  ").Single().Id);
    Igual(0, g.Buscar(tecnico: "Nome inexistente").Count);
    foreach (var invalido in new[] { "", " ", "\t\r\n", new string('x', 121) })
        Lanca<ArgumentException>(() => g.Buscar(tecnico: invalido));
    Igual(2, g.Buscar().Count);
});

Testar("busca de clientes rejeita filtro inválido sem divulgar toda a lista", () =>
{
    var cadastro = new CadastroOficina();
    var a = cadastro.CadastrarCliente("Cliente Exemplo A", "a@example.test");
    cadastro.CadastrarCliente("Cliente Exemplo B", "b@example.test");
    Igual(2, cadastro.ListarClientes().Count);
    Igual(a.Id, cadastro.ListarClientes("  A@EXAMPLE.TEST  ").Single().Id);
    Igual(0, cadastro.ListarClientes("Inexistente").Count);
    foreach (var invalido in new[] { "", " ", "\t\r\n", new string('x', 255) })
        Lanca<ArgumentException>(() => cadastro.ListarClientes(invalido));
    Igual(2, cadastro.ListarClientes(null).Count);
});

Testar("busca de equipamentos rejeita filtro inválido mesmo com cliente selecionado", () =>
{
    var cadastro = new CadastroOficina();
    var a = cadastro.CadastrarCliente("Cliente Exemplo A", "a@example.test");
    var b = cadastro.CadastrarCliente("Cliente Exemplo B", "b@example.test");
    var equip = cadastro.CadastrarEquipamento(a.Id, "PC", "Marca", "Modelo A");
    cadastro.CadastrarEquipamento(a.Id, "PC", "Marca", "Modelo B");
    cadastro.CadastrarEquipamento(b.Id, "PC", "Marca", "Modelo C");
    Igual(3, cadastro.ListarEquipamentos().Count);
    Igual(2, cadastro.ListarEquipamentos(a.Id).Count);
    Igual(equip.Id, cadastro.ListarEquipamentos(busca: "  MODELO A  ").Single().Id);
    Igual(0, cadastro.ListarEquipamentos(b.Id, "Modelo A").Count);
    foreach (var invalido in new[] { "", " ", "\t\r\n", new string('x', 121) })
    {
        Lanca<ArgumentException>(() => cadastro.ListarEquipamentos(busca: invalido));
        Lanca<ArgumentException>(() => cadastro.ListarEquipamentos(a.Id, invalido));
    }
    Igual(3, cadastro.ListarEquipamentos(busca: null).Count);
});

Testar("planejamento classifica carga por prioridade e janela inclusiva sem expor detalhes", () =>
{
    var g = new GestaoOficina();
    var c = g.Cadastro.CadastrarCliente("Cliente Fictício Privado", "cliente@example.test");
    var e = g.Cadastro.CadastrarEquipamento(c.Id, "PC", "Marca", "Modelo");
    var inicio = agora.AddDays(2);
    var fim = inicio.AddDays(7);
    OrdemServico Criar(PrioridadeOrdem p, DateTimeOffset? prazo) =>
        g.Abrir(c.Id, e.Id, "Descrição privada", p, prazo, agora);
    var atrasada = Criar(PrioridadeOrdem.Urgente, inicio.AddTicks(-1));
    var hoje = Criar(PrioridadeOrdem.Urgente, inicio);
    var limite = Criar(PrioridadeOrdem.Urgente, fim);
    Criar(PrioridadeOrdem.Urgente, fim.AddTicks(1));
    Criar(PrioridadeOrdem.Urgente, null);
    var fechada = Criar(PrioridadeOrdem.Urgente, inicio);
    g.Avancar(fechada.Id, StatusOrdem.Cancelada, agora);
    g.AtribuirTecnico(atrasada.Id, "Técnico privado", agora);
    g.Avancar(hoje.Id, StatusOrdem.EmExecucao, agora);
    g.Avancar(limite.Id, StatusOrdem.EmExecucao, agora);
    g.Avancar(limite.Id, StatusOrdem.Pronta, agora);
    var antes = g.ObterRegistro(atrasada.Id);
    var carga = g.PlanejarCarga(inicio, fim);
    Igual(4, carga.Count);
    Igual(PrioridadeOrdem.Urgente, carga[0].Prioridade);
    Igual(new CargaPorPrioridade(PrioridadeOrdem.Urgente, 5, 1, 2, 1, 1, 4), carga[0]);
    Igual(new CargaPorPrioridade(PrioridadeOrdem.Baixa, 0, 0, 0, 0, 0, 0), carga[3]);
    SomenteLeitura(carga);
    Igual(antes, g.ObterRegistro(atrasada.Id));
    g.RemoverPrazo(atrasada.Id, agora);
    Igual(1, carga[0].Atrasadas);
    Igual(0, g.PlanejarCarga(inicio, fim)[0].Atrasadas);
});

Testar("planejamento rejeita intervalo invertido e conta instante equivalente", () =>
{
    var g = new GestaoOficina();
    Lanca<ArgumentException>(() => g.PlanejarCarga(agora, agora.AddTicks(-1)));
    var c = g.Cadastro.CadastrarCliente("Fictício", "cliente@example.test");
    var e = g.Cadastro.CadastrarEquipamento(c.Id, "PC", "Marca", "Modelo");
    g.Abrir(c.Id, e.Id, "Serviço", PrioridadeOrdem.Alta, agora, agora);
    var carga = g.PlanejarCarga(agora, agora.ToOffset(TimeSpan.FromHours(-3)));
    Igual(new CargaPorPrioridade(PrioridadeOrdem.Alta, 1, 0, 1, 0, 0, 1), carga[1]);
});

Testar("planejamento vazio retorna quatro categorias zeradas", () =>
{
    var g = new GestaoOficina();
    var carga = g.PlanejarCarga(agora, agora);
    Igual(4, carga.Count);
    Verdadeiro(carga.All(c => c.Total == 0 && c.Atrasadas == 0 && c.NaJanela == 0
        && c.AposJanela == 0 && c.SemPrazo == 0 && c.SemTecnico == 0));
});

Testar("resumo de encerramentos usa instante do movimento e separa prazos da entrega", () =>
{
    var g = new GestaoOficina();
    var c = g.Cadastro.CadastrarCliente("Cliente fictício", "cliente@example.test");
    var e = g.Cadastro.CadastrarEquipamento(c.Id, "PC", "Marca", "Modelo");
    var inicio = agora.AddDays(1);
    var fim = inicio.AddDays(1);
    OrdemServico Entregar(DateTimeOffset? prazo, DateTimeOffset instante)
    {
        var o = g.Abrir(c.Id, e.Id, "Serviço fictício", prazo: prazo, agora: agora);
        g.Avancar(o.Id, StatusOrdem.EmExecucao, agora);
        g.Avancar(o.Id, StatusOrdem.Pronta, agora);
        return g.Avancar(o.Id, StatusOrdem.Entregue, instante);
    }
    var pontual = Entregar(inicio, inicio.ToOffset(TimeSpan.FromHours(-3)));
    Entregar(inicio, fim);
    Entregar(null, fim);
    Entregar(inicio, inicio.AddTicks(-1));
    Entregar(fim, fim.AddTicks(1));
    var cancelada = g.Abrir(c.Id, e.Id, "Cancelada", agora: agora);
    g.Avancar(cancelada.Id, StatusOrdem.Cancelada, fim);
    g.Abrir(c.Id, e.Id, "Ainda aberta", agora: agora);
    // Uma nota posterior não é um novo encerramento.
    g.Anotar(pontual.Id, "Autor fictício", "Nota", fim.AddDays(2));
    var antes = g.ObterRegistro(pontual.Id);
    Igual(new EncerramentosOficina(4, 3, 1, 1, 1, 1), g.ResumoEncerramentos(inicio, fim));
    Igual(antes, g.ObterRegistro(pontual.Id));
});

Testar("resumo de encerramentos vazio e intervalo de um instante", () =>
{
    var g = new GestaoOficina();
    Igual(new EncerramentosOficina(0, 0, 0, 0, 0, 0), g.ResumoEncerramentos(agora, agora));
    Lanca<ArgumentException>(() => g.ResumoEncerramentos(agora, agora.AddTicks(-1)));
    var c = g.Cadastro.CadastrarCliente("Cliente fictício", "cliente@example.test");
    var e = g.Cadastro.CadastrarEquipamento(c.Id, "PC", "Marca", "Modelo");
    var o = g.Abrir(c.Id, e.Id, "Serviço fictício", agora: agora);
    g.Avancar(o.Id, StatusOrdem.Cancelada, agora);
    Igual(new EncerramentosOficina(1, 0, 1, 0, 0, 0),
        g.ResumoEncerramentos(agora, agora.ToOffset(TimeSpan.FromHours(2))));
});

Testar("tempo de entrega considera abertura e entrega efetiva, sem contar cancelamentos", () =>
{
    var g = new GestaoOficina();
    var c = g.Cadastro.CadastrarCliente("Cliente fictício", "cliente@example.test");
    var e = g.Cadastro.CadastrarEquipamento(c.Id, "PC", "Marca", "Modelo");
    var inicio = agora.AddDays(1);
    var fim = inicio.AddDays(1);
    OrdemServico Entregar(DateTimeOffset aberta, DateTimeOffset entregue)
    {
        var o = g.Abrir(c.Id, e.Id, "Serviço fictício", agora: aberta);
        g.Avancar(o.Id, StatusOrdem.EmExecucao, aberta);
        g.Avancar(o.Id, StatusOrdem.Pronta, aberta);
        return g.Avancar(o.Id, StatusOrdem.Entregue, entregue);
    }
    var o = Entregar(inicio.AddTicks(-3), inicio.ToOffset(TimeSpan.FromHours(-3)));
    Entregar(fim.AddTicks(-4), fim);
    Entregar(inicio.AddTicks(-2), inicio.AddTicks(-1));
    Entregar(fim, fim.AddTicks(1));
    var cancelada = g.Abrir(c.Id, e.Id, "Cancelada", agora: inicio);
    g.Avancar(cancelada.Id, StatusOrdem.Cancelada, inicio);
    g.Abrir(c.Id, e.Id, "Pendente", agora: inicio);
    g.Anotar(o.Id, "Autor fictício", "Nota posterior", fim.AddDays(1));
    var antes = g.ObterRegistro(o.Id);
    Igual(new TempoEntregaOficina(2, TimeSpan.FromTicks(3), TimeSpan.FromTicks(4), TimeSpan.FromTicks(3)),
        g.ResumoTempoEntrega(inicio, fim));
    Igual(antes, g.ObterRegistro(o.Id));
});

Testar("tempo de entrega vazio não inventa duração e rejeita janela invertida", () =>
{
    var g = new GestaoOficina();
    Igual(new TempoEntregaOficina(0, null, null, null), g.ResumoTempoEntrega(agora, agora));
    Lanca<ArgumentException>(() => g.ResumoTempoEntrega(agora, agora.AddTicks(-1)));
});

Testar("tempo de entrega calcula média sem overflow de soma em ticks", () =>
{
    var g = new GestaoOficina();
    var c = g.Cadastro.CadastrarCliente("Cliente fictício", "cliente@example.test");
    var e = g.Cadastro.CadastrarEquipamento(c.Id, "PC", "Marca", "Modelo");
    var inicio = DateTimeOffset.MinValue;
    var fim = DateTimeOffset.MaxValue;
    for (int i = 0; i < 4; i++)
    {
        var o = g.Abrir(c.Id, e.Id, "Serviço fictício", agora: inicio);
        g.Avancar(o.Id, StatusOrdem.EmExecucao, inicio);
        g.Avancar(o.Id, StatusOrdem.Pronta, inicio);
        g.Avancar(o.Id, StatusOrdem.Entregue, fim);
    }
    var duracao = fim - inicio;
    Igual(new TempoEntregaOficina(4, duracao, duracao, duracao), g.ResumoTempoEntrega(fim, fim));
});

Console.WriteLine($"Oficina Digital: {executados} testes aprovados, {falhas.Count} falhas.");
if (falhas.Count > 0)
    throw new Exception(string.Join(Environment.NewLine, falhas));
