# Retorno da segunda revisão da `avalonia-12`

Resposta ao relatório `SEGUNDA-REVISAO-AVALONIA-12.md`, em 27/12/2026. As mudanças estão na worktree, sobre o commit `9abbbcf08` e junto com as da rodada anterior, **sem commit, push, merge, tag, release ou GitHub Actions**. Para revisar: `git diff 9abbbcf08` e os arquivos novos de `git status`.

## Resumo

- Os dois problemas foram reproduzidos com processos encerrados de verdade, antes de qualquer correção, e corrigidos.
- Um save agora é gravado em três etapas: **preparar, entregar e confirmar**. Antes de tocar no arquivo, o app registra no disco o que vai gravar. Só confirma depois que o arquivo do usuário foi gravado e conferido.
- Se o app cair em qualquer passo, a abertura seguinte compara o arquivo com o registro. Na dúvida, os originais voltam para o Bank: **um Pokémon pode ficar repetido, mas não some**.
- A suíte nova `SaveSafety` encerra o app em cada passo de 14 cenários e abre de novo em outro processo.
- Das 88 suítes, 87 passaram na rodada final. A outra, `FirstSteps`, quebrou por falta de uma espera no próprio teste e passou depois de corrigida. Desktop Release e Android Debug compilam sem erros nem avisos.
- Continuam sem validação: celular, provedores de arquivos reais do Android, Linux e macOS.

## Causas identificadas

### 1. Android: confirmação antes da gravação no documento

A tela chamava `MainViewModel.Export` para gerar uma cópia privada e só depois enviava essa cópia ao documento escolhido. O `Export` já marcava o save como salvo, atualizava a linha do tempo e confirmava a operação no `BankVault`, que então apagava os originais guardados. A volta atrás dependia do `catch` da tela (`MarkNotSaved`), que não roda quando o processo é encerrado.

O mesmo desenho causava outros defeitos:

- depois da espera, a confirmação valia para a aba na tela, e não para a que tinha sido gravada;
- mudanças feitas durante a gravação eram dadas como salvas;
- uma falha antes de gravar desfazia a confirmação de uma gravação anterior que tinha dado certo.

### 2. Entre dois saves: intervalo sem registro

O arquivo de origem era gravado, e só depois o `BankVault` anotava que o Pokémon tinha saído dele. Se o app caísse entre as duas coisas, o registro dizia que o Pokémon ainda estava na origem, e a recuperação não devolvia nada. O arquivo e o registro não podem ser gravados no mesmo instante, então inverter a ordem só mudaria o lado do problema.

## Correções implementadas

### Preparar, entregar e confirmar (`ViewModels/MainViewModel.Saving.cs`, novo)

- **`PrepareSave`** monta os bytes e fotografa a aba, o histórico, o número de mudanças e o que está a caminho do Bank. Não marca nada como salvo.
- **`ConfirmSave`** só roda depois da gravação conferida e vale para o que foi fotografado. O que mudou no meio continua por salvar, e a aba que está na tela não é afetada.
- **`AbortSave`** mantém tudo pendente, sem mexer em confirmações anteriores.
- Fechar a aba, recarregar ou fechar o app espera a gravação em andamento. Dois saves do mesmo ZIP esperam um pelo outro.

### Intenção registrada antes de gravar (`Services/BankVault.cs`)

- Cada operação guarda as gravações iniciadas: arquivo, hash de antes, hash de depois, lado (origem ou destino) e estado que passará a valer.
- **Se o registro não puder ser gravado, o save não é tocado.** O usuário recebe o motivo, e as mudanças continuam abertas.
- Registros da versão anterior, sem essa lista, continuam sendo lidos.
- Uma queda durante a própria recuperação não devolve o mesmo Pokémon duas vezes.

### Documentos do Android (`Services/MobileDocuments.cs`, `MobileSaveFolder.cs`)

- A cópia privada só é atualizada **depois** que o documento foi gravado e conferido. Por isso, ela serve de prova de que a entrega aconteceu.
- Se a queda deixar o documento pela metade, ele não substitui a cópia boa do app na sincronização da pasta, e dá para salvar por cima.

### Fluxos conferidos

