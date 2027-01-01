# Oficina Digital

**Navegação** · [Funcionalidades implementadas](#funcionalidades-implementadas) · [Executar](#executar) · [Exemplo de uso](#exemplo-de-uso) · [Código e estudo](docs/ENGENHARIA_REVERSA.md)

Núcleo de gestão de assistência técnica v0.1.1 em **.NET 8 / C#**, sem dependências externas e com testes executáveis no CI. Preserva as classes originais `OrdemServico` e `OficinaService`.

## Funcionalidades implementadas

- **Clientes:** cadastro, edição, exclusão condicionada, validação de email, pesquisa e unicidade.
- **Equipamentos:** vínculo ao cliente, número de série único, filtros e alertas de garantia. A consulta de vencimentos inclui as duas datas do período. Se o período ultrapassar a maior data representável, considera as garantias até essa data.
- **Ordens de serviço:** abertura, transições válidas, cancelamento, entrega e histórico de eventos.
- **Operação:** técnico responsável, prioridade, notas de acompanhamento, prazos e atrasos.
- **Orçamentos:** peças, mão de obra, quantidades, descontos, impostos, envio, aprovação, recusa, expiração e histórico.
- **Indicadores:** totais por estado, atrasos e valor de orçamentos aprovados.
- **Ordens em memória:** aberturas, mudanças de status e operações integradas de cadastro e orçamento em uma mesma instância são sincronizadas. A listagem é um retrato somente leitura; solicite outra lista para ver mudanças posteriores.
- **Exportação CSV:** relatório de ordens com escape de campos e mitigação de injeção de fórmulas.

## Executar

É necessário instalar o SDK .NET 8. Na raiz do repositório:

```bash
dotnet build src/OficinaDigital/OficinaDigital.csproj --configuration Release
dotnet run --project tests/OficinaDigital.Tests/OficinaDigital.Tests.csproj --configuration Release
```

O teste executável usa apenas a biblioteca padrão do .NET; o processo termina com erro caso alguma verificação falhe. O GitHub Actions executa esses comandos em push e pull request, além dos testes e do exemplo em uma extração limpa do pacote fonte.

### Pacote fonte para validação local

Com Python 3.10+ e SDK .NET 8, gere e verifique o arquivo versionado:

```bash
python tools/package_source.py dist/oficina-digital-0.1.1-source.zip
python tools/verify_source.py
```

A verificação compara dois arquivos ZIP byte a byte, valida os membros da
lista explícita, extrai em uma pasta temporária e executa todos os testes e o
exemplo do consumidor. Não inclui dependências instaladas, arquivos pessoais
ou binários. O empacotador recusa arquivos fonte com links simbólicos ou
físicos e limita a leitura de cada membro a 2 MiB (2.097.152 bytes).
Ele compara identidade, tamanho e metadados antes/depois da leitura e
reconfere os caminhos de toda a lista antes de criar o ZIP. Se detectar
alterações durante a coleta, recusa o pacote sem tocar nas fontes. Isso
não constitui uma transação do sistema de arquivos e não impede toda
corrida; mantenha o checkout estável. O ZIP é montado em temporário privado, com CRC verificado, e as fontes
são reconferidas antes da publicação exclusiva por hardlink (sem sobrescrever).
Uma falha remove o temporário sem publicar arquivo incompleto. O filesystem
de destino deve suportar hardlinks. Em POSIX, as permissões são 0600 ou mais
restritas desde a criação. Para conferir somente o pacote, sem SDK .NET,
execute `python tools/verify_source.py --package-only`. Use checkout e diretório de saída confiáveis;
em Windows a proteção por ACL cabe ao ambiente.
A versão anterior pode ser restaurada reconstruindo a biblioteca
a partir do commit correspondente; não há migração de estado porque é volátil.
O pacote é para validação pelo mantenedor, não publicação comercial.
Consulte o [histórico](CHANGELOG.md) e as [medições locais e seus limites](docs/GUIA_DE_VALIDACAO.md).

## Exemplo de uso

O [exemplo completo](examples/PrimeiraOrdem/Program.cs) usa dados fictícios,
aprova um orçamento de R$ 250,00 e acompanha a ordem até a entrega. Na raiz
do clone, execute:

```bash
dotnet run --project examples/PrimeiraOrdem/PrimeiraOrdem.csproj --configuration Release
```

O resultado é um CSV com cabeçalho e uma única linha para o equipamento
`Marca Exemplo Modelo X`, no estado `Entregue`. A coluna `aberta_em` varia conforme o
horário de execução. O exemplo não grava dados nem precisa de banco.

Para organizar a retirada e a execução, `gestao.ListarPendentes()` lista primeiro as ordens prontas,
depois as em execução e por fim as abertas, ordenadas por ID dentro de cada estado.
`gestao.BuscarPorEquipamento("Latitude")` busca parte do nome do equipamento sem diferenciar
maiúsculas de minúsculas, incluindo ordens encerradas. A busca rejeita termos
sem conteúdo visível (inclusive controles, marcas isoladas e espaços) ou com
UTF-16 malformado, sem alterar a compatibilidade dos termos válidos. As duas
consultas retornam retratos somente leitura, sem alterar as ordens.

As listagens de clientes, equipamentos, garantias, ordens e orçamentos também
retornam coleções somente leitura. Para ver mudanças feitas depois da
consulta, solicite uma nova lista.

`gestao.Buscar(tecnico: "Ana Castro")` filtra por nome inteiro, sem
diferenciar maiúsculas/minúsculas e ignorando espaços nas pontas. Para listar
sem esse filtro, omita o parâmetro ou use `null`. Um nome explicitamente
vazio, composto apenas por espaços ou maior que 120 caracteres gera erro,
em vez de ampliar silenciosamente a consulta para todas as ordens. Esse
filtro evita exposições acidentais, mas **não é autorização de acesso**.

Também nas consultas `Cadastro.ListarClientes(busca)` e
`Cadastro.ListarEquipamentos(clienteId, busca)`, somente omitir a busca ou usar
`null` desativa o filtro textual. Uma busca explicitamente vazia ou composta
por espaços gera erro, assim como termos acima de 254 caracteres para
clientes (email) ou 120 para equipamentos (modelo). As buscas válidas
continuam parciais, sem distinção de maiúsculas/minúsculas e com remoção de
espaços nas pontas, respeitando o cliente selecionado.

Quando uma ordem ainda ativa ficar sem responsável, use
`gestao.RemoverTecnico(ordem.Id)`. A ordem mantém seu estado e prazo,
pode receber outro técnico e registra o responsável anterior no histórico.
Repetir a remoção em uma ordem ativa já sem técnico não cria outro evento.

Para planejar a próxima semana, use `gestao.ProximosVencimentos(inicio, fim)`:
a consulta lista apenas ordens abertas, em execução ou prontas que têm prazo
dentro do intervalo, incluindo os dois limites. A lista é somente leitura e
ordenada por prazo, com desempate por ID. Para planejar os vencimentos de uma
pessoa, use `gestao.ProximosVencimentos(inicio, fim, "Ana Castro")`, com a mesma
comparação de nome usada para as ordens atrasadas. Para prazos já vencidos, use
`gestao.Atrasadas(agora)`. Para acompanhar a fila de uma pessoa, use
`gestao.Atrasadas(agora, "Ana Castro")`: a busca compara o nome inteiro,
ignora espaços nas pontas e diferenças de maiúsculas/minúsculas, e rejeita
nome vazio. Ambos os métodos retornam retratos somente leitura, por prazo
e depois por ID. Uma ordem só entra após passar o prazo; ordens encerradas
ou sem prazo ficam de fora.

Se um prazo deixar de valer, use `gestao.RemoverPrazo(ordem.Id)` na ordem
ainda não encerrada. A ordem sai das consultas por prazo sem perder o valor
anterior no histórico. O status não muda; repetir a remoção não duplica
o registro.

Para identificar trabalhos ainda sem responsável, consulte
`gestao.ListarSemTecnico()`. O método retorna ordens não encerradas sem
técnico, por ID, em uma lista somente leitura. Não atribui ninguém nem
muda o histórico ou o estado das ordens.

Para exportar apenas as ordens prontas para retirada, use
`gestao.ExportarCsv(StatusOrdem.Pronta)`. O CSV mantém o cabeçalho e a ordem
por ID; se nenhum registro corresponder, retorna só o cabeçalho.
`gestao.ExportarCsv()` continua incluindo todas as ordens.

Para acompanhar o fluxo por ID com menos dados pessoais, use
`gestao.ExportarCsvOperacional()` ou
`gestao.ExportarCsvOperacional(StatusOrdem.Pronta)`. O relatório contém
somente ID da ordem, estado, prioridade, abertura e prazo. Exclui nomes,
equipamentos, técnicos, notas, descrições e dados de contato. IDs e datas
ainda podem permitir associação a registros internos; não é anonimização.

Para planejar a distribuição da equipe sem compartilhar dados individuais,
use `gestao.PlanejarCarga(inicio, fim)`. A consulta devolve quatro linhas
imutáveis, da prioridade urgente à baixa, inclusive prioridades sem ordens.
Considera somente ordens abertas, em execução e prontas. Em cada prioridade,
o total se divide entre atrasadas (prazo anterior ao início), na janela
(ambos os limites inclusivos), após a janela e sem prazo. A contagem sem técnico
é independente dessas faixas e pode se sobrepor a elas. Um intervalo invertido
gera erro; instantes equivalentes em fusos distintos são comparados como o
mesmo instante. A consulta não altera as ordens e não inclui nomes, IDs,
valores ou datas individuais; contagens ainda podem revelar atividade da oficina.

Para acompanhar as entregas e cancelamentos de um período, use
`gestao.ResumoEncerramentos(inicio, fim)`. O resultado inclui o total de
encerramentos, entregas, cancelamentos e três contagens exclusivas de entregas:
no prazo (inclusive no instante exato do prazo), atrasadas e sem prazo.
O intervalo é inclusivo, usa o instante real de transição ao estado terminal
e compara instantes independentemente do fuso. Notas posteriores não alteram
a data de encerramento. Cancelamentos não contam como entregas atrasadas.
O resultado não expõe IDs, nomes, textos, prazos individuais nem valores;
as contagens ainda podem revelar atividade da oficina. A consulta rejeita
intervalos invertidos e não altera os registros.

Para acompanhar o tempo decorrido de entrega, use
`gestao.ResumoTempoEntrega(inicio, fim)`: retorna quantidade de entregas,
menor, maior e média das durações entre abertura e transição efetiva de entrega,
com limites inclusivos e sem nomes, identificadores ou datas individuais. A
média descarta frações de tick (100 ns); quando não há entregas, as durações
são nulas. Não inclui cancelamentos nem mede horas trabalhadas, tampouco
garante anonimização por si só.

## Regras de negócio

Campos textuais obrigatórios rejeitam texto Unicode malformado (UTF-16) e
valores compostos somente por espaços, controles, marcas de formato ou
marcas combinantes não espaçadoras. Texto válido, incluindo acentos,
escritas da direita para a esquerda e emojis com junção, continua aceito.
A rejeição precede alterações no cadastro e no histórico da gestão. A API
legada de ordens mantém sua numeração e seus limites anteriores.

No agregado `GestaoOficina`, a exclusão de um equipamento referenciado por qualquer ordem (inclusive encerrada) é rejeitada e o cliente vinculado permanece no cadastro. A criação de orçamento via `CriarOrcamento` ou `Orcamentos.Criar` valida a existência e o estado da ordem sob o mesmo lock das transições. Editar, enviar ou decidir uma proposta integrada também exige ordem ativa: uma ordem cancelada ou entregue não recebe edições, envios ou decisões de orçamento. Propostas pendentes ainda podem ser retiradas ou expirar conforme as regras de validade, preservando o histórico. Serviços instanciados separadamente continuam sendo componentes autônomos, sem acesso aos vínculos externos. Apenas rascunhos podem ter itens ou tributos alterados. Uma ordem com orçamento ativo exige uma proposta aprovada antes do início do serviço. Ordens entregues e canceladas não podem ser reabertas; o histórico é preservado. Movimentos de uma ordem ou orçamento não podem ser registrados com data anterior ao último movimento do próprio histórico; horários que representam o mesmo instante são aceitos. A validade do orçamento é inclusiva. O imposto incide sobre o subtotal já descontado; valores monetários são arredondados para duas casas. Itens, notas e históricos retornados pelos serviços são retratos somente leitura; uma atualização não altera os resultados já retornados.

Antes do envio, use `gestao.Orcamentos.AlterarValidade(orcamento.Id, hoje.AddDays(7), hoje)`
para corrigir o vencimento no mesmo rascunho. A mudança fica no histórico;
datas anteriores a hoje são rejeitadas, e uma proposta já enviada não muda.

Para corrigir um item de rascunho, use `OrcamentosService.AlterarItem`.
O ID e a posição do item ficam intactos, e o histórico registra a alteração
sem duplicá-la ao reenviar os mesmos dados. Veja os [critérios de edição](docs/specs/corrigir-item-do-rascunho.md).

Se precisar corrigir uma proposta já enviada e ainda válida, use
`OrcamentosService.Retirar(id, hoje, motivo)` antes de criar outra. A
proposta original fica no histórico como retirada, não como recusada
pelo cliente. A retirada não equivale a aprovação para iniciar o
serviço. Veja os [critérios](docs/specs/retirar-orcamento-enviado.md).

## Limitações conhecidas

Esta implementação é **em memória**: ao encerrar o processo, os dados são perdidos. Não possui API HTTP, autenticação, banco de dados, interface gráfica ou emissão de documentos fiscais. O CSV é uma exportação de relatório, **não** um backup restaurável. O validador de email cobre formato básico, não verifica a existência do domínio. Espaços internos e caracteres Unicode de controle ou formatação, inclusive invisíveis e bidirecionais, são recusados tanto no cadastro quanto na edição: não podem criar endereços visualmente ambíguos. O serviço não é um substituto para um ERP de produção.

## Privacidade e segurança

Use dados fictícios durante desenvolvimento e testes. Não envie informações pessoais reais ou credenciais ao repositório. O CSV substitui controles de terminal C0/C1 e DEL (exceto tabulação, CR e LF, que mantêm o escape existente), controles Unicode de direção bidirecional e separadores U+2028/U+2029 por espaços antes da proteção de fórmulas. Caracteres de junção, como ZWJ em emojis, permanecem intactos. Os campos de CSV são escapados e marcadores de fórmula (inclusive após BOM, espaços e variantes de largura inteira) são prefixados por apóstrofo, sem alterar os dados cadastrados. A proteção reduz o risco, mas não garante o comportamento de todos os importadores; dados não confiáveis devem ser importados como texto. Não armazene senhas no domínio. O CSV contém nomes de clientes e técnicos;
controle a distribuição e o armazenamento do relatório no aplicativo consumidor.
Use `gestao.Resumo(agora)` para indicadores agregados sem nomes, incluindo o
valor aprovado. Para compartilhar somente números de ordens, use
`gestao.ResumoOperacional(agora)`: retorna o retrato imutável
`ContagensOficina`, com sete contagens (total, aberta, em execução, pronta,
entregue, cancelada e atrasada). Não contém valores, IDs, nomes, prazos
individuais nem texto livre e não consulta o total dos orçamentos. Atraso
significa prazo estritamente anterior à referência, exceto ordens encerradas.
As contagens ainda podem revelar informações sobre a atividade da oficina;
não são uma forma de autorização ou anonimização.
Não há política de retenção, autenticação, criptografia ou eliminação de dados
durável no núcleo; essas responsabilidades pertencem ao aplicativo consumidor.

## Organização

- `src/OficinaDigital/Domain.cs` — domínio e serviço originais, preservados.
- `src/OficinaDigital/Cadastro.cs` — clientes, equipamentos, validações e garantias.
- `src/OficinaDigital/Orcamentos.cs` — itens, cálculo, aprovação e auditoria.
- `src/OficinaDigital/Gestao.cs` — fluxo integrado, prazos, filtros e relatórios.
- `tests/OficinaDigital.Tests/Program.cs` — testes de regressão e casos de borda.

### Mapa de arquitetura

<!-- mapa-arquitetura: referencia-2026-12-17 -->
```mermaid
flowchart TD
    subgraph MAPA["Fluxo do projeto"]
        subgraph uso["Entrada local"]
            exemplo("Exemplo executável<br/>examples/PrimeiraOrdem/Program.cs")
        end
        subgraph operacao["Fluxo da oficina"]
            gestao("Gestão, prazos e histórico<br/>Gestao.cs · GestaoOficina")
        end
        subgraph dominio["Regras e dados em memória"]
            cadastro("Clientes e equipamentos<br/>Cadastro.cs · CadastroOficina")
            validacao("Validação de conteúdo, Unicode e email sem formatação<br/>Cadastro.cs · Validation")
            ordens("Ciclo da ordem<br/>Domain.cs · OficinaService")
            orcamentos("Itens, valores e aprovação<br/>Orcamentos.cs · OrcamentosService")
        end
        subgraph saida["Consulta e exportação"]
            csv("Relatório CSV · proteção visual/terminal<br/>Gestao.cs · ExportarCsv / ExportarCsvOperacional")
            resumo("Indicadores agregados<br/>Gestao.cs · Resumo / ResumoOperacional / PlanejarCarga / ResumoEncerramentos / ResumoTempoEntrega")
        end
        exemplo -->|"abre e acompanha a ordem"| gestao
        gestao -->|"protege vínculo e exclusão"| cadastro
        gestao -->|"valida termos de consulta"| validacao
        cadastro -->|"valida campos e filtros"| validacao
        gestao -->|"aplica transições de estado"| ordens
        gestao -->|"exige ordem ativa para criar, editar, enviar ou decidir"| orcamentos
        gestao -->|"formata o relatório"| csv
        gestao -->|"conta estados, atrasos e carga por prioridade"| resumo
        csv -->|"devolve o CSV ao exemplo"| exemplo
    end

    classDef entrada fill:#DCECFB,stroke:#587B9A,color:#172C42
    classDef fluxo fill:#DDF2E6,stroke:#498467,color:#193B2C
    classDef regra fill:#FBE8D7,stroke:#A07146,color:#462D1A
    classDef exporta fill:#F7DFE8,stroke:#9B6280,color:#43243A
    class exemplo entrada
    class gestao fluxo
    class cadastro,ordens,orcamentos,validacao regra
    class csv,resumo exporta
    style uso fill:#F0F7FD,stroke:#587B9A,color:#172C42,rx:12,ry:12
    style operacao fill:#EFF8F2,stroke:#498467,color:#193B2C,rx:12,ry:12
    style dominio fill:#FFF4E8,stroke:#A07146,color:#462D1A,rx:12,ry:12
    style saida fill:#FDF1F5,stroke:#9B6280,color:#43243A,rx:12,ry:12
    style MAPA fill:#e4e8fb,stroke:#9b8cba,color:#232642,rx:14,ry:14
```

### Fluxo de distribuição local

```mermaid
flowchart LR
    fonte["Lista explícita de fontes<br/>tools/package_source.py"] --> leitura["Leitura limitada<br/>2 MiB por arquivo"]
    leitura --> conferir["Identidade e metadados<br/>antes, depois e ao final"]
    conferir -->|"sem alteração detectada"| staging["ZIP temporário privado<br/>CRC + fsync + reconferência"]
    staging --> zip["Publicação exclusiva<br/>hardlink"]
    conferir -->|"alteração detectada"| erro["Recusa<br/>sem criar ZIP"]
    zip --> validar["tools/verify_source.py<br/>duas gerações + extração"]
    validar --> testes["Testes e exemplo<br/>.NET 8"]
```

Este fluxo é tooling de validação separado do núcleo em memória; não publica
artefatos nem substitui controle de acesso no checkout.

No código: [exemplo](examples/PrimeiraOrdem/Program.cs), [gestão e CSV](src/OficinaDigital/Gestao.cs),
[cadastro](src/OficinaDigital/Cadastro.cs), [ordens](src/OficinaDigital/Domain.cs)
e [orçamentos](src/OficinaDigital/Orcamentos.cs). O núcleo opera em memória,
sem banco ou servidor; o exemplo imprime o CSV no terminal.

## Licença

Ainda não definida; a disponibilidade pública do código não autoriza por si só a redistribuição comercial. Nenhuma publicação de pacote foi realizada.

## Guia para contribuir

Veja o [roteiro de testes e manutenção](docs/GUIA_DE_VALIDACAO.md) para validar mudanças com comandos e cenários específicos deste projeto.

## Código e roteiro de estudo

Em qual camada você impediria o avanço de uma ordem com orçamento pendente? O [guia de engenharia reversa](docs/ENGENHARIA_REVERSA.md) reúne o mapa dos módulos e uma pergunta técnica baseada no projeto.

Mantido por [João Junior](https://github.com/juniordev830).

Use `gestao.ListarSemPrazo()` para encontrar ordens ativas que ainda precisam
de prazo. Na distribuição por responsável, `gestao.ListarSemPrazo("Ana Castro")`
retorna só as ordens atribuídas a esse nome completo, sem distinguir maiúsculas
de minúsculas. As consultas não alteram o cadastro, excluem ordens encerradas e
ordenam o resultado por ID.
