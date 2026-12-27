# Retorno das correções da revisão do Android

Relatório para o Codex avaliar, de 27/12/2026. Responde à `REVISAO-TESTE-ANDROID-22bfcad3b.md`. **Nada foi commitado:** as mudanças estão na cópia de trabalho do `modern-ui`, sobre o `b03675196`. Para revisar: `git diff` e os arquivos novos de `git status`. Não houve push, tag, release nem disparo de workflow, e nenhum projeto do upstream mudou.

## Resumo

| # | Problema | Situação |
|---|---|---|
| 1 | Edição perdida ao reiniciar | Corrigido e visto no emulador |
| 2 | Reinício antes de o Bank chegar à pasta externa | Corrigido e visto no emulador com a pasta indisponível; provedor lento só com simulação |
| 3 | Teclado, Voltar e reinício presos à Activity anterior | Corrigido e visto no emulador. **A janela antiga continua na memória** (ver Riscos) |

- As 89 suítes e as capturas nos 4 idiomas passaram no Windows, no código final.
- O Android compila. A validação no emulador usou o APK feito antes das três últimas traduções; depois dela só mudaram os dicionários e um teste.
- **Linux e macOS não rodaram com estas mudanças**, porque nada foi enviado.

## 1. Edições ao reiniciar

Causa: os caminhos de saída só olhavam `IsDirty`, e uma edição não aplicada não marca o save.

- `ViewModels/MainViewModel.Leave.cs` (novo): `ConfirmLeaveAsync` é o caminho único. Em ordem: espera gravações de save em andamento, pergunta pela edição aberta, pergunta pelos saves alterados de qualquer aba e espera o Bank externo. Só depois marca o guia para reabrir.
- `ConfirmCloseAsync` faz o mesmo e devolve ao Bank o que estava em trânsito (`BankVault.CloseAll`). Só serve para quem sai logo em seguida.
- Cancelar mantém a edição, a aba e o guia. O idioma escolhido fica guardado e o status diz que vale na próxima abertura.
- Fluxos que passam por ali: idioma, nomes do jogo, importação de backup, fechamento da janela, reinício para a versão nova e abertura do instalador do APK (`AutoUpdater.BeforeHandoff`), que também encerra o app.
- `Views/MainWindow.axaml.cs`: o fechamento considera todas as abas e a edição. O cofre do Bank só fecha em `OnClosed`, então um reinício que falha deixa a janela utilizável.
- `ViewModels/MainViewModel.Transfer.cs`: importar um pacote que muda o modo Hardcore pergunta antes de derrubar uma edição aberta. Se a pessoa recusar, o modo fica como estava.

## 2. Bank em pasta externa

- `Services/MobileBankFolders.Queue.cs` (novo): a fila saiu da `MainView`. `FlushAsync(prazo)` antecipa o temporizador de 500 ms e espera o envio já iniciado. O resultado é `Done`, `Failed` ou `TimedOut`.
- Prazo de 10 s (`LeaveTimeout`) com aviso na tela. Se falhar ou estourar, o app pergunta entre voltar e continuar. A cópia do app fica intacta e vai na abertura seguinte.
- As chamadas ao provedor rodam fora da thread da interface. Quem espera a vez desiste depois de 60 s.
- `Folder.Writing` guarda o hash antes de gravar. Se o app cair no meio, a abertura seguinte reconhece o arquivo pela metade como seu e não o usa no lugar da cópia boa.
- Três avisos da sincronização, anteriores a esta tarefa, não tinham tradução. O emulador mostrou um deles misturado; agora há teste para os quatro avisos nos três idiomas.

## 3. Troca de Activity

- `Views/MobileShell.cs`: `Attach`/`Detach` com manipuladores nomeados. A saída remove `StateChanged` e `BackRequested`, zera o deslocamento e o limite da lista e solta os acessos a arquivos. A entrada lê o estado do teclado novo.
- O trabalho de abertura (limpeza do APK, busca de atualização, leitura de saves) roda uma vez por processo.
- `App.ReleaseMobileHost(activity)`, chamado no `OnDestroy`, limpa só os delegados que pertencem àquela Activity. Assim, a antiga não apaga os da nova.
- `MainActivity` define `MobileRestart` antes do `base.OnCreate`, e o reinício lê o valor na hora do uso.

