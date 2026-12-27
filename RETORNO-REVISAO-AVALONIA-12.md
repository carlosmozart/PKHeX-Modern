# Retorno da revisão da `avalonia-12`

Resposta ao relatório `REVISAO-AVALONIA-12-9abbbcf08.md`, em 26/12/2026. As mudanças estão na worktree, sobre o commit `9abbbcf08`, **sem commit, push, merge, tag, release ou GitHub Actions**. Para revisar: `git diff 9abbbcf08` e os arquivos novos de `git status`.

## Resumo

- Os três problemas de perda de Pokémon foram reproduzidos por teste e corrigidos. A investigação achou outros do mesmo tipo, também corrigidos.
- No código revisado, 68 das 136 conferências da suíte nova `BankSafety` falhavam. Hoje são 174, e todas passam.
- Regra adotada: **na dúvida, um Pokémon fica repetido, nunca apagado**.
- As melhorias de interface e a identificação de origem e destino foram feitas e conferidas em 800×360 e 892×412.
- Das 87 suítes, 86 passaram na rodada final; a outra tinha um defeito no próprio teste e passou depois de corrigida. Desktop Release e Android Debug compilam sem erros nem avisos.
- Continuam sem validação: celular, Linux e macOS reais, e uma pessoa que nunca usou o app.

## Problemas reproduzidos

Todos com saves sintéticos, Bank isolado e pasta temporária.

### Apontados pela revisão

| # | Problema | Reprodução em `BankSafety` |
|---|---|---|
| 1 | Com a tela velha, mover apagava o Pokémon que estava no Bank naquele momento | Origem e destino trocados por fora antes da ação, com a pergunta aberta, em lote, entre caixas do Bank e em pasta externa |
| 1 | Dois erros de leitura contavam como “nada mudou” | Origem travada antes e depois da pergunta |
| 2 | A substituição apagava o antigo antes de gravar o novo | Gravação negada em slot único, troca, lote, ordenação e pasta externa |
| 2 | O lote perdia Pokémon se a segunda gravação falhasse | Falha injetada na segunda gravação, nos dois sentidos |
| 3 | Desfazer só recuperava o save | Ida, desfazer, refazer e desfazer de novo, comparando os bytes dos dois lados |
| 3 | Fechar sem salvar perdia o que tinha saído do Bank | Fechar a aba, fechar o app, recarregar, falha ao salvar e encerramento no meio |
| 4 | Dois saves iguais tinham o mesmo nome na prévia | Dois `Black.sav` em pastas diferentes, membros de um ZIP e hackrom |
| 5 | Alvos menores que 48; editor e Pokédex sem conteúdo à vista em 800×360 | `Adaptive`, agora em todas as páginas |

### Achados na investigação

- Um arquivo do Bank que o app não consegue ler aparecia como slot vazio, e dava para gravar por cima.
- Excluir ou importar com a tela velha atingia outro Pokémon.
- Excluir uma caixa sem slots ocupados apagava, sem perguntar, arquivos fora da numeração. Excluir caixa ou banco apagava também o que chegasse com a pergunta aberta.
- “Atualizar anexado” sobrescrevia a versão anterior sem guardar cópia.
- Com o `anexados.json` ilegível, a gravação seguinte apagava a lista antiga.
- Mover um anexado para um save apagava as variantes dele.
- O mesmo save aberto numa aba e em “Outro save”: o último a salvar apagava as mudanças do outro.
- “Outro save” não devolvia ao Bank o que saiu dele, ao desfazer ou ao fechar.
- Uma importação de dados interrompida durante a troca de pastas deixava o app sem o Bank anterior.
- Mover entre caixas do Bank regravava o arquivo, em vez de levar os bytes originais.
- Arquivos `.tmp` de outros programas na pasta do Bank eram lidos como Pokémon.
- No celular, durante o arraste, parar na seta podia passar várias caixas de uma vez se a tela demorasse a desenhar. Não havia perda, mas o Pokémon caía numa caixa mais distante.

## Causas identificadas

1. **A tela era tratada como verdade.** A prévia usava o Pokémon em memória, e a conferência, o arquivo atual. Nada comparava os dois.
2. **Falta de uma operação única.** Cada fluxo chamava gravar e apagar por conta própria, em ordens diferentes e às vezes ignorando o resultado.
3. **O histórico só conhecia o save.** O lado do Bank era gravado na hora, e os bytes originais se perdiam. Converter de volta não recupera campos que a outra geração não tem.
4. **Erro, vazio e ilegível eram o mesmo valor**, `null`.
5. **O nome mostrado era o do jogo**, e não o do arquivo.
6. **Os testes de toque mediam três páginas**, e nenhum verificava se havia conteúdo à vista.

