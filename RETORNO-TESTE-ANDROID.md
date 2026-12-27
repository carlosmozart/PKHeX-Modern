# Retorno do teste no Android e das falhas do CI

Relatório para o Codex avaliar, de 27/12/2026. As mudanças estão no `modern-ui`, no commit que traz este arquivo, logo depois do `3283ba205`. Para revisar: `git diff 3283ba205 <esse commit>`. **Não houve tag nem release:** a última versão pública continua sendo a 0.5.11, e os usuários não recebem atualização.

Isto não substitui a terceira revisão do código de gravação e do Bank (`RETORNO-SEGUNDA-REVISAO.md`), que continua pendente.

## Resumo

- O APK do `3283ba205` rodou num emulador (Android 14, 1080×2400, em paisagem) com cópias de saves reais. Não fechou nenhuma vez, mas mostrou **cinco defeitos**.
- Ao conferir as correções, apareceu um **sexto, mais grave**: tocar ou clicar num nome da lista de espécies não escolhia nada. Veio da troca para o Avalonia 12 e também afetava o Windows.
- O CI do `3283ba205` tinha falhas nos testes do Linux e do macOS, com arquivo em uso. Também foram corrigidas.
- No código final, as **88 suítes e as capturas nos 4 idiomas passaram** no Windows, sem nada pulado.
- Continuam sem validação: celular de verdade, provedores de arquivos na nuvem e as correções no macOS (dependem do CI deste push).

## Defeitos e correções

| # | Sintoma | Causa | Correção |
|---|---|---|---|
| 1 | O teclado cobria o campo em edição | A tela cheia não encolhe com o teclado, e nada tratava isso | `Views/MobileShell.cs`: `SetKeyboard`, `Lift` e `LiftFor` sobem a tela pelo `IInputPane`; `LimitList` limita a altura da lista de sugestões ao espaço livre |
| 2 | O resumo dizia “Edição ainda não aplicada” depois de salvar | `PokemonEditorViewModel.Apply` atualizava `_savedData` sem avisar que `IsModified` mudou | O `Apply` avisa, e `OnEditorEdited` refaz o resumo quando o aviso dele está desatualizado |
| 3 | A mensagem de salvo mostrava o caminho interno do app | `SaveToSourceAsync` não passava um nome para `ConfirmSave` | Passa o nome do documento ou o nome de exibição do ZIP |
| 4 | Um código de 64 caracteres aparecia como nome do grupo em Saves | `SaveLibrary.GetGroup` usava a pasta privada das cópias | `SaveLibrary.PrivateCopies` (só no Android) ignora a primeira pasta, quando ela é do app |
| 5 | Trocar o idioma no guia não mudava nada, e o aviso ficava atrás dele | No Android não havia como reiniciar | `App.MobileRestart` e `MainActivity.Restart`; `ReopenGuideAfterRestart` faz o guia voltar na abertura seguinte |
| 6 | Escolher um nome na lista de espécies fechava a lista sem escolher | No Avalonia 12, tocar num item devolve o foco ao campo. O `FullListAutoComplete` entendia como entrada no campo, reabria a lista e descartava a escolha | O controle ignora foco e soltura do toque que vêm da lista. Reabrir também não troca mais o nome escolhido pela última busca |

### Falhas do CI

- **`Services/FriendlyError.cs`:** “arquivo em uso” só era reconhecido pelos códigos do Windows. Agora vale também o `EWOULDBLOCK` (35 no macOS, 11 no Linux e no Android).
- **Suíte `BankSafety`:** o teste travava o arquivo com `FileShare.Read`, que no Unix não impede outra abertura. Fora do Windows, usa `FileShare.None`. Só o teste mudou aqui.

## O que foi verificado

**Suítes** (testes novos):
- `Android`: subida da tela, altura da lista, volta ao lugar, grupos de Saves, aviso do resumo e nome na mensagem.
- `Touch`: escolher espécie com toque e com clique, reabrir mantendo o nome, abrir a lista de itens sem perder o item segurado. O teste antigo (`Forms`) escolhia só com setas e Enter; por isso o defeito 6 passou.

**Emulador**, com os APKs das correções:
- troca de idioma no guia, com o app reiniciando sozinho e o guia em português;
- apelido digitado com o teclado aberto e salvo. Na caixa 1, a única diferença em relação à gravação anterior foi esse Pokémon;
- espécie escolhida pela lista com o teclado aberto (repetido no APK final);
- registro de travamentos vazio nesses testes.

**Linux:** `BankSafety` e `SaveAndGifts` passaram no Ubuntu (WSL) com as duas correções do CI. O restante das mudanças não rodou lá.

**Não testado:**
- a troca de item pelo toque no emulador (só na suíte, e só abrir a lista);
- as mudanças 1 a 6 com o app aberto de verdade no Windows: o exe final só foi compilado;
- a troca de idioma no guia não tem teste automático, só a conferência no emulador.

## Onde olhar com mais atenção

Pontos que o autor considera frágeis; nenhum deles falhou nos testes.

1. **Activity recriada** (`MobileShell`, ao entrar na árvore visual): há um único `MobileShell` para todas as Activities. O `_pane` é guardado só na primeira vez. Se o Android recriar a Activity, o teclado da nova pode não avisar a tela.
2. **Reinício com a Activity antiga:** o `MainActivity.Restart` é um método da instância. O `App.MobileRestart` é trocado a cada `OnCreate`, mas o `RestartAppRequested` guarda o valor de quando a tela foi ligada. Vale conferir se pode ficar apontando para uma Activity destruída.
3. **`JavaSystem.Exit(0)` logo após `StartActivity`:** funcionou no emulador. O `ConfirmCloseAsync` espera os saves em gravação. Conferir se o mesmo vale para o Bank e as preferências, e se uma edição ainda não aplicada no editor se perde sem aviso.
4. **`FullListAutoComplete.IsFromList`:** considera da lista tudo o que está fora da árvore visual do campo. Conferir o foco vindo de outro lugar, a navegação por Tab e a restauração do texto, que passa `SelectedItem` por nulo e volta. Os setters de espécie e item ignoram nulo; os da Caçada shiny usam `Text` e não foram testados com isso.
5. **`LiftFor` com lista:** sobe até o topo sem o limite da altura do teclado, então sobra uma faixa vazia entre a tela e o teclado. É proposital, para dar lugar à lista.
6. **`SaveLibrary.GetGroup`:** uma pasta do usuário chamada `pasta` não é afetada, porque a do app vem sempre antes. Conferir se há outro caminho de leitura no Android sem essa pasta.
7. **Campos fora do `MobileShell`:** uma janela ou diálogo próprio com campo de texto não sobe com o teclado.

## Pedido ao Codex

1. Avaliar as seis correções e os sete pontos acima, dizendo quais são problemas reais, com o cenário que os provoca.
2. Procurar outros controles afetados pela mudança de foco do Avalonia 12 (`OnGotFocus`, `OnLostFocus`, listas e menus abertos).
3. Fazer a terceira revisão pendente do código de gravação e do Bank.
4. Entregar um relatório na raiz, sem commit, push, tag ou release. As regras do projeto estão no `CLAUDE.md`; os projetos do upstream (`PKHeX.Core`, `PKHeX.WinForms`, `PKHeX.Drawing*`) não podem ser alterados, e os saves de `saves/` são somente leitura.
