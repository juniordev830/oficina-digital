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

## Pacote fonte independente

`python tools/verify_source.py` (Python 3.10+ e SDK .NET 8) compara duas
gerações do ZIP, abre o arquivo, extrai os membros permitidos e confirma a
suíte e a saída CSV do exemplo. Também verifica que o ZIP existente não é
sobrescrito, que novos ZIPs POSIX não permitem acesso a grupo/outros e que
um arquivo fonte com link físico é rejeitado sem modificar a origem.
Fixtures determinísticas verificam leitura de exatamente 2 MiB, recusa
de arquivo acima do limite, crescimento depois da inspeção inicial e uma
alteração de mesmo tamanho em membro anterior durante a coleta e uma falha
sintética de escrita do ZIP. O temporário privado não fica visível no destino
como pacote completo até a validação CRC e a publicação exclusiva por hardlink.
O modo `--package-only` verifica o ZIP sem executar testes .NET; o modo
completo continua obrigatório na CI.
Em cada recusa, as fontes modificadas externamente permanecem intactas e
nenhum ZIP novo é criado. A comparação de identidade/metadados detecta
mudanças observáveis, não garante uma captura atômica; não edite o checkout
enquanto o pacote é criado. Os controles de ACL do Windows e a proteção do checkout/diretório de saída
dependem do ambiente consumidor. O pacote não substitui uma licença autoral,
nem inclui dados reais ou dependências instaladas.

## Regressões que vale conferir

- Ordens: equipamento do cliente certo, impedir exclusão de equipamento vinculado a ordem inclusive encerrada, disputa concorrente de abertura/exclusão e transições permitidas.
- Validação textual: rejeitar campos obrigatórios sem conteúdo visível e pares UTF-16 inválidos antes de modificar cadastros, ordens, notas ou propostas. Preservar acentos, escrita RTL e emojis válidos.
- Orçamentos: vínculo de ordem válido também no serviço público integrado, bloqueio de edição/envio/decisão quando a ordem é encerrada (sem impedir retirada ou expiração), validade inclusiva, aprovação antes de iniciar o serviço quando já há orçamento e arredondamento dos totais.
- Consultas: nome de técnico explicitamente vazio ou inválido não amplia a busca; omitir o filtro mantém a listagem geral. Isso não constitui autorização. A busca obrigatória por equipamento nas ordens também recusa termos sem conteúdo visível e UTF-16 malformado; confirme que acentos, emojis com junção, pesquisa parcial e ordens encerradas permanecem consultáveis, sem alterar o cadastro.
- Indicadores: conferir as sete contagens de `ResumoOperacional` (inclusive vazio), limites de prazo, exclusão de encerradas do atraso, ausência de valores e dados individuais na serialização e compatibilidade do resumo completo.
- Históricos: uma edição não altera as notas ou os itens já retornados em uma revisão anterior.
- Exportação: o relatório mantém cabeçalho, escapa aspas e delimitadores e neutraliza marcadores de fórmula após BOM e variantes de largura inteira. Controles de terminal C0/C1 e DEL (exceto tabulação e CR/LF), controles de direção bidirecional e separadores U+2028/U+2029 são substituídos por espaços antes de verificar fórmulas; a apresentação muda, mas o cadastro permanece intacto. O CSV operacional contém cinco colunas, não inclui nomes ou textos livres, mantém ordem por ID e filtro opcional de estado e não modifica os registros. IDs e datas não são anonimizados.

Use somente clientes, equipamentos e valores fictícios. Para conhecer o fluxo completo, veja o [exemplo no README](../README.md#exemplo-de-uso).


## Medição local (25/12/2026)

```bash
dotnet run --project examples/Benchmark/Benchmark.csproj --configuration Release
```

SDK .NET 8.0.419, Linux, uma única instância em memória, cliente e equipamento
fictícios, um aquecimento seguido de três medições por tamanho. Medianas
observadas, em milissegundos:

| Ordens | Abertura do lote | Listagem pendente | Exportação CSV |
| ---: | ---: | ---: | ---: |
| 100 | 0,051 | 0,014 | 0,084 |
| 1.000 | 0,510 | 0,093 | 0,669 |
| 5.000 | 3,327 | 0,514 | 1,958 |

A exportação de 5.000 ordens produziu 393.958 bytes UTF-8. A observação não
inclui persistência, rede, usuários concorrentes ou hardware real de oficina.
O cadastro e a busca de referências ainda percorrem coleções em memória;
o agregado usa um lock por instância e não garante escala de produção.

### Resumo de encerramentos

Os testes do consumidor e da suíte de domínio verificam `ResumoEncerramentos(inicio, fim)`: limites inclusivos, fusos equivalentes, cancelamentos separados, entregas com e sem prazo, nota posterior ao encerramento, intervalo inválido e preservação do histórico.

O relatório `ResumoTempoEntrega(inicio, fim)` verifica abertura até entrega efetiva, exclusão de cancelamentos, limites inclusivos, fusos equivalentes, notas posteriores, média em ticks sem overflow da soma e ausência de dados individuais. Sem entregas retorna durações nulas. O consumidor extraído também exercita a API.
