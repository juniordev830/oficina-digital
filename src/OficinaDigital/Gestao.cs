using System.Collections.Immutable;
using System.Text;

namespace OficinaDigital;

public enum PrioridadeOrdem
{
    Baixa,
    Normal,
    Alta,
    Urgente
}

public sealed record RegistroOrdem(
    int OrdemId,
    int ClienteId,
    int EquipamentoId,
    PrioridadeOrdem Prioridade,
    string? Tecnico,
    DateTimeOffset AbertaEm,
    DateTimeOffset? Prazo,
    IReadOnlyList<NotaOrdem> Notas,
    IReadOnlyList<MovimentoOrdem> Historico);

public sealed record NotaOrdem(DateTimeOffset Quando, string Autor, string Texto);
public sealed record MovimentoOrdem(DateTimeOffset Quando, string Evento, string? Detalhe);

public sealed record ResumoOficina(
    int Total,
    int Abertas,
    int EmExecucao,
    int Prontas,
    int Entregues,
    int Canceladas,
    int Atrasadas,
    decimal ValorAprovado);

/// <summary>Retrato somente de contagens, sem valores monetários nem registros individuais.</summary>
public sealed record ContagensOficina(
    int Total,
    int Abertas,
    int EmExecucao,
    int Prontas,
    int Entregues,
    int Canceladas,
    int Atrasadas);

/// <summary>Contagens de ordens ativas por prioridade, sem dados individuais.</summary>
public sealed record CargaPorPrioridade(
    PrioridadeOrdem Prioridade,
    int Total,
    int Atrasadas,
    int NaJanela,
    int AposJanela,
    int SemPrazo,
    int SemTecnico);

/// <summary>Contagens de ordens encerradas em um intervalo, sem detalhes individuais.</summary>
public sealed record EncerramentosOficina(
    int Total, int Entregues, int Canceladas,
    int EntreguesNoPrazo, int EntreguesAtrasadas, int EntreguesSemPrazo);

/// <summary>Duração decorrida entre abertura e entrega efetiva; nulos quando não há entregas.</summary>
public sealed record TempoEntregaOficina(
    int Total, TimeSpan? Menor, TimeSpan? Maior, TimeSpan? Media);

public sealed class GestaoOficina
{
    private readonly object _gate = new();
    private readonly OficinaService _ordens = new();
    private readonly Dictionary<int, RegistroOrdem> _registros = new();

    public CadastroOficina Cadastro { get; }
    public OrcamentosService Orcamentos { get; }

    public GestaoOficina()
    {
        Cadastro = new CadastroOficina(_gate,
            id => _registros.Values.Any(r => r.EquipamentoId == id));
        Orcamentos = new OrcamentosService(_gate, ValidarOrdemParaOrcamento);
    }

    private void ValidarOrdemParaOrcamento(int ordemId)
    {
        RegistroInterno(ordemId);
        if (_ordens.Obter(ordemId).Status is StatusOrdem.Entregue or StatusOrdem.Cancelada)
            throw new InvalidOperationException("Ordem encerrada.");
    }

    public OrdemServico Abrir(int clienteId, int equipamentoId, string descricao,
        PrioridadeOrdem prioridade = PrioridadeOrdem.Normal,
        DateTimeOffset? prazo = null, DateTimeOffset? agora = null)
    {
        if (!Enum.IsDefined(prioridade))
            throw new ArgumentOutOfRangeException(nameof(prioridade));
        var instante = agora ?? DateTimeOffset.UtcNow;
        if (prazo is not null && prazo < instante)
            throw new ArgumentException("Prazo anterior à abertura.", nameof(prazo));
        var texto = Validation.Required(descricao, nameof(descricao), 1000);
        lock (_gate)
        {
            var cliente = Cadastro.ObterCliente(clienteId);
            var equipamento = Cadastro.ObterEquipamento(equipamentoId);
            if (equipamento.ClienteId != clienteId)
                throw new InvalidOperationException("Equipamento não pertence ao cliente.");
            var ordem = _ordens.AbrirOrdem(cliente.Nome,
                $"{equipamento.Marca} {equipamento.Modelo}", texto);
            _registros.Add(ordem.Id, new RegistroOrdem(
                ordem.Id, clienteId, equipamentoId, prioridade, null, instante, prazo,
                ImmutableList<NotaOrdem>.Empty,
                ImmutableList.Create(new MovimentoOrdem(instante, "Aberta", null))));
            return ordem;
        }
    }

