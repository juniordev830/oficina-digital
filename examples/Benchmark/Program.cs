using OficinaDigital;
using System.Diagnostics;

// Cenário sintético local: não representa uma carga de produção.
var instante = new DateTimeOffset(2026, 12, 25, 0, 0, 0, TimeSpan.Zero);
Console.WriteLine("ordens,repeticao,abertura_ms,lista_ms,csv_ms,bytes");
foreach (var quantidade in new[] { 100, 1000, 5000 })
{
    for (var repeticao = 0; repeticao < 4; repeticao++)
    {
        var gestao = new GestaoOficina();
        var cliente = gestao.Cadastro.CadastrarCliente("Fictício", "ficticio@example.test");
        var equipamento = gestao.Cadastro.CadastrarEquipamento(cliente.Id, "PC", "Marca", "A");
        var relogio = Stopwatch.StartNew();
        for (var i = 0; i < quantidade; i++)
            gestao.Abrir(cliente.Id, equipamento.Id, "Fictícia", agora: instante);
        var abertura = relogio.Elapsed.TotalMilliseconds;
        var lista = gestao.ListarPendentes();
        var consulta = relogio.Elapsed.TotalMilliseconds;
        var csv = gestao.ExportarCsv();
        var exportacao = relogio.Elapsed.TotalMilliseconds;
        if (lista.Count != quantidade)
            throw new InvalidOperationException("Consulta incompleta.");
        if (repeticao > 0)
            Console.WriteLine(FormattableString.Invariant(
                $"{quantidade},{repeticao},{abertura:F3},{consulta - abertura:F3},{exportacao - consulta:F3},{System.Text.Encoding.UTF8.GetByteCount(csv)}"));
    }
}