| Fluxo | Situação encontrada | Agora |
|---|---|---|
| Salvar, arquivo do computador | Janela entre gravar e registrar | Intenção antes, confirmação depois |
| Salvar, documento do Android | Problema 1 | Confirma só depois do documento |
| Salvar como, Android | Problema 1 | Confirma só depois do documento |
| Save dentro de ZIP | Problema 1. “Gravar dentro do .zip” não chegava ao documento do Android | Os dois caminhos chegam ao documento |
| “Outro save” | Problema 2. “Salvar este save” não chegava ao documento do Android | Mesmas etapas, inclusive na gravação assíncrona |
| Pasta de saves do Android | A sincronização podia trocar a cópia de um save aberto em “Outro save” ou dentro de um ZIP | Arquivos abertos são ignorados |
| Emuladores | Usam o caminho direto do arquivo, sem código próprio de gravação | Igual ao Salvar no computador |

## Estratégia de recuperação

Na abertura, para cada gravação sem confirmação:

| Conteúdo do arquivo | Conclusão | O que acontece |
|---|---|---|
| Igual ao hash novo | A gravação aconteceu | Passa a valer; nada é repetido |
| Igual ao hash antigo, arquivo local | Não aconteceu | A intenção é descartada; os originais voltam se for preciso |
| Outro conteúdo, arquivo ausente ou documento sem prova | Dúvida | Os originais voltam para o Bank |

Numa transferência entre dois saves, os originais só deixam de ser guardados quando se sabe que o destino recebeu ou que a origem ainda tem o Pokémon. O que volta usa os bytes guardados, sem nova conversão. Se o lugar estiver ocupado, vai para um slot livre ou para a caixa “Recuperados”.

## Testes

### Reprodução antes da correção

Log em `evidencias/seg-antes.log`, com o código da rodada anterior:

| Cenário | Resultado antes |
|---|---|
| Salvar no documento: um Pokémon, lote e troca | Falhou: o Pokémon sumia em todos os passos anteriores à entrega |
| Salvar como | Falhou |
| ZIP do provedor e “Gravar dentro do .zip” | Falhou |
| Entre dois saves, morto antes de confirmar | Falhou: origem 0, destino 0, voltaram 0 |
| Controles: guardar no Bank; entre dois saves já confirmado | Passaram |

### Suíte nova `SaveSafety`

O programa inicia outro processo, que faz a transferência e se encerra no passo N com `Kill`, sem fechamento nem compensação. Um processo diferente faz a recuperação, duas vezes, e confere se nada sumiu, se os originais voltaram com os mesmos bytes, se não há repetição quando a operação terminou e se não sobrou temporário no Bank. Depois repete com N+1, até o fim. Os cenários `doc` e `como` usam a tela de verdade com um provedor de documentos falso; os outros usam os mesmos métodos, sem montar a tela.

| Pedido | Onde está |
|---|---|
| Encerrar antes, durante e depois de cada etapa | 14 cenários, de 13 a 47 passos cada |
| Falha ao gravar o registro de recuperação | Arquivo local e documento |
| Falha no documento final | Ao abrir e no meio, com e sem restauração do anterior |
| Permissão revogada | `permissão revogada` |
| Cancelamento | `Salvar como: cancelar e falhar` |
| Disco cheio | Erro 0x80070070 no registro e no meio do documento |
| Troca de aba durante a gravação | `trocar de aba durante a gravação` |
| Edições durante a gravação | Save principal, desfazer no meio e “Outro save” |
| Dois sentidos | `entre` e `entre-volta`; Bank para save e save para Bank |
| Individual e em lote | `local`/`doc` e `local-misto`/`doc-misto`/`entre-lote` |
| Várias reinicializações | Queda em cada passo da recuperação, e até 8 quedas seguidas |
| Bytes originais e ausência de repetição | Conferidos em todos os cenários |

Os cenários “misto” juntam lote, troca e guardar no Bank numa só gravação, para a suíte não repetir o mesmo caminho quatro vezes. “Gravar dentro do .zip” deixou de ter encerramento em cada passo, porque passou a usar o mesmo método do cenário `zip`; ficou com um teste do fluxo completo na tela.

Nenhuma conferência existente foi afrouxada. Duas suítes antigas mudaram: a `Android` ganhou casos de documento pela metade, e a `FirstSteps` ganhou uma espera (explicada abaixo).

### Resultados