## Correções implementadas

### Segurança dos dados

- **Gravação segura (`Services/SafeFile.cs`):** grava num temporário, confere e só então troca. O arquivo anterior continua no lugar até o fim. Vale para o Bank, saves, ZIPs, preferências, linha do tempo e espelhos do Android.
- **Operação única (`BankTransaction`, em `Services/BankVault.cs`):** remover, gravar, trocar e vincular valem juntos ou não valem. Se um passo falha, os anteriores são revertidos.
- **Originais guardados:** os bytes de tudo o que sai do Bank ficam em `bank/.guardados/` até o save ser gravado. Desfazer, refazer, fechar sem salvar e recarregar devolvem os dois lados, com vínculos e variantes.
- **Interrupção:** ao abrir, o app devolve o que ficou no meio e avisa. Se o lugar foi ocupado, o Pokémon vai para outro slot ou para a caixa “Recuperados”; o ocupante não é tocado.
- **Tela velha:** cada slot guarda a marca do arquivo que mostrou. O app compara com o disco antes de perguntar e antes de gravar. Se mudou, recarrega, avisa e não move nada.
- **Arquivo ilegível:** aparece como “Desconhecido”, ocupa o slot e nunca é substituído.
- **Versões anteriores:** “Atualizar anexado” guarda as 5 últimas em `.anteriores`.
- **Exclusão de caixa e banco:** conta todos os arquivos da pasta e não apaga se algo mudou durante a pergunta.
- **Mesmo arquivo aberto duas vezes:** aba e “Outro save” se recusam a abrir o mesmo save.

### Interface

- **Origem e destino:** a prévia mostra o arquivo, ou `ZIP › arquivo`, com o mínimo de pasta que distingue os iguais, nunca o caminho completo. Hackroms aparecem como “ROM modificada”. Em lote, cada origem leva o próprio arquivo.
- **Editor básico no celular:** Básico e Avançado foram para a linha de voltar, e o cartão ficou compacto. Tipos, bola, origem e Showdown ficam em “Ficha ▾”. O apelido aparece sem rolar.
- **Pokédex no celular:** abre com as espécies à vista; “Filtros” e “Resumo e ações” são botões.
- **Pesquisa e Jogo:** tinham o mesmo problema e receberam a mesma solução. Na página Jogo, a contagem também cobria um botão.
- **Toque:** os seis alvos pequenos passaram a ter 48. Os slots compactos são a exceção documentada: pelo menos 48 de largura e altura mínima de 40 (892×412) ou 32 (800×360). “Selecionar” é a alternativa.
- **Seta durante o arraste:** a próxima troca só conta depois de a caixa nova aparecer.
- O desktop foi conferido nas telas alteradas e não mudou visualmente.

### Traduções

- **23 chaves removidas:** conferidas por script nos três idiomas. São textos reescritos ou retirados, como “ATALHOS”, “SAVES RECENTES”, “Erro ao salvar: {0}” e versões antigas da Ajuda. Nenhuma é usada pela interface, então não voltaram.
- **2 chaves repetidas no inglês:** “A caixa atual está cheia…” e “Cartões”, com valores iguais. Ficou a primeira de cada.
- **34 textos novos** em inglês, espanhol e chinês. Os três dicionários têm 3.221 chaves, na mesma ordem e sem repetição.
- Ajuda com dois tópicos novos sobre o Bank. Os quatro changelogs têm a seção “Bank mais seguro” e a correção da seta.

## Arquivos modificados

Nenhum arquivo de `PKHeX.Core`, `PKHeX.WinForms`, `PKHeX.Drawing*` ou `Tests` mudou.

- **Novos:** `PKHeX.Modern/Services/SafeFile.cs`, `PKHeX.Modern/Services/BankVault.cs`, `Tools/PKHeX.Modern.Tests/BankSafety/` e este relatório.
- **Serviços:** `AppSettings`, `AppTransfer`, `BankLinks`, `BankStorage`, `CollectionSources`, `CoreAdapter`, `FriendlyError`, `HelpContent`, `MobileBankFolders`, `MobileSaveFolder`, `SaveBackup`, `SaveTimeline`, `SlotHistory`, `ZipSaves`.
- **ViewModels:** `BankPageViewModel`, `MainViewModel` (e `.Startup`, `.TransferGuard`), `OtherSaveViewModel`, `SaveTabViewModel`, `SlotViewModel`.
- **Telas:** `App.axaml`, `Theme/Styles.axaml`, `MainView.axaml`, `MainWindow.axaml.cs`, `PokemonEditorView.axaml`, `SlotDragController.cs`.
- **Textos:** os três dicionários, os quatro changelogs, `CONTINUAR.md` e `PLANO-AVALONIA-12.md`.
- **Testes:** `Adaptive`, `Home`, `Touch`, `Transfers` e `run-tests.ps1`.