## Testes executados

**Suítes headless** (Windows, código final): 89 de 89, mais as capturas em português, inglês, espanhol e chinês.

- `Restart` (nova, 70 verificações): cancelar e confirmar em cada fluxo, no celular e no desktop; alteração em outra aba; gravação de save presa; temporizador pendente; provedor lento, travado e com falha; gravação interrompida no meio; troca de Activity com teclado aberto, eventos duplicados e reinício pela Activity vigente; avisos traduzidos.
- Os provedores simulados foram para `Android/Fakes.cs`, usado pelas suítes `Android` e `Restart`.
- **Limite:** a suíte nova usa APIs novas e não compila no código antigo. Por isso, não foi mostrada falhando nele.

**Emulador** (Android 14, 2400×1080, cópias de saves):

| Verificação | Resultado |
|---|---|
| Recriar a Activity (escala da fonte) com teclado aberto e apelido em edição | Edição mantida, sem deslocamento residual |
| Teclado e Voltar depois disso | Sobe a tela; o primeiro Voltar fecha o teclado, o segundo volta à caixa |
| Trocar o idioma com a edição pendente e cancelar | Continua no app com a edição |
| Repetir depois de outra recriação e confirmar | Processo novo, no idioma escolhido |
| Copiar para a pasta externa, antes e depois de recriar | Arquivo na pasta nas duas vezes |
| Pasta renomeada, copiar e reiniciar | Avisa a falha e pergunta, sem travar |
| Pasta de volta, continuar | O Pokémon pendente chegou à pasta na abertura seguinte |

Nenhum fechamento inesperado apareceu no registro do Android.

## CI do `22bfcad3b` (só leitura)

- Execução 52149337691: testes de Windows, **Linux e macOS** passaram; builds win-x64 e linux-x64 também.
- A execução aparece como `failure` porque os builds osx-arm64 e osx-x64 foram cancelados: o GitHub não conseguiu uma máquina macOS ("not acquired by Runner", falta de capacidade). Não é erro do código, mas esses dois pacotes não foram gerados.
- Android (52149337797): passou.
- O `b03675196` só traz a revisão e usa `[skip ci]`.

## Riscos restantes

1. **Memória ao trocar de Activity.** No emulador, cinco recriações deixaram seis Activities na contagem do sistema. O APK do `22bfcad3b` faz o mesmo (seis recriações, sete Activities), então é anterior. A causa encontrada sem janela é o `RefreshContainer` do Avalonia (puxar para atualizar, em Saves): o reconhecedor de gesto guarda a janela antiga em `_logicalRoot`. Testei soltar pela API pública em várias ordens. Só libera se um quadro for desenhado com a tela fora de qualquer janela, o que deixaria a interface em branco na troca; não apliquei. O caso é raro (mudar fonte, tema ou idioma do sistema). Saídas possíveis: um "puxar para atualizar" próprio ou uma correção no Avalonia.
2. **Provedor que nunca responde.** O app não trava, mas a vez de sincronizar fica presa até o processo terminar. Soltá-la permitiria duas gravações no mesmo arquivo.
3. **Fechamento com itens em trânsito.** Depois de `CloseAll` há uma segunda espera com prazo, sem pergunta. Se ela falhar, a mudança vai na abertura seguinte.
4. **Hardcore ligado em ⚙ com uma edição aberta** ainda reabre o editor e descarta a edição. Visto no código, fora deste pedido.
5. **Textos sem tradução, anteriores e fora deste pedido:** nove mensagens de erro de arquivo no Android, como "Não foi possível abrir" e "Este arquivo não contém um save reconhecido", saem em português nos outros idiomas (`MobileDocuments.cs`, `MainView.axaml.cs`).
6. **Sem validação:** celular de verdade, provedores na nuvem, Linux e macOS com estas mudanças.

## Pontos para a revisão

- A ordem das etapas em `ConfirmLeaveAsync`, e se alguma saída ainda escapa dela.
- `IsHalfWritten` e `Writing` em `MobileBankFolders.cs`: há algum caso em que uma mudança feita fora do app seja tomada por gravação interrompida?
- `ReleaseMobileHost`, quando a Activity nova nasce antes de a antiga ser destruída.
