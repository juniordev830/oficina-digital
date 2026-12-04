# Roteiro de manutenção — Oficina Digital

## O que roda hoje

Biblioteca C#/.NET 8 em memória para cadastro de clientes e equipamentos, ordens de serviço, orçamentos e exportação de relatório CSV. Não há servidor, tela, banco ou arquivo de dados para configurar. Ao reiniciar o processo, os registros são perdidos. O CSV não permite restaurá-los.

## Por onde começar

| Se a mudança é sobre… | Comece por… |
| --- | --- |
| Dados de clientes, equipamentos ou garantias | [Cadastro.cs](../src/OficinaDigital/Cadastro.cs) |
| Estados e transições básicas da ordem | [Domain.cs](../src/OficinaDigital/Domain.cs) |
| Acompanhamento, prazos, notas, relatórios e integração com orçamentos | [Gestao.cs](../src/OficinaDigital/Gestao.cs) |
| Itens, valores, validade e aprovação de propostas | [Orcamentos.cs](../src/OficinaDigital/Orcamentos.cs) |
| Casos executados pelo GitHub Actions | [Program.cs de testes](../tests/OficinaDigital.Tests/Program.cs) |

## Validar uma mudança

Da raiz do repositório, com o SDK .NET 8 instalado:

```sh
dotnet build src/OficinaDigital/OficinaDigital.csproj --configuration Release
dotnet run --project tests/OficinaDigital.Tests/OficinaDigital.Tests.csproj --configuration Release
```

O segundo comando executa os cenários do projeto de testes e termina com código diferente de zero se algum falhar. Use estes mesmos comandos de [CI](../.github/workflows/ci.yml) para validar antes de abrir um PR. Não é necessário iniciar um serviço externo.

## Regressões que vale conferir

- Ordens: equipamento do cliente certo, transições permitidas e atrasos contados apenas em ordens não encerradas.
- Orçamentos: validade inclusiva, aprovação antes de iniciar o serviço quando já há orçamento e arredondamento dos totais.
- Históricos: uma edição não altera as notas ou os itens já retornados em uma revisão anterior.
- Exportação: o relatório mantém o cabeçalho e escapa aspas e delimitadores.

Use somente clientes, equipamentos e valores fictícios. Para conhecer o fluxo completo, veja o [exemplo no README](../README.md#exemplo-de-uso).