## Testes de regressão adicionados

- **`BankSafety` (nova, 174 conferências):** além dos casos acima, injeta uma falha e encerra o processo **em cada passo do disco**, nas operações de guardar, trazer, trocar e lote. Cobre também Gen 1 e 2, duas janelas do app, caixa renomeada ou excluída antes de desfazer, troca de aba e importação interrompida.
- **`Transfers`:** desfazer precisa devolver o mesmo arquivo do Bank; a seção 9 confere a identificação nos quatro idiomas.
- **`Adaptive`:** alvos de 48 em todas as páginas; Pokédex, Pesquisa, Jogo e editor com conteúdo à vista nos dois tamanhos de celular.
- **`Touch`:** caixa lenta para desenhar durante o arraste.

## Resultados dos builds e testes

Tudo local, neste PC, com Windows.

| Verificação | Resultado |
|---|---|
| Suíte completa, 87 suítes em Release, quatro por vez | 86 passaram; a `Home` falhou por um defeito do teste. Corrigida, passou nas 7 execuções seguintes, 6 delas ao mesmo tempo |
| `BankSafety` | 174 de 174 (no código revisado, 68 de 136 falhavam) |
| Desktop Release | 0 erros, 0 avisos |
| Android Debug | 0 erros, 0 avisos |
| `git diff --check` | limpo |
| Projetos originais do PKHeX | nenhum arquivo alterado |

Depois da rodada completa, só o teste da `Home` mudou; o código do app é o mesmo que foi testado e compilado.

As suítes foram compiladas juntas e executadas quatro por vez, com os mesmos argumentos e cópias de saves do `run-tests.ps1`, que roda uma por vez. Os saves reais só foram lidos em cópias temporárias, como o próprio script já faz.

**Falhas encontradas no caminho**
- **Primeira rodada completa: 84 de 87.** Meu script compilava as bibliotecas em Debug. Isso fez a `GameEvents` parar num `Debug.Assert` do Core e deixou a `ShowdownLegal` lenta, até passar do limite de 20 s do legalizador. As duas passaram em Release, sem mudança no código delas.
- **`Touch`, na mesma rodada:** defeito real, o da seta que passava várias caixas. A falha já tinha aparecido em outras duas execuções. Foi reproduzida com uma caixa lenta para desenhar e corrigida.
- **`Home`, na segunda rodada:** o teste conferia o resumo da Pokédex antes de a leitura em segundo plano terminar. O teste agora espera, e a conferência do filtro por geração exige que haja cartões.

## Evidências visuais

Renderizadas sem janela, com saves sintéticos, na pasta `evidencias/revisao/` (fora do Git, só neste PC). “Antes” é o commit `9abbbcf08`, com os mesmos saves e seleções.

- [Antes e depois no celular, 800×360 e 892×412](evidencias/revisao/folha-antes-depois-celular.png)
- [Idiomas e temas no celular](evidencias/revisao/folha-idiomas-temas.png)
- [Desktop depois das mudanças](evidencias/revisao/folha-desktop.png)
- [Índice de todas as imagens](evidencias/INDICE.md)

## Pendências e riscos remanescentes

**Sem validação, e por isso abertas no plano**
- Android em aparelho físico, inclusive o app encerrado pelo sistema durante uma gravação. Linux e macOS reais.
- Uma pessoa que nunca usou o app.
- Revisão nativa dos textos novos em espanhol e chinês.

**Comportamentos aceitos**
- Guardar um Pokémon no Bank e fechar o save sem salvar deixa o Pokémon nos dois lugares. É proposital.
- Depois de o save ser gravado, os originais guardados são liberados. Desfazer dentro da sessão continua valendo; depois de fechar, a volta é pelos backups.
- `.guardados` não entra na exportação do app. Exporte com os saves já gravados.
- Os botões internos de subir e descer dos campos numéricos mantêm o tamanho do Avalonia; o campo inteiro tem 48 de altura.
- Levar **um** Pokémon direto do Bank para “Outro save” continua recusado com aviso, como antes. Em lote funciona.

**Riscos**
- `MainViewModel.cs` concentra a mudança mais delicada: mover, desfazer e fechar. É onde a segunda revisão rende mais.
- A gravação segura depende de o sistema trocar arquivos de forma atômica. Em pastas de rede ou do Android isso pode não valer; nesses casos, a proteção é a cópia guardada.
- O travamento antigo do ⚖ com shiny no FireRed não voltou a acontecer, e a causa continua desconhecida.