    public OrdemServico ObterOrdem(int id)
    {
        lock (_gate)
            return _ordens.Obter(id);
    }

    public RegistroOrdem ObterRegistro(int id)
    {
        lock (_gate) return RegistroInterno(id);
    }

    private RegistroOrdem RegistroInterno(int id)
    {
        return _registros.TryGetValue(id, out var registro)
            ? registro : throw new KeyNotFoundException($"Ordem {id} não encontrada.");
    }

    private static void ValidarDataDoMovimento(RegistroOrdem registro, DateTimeOffset instante)
    {
        if (instante < registro.Historico[^1].Quando)
            throw new ArgumentException("Movimento anterior ao último registro da ordem.", nameof(instante));
    }

    private RegistroOrdem AtualizarRegistro(RegistroOrdem anterior,
        string evento, string? detalhe, DateTimeOffset instante,
        Func<RegistroOrdem, RegistroOrdem> atualizar)
    {
        ValidarDataDoMovimento(anterior, instante);
        var novo = atualizar(anterior);
        novo = novo with
        {
            Historico = anterior.Historico.ToImmutableList().Add(
                new MovimentoOrdem(instante, evento, detalhe))
        };
        _registros[anterior.OrdemId] = novo;
        return novo;
    }

    public RegistroOrdem AtribuirTecnico(int ordemId, string tecnico,
        DateTimeOffset? agora = null)
    {
        var nome = Validation.Required(tecnico, nameof(tecnico), 120);
        lock (_gate)
        {
            var registro = RegistroInterno(ordemId);
            if (ObterOrdem(ordemId).Status is StatusOrdem.Entregue or StatusOrdem.Cancelada)
                throw new InvalidOperationException("Ordem encerrada.");
            return AtualizarRegistro(registro, "TecnicoAtribuido", nome,
                agora ?? DateTimeOffset.UtcNow, r => r with { Tecnico = nome });
        }
    }

    /// <summary>Remove o técnico de uma ordem ativa sem mudar seu status.</summary>
    public RegistroOrdem RemoverTecnico(int ordemId, DateTimeOffset? agora = null)
    {
        lock (_gate)
        {
            var registro = RegistroInterno(ordemId);
            if (_ordens.Obter(ordemId).Status is StatusOrdem.Entregue or StatusOrdem.Cancelada)
                throw new InvalidOperationException("Ordem encerrada.");
            if (registro.Tecnico is null)
                return registro;
            return AtualizarRegistro(registro, "TecnicoRemovido", registro.Tecnico,
                agora ?? DateTimeOffset.UtcNow, r => r with { Tecnico = null });
        }
    }

    public RegistroOrdem DefinirPrazo(int ordemId, DateTimeOffset prazo,
        DateTimeOffset? agora = null)
    {
        lock (_gate)
        {
            var registro = RegistroInterno(ordemId);
            if (prazo < registro.AbertaEm)
                throw new ArgumentException("Prazo anterior à abertura.", nameof(prazo));
            if (ObterOrdem(ordemId).Status is StatusOrdem.Entregue or StatusOrdem.Cancelada)
                throw new InvalidOperationException("Ordem encerrada.");
            return AtualizarRegistro(registro, "PrazoAlterado", prazo.ToString("O"),
                agora ?? DateTimeOffset.UtcNow, r => r with { Prazo = prazo });
        }
    }

