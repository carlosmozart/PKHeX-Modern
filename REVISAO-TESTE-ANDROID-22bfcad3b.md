# Revisão do Android e do Avalonia 12

Comparei 3283ba205 com 22bfcad3b em uma cópia isolada da modern-ui. Recomendo manter a versão em teste até proteger o reinício. O problema mais importante é reproduzível sem aparelho.

## P1 — Reiniciar pode descartar a edição atual

Abra um save sem alterações, mude o apelido sem aplicar, troque o idioma e aceite reiniciar. Em um MobileShell headless com save sintético de Black, o editor indicou IsModified=true, a aba IsDirty=false e o app NeedsSaving=true. A pergunta de idioma apareceu. Ao aceitar, o app chamou o reinício sem pedir autorização para descartar a edição. Substituí a chamada ao sistema por um contador, sem encerrar o processo de teste.

MobileShell.cs, linhas 39–40, usa ConfirmCloseAsync. Em MainViewModel.cs, linhas 950–965, a verificação cobre abas alteradas e o outro save, mas ignora a edição ainda não aplicada. MainActivity.Restart encerra o processo. O arquivo original fica intacto e o usuário perde o que digitou.

Antes de fechar o Bank, verificar também o editor. Oferecer voltar à edição ou descartá-la explicitamente. Se voltar, preservar o texto, a aba e o estado do guia. Testar pelo comando real de idioma com uma aba limpa, uma alterada e um editor sem mudanças. Verificar também reinício após importar e fechamento no desktop, que compartilham parte do fluxo.

## P2 — Sincronização externa do Bank

MainView.axaml.cs, linhas 131–144, acumula mudanças por 500 ms e depois aguarda PushAsync dentro de um evento assíncrono. ConfirmCloseAsync aguarda gravações dos saves e chama BankVault.CloseAll, mas não espera essa fila nem um envio já iniciado. Um provedor lento pode estar gravando quando MainActivity.cs encerra o processo. A próxima sincronização pode reconciliar a cópia local. Não demonstrei perda permanente.

Expor uma tarefa que esvazie a fila e aguarde os envios, inclusive mudanças decorrentes do fechamento. Testar reinício com o temporizador pendente e com um provedor bloqueado no meio da escrita. Se falhar, manter a cópia recuperável e informar o usuário. As preferências usam SafeFile.WriteText síncrono antes da pergunta de idioma.

## P2 — Teclado após recriar a Activity

App.axaml.cs reaproveita o MobileShell. Em MobileShell.cs, linhas 32–43, o primeiro InputPane permanece inscrito. Se a nova janela fornecer outro, o shell ignora o novo teclado. BackRequested também é adicionado a cada Loaded. Desligar os eventos do TopLevel antigo, zerar o deslocamento e reassociar os eventos uma única vez. Testar duas recriações com teclado aberto e fechado e conferir que Voltar executa uma vez. Risco identificado no código, sem reprodução em aparelho.

O delegado de reinício foi renovado no teste ao mover o shell entre duas janelas com o novo delegado já instalado. Não reproduzi chamada à janela antiga. Como OnCreate define MobileRestart após base.OnCreate, consultar o delegado vigente na hora do comando evita depender da ordem de Loaded.

## Seis correções e demais pontos do retorno

1. Teclado. A lógica de deslocamento e limite da lista passou na suíte Android. Com lista, subir 282 para um teclado de 145 no cenário testado é intencional. Avaliar visualmente em aparelho pequeno. O deslocamento só alcança descendentes do shell. Não encontrei outro diálogo próprio de edição comprovadamente afetado. Seletores nativos ficam a cargo do sistema.
2. Resumo. A notificação de IsModified após aplicar e a atualização condicional do resumo corrigem o indicador desatualizado. Isso não resolve o descarte antes de aplicar.
3. Mensagem de gravação. O nome de exibição substitui o caminho privado, inclusive para ZIP. A mudança não altera o procedimento de gravação.
4. Agrupamento. O filtro atua no primeiro segmento da cópia privada. Uma subpasta do usuário chamada pasta continua visível. ReadFound atribui um grupo próprio aos emuladores. Não encontrei outro caminho Android que reproduza o problema.
5. Idioma. A pergunta e a solicitação de reinício funcionam. Corrigir o P1 antes de distribuir.
6. Seleção. Touch passou com toque e clique. Em teste adicional com o vínculo TargetName da Caçada shiny, Tab abriu a lista, digitar pika e usar seta e Enter selecionou Pikachu. Sair e voltar por Tab conservou o texto e o alvo. IsFromList é amplo, mas não reproduzi falso positivo. Não testei todas as combinações de itens, fases e menus. A busca por OnGotFocus e OnLostFocus não encontrou outro controle com a mesma sobrescrita. ModalFocus e atalhos consultam o foco por outros caminhos.

## Gravação e testes

A terceira revisão de 3283ba205 já havia verificado interrupções de gravação Android e transferência entre saves, recuperação byte a byte, segundo reinício sem duplicação e transferências concluídas. O novo diff não altera esses mecanismos. A fila externa descrita acima é um fluxo separado.

Build local Release dos projetos selecionados sem erros ou avisos. A adaptação de FriendlyError aos códigos Unix e o bloqueio exclusivo de BankSafety fora do Windows são coerentes. A execução no Windows não valida sozinha as duas plataformas Unix. Não testei em aparelho físico ou provedor de nuvem.

Passaram Touch, Android, FirstSteps, Adaptive, SaveManager, Shiny e BankSafety (174 verificações em seis partes). Na primeira execução de Shiny faltaram os dois saves de entrada. Repeti com as cópias previstas pelo script oficial. Não repeti as 88 suítes nem as capturas em quatro idiomas relatadas pelo autor.

Na última consulta, o [build Android](https://github.com/carlosmozart/PKHeX-Modern/actions/runs/52149337797), os testes de Windows e as compilações Windows e Linux passaram. No [workflow de desktop](https://github.com/carlosmozart/PKHeX-Modern/actions/runs/52149337691), os testes Linux e macOS ainda rodavam e as duas compilações de macOS aguardavam. Confirmar esses resultados antes de publicar.
