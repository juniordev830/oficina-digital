namespace OficinaDigital;

public enum StatusOrdem
{
    Aberta,
    EmExecucao,
    Pronta,
    Entregue,
    Cancelada
}

public sealed record OrdemServico(
    int Id,
    string Cliente,
    string Equipamento,
    string Descricao,
    StatusOrdem Status)
{
    public static OrdemServico Abrir(int id, string cliente, string equipamento, string descricao)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        return new OrdemServico(id,
            Validation.Required(cliente, nameof(cliente), int.MaxValue),
            Validation.Required(equipamento, nameof(equipamento), int.MaxValue),
            Validation.Required(descricao, nameof(descricao), int.MaxValue),
            StatusOrdem.Aberta);
    }

    public OrdemServico Avancar(StatusOrdem novoStatus)
    {
        if (novoStatus == Status) return this;
        var permitido = (Status, novoStatus) switch
        {
            (StatusOrdem.Aberta, StatusOrdem.EmExecucao) => true,
            (StatusOrdem.Aberta, StatusOrdem.Cancelada) => true,
            (StatusOrdem.EmExecucao, StatusOrdem.Pronta) => true,
            (StatusOrdem.EmExecucao, StatusOrdem.Cancelada) => true,
            (StatusOrdem.Pronta, StatusOrdem.Entregue) => true,
            _ => false
        };
        if (!permitido) throw new InvalidOperationException($"Transição inválida: {Status} -> {novoStatus}.");
        return this with { Status = novoStatus };
    }
}

public sealed class OficinaService
{
    private readonly object _gate = new();
    private readonly List<OrdemServico> _ordens = [];
    private readonly Dictionary<int, int> _indicesPorId = new();
    private int _nextId = 1;

    public OrdemServico AbrirOrdem(string cliente, string equipamento, string descricao)
    {
        lock (_gate)
        {
            var ordem = OrdemServico.Abrir(_nextId++, cliente, equipamento, descricao);
            _indicesPorId.Add(ordem.Id, _ordens.Count);
            _ordens.Add(ordem);
            return ordem;
        }
    }

    public OrdemServico AtualizarStatus(int id, StatusOrdem status)
    {
        lock (_gate)
        {
            var index = ObterIndice(id);
            var atualizada = _ordens[index].Avancar(status);
            _ordens[index] = atualizada;
            return atualizada;
        }
    }

    internal OrdemServico Obter(int id)
    {
        lock (_gate) return _ordens[ObterIndice(id)];
    }

    private int ObterIndice(int id) =>
        _indicesPorId.TryGetValue(id, out var index)
            ? index : throw new KeyNotFoundException($"Ordem {id} não encontrada.");

    public IReadOnlyList<OrdemServico> Listar()
    {
        lock (_gate) return Array.AsReadOnly(_ordens.ToArray());
    }
}