    /// <summary>Retira o prazo de uma ordem ativa, registrando o valor anterior.</summary>
    public RegistroOrdem RemoverPrazo(int ordemId, DateTimeOffset? agora = null)
    {
        lock (_gate)
        {
            var registro = RegistroInterno(ordemId);
            if (_ordens.Obter(ordemId).Status is StatusOrdem.Entregue or StatusOrdem.Cancelada)
                throw new InvalidOperationException("Ordem encerrada.");
            if (registro.Prazo is not { } prazoAnterior)
                return registro;
            return AtualizarRegistro(registro, "PrazoRemovido", prazoAnterior.ToString("O"),
                agora ?? DateTimeOffset.UtcNow, r => r with { Prazo = null });
        }
    }

    public RegistroOrdem AlterarPrioridade(int ordemId, PrioridadeOrdem prioridade,
        DateTimeOffset? agora = null)
    {
        if (!Enum.IsDefined(prioridade))
            throw new ArgumentOutOfRangeException(nameof(prioridade));
        lock (_gate)
        {
            var registro = RegistroInterno(ordemId);
            if (ObterOrdem(ordemId).Status is StatusOrdem.Entregue or StatusOrdem.Cancelada)
                throw new InvalidOperationException("Ordem encerrada.");
            return AtualizarRegistro(registro, "PrioridadeAlterada", prioridade.ToString(),
                agora ?? DateTimeOffset.UtcNow, r => r with { Prioridade = prioridade });
        }
    }