| Verificação | Resultado |
|---|---|
| `SaveSafety` | 69 conferências, todas passaram, também pelo `run-tests.ps1` |
| `BankSafety` | 174 conferências, todas passaram |
| `Transfers`, `Android`, `SaveAndGifts`, `Tabs` | Passaram |
| Rodada completa, em Release | 87 de 88 |
| `FirstSteps`, depois da correção do teste | 16 de 16 execuções, oito ao mesmo tempo |
| Desktop Release | 0 erros, 0 avisos |
| Android Debug | 0 erros, 0 avisos |
| `git diff --check` | Limpo |
| Projetos originais do PKHeX | Nenhum arquivo alterado |

**`FirstSteps`:** o teste procurava o cartão do save no celular sem esperar a lista, que é lida em segundo plano. Com o computador carregado, às vezes ela ainda estava vazia (1 em 6 execuções simultâneas). Agora ele espera a lista; se o cartão não aparecer, continua falhando. A rodada completa não foi repetida depois disso, porque só esse arquivo de teste mudou.

## Evidências de integridade

- `evidencias/seg-antes.log` e `evidencias/seg-depois.log` (fora do Git): a mesma suíte antes e depois.
- Os originais são comparados byte a byte com os do início em cada queda, não só pela espécie.
- Só foram usados saves sintéticos em pasta temporária, com Bank, backups e histórico isolados.

## Como repetir os dois cenários

1. **Entre dois saves:** o roteiro da segunda revisão funciona igual. `BankVault.Saving(origem)` agora registra a intenção; grave a origem e encerre sem chamar o retorno. A recuperação em outro processo devolve um Pokémon.
2. **Android:** o roteiro chamava `vm.Export("TEMP.sav")`. **Esse roteiro literal ainda termina com o save marcado como salvo, e isso é esperado:** `Export` serve só para gravar num arquivo final do disco, e a tela não o usa mais para gerar temporários. O caminho equivalente é `vm.PrepareSave(caminho, remote: true)` seguido do encerramento: o save continua por salvar e o original volta. Pela tela, com o provedor falso, é o cenário `doc`.

Para rodar tudo: `Tools/PKHeX.Modern.Tests/run-tests.ps1 SaveSafety` (cerca de 10 minutos).

## Arquivos modificados nesta rodada

- **Novos:** `PKHeX.Modern/ViewModels/MainViewModel.Saving.cs`, `Tools/PKHeX.Modern.Tests/SaveSafety/`, este relatório.
- **Serviços:** `BankVault.cs`, `SafeFile.cs`, `CoreAdapter.cs`, `ZipSaves.cs`, `MobileDocuments.cs`, `MobileSaveFolder.cs`, `SaveLibrary.cs`.
- **Telas e modelos:** `MainViewModel.cs`, `OtherSaveViewModel.cs`, `SaveTabViewModel.cs`, `MainView.axaml.cs` (só o código; nenhum arquivo `.axaml` mudou).
- **Testes:** `Android/Program.cs`, `FirstSteps/Program.cs`, `run-tests.ps1`.
- **Documentação:** `CONTINUAR.md`, `PLANO-AVALONIA-12.md` e os quatro changelogs, com dois itens novos.

## Riscos remanescentes

- **Repetição em documentos do Android:** se o app cair depois de gravar o documento e antes de atualizar a cópia privada, não há prova da entrega, e o original volta para o Bank mesmo já estando no save. O mesmo vale para “Salvar como” num documento novo. É a escolha segura, mas o usuário pode ver um Pokémon repetido.
- **Troca entre dois saves:** são dois arquivos, gravados um depois do outro. Se o app cair entre as duas gravações, um dos Pokémon da troca pode ficar repetido.
- **Documento pela metade:** o Android não oferece troca atômica nesses arquivos. Uma queda no meio pode deixar o documento incompleto; o conteúdo anterior fica em `document-backups`, e a cópia do app continua boa.
- **Queda de energia:** os testes encerram o processo, não o computador. A ordem em que o sistema leva os dados ao disco nesse caso não foi testada.
- **Provedores reais:** Google Drive e semelhantes podem confirmar uma gravação que ainda não enviaram. O provedor dos testes é simulado.
- **“Sincronizar todos” da Pokédex no Android:** já gravava só a cópia do app nos saves fechados, e continua assim. Não move Pokémon.