    public RegistroOrdem Anotar(int ordemId, string autor, string texto,
        DateTimeOffset? agora = null)
    {
        var nome = Validation.Required(autor, nameof(autor), 120);
        var nota = Validation.Required(texto, nameof(texto), 2000);
        var instante = agora ?? DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var registro = RegistroInterno(ordemId);
            return AtualizarRegistro(registro, "NotaAdicionada", nome, instante,
                r => r with
                {
                    Notas = r.Notas.ToImmutableList().Add(new NotaOrdem(instante, nome, nota))
                });
        }
    }

    public OrdemServico Avancar(int ordemId, StatusOrdem status,
        DateTimeOffset? agora = null)
    {
        lock (_gate)
        {
            var registro = RegistroInterno(ordemId);
            var atual = ObterOrdem(ordemId);
            if (status == StatusOrdem.EmExecucao && atual.Status == StatusOrdem.Aberta)
            {
                var orcamentos = Orcamentos.Listar(ordemId);
                if (orcamentos.Count > 0 && !orcamentos.Any(o =>
                    o.Estado == EstadoOrcamento.Aprovado))
                    throw new InvalidOperationException("Orçamento exige aprovação.");
            }
            var instante = agora ?? DateTimeOffset.UtcNow;
            if (status != atual.Status)
                ValidarDataDoMovimento(registro, instante);
            var nova = _ordens.AtualizarStatus(ordemId, status);
            if (nova.Status != atual.Status)
                AtualizarRegistro(registro, "StatusAlterado", status.ToString(), instante, r => r);
            return nova;
        }
    }

    public Orcamento CriarOrcamento(int ordemId, DateOnly validoAte, DateOnly hoje,
        DateTimeOffset? agora = null)
        => Orcamentos.Criar(ordemId, validoAte, hoje, agora);

    public IReadOnlyList<OrdemServico> Buscar(StatusOrdem? status = null,
        int? clienteId = null, int? equipamentoId = null, PrioridadeOrdem? prioridade = null,
        string? tecnico = null)
    {
        // null é a omissão deliberada do filtro; um nome fornecido, porém
        // inválido, não pode ampliar a consulta para todas as ordens.
        var nome = tecnico is null ? null : Validation.Required(tecnico, nameof(tecnico), 120);
        lock (_gate)
        {
            var query = _ordens.Listar().AsEnumerable();
            if (status is not null) query = query.Where(o => o.Status == status.Value);
            if (clienteId is not null)
                query = query.Where(o => _registros[o.Id].ClienteId == clienteId);
            if (equipamentoId is not null)
                query = query.Where(o => _registros[o.Id].EquipamentoId == equipamentoId);
            if (prioridade is not null)
                query = query.Where(o => _registros[o.Id].Prioridade == prioridade);
            if (nome is not null)
                query = query.Where(o => string.Equals(_registros[o.Id].Tecnico,
                    nome, StringComparison.OrdinalIgnoreCase));
            return Array.AsReadOnly(query.OrderBy(o => o.Id).ToArray());
        }
    }

    /// <summary>Lista ordens prontas, em execução e abertas, nessa ordem.</summary>
    public IReadOnlyList<OrdemServico> ListarPendentes()
    {
        var ordens = _ordens.Listar();
        return Array.AsReadOnly(ordens
            .Where(o => o.Status is StatusOrdem.Pronta or StatusOrdem.EmExecucao or StatusOrdem.Aberta)
            .OrderBy(o => o.Status switch
            {
                StatusOrdem.Pronta => 0,
                StatusOrdem.EmExecucao => 1,
                _ => 2
            })
            .ThenBy(o => o.Id)
            .ToArray());
    }

    /// <summary>Consulta ordens não encerradas e ainda sem técnico, por ID.</summary>
    public IReadOnlyList<OrdemServico> ListarSemTecnico()
    {
        lock (_gate)
        {
            return Array.AsReadOnly(_ordens.Listar()
                .Where(o => o.Status is not (StatusOrdem.Entregue or StatusOrdem.Cancelada)
                    && _registros[o.Id].Tecnico is null)
                .OrderBy(o => o.Id)
                .ToArray());
        }
    }

    /// <summary>Consulta ordens não encerradas e ainda sem prazo, por ID.</summary>
    public IReadOnlyList<OrdemServico> ListarSemPrazo() => ConsultarSemPrazo(null);

    /// <summary>Consulta ordens ativas sem prazo atribuídas ao técnico informado.</summary>
    public IReadOnlyList<OrdemServico> ListarSemPrazo(string tecnico) =>
        ConsultarSemPrazo(Validation.Required(tecnico, nameof(tecnico), 120));

    private IReadOnlyList<OrdemServico> ConsultarSemPrazo(string? tecnico)
    {
        lock (_gate)
        {
            return Array.AsReadOnly(_ordens.Listar()
                .Where(o => o.Status is not (StatusOrdem.Entregue or StatusOrdem.Cancelada)
                    && _registros[o.Id].Prazo is null
                    && (tecnico is null || string.Equals(_registros[o.Id].Tecnico, tecnico, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(o => o.Id)
                .ToArray());
        }
    }

    /// <summary>Busca uma parte do nome do equipamento, incluindo ordens encerradas.</summary>
    public IReadOnlyList<OrdemServico> BuscarPorEquipamento(string termo)
    {
        // Compartilha a validação Unicode dos outros filtros, sem alterar
        // o limite histórico desta consulta por nome composto.
        var texto = Validation.Required(termo, nameof(termo), int.MaxValue);
        var ordens = _ordens.Listar();
        return Array.AsReadOnly(ordens
            .Where(o => o.Equipamento.Contains(texto, StringComparison.OrdinalIgnoreCase))
            .OrderBy(o => o.Id)
            .ToArray());
    }

    public IReadOnlyList<OrdemServico> Atrasadas(DateTimeOffset agora) =>
        ConsultarAtrasadas(agora, null);

    /// <summary>Lista as ordens atrasadas atribuídas a um técnico específico.</summary>
    public IReadOnlyList<OrdemServico> Atrasadas(DateTimeOffset agora, string tecnico) =>
        ConsultarAtrasadas(agora, Validation.Required(tecnico, nameof(tecnico), 120));

    private IReadOnlyList<OrdemServico> ConsultarAtrasadas(DateTimeOffset agora, string? tecnico)
    {
        lock (_gate)
            return Array.AsReadOnly(_ordens.Listar().Where(o =>
                o.Status is not (StatusOrdem.Entregue or StatusOrdem.Cancelada)
                && _registros[o.Id].Prazo is { } prazo && prazo < agora
                && (tecnico is null || string.Equals(_registros[o.Id].Tecnico,
                    tecnico, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(o => _registros[o.Id].Prazo)
                .ThenBy(o => o.Id)
                .ToArray());
    }

    /// <summary>Lista ordens não encerradas com prazo no intervalo inclusivo.</summary>
    public IReadOnlyList<OrdemServico> ProximosVencimentos(DateTimeOffset inicio, DateTimeOffset fim) =>
        ConsultarVencimentos(inicio, fim, null);

    /// <summary>Lista vencimentos no intervalo inclusivo para o técnico informado.</summary>
    public IReadOnlyList<OrdemServico> ProximosVencimentos(DateTimeOffset inicio,
        DateTimeOffset fim, string tecnico) =>
        ConsultarVencimentos(inicio, fim, Validation.Required(tecnico, nameof(tecnico), 120));

    private IReadOnlyList<OrdemServico> ConsultarVencimentos(DateTimeOffset inicio,
        DateTimeOffset fim, string? tecnico)
    {
        if (fim < inicio)
            throw new ArgumentException("Fim anterior ao início do intervalo.", nameof(fim));
        lock (_gate)
        {
            return Array.AsReadOnly(_ordens.Listar()
                .Where(o => o.Status is not (StatusOrdem.Entregue or StatusOrdem.Cancelada)
                    && _registros[o.Id].Prazo is { } prazo && prazo >= inicio && prazo <= fim
                    && (tecnico is null || string.Equals(_registros[o.Id].Tecnico,
                        tecnico, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(o => _registros[o.Id].Prazo)
                .ThenBy(o => o.Id)
                .ToArray());
        }
    }

    /// <summary>Planeja a carga ativa por prioridade, da urgente à baixa.</summary>
    /// <remarks>Os limites da janela são inclusivos; a contagem sem técnico
    /// pode sobrepor qualquer faixa de prazo. Não altera as ordens.</remarks>
    public IReadOnlyList<CargaPorPrioridade> PlanejarCarga(
        DateTimeOffset inicio, DateTimeOffset fim)
    {
        if (fim < inicio)
            throw new ArgumentException("Fim anterior ao início do intervalo.", nameof(fim));

        lock (_gate)
        {
            var prioridades = Enum.GetValues<PrioridadeOrdem>().OrderDescending().ToArray();
            var contagens = prioridades.ToDictionary(p => p,
                p => new CargaPorPrioridade(p, 0, 0, 0, 0, 0, 0));
            foreach (var ordem in _ordens.Listar())
            {
                if (ordem.Status is StatusOrdem.Entregue or StatusOrdem.Cancelada)
                    continue;

                var registro = _registros[ordem.Id];
                var atual = contagens[registro.Prioridade];
                var prazo = registro.Prazo;
                contagens[registro.Prioridade] = atual with
                {
                    Total = atual.Total + 1,
                    Atrasadas = atual.Atrasadas + (prazo < inicio ? 1 : 0),
                    NaJanela = atual.NaJanela + (prazo >= inicio && prazo <= fim ? 1 : 0),
                    AposJanela = atual.AposJanela + (prazo > fim ? 1 : 0),
                    SemPrazo = atual.SemPrazo + (prazo is null ? 1 : 0),
                    SemTecnico = atual.SemTecnico + (registro.Tecnico is null ? 1 : 0)
                };
            }
            return Array.AsReadOnly(prioridades.Select(p => contagens[p]).ToArray());
        }
    }

    /// <summary>Conta encerramentos pelo instante efetivo da transição, em intervalo inclusivo.</summary>
    /// <remarks>A pontualidade usa o prazo vigente no encerramento (imutável após
    /// entrega). Cancelamentos não entram nas faixas de pontualidade.</remarks>
    public EncerramentosOficina ResumoEncerramentos(DateTimeOffset inicio, DateTimeOffset fim)
    {
        if (fim < inicio)
            throw new ArgumentException("Fim anterior ao início do intervalo.", nameof(fim));
        lock (_gate)
        {
            int entregues = 0, canceladas = 0, noPrazo = 0, atrasadas = 0, semPrazo = 0;
            foreach (var ordem in _ordens.Listar())
            {
                if (ordem.Status is not (StatusOrdem.Entregue or StatusOrdem.Cancelada))
                    continue;
                var registro = _registros[ordem.Id];
                // Notas podem ser acrescentadas após o encerramento.
                var encerradaEm = registro.Historico.Last(m => m.Evento == "StatusAlterado").Quando;
                if (encerradaEm < inicio || encerradaEm > fim)
                    continue;
                if (ordem.Status == StatusOrdem.Cancelada)
                {
                    canceladas++;
                    continue;
                }
                entregues++;
                if (registro.Prazo is not { } prazo)
                    semPrazo++;
                else if (encerradaEm <= prazo)
                    noPrazo++;
                else
                    atrasadas++;
            }
            return new EncerramentosOficina(entregues + canceladas, entregues, canceladas,
                noPrazo, atrasadas, semPrazo);
        }
    }

    /// <summary>Tempo decorrido das entregas efetivas em intervalo inclusivo, sem dados individuais.</summary>
    /// <remarks>Não mede horas trabalhadas. A média descarta frações de tick;
    /// sem entregas, as três durações são nulas. Cancelamentos não entram no cálculo.</remarks>
    public TempoEntregaOficina ResumoTempoEntrega(DateTimeOffset inicio, DateTimeOffset fim)
    {
        if (fim < inicio)
            throw new ArgumentException("Fim anterior ao início do intervalo.", nameof(fim));
        lock (_gate)
        {
            var total = 0;
            long menor = long.MaxValue, maior = 0;
            decimal soma = 0;
            foreach (var ordem in _ordens.Listar())
            {
                if (ordem.Status != StatusOrdem.Entregue)
                    continue;
                var registro = _registros[ordem.Id];
                var entregueEm = registro.Historico.Last(m => m.Evento == "StatusAlterado").Quando;
                if (entregueEm < inicio || entregueEm > fim)
                    continue;
                var ticks = (entregueEm - registro.AbertaEm).Ticks;
                total++;
                menor = Math.Min(menor, ticks);
                maior = Math.Max(maior, ticks);
                soma += ticks;
            }
            return total == 0
                ? new TempoEntregaOficina(0, null, null, null)
                : new TempoEntregaOficina(total, TimeSpan.FromTicks(menor),
                    TimeSpan.FromTicks(maior), TimeSpan.FromTicks((long)(soma / total)));
        }
    }

    /// <summary>Indicadores operacionais sem calcular ou divulgar valores aprovados.</summary>
    public ContagensOficina ResumoOperacional(DateTimeOffset agora)
    {
        lock (_gate) return ContarOrdens(agora);
    }

    public ResumoOficina Resumo(DateTimeOffset agora)
    {
        lock (_gate)
        {
            var resumo = ContarOrdens(agora);
            return new ResumoOficina(resumo.Total, resumo.Abertas, resumo.EmExecucao,
                resumo.Prontas, resumo.Entregues, resumo.Canceladas, resumo.Atrasadas,
                Orcamentos.TotalAprovado());
        }
    }

    // Chamado sob o lock compartilhado pela gestão.
    private ContagensOficina ContarOrdens(DateTimeOffset agora)
    {
        var ordens = _ordens.Listar();
        int abertas = 0, emExecucao = 0, prontas = 0, entregues = 0, canceladas = 0, atrasadas = 0;
        foreach (var ordem in ordens)
        {
            switch (ordem.Status)
            {
                case StatusOrdem.Aberta: abertas++; break;
                case StatusOrdem.EmExecucao: emExecucao++; break;
                case StatusOrdem.Pronta: prontas++; break;
                case StatusOrdem.Entregue: entregues++; break;
                case StatusOrdem.Cancelada: canceladas++; break;
            }
            if (ordem.Status is not (StatusOrdem.Entregue or StatusOrdem.Cancelada)
                && _registros[ordem.Id].Prazo is { } prazo && prazo < agora)
                atrasadas++;
        }

        return new ContagensOficina(ordens.Count, abertas, emExecucao,
            prontas, entregues, canceladas, atrasadas);
    }

    private static string Csv(string? value)
    {
        // Neutraliza controles de terminal, direção e separadores Unicode antes
        // de analisar o prefixo de fórmula, sem alterar dados cadastrados.
        // Conserva tabulações, CR/LF, BOM e caracteres de junção, como ZWJ em emojis.
        var clean = new string((value ?? "").Select(c =>
            (char.IsControl(c) && c is not ('\t' or '\r' or '\n')) ||
            c is '\u061C' or '\u200E' or '\u200F' or
                >= '\u2028' and <= '\u202E' or >= '\u2066' and <= '\u2069'
                ? ' ' : c).ToArray());
        foreach (var caractere in clean)
        {
            if ("=+-@＝＋－＠\t\r\n".Contains(caractere))
            {
                clean = "'" + clean;
                break;
            }
            // Alguns importadores ignoram espaços iniciais ou o BOM.
            if (!char.IsWhiteSpace(caractere) && caractere != '\uFEFF')
                break;
        }
        return "\"" + clean.Replace("\"", "\"\"") + "\"";
    }

    public string ExportarCsv() => MontarCsv(null);

    /// <summary>Exporta apenas as ordens no estado escolhido, mantendo as colunas do relatório completo.</summary>
    public string ExportarCsv(StatusOrdem status)
    {
        if (!Enum.IsDefined(status))
            throw new ArgumentOutOfRangeException(nameof(status));
        return MontarCsv(status);
    }

    /// <summary>Exporta ID, status, prioridade e prazos sem nomes de clientes, equipamentos ou técnicos.</summary>
    public string ExportarCsvOperacional(StatusOrdem? status = null)
    {
        if (status is not null && !Enum.IsDefined(status.Value))
            throw new ArgumentOutOfRangeException(nameof(status));
        return MontarCsv(status, operacional: true);
    }

    private string MontarCsv(StatusOrdem? status, bool operacional = false)
    {
        var builder = new StringBuilder();
        builder.AppendLine(operacional
            ? "id;status;prioridade;aberta_em;prazo"
            : "id;cliente;equipamento;status;prioridade;tecnico;aberta_em;prazo");
        lock (_gate)
        {
            foreach (var ordem in _ordens.Listar().OrderBy(o => o.Id))
            {
                if (status is not null && ordem.Status != status.Value)
                    continue;
                var registro = _registros[ordem.Id];
                var campos = operacional ? new[]
                {
                    ordem.Id.ToString(),
                    ordem.Status.ToString(),
                    registro.Prioridade.ToString(),
                    registro.AbertaEm.ToString("O"),
                    registro.Prazo?.ToString("O") ?? ""
                } : new[]
                {
                    ordem.Id.ToString(),
                    Csv(ordem.Cliente),
                    Csv(ordem.Equipamento),
                    ordem.Status.ToString(),
                    registro.Prioridade.ToString(),
                    Csv(registro.Tecnico),
                    registro.AbertaEm.ToString("O"),
                    registro.Prazo?.ToString("O") ?? ""
                };
                builder.AppendLine(string.Join(';', campos));
            }
        }
        return builder.ToString();
    }
}
