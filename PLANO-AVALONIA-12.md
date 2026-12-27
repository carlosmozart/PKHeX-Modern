# PKHeX Modern — plano de correções e evolução da interface

Preparado em 26/12/2026 para execução pelo Claude e revisão pelo Codex. Este documento é local na raiz da worktree `avalonia-12`. O código analisado foi `82fe1209b`, com Avalonia 12.2.2. A referência da `modern-ui` era `16745d907`. Confira o estado atual antes de editar. O projeto é usado em dois PCs.

## Pedido para o Claude

Leia o plano inteiro, `CLAUDE.md`, as instruções do usuário em `AGENTS.md` quando disponível, `PKHeX.Modern/CONTINUAR.md` e `PKHeX.Modern/ROADMAP.md`. Execute as etapas A a D na ordem indicada. Comece pelos testes de reprodução. Entregue as melhorias visuais junto com as correções, em lotes que possam ser avaliados separadamente. A etapa E é uma fila de propostas para outra rodada. Registre o que concluiu, os comandos e as evidências no fim deste documento. Se um caso já estiver resolvido, comprove com um teste e evite refazê-lo.

**Limites do trabalho**

- Trabalhe apenas na worktree da branch `avalonia-12`. Neste PC, a partir da raiz principal, entre em `.worktrees/avalonia-12`. Os caminhos abaixo partem dessa worktree. Arquivos de produto como `Services/...`, `Views/...`, `ViewModels/...` e `App.axaml` ficam sob `PKHeX.Modern/`.
- Execute `git worktree list`, `git status -sb`, `git log -10 --oneline` e `git diff --stat modern-ui...HEAD`. Anote o SHA. Preserve trabalho alheio. Se o HEAD mudou, confira em especial os arquivos dos lotes A e B. Não faça reset, sincronização automática ou troca de branch.
- Sem commit, push, merge, tag, release, deploy, alteração de versão ou GitHub Actions. A cota do usuário estava perto de 90%. Faça os builds e testes localmente. Não acesse credenciais nem a keystore. Não publique APK. Os lotes são divisões de trabalho, não instruções de publicação.
- Não edite Core, WinForms, Drawing, testes do upstream ou seus arquivos de projeto. Leia as APIs necessárias. Não instale novos pacotes nem baixe material de terceiros sem autorização. A restauração das dependências já declaradas está liberada.
- Saves reais são somente leitura. Use cópias temporárias, de preferência casos sintéticos. Isole Bank, backups, histórico, caçadas e configurações. Nunca capture a tela do computador. Renderize em modo headless com saves sintéticos. Não inclua nome de treinador real, caminho pessoal ou dados de usuário nas evidências.
- Preserve a identidade visual do Modern e o comportamento desktop. Reutilize Avalonia, estilos, serviços e ViewModels. Não copie código, imagens, sons ou identidade do PKForge. Não adicione uma segunda tecnologia de UI. Não introduza novos atalhos que conflitem com os existentes.
- Os números de versão 0.5.12 e 0.6.0 são sugestões de agrupamento. Mantenha os itens dos quatro changelogs em Próxima versão. Deixe as decisões de lançamento com Carlos.

## A. Confiabilidade dos saves — prioridade máxima

Os dois primeiros erros foram reproduzidos no commit de referência, mesmo com as 83 suítes aprovadas. A3 a A5 são riscos observados na revisão. Primeiro demonstre o comportamento atual. Para cada correção, registre o caso que falhava e o resultado após o ajuste. Não misture alterações cosméticas neste lote.

### A1. Espécie fora do catálogo na comparação

- [x] Em `Tools/PKHeX.Modern.Tests/SaveCompare/Program.cs`, crie dois `SAV4HGSS` novos. No primeiro, insira um `PK4` de espécie 2000, com checksum atualizado, em caixa 0, slot 0, via `SlotWrite.Exact`. Deixe o segundo vazio. Use o objeto em memória para evitar que o carregador normalize o exemplo.
- [x] Execute `SaveCompare.Compare(a,b)`. Na versão inicial, `OnlyLeft.Count == 1` e a leitura de `new SaveCompareEntryViewModel(resultado.OnlyLeft[0]).Name` lança exceção por índice. Teste a propriedade diretamente. Uma captura sozinha pode esconder erro de binding.
- [x] Revise `ViewModels/SaveCompareViewModel.cs`, `Services/SaveCompare.cs`, `Services/BackupCompare.cs`, `Services/SaveTimeline.cs`, `Services/EntitySearch.cs`, `Services/RomHack.cs` e o caminho do sprite. Reaproveite um resolvedor de nomes com limites verificados. Para o ID 2000 exiba `#2000` quando não houver nome. Não substitua por outra espécie. Preserve ovo, shiny e localização.
- [x] Teste também nível, ordenação, tooltip e renderização das duas colunas. Onde a tabela de dados pessoais ou o sprite não suportar o ID, use informação indisponível ou ícone neutro. Não deixe uma falha de sprite apagar a coleção. Distinga slot realmente vazio de `CoreAdapter.IsUnknown` nas gerações que decodificam espécie interna inválida como zero. Não exponha comandos de gravação sobre slots protegidos.
- [x] Aceite quando inverter os lados, fechar e reabrir funcionar nos quatro idiomas, sem exceção, sem alterar bytes e sem transformar um desconhecido em vaga livre. Cubra também uma espécie normal e uma espécie conhecida pelo catálogo global que o jogo original não possui.

### A2. Falsos Pokémon em comum nas gerações 1 e 2

- [x] Em dois `SAV2(LanguageID.English, GameVersion.C)`, insira respectivamente um `PK2` Pikachu e um clone dele com a espécie alterada para Bulbasaur. Mantenha OT DEMO, TID 1234 e todos os DVs iguais. Use o primeiro slot de caixa e confirme que a leitura devolve 25 e 1. Hoje o resultado é 1 em comum e zero exclusivos. O esperado é zero em comum e um exclusivo de cada lado.
- [x] Investigue `BackupCompare.Key`, os dois métodos `Missing` em `BackupCompare` e `SaveCompare` e todos os consumidores. Centralize o pareamento em um único serviço. Preserve o critério de EC, PID e treinador para Gen 3+ e o contrato de qualquer chave persistida. Não use texto traduzido como identidade.
- [x] Para Gen 1/2 forme grupos por treinador, TID e DVs. Dentro de cada grupo consuma correspondências exatas primeiro. Depois aceite somente espécies compatíveis por evolução em uma direção ou na outra, inclusive etapas intermediárias. Consulte as cadeias de evolução do Core e `Services/AssistedEvolution.cs`. Uma raiz familiar comum sozinha confundiria Jolteon com Vaporeon.
- [x] Em grupos com colisões, preserve multiplicidade, resultado determinístico e simetria ao inverter os saves. Prefira o maior número de pares válidos após os exatos. Nunca use a mesma entrada duas vezes. Evite uma busca quadrática sobre caixas inteiras. Espécies sem família resolvível só podem corresponder por identificador confiável. Não afirme identidade única quando os dados antigos não permitem distingui-la.
- [x] Replique os testes em `BackupCompare` e `SaveCompare`. Cubra Gen 1, Gen 2, Gen 1 ↔ 2 quando suportado, Pikachu ↔ Raichu, Eevee ↔ Vaporeon, Jolteon ↔ Vaporeon, OT ou DV diferente, clones 2 contra 1, mudança de caixa, nível e ordem, e o caminho Gen 3+. Para toda leitura completa verifique `Both + OnlyLeft.Count == totalA` e o equivalente à direita.

### A3. Leitura incompleta não pode parecer coleção vazia

- [x] Examine os blocos que retornam lista vazia ou zero ao capturar exceções em `SaveCompare.Read`, `BackupCompare.Pokemon` e `SaveTimeline.Capture`. Simule uma falha após ler uma caixa com método interno testável, mantendo o Core intacto. Compare com um save legitimamente vazio.
- [x] Modele explicitamente valor válido, indisponível e parcial onde necessário. Se somente os metadados forem confiáveis, mostre-os e sinalize qual lado falhou. Suprima totais em comum e exclusivos inconclusivos. Não informe que todos os Pokémon sumiram nem que os saves são idênticos. Não grave um snapshot incompleto como progresso válido.
- [x] Em `ViewModels/SaveManagerViewModel.cs` preserve o retorno e a seleção. Impeça restauração a partir de uma prévia enganosa. Mantenha o fluxo independente de restauração com suas confirmações e backup preventivo. Registre somente o estágio e o tipo da falha no diagnóstico. Teste falha à esquerda, à direita, nas duas, arquivo removido e nova tentativa.

### A4. Resumo do backup e significado de progresso

- [x] Compare `Services/BackupChanges.cs`, `SaveTimeline.Diff`, `BackupCompare.Compare` e `BackupEntryViewModel.ChangeTitle`. Hoje a linha do tempo filtra diferenças financeiras abaixo de 1.000 e alguns recuos. Um resumo vazio não prova igualdade.
- [x] Separe a política de resumo da linha do tempo da comparação entre backups. Preserve a linha do tempo enxuta. Nos backups mostre diferenças positivas e negativas nos campos acompanhados, inclusive dinheiro abaixo do limite, tempo, Pokémon, espécies, shinies, insígnias e Pokédex quando disponíveis. Compare multiplicidades. Evite extrair sinais e categorias de frases traduzidas.
- [x] Diferencie primeiro backup, leitura incompleta, nenhuma mudança nos indicadores e mudanças detectadas. Não prometa igualdade byte a byte. Revise agrupamento por origem, jogo e treinador, nomes repetidos, ZIP com múltiplas entradas e atualização assíncrona da lista. Não misture históricos de treinadores diferentes.
- [x] Casos mínimos com diferenças de 1, 999 e 1.000 em ambos os sentidos, remoção de um shiny, redução de Pokédex, contagem constante com troca de espécie, backup anterior ilegível, horários iguais e atualização cancelada. Teste também que restaurar continua exigindo confirmação.

### A5. Coleções grandes e responsividade

- [x] Meça antes de otimizar. Em `SaveCompareSideViewModel` a primeira página tem 60 entradas e Mostrar todos materializa o restante em `Views/SaveCompareView.axaml`. Use saves sintéticos com 0, 1, 59, 60, 61 e mais de 1.000 exclusivos, respeitando a capacidade de cada jogo.
- [x] Se a lista inteira for criada, prefira paginação limitada por lado ou virtualização real verificada. Um botão Mostrar mais que acumula todos os controles indefinidamente não resolve o pior caso. Preserve ordenação, contagem, contexto ao inverter, rolagem e navegação por teclado. Crie sprites sob demanda. Mantenha bindings e controles na thread da interface.
- [x] Meça tempo até a primeira interação, maior intervalo sem resposta do Dispatcher, número de cartões materializados e memória após dez aberturas e fechamentos. Compare na mesma máquina e configuração. Verifique que fechar durante carregamento não reabre uma comparação antiga. Registre números e limitações do teste headless.

**Saída de A** — Execute `SaveCompare BackupCompare RomHack PartyGaps Timeline SaveManager BackupMetadata Evolution`. Registre falhas e resultados. Mantenha o lote de correções publicável independentemente da reformulação visual.

## B. Protótipos e estrutura da interface adaptativa

Objetivo principal da segunda etapa. Na referência, `Views/MobileShell.cs` dimensiona uma área de 1180 × 620. Em 892 × 412 a escala é cerca de 0,665. A captura Android de `Tools/PKHeX.Modern.Tests/Docs/Program.cs` usa 1536 × 650 e não revela essa redução. A interface deve permanecer confortável e operacional em espaço menor.

### B1. Registrar a referência e desenhar as três telas mais importantes

- [x] Gere uma referência local antes de alterar o layout. Use os mesmos saves sintéticos, seleções, idioma, tema e tamanho no antes e depois. Fixe os dados variáveis. Guarde imagens temporárias fora dos arquivos publicados. Não substitua as capturas oficiais do site ou do README nesta etapa.
- [x] Produza seis protótipos headless com Avalonia, Início, Caixas e Bank em desktop 1440 × 900 e celular 892 × 412. Use controles funcionais sempre que possível. Compare com a referência e registre escolhas antes de propagar o padrão. Mostre as variantes com seleção, sem seleção e texto longo. Não é necessária uma nova dependência.
- [x] Preserve vermelho do tema padrão, cartões, sprites, indicadores de tipos, origem, shiny e legalidade. Use recursos dinâmicos de cor e tipografia. Não fixe o tema padrão em controles novos. Mantenha o foco no conteúdo e reduza contornos e comandos repetidos.

Esboços de distribuição, com liberdade para ajustar medidas conforme os testes:

| Tela | Desktop | Celular em paisagem |
|---|---|---|
| Início | Navegação fixa, jogo ativo, recentes e progresso | Cabeçalho curto, retomar jogo, biblioteca rolável e destinos principais |
| Caixas | Navegação, grade e editor lateral ajustável | Menu recolhido, caixa central, equipe compacta, ações próximas aos polegares e inspetor expansível |
| Bank | Origem e destino visíveis lado a lado | Origem e destino sempre nomeados, uma grade por vez nos menores tamanhos, botão explícito para alternar |

### B2. Layout e navegação compartilhados

- [x] Mapeie `Views/MainView.axaml`, seu code-behind, `Views/MobileShell.cs`, `App.axaml`, `App.axaml.cs` e os estilos em `Theme/`. Localize dimensões fixas, barras, overlays, teclas, redimensionamento, margens da área segura e ciclo de vida da Activity. Não duplique o MainViewModel.
- [x] Crie um cálculo de layout puro e testável. Separe espaço disponível de modo de entrada. Desktop amplo preserva os três painéis, compacto recolhe painéis quando falta espaço, Touch aumenta alvos e simplifica comandos. Um tablet pode usar duas colunas e uma janela estreita no Windows precisa de modo compacto mesmo com mouse. Determine pontos de quebra pela largura mínima real dos painéis. Teste um pixel lógico abaixo e acima e evite oscilações.
- [x] Substitua gradualmente a redução global nas telas migradas. Não altere apenas as duas constantes. Preserve uma alternativa funcional para páginas ainda não adaptadas. Centralize espaçamentos, dimensões de toque e largura dos painéis em recursos compartilhados. Não duplique serviços, lógica de transferência ou edição entre variantes.
- [x] No celular, mostre menu recolhível, identificação do save ativo, estado de edição pendente, seletor de abas e Salvar. Mova ações secundárias para Mais. Mantenha a paleta acessível. Evite Excluir imediatamente ao lado de Salvar. Preserve confirmações. Não mostre atalhos de teclado como principal instrução de toque.
- [x] Voltar ou Esc deve fechar primeiro o elemento mais superficial, como menu, modal, inspetor ou seleção. Depois aplique a navegação existente. Ao alternar modos preserve save, Pokémon, caixa, filtro, marcações, rolagem quando possível, foco e edição pendente. Uma rotação ou recriação da Activity não deve duplicar handlers, carregar o arquivo novamente nem descartar alterações.
- [x] Considere recortes de câmera, barras do sistema, teclado virtual e área útil já fornecida pela Activity. Evite aplicar margens duas vezes. Não force nova orientação nesta rodada. Modo retrato completo fica para avaliação posterior.

### B3. Acessibilidade e critérios visuais

- [x] Meta de projeto para botões primários de toque de 48 × 48 unidades lógicas úteis após o layout. Amplie a área clicável sem ampliar todos os ícones. Para grades densas, meça cada slot, reorganize colunas ou permita rolagem. Documente exceções e disponibilize alternativa de seleção precisa. *Reaberto em 26/12 pela revisão do Codex e refeito: a verificação só cobria Início, Caixas e Bank. Agora a `Adaptive` mede todas as páginas; caixas de marcar e botões de opção têm 48 de largura no toque. Exceção documentada: slots compactos (pelo menos 48 de largura; altura mínima de 40 em 892×412 e de 32 em 800×360), com “Selecionar” como alternativa.*
- [x] Preserve foco visível, Tab, Shift+Tab, setas, Enter e Esc. Forneça nomes acessíveis para ações com apenas ícone. Nenhuma função essencial pode depender de hover, cor ou gesto oculto. Associe texto ou símbolo a sucesso, erro, seleção, alterações pendentes e bloqueio.
- [x] Verifique contraste nos temas claro e escuro, fonte Pokémon GB, caracteres chineses, ♂/♀, estrelas e ícones. Teste textos ampliados e nomes longos. Reticências são aceitáveis se houver acesso ao texto completo por toque ou teclado. Nenhuma ação primária pode ficar cortada, sobreposta ou atrás do teclado.

## C. Melhorias por tela e interação

### C1. Início e biblioteca de saves

- [x] Parta de `ViewModels/HomePageViewModel.cs`, `SaveManagerViewModel.cs`, `Services/SaveLibrary.cs` e templates em `App.axaml`. Use os dados da biblioteca já carregada. Não rescaneie todas as pastas ou decifre todas as caixas ao navegar.
- [x] Com um save aberto, priorize nome, jogo, equipe, alterações pendentes, backup mais recente e ação de continuar. Abaixo, mostre recentes e favoritos, progresso da coleção, últimas mudanças e caçada ativa quando houver dados. Reduza atalhos duplicados da barra lateral. Preserve acesso a todas as páginas.
- [x] Sem save aberto, priorize Abrir save e recentes. Sem biblioteca, explique como escolher um arquivo ou pasta. Exiba alternativas para permissão revogada, arquivo ausente e histórico vazio. Não solicite permissões na inicialização sem ação do usuário.
- [x] Nos cartões use arte já disponível, arquivo ou membro do ZIP, treinador, tempo, última alteração e equipe quando couber. Para dois jogos iguais com mesmo OT diferencie pelo arquivo, depois pelo mínimo de contexto necessário. Aplique a mesma identificação em abas, comparação, seleção de destino e restauração. Respeite ocultação de SID e não exponha caminhos completos por padrão.
- [x] Favoritos são opcionais para o usuário, persistidos como preferência local. Se armazenar caminhos, exclua-os da exportação entre aparelhos em `Services/AppTransfer.cs`. Trate renomeação ou arquivo removido sem abrir o save errado. Preserve o gerenciador Saves para busca avançada, backups e restauração.

### C2. Caixas, equipe e editor

- [x] No desktop, permita recolher e ajustar o editor com limites mínimos e botão para restaurar. Preserve a grade e a ordem original dos slots. Teste abrir, fechar, maximizar e redimensionar repetidamente para evitar a regressão corrigida em `1ae76287d`.
- [x] No celular, priorize a grade e o nome da caixa. Deixe a equipe acessível em uma faixa compacta ou painel. Selecionar um Pokémon abre o inspetor resumido. Editar expande o formulário. Ao voltar, restaure o slot e a posição. Mantenha Aplicar, Cancelar e Salvar distinguíveis e acessíveis.
- [x] Disponibilize uma visão geral para saltar entre caixas, com nome, ocupação e destaque da atual. Reaproveite o seletor existente se cobrir o caso. Inclua filtros rápidos por shiny, legalidade, tipo e geração quando aplicáveis. Em uma caixa editável, diminua a ênfase dos não correspondentes sem reordenar nem deslocar slots. Não execute análise de legalidade de todas as caixas no caminho de renderização.
- [x] Ao marcar vários, substitua ações individuais pelo total e ações compatíveis. Não execute uma ação destrutiva ao soltar o dedo. Teste seleção vazia, equipe cheia, ovo, espécie desconhecida, slot bloqueado e edição não aplicada.

### C3. Gestos e animação das caixas

- [x] Revise `Views/SlotDragController.cs`, `Views/BoxSwipe.cs`, handlers de `MainView` e os testes `Touch`, `Gestures` e `Motion`. Faça um único reconhecedor assumir cada sequência. Preserve o toque inicial usado pelo Avalonia 12 e a correção `ac07be36c`.

| Estado inicial | Interação | Efeito esperado |
|---|---|---|
| Normal | Toque curto | Selecionar e inspecionar |
| Normal | Segurar até o destaque e mover | Arrastar o Pokémon ou grupo |
| Normal | Deslizar horizontal rápido antes do destaque | Navegar uma caixa no painel correto |
| Normal | Rolar verticalmente, inclusive devagar | Rolar sem marcar nem arrastar |
| Selecionar | Tocar ou passar o dedo sobre slots | Marcar ou desmarcar continuamente |
| Qualquer | Perder captura, cancelar, mudar de página | Limpar o gesto sem gravar, mover ou deixar prévia presa |

- [x] Na seleção contínua, o primeiro slot determina marcar ou desmarcar. Visitar o mesmo slot novamente não inverte seu estado. Interpole trajetos rápidos para não pular células. Ignore slots vazios ou protegidos conforme a regra existente. Mostre o total e uma forma inequívoca de sair. Preserve seleção pelo teclado e arraste de grupo pelo método já suportado, com comando explícito se necessário.
- [x] Durante a troca de caixa, acompanhe o dedo, mostre parte da próxima caixa e finalize ou volte à posição inicial. Nas extremidades, respeite a regra atual de navegação. Só troque o índice uma vez ao confirmar. Não carregue todas as caixas para animar. Use a política de movimento reduzido existente. Preserve rolagem das abas, lista de saves e independência dos painéis do Bank.

### C4. Bank e inspetor reutilizável

- [x] Torne origem, destino, jogo, arquivo, caixa e vagas explícitos. No compacto, alternar qual grade está visível não deve inverter a direção da operação. Diferencie Mover de Copiar. Indique quantidade, destino efetivo e bloqueios antes de confirmar. Teste Bank ↔ save, outro save, caixas cheias, anexos e variantes. *Reaberto em 26/12 pela revisão do Codex e refeito: a prévia mostra o arquivo, ou ZIP › arquivo, com o mínimo de pasta que distingue dois saves iguais, e “ROM modificada”. `Transfers`, seção 9, nos quatro idiomas.*
- [x] Reutilize `BankDetailsViewModel`, editor de Pokémon e serviços de sprites. Crie uma visão resumida compartilhada por Caixas, Equipe, Bank e Pesquisa. Mostre sprite, espécie, nível, origem, tipos, shiny, legalidade e localização. Expanda para habilidade, natureza, golpes e IVs. Disponibilize Editar apenas quando permitido pela origem.
- [x] Use barras ou valores de IV com rótulos legíveis. Exiba soma e Hidden Power apenas onde os dados e mecânicas fizerem sentido. Respeite DVs e regras por geração. Preserve localização do resultado, caminho de volta e dados não aplicados. Descarte resultados assíncronos de seleções anteriores.

### C5. Prévia de transferência

- [x] Revise a confirmação existente em `ViewModels/MainViewModel.cs` e `Services/PokemonDiff.cs`, `Services/CoreAdapter.cs`, `ViewModels/LivingDexViewModel.Apply.cs` e `ChangePreview`. Reutilize a conversão e o resumo de lote. Não crie um segundo conversor, não flexibilize a recusa de espécies ou formas ausentes.
- [x] Apresente origem e destino, operação, campos preservados relevantes, mudanças de antes para depois, perdas e bloqueios. Destaque perdas primeiro. Permita expandir detalhes por Pokémon em lote. Só liste efeitos comprovados pelo resultado real da conversão. Se nada mudou, preserve o fluxo rápido atual. *Reaberto em 26/12 pela revisão do Codex e refeito: ver o item de C4; em lote, cada origem aparece com o próprio arquivo.*
- [x] Prévia e cancelamento não alteram save, Bank, anexos ou histórico. Confirme o mesmo candidato apresentado, revalidando origem, destino, vagas e edição pendente. Se algo mudou, refaça a prévia. Teste conversão sem mudanças, perda de golpe, espécie recusada, lote misto, cancelamento e desfazer. Não prometa desfazer quando a operação não suportar isso. *Reaberto em 26/12 pela revisão do Codex e refeito: a tela é comparada com o disco antes de perguntar e de novo antes de gravar; dois erros de leitura não valem como igualdade; a gravação é tudo ou nada; desfazer e fechar sem salvar valem para os dois lados. Suíte `BankSafety`.*

### C6. Pokédex, filtros e comparação de saves

- [x] Mantenha busca, escopo, progresso e filtros mais usados visíveis. Agrupe os avançados em painel expansível com contador de ativos e Limpar filtros. Preserve Living Dex, Origin Dex, formas, gênero, Nuzlocke e escolha entre save e coleção. Diferencie filtros de ações que escrevem na Pokédex. *Reaberto em 26/12 pela revisão do Codex e refeito: no celular, resumo, ações e filtros viraram botões, e as espécies aparecem ao abrir, também em 800×360.*
- [x] Em `Views/SaveCompareView.axaml` adapte a coluna de rótulos fixa para larguras pequenas. Mantenha os dois arquivos identificáveis durante rolagem, destaque somente diferenças relevantes e ofereça alternância entre os lados quando duas colunas ficarem ilegíveis. Preserve a indicação de que a comparação lê o arquivo gravado, sem mudanças pendentes.
- [x] Diferencie Visualizar de Restaurar. Na lista de backups, mostre os indicadores mais importantes e uma ação acessível para expandir o restante, inclusive por toque. Não dependa exclusivamente do tooltip.

### C7. Primeiros passos — implementar nesta rodada

Inclua a apresentação inicial nos protótipos de B1. O primeiro objetivo é que alguém sem familiaridade com o PKHeX consiga abrir uma cópia de um save, encontrar um Pokémon, editar e reconhecer quando a alteração chegou ao arquivo.

- [x] Em `Services/AppSettings.cs`, diferencie instalação nova, preferências existentes e arquivo ilegível antes de aplicar valores padrão. Guarde localmente o estado do guia (pendente, pulado ou concluído). Preserve preferências e trate configurações anteriores sem a chave como usuário existente. Ofereça o guia discretamente no Início para quem atualizou. Não reabra automaticamente após cada atualização, troca de idioma, importação de preferências ou recriação da Activity. Exclua esse estado da transferência entre aparelhos.
- [x] Em `App.axaml.cs` e `ViewModels/MainViewModel.Startup.cs`, apresente o guia após determinar o idioma e criar a janela ou shell. Confira também a primeira abertura limpa do Android, onde o fluxo de recuperação pode nem ser chamado. Dê prioridade à recuperação de falha, a arquivos recebidos por argumento ou Intent e à confirmação de edição pendente. Adie o guia ou deixe um convite no Início sem empilhar diálogos.
- [x] Use até quatro cartões breves com ilustrações sintéticas, posição atual e uma ação por vez. Permita Voltar, Avançar e Pular desde o início. Esc e Voltar do Android saem sem fechar o app. Reabrir por Ajuda › Primeiros passos, Configurações ou paleta não pode limpar a sessão.

| Cartão | Conteúdo e ação |
|---|---|
| 1. Boas-vindas | Confirmar idioma e mostrar como escolher interface automática, compacta ou por toque. Aceitar os padrões sem exigir configuração. |
| 2. Abra seu jogo | Explicar a diferença entre save e ROM. Oferecer Abrir save ou localizar pasta do emulador quando compatível. Solicitar permissão apenas após escolha explícita. Se abrir um arquivo, continuar o guia como dica dispensável. |
| 3. Encontre e edite | Mostrar Caixas, Equipe, seleção e edição. Adaptar a instrução para mouse ou toque. Explicar como o Modo legal sinaliza problemas. |
| 4. Salve com segurança | Mostrar Aplicar, Salvar, Salvar como e backups. Encerrar com Abrir save ou Continuar, conforme o contexto. Indicar onde pedir ajuda, relatar um erro ou sugerir algo. |

- [x] Funcione offline, sem conta, sem baixar imagens, sem modificar saves e sem exigir acesso a pastas. Teste concluir, pular, reabrir, interromper, recusar permissão, cancelar o seletor e iniciar com configuração antiga ou corrompida. Verifique que jamais bloqueia a abertura normal.

### C8. Ajuda contextual, estados vazios e favoritos

- [x] Em Caixas, Bank, Pokédex, Saves e editor, ofereça um botão Ajuda com nome acessível que abra o tópico da tela em `Services/HelpContent.cs`. Preserve a página e o estado ao voltar. Reutilize `HelpPageViewModel` e identificadores estáveis, sem procurar pelo título traduzido. Inclua dicas breves para gestos e ações pouco óbvias, dispensáveis e disponíveis também por teclado.
- [x] Para cada estado vazio, informe o motivo e a próxima ação. Sem save → Abrir save. Bank vazio → Como guardar um Pokémon. Busca sem resultados → Limpar filtros. Nenhum backup → explicar quando é criado. Permissão revogada → Escolher pasta novamente. Distinga falha de leitura de ausência legítima de conteúdo. Nunca sugira sobrescrever um arquivo ilegível.
- [x] Acrescente favoritos de **ferramentas**, separados dos favoritos de **saves** de C1. Permita fixar e desafixar pelo menu de navegação ou paleta, com acesso rápido no Início, ordem estável e persistência por ID. Para ferramenta indisponível, explique o requisito. Não duplique itens nem esconda as demais ferramentas.

### C9. Editor simplificado e avançado

- [x] Em `Views/PokemonEditorView.axaml` e `ViewModels/PokemonEditorViewModel.cs`, ofereça uma alternância visível entre Básico e Avançado usando o mesmo estado de edição. Para perfis novos, comece em Básico. Para os existentes, preserve o editor completo até escolha explícita. Lembre a preferência. O modo do editor deve ser independente do layout Touch ou Desktop e do Modo legal.
- [x] Em Básico, priorize identificação, apelido, nível, natureza, habilidade, item, golpes e situação de legalidade. Mostre apenas campos suportados pelo jogo. Em Avançado, mantenha as abas e recursos atuais, incluindo IVs, EVs, encontro, treinador e dados técnicos. Mostre uma indicação de como acessar os demais campos. *Reaberto em 26/12 pela revisão do Codex e refeito: no celular, o cabeçalho ficou compacto (o resto em “Ficha ▾”) e há campo editável visível sem rolar, também em 800×360.*
- [x] A alternância deve preservar o clone, alterações não aplicadas, validações, desfazer e refazer. Se uma pendência em campo oculto impedir a gravação, explique o motivo e ofereça Ir ao campo. Teste ida e volta com mudanças nos dois modos, inclusive um Pokémon de geração antiga. Nenhum campo oculto pode ser zerado ou alterado por alternar modo.

### C10. Ações consistentes, erros orientativos e retorno imediato

- [x] Padronize posição, ordem e rótulos em editor, mochila, treinador, Bank e modais. Aplicar atualiza o save em memória. Salvar grava no arquivo e mantém a tentativa atual de aplicar a edição pendente quando permitido. Salvar como escolhe um destino. Cancelar fecha a operação sem gravar. Descartar alterações exige intenção explícita. Use o verbo específico da ação no lugar de um botão genérico quando houver risco.
- [x] Mostre estados distintos para edição pendente, alteração aplicada em memória e arquivo gravado. Após Aplicar, indique que ainda falta salvar e ofereça Salvar. Só anuncie sucesso após a operação efetiva. Ao salvar, importar, transferir ou restaurar, mostre andamento e evite cliques duplicados. Informe o resultado e a quantidade de itens afetados. Não interrompa ações frequentes com modais de sucesso.
- [x] Erros devem dizer o que falhou, o que foi preservado quando verificável e qual ação tentar. Exemplo para permissão negada antes de gravar — “Não foi possível gravar nesta pasta. Sua edição continua aberta.” Ofereça Salvar como. Se a integridade do destino for incerta, informe isso e oriente verificar o arquivo ou backup. Não mostre mensagens técnicas brutas na ação principal. Mantenha erros importantes até serem lidos. Ofereça Desfazer apenas quando suportado.
- [x] Verifique falha de gravação, formato incompatível, pasta ausente, transferência bloqueada, Modo legal impedindo uma operação e cancelamento do usuário. Cancelar não deve disparar um alerta de erro. Em todos os casos preserve a edição quando possível e não registre sucesso indevido.

### C11. Relatar problemas e sugerir melhorias

Já existem os botões Relatar um problema e Dúvidas e ideias em `App.axaml`. `ViewModels/HelpPageViewModel.cs` expõe `OpenIssuesCommand` e `OpenDiscussionsCommand`. Reutilize os comandos, `UpdateChecker.Repo`, `IssuesUrl`, `DiscussionsUrl` e `Links` em `Services/UpdateChecker.cs`. Mantenha um único ponto de definição dos destinos. Nenhum servidor novo é necessário.

- [x] Inclua um atalho discreto com texto **Relatar erro ou sugerir melhoria** no Início, inclusive sem save aberto. No compacto, mantenha-o acessível pelo menu principal. Na Ajuda, coloque as escolhas perto do topo. Na paleta, indexe “erro”, “bug”, “sugestão”, “ideia”, “feedback” e equivalentes traduzidos. Meta de até duas ações a partir do Início para abrir o destino escolhido.
- [x] Ao tocar no atalho, mostre duas ações principais e mantenha as perguntas gerais disponíveis na Ajuda. Não faça o usuário escolher primeiro entre termos técnicos do GitHub.

| Ação | Destino e comportamento |
|---|---|
| Relatar um erro | [Escolher formulário no GitHub](https://github.com/carlosmozart/PKHeX-Modern/issues/new/choose). Preserve os modelos de erro, tradução e save não encontrado. |
| Sugerir uma melhoria | [Categoria Ideas](https://github.com/carlosmozart/PKHeX-Modern/discussions/categories/ideas). Oriente a iniciar uma discussão. Verifique o link antes da entrega e mantenha Discussões como alternativa se a categoria mudar. |
| Tirar uma dúvida | [Discussões do projeto](https://github.com/carlosmozart/PKHeX-Modern/discussions). Preserve o acesso geral existente. |

- [x] Ofereça Relatar este problema em falhas inesperadas e no diagnóstico da Ajuda. Na recuperação de `OpenGuard`, preserve o fluxo original e evite abrir um segundo modal por cima. Prefira a solução local primeiro, como Tentar novamente ou Escolher pasta. Não induza envio para cancelamentos, filtros vazios ou bloqueios de legalidade esperados.
- [x] Explique que o GitHub é externo, as publicações são públicas e o envio pode exigir login. O usuário revisa e publica por conta própria. Não abra o navegador automaticamente. Não crie issue, discussão ou comentário, nem envie logs, dados de save ou telemetria. Não inclua dados pessoais em parâmetros de URL.
- [x] Disponibilize **Copiar modelo de relato** como alternativa offline e **Copiar link** se o navegador não abrir. Para erros, ofereça versão, plataforma, nome genérico da tela, passos, resultado esperado e observado. Para sugestões, pergunte qual tarefa o usuário queria realizar e o que facilitaria. Traduza os modelos. Não inclua caminho, nome de arquivo, treinador, IDs, conteúdo do save ou exceção bruta. Mantenha o diagnóstico sanitizado como ação separada, explícita e revisável. Não sobrescreva a área de transferência sem comando do usuário.
- [x] No Android, confira o resultado assíncrono de `Launcher.LaunchUriAsync` em `Views/MobileShell.cs`. Hoje o adaptador retorna sucesso antes da conclusão. Trate false e exceções sem bloquear a interface. No desktop, trate falha de abertura pelo sistema. Não tente detectar login, publicação ou carregamento da página pelo retorno do navegador. Preserve a edição ao sair e voltar.
- [x] Teste os destinos com um abridor simulado, sem rede ou publicação. Verifique URLs HTTPS exatas, nenhum dado privado, um único disparo por clique, falha, cancelamento, cópia explícita, retorno ao app e ausência de abertura espontânea. Restaure os hooks globais ao final. Use os quatro idiomas e teste mesmo sem save aberto.

## D. Verificação e entrega

### D1. Testes durante cada lote

Use PowerShell na raiz da worktree. O script aceita `PKHEX_TEST_SAVES` e copia os arquivos para diretórios temporários. Confira se a pasta existe e se os testes realmente rodaram. Se um teste adicional precisar abrir uma coleção real, dê a ele uma cópia isolada. Não altere os originais.

```powershell
$env:PKHEX_TEST_SAVES = (Resolve-Path '../../saves').Path
$runner = 'Tools/PKHeX.Modern.Tests/run-tests.ps1'
pwsh -NoProfile -File $runner SaveCompare BackupCompare RomHack PartyGaps Timeline SaveManager BackupMetadata Evolution
pwsh -NoProfile -File $runner Layout Touch Gestures Motion Android Tabs SidebarSaves Home BoxTabs
pwsh -NoProfile -File $runner BankDetails Search Compare ChangePreview LivingDexApply OriginDex LivingDex AppTransfer
pwsh -NoProfile -File $runner Language LanguageEs LanguageZh Fonts Symbols ThemePicker
pwsh -NoProfile -File $runner Home Palette OpenGuard Diagnostics Updates ChangePreview SaveAndGifts AppTransfer
```

- [x] Estenda as suítes relevantes. Registre novas suítes em `run-tests.ps1`. Em testes assíncronos headless, bombeie o Dispatcher com limite de tempo e trate explicitamente as confirmações esperadas. Não esconda falhas nem relaxe limites para a suíte passar.
- [x] Use o padrão de inicialização com Skia, HarfBuzz, Inter e fallbacks de `Docs`. Valide erros de binding e exceções tratadas pelo Dispatcher. Verifique dimensões reais, sobreposições, foco e ações acionadas. Uma imagem bonita não comprova que Salvar ou Voltar funciona.
- [x] Investigue os oito avisos anteriores nos testes `Fonts`, `GameHistory`, `SidebarSaves`, `Tabs`, `Variants` e `Yellow`. Priorize a chamada sem espera em `GameHistory`, preservando o bombeamento de diálogos. Corrija avisos localmente quando justificado. Não desative avisos globalmente.

### D1.1. Critérios de usabilidade para C7 a C11

- [x] Crie ou estenda testes headless para Primeiros passos, Ajuda contextual, alternância do editor e canais de contato. Em desktop e celular, renderize primeiro acesso, guia pulado, estado vazio, erro recuperável, edição pendente e painel de contato. Valide ações e foco além das imagens.
- [x] Percorra estes fluxos com dados sintéticos sem recorrer a comandos ocultos. Abrir um save e encontrar Pikachu. Alterar o apelido e identificar se a mudança já chegou ao arquivo. Transferir ao Bank e reconhecer o destino. Corrigir uma falha de gravação sem perder a edição. Encontrar como relatar um erro e como sugerir melhoria antes de abrir um save.
- [ ] **Pendente:** sem participante. Na revisão humana, se possível, observe alguém que nunca usou o PKHeX tentando esses fluxos sem instruções. Registre onde hesitou, quantas ações precisou, se pediu ajuda e se entendeu o resultado. Não publique nada durante o teste. Não apresente a aprovação automatizada como prova de que iniciantes acharam a interface intuitiva. Se não houver participante, marque o teste humano como pendente.

### D2. Matriz visual mínima

| Área disponível em unidades lógicas | Verificações |
|---|---|
| 1920 × 1080 e 1440 × 900 | Desktop, mouse e teclado, editor aberto e recolhido, grade sem distorção |
| 1180 × 620 e 1024 × 600 | Janelas compactas, transição de painéis, foco e rolagem |
| 1536 × 650 e 1280 × 800 | Comparabilidade com Docs e tablet, Touch com espaço para duas colunas |
| 892 × 412 e 800 × 360 | Celular, teclado, recortes, área dos alvos, seleção contínua e ações principais |

- [x] Renderize Início, Caixas, Bank, Equipe, Pokédex, Saves, comparação, prévia e editor. No mínimo, faça as três telas prioritárias em todos os tamanhos e as demais em desktop e celular pequeno. Verifique PT-BR, inglês, espanhol e chinês nas telas alteradas. Inclua temas padrão, claro e ORAS com Pokémon GB. Compare com o mesmo estado inicial. Não dependa de uma comparação exata de pixels entre sistemas.
- [x] Crie uma folha comparativa antes/depois e liste caminhos para imagens completas. Identifique tamanho, tema e idioma no nome. Deixe os artefatos temporários fora do Git. A regeneração oficial de todas as capturas e publicação do site são tarefas separadas.
- [ ] **Pendente:** sem aparelho Android, Linux nem macOS nesta máquina. No Windows, só testes headless e o build. Windows real quando disponível, Linux e macOS em ambiente nativo, Android em aparelho físico. Confira seletor de arquivos, permissões, fontes, copiar e colar, drag-and-drop, atalhos, reabrir e salvar cópias. No Android inclua retorno do segundo plano, Activity recriada, gesto de voltar, recortes, teclado, armazenamento e abertura de saves grandes. Se não houver aparelho ou sistema, registre como pendente. Não execute CI para compensar.

### D3. Documentação e validação final

- [x] Atualize `Services/HelpContent.cs` para funcionalidades e gestos novos. Registre mudanças nos quatro CHANGELOGs em Próxima versão com a mesma ordem e quantidade de itens. Acrescente traduções no fim de `Assets/lang/en.json`, `es.json` e `zh-Hans.json`, sem reformatar, mesmas chaves e ordem, glossários e variáveis preservados. Confira cobertura da fonte chinesa. Não baixe fontes sem permissão. *Reaberto em 26/12 pela revisão do Codex e refeito: duas chaves repetidas no `en.json` removidas (mesmo valor); as 23 chaves retiradas na primeira entrega foram conferidas e não são mais usadas. 34 textos novos nos três dicionários.*
- [x] Atualize `CONTINUAR.md` com decisões de layout, testes e limitações. Altere o roadmap somente para refletir o que foi entregue. Não marque validações físicas como realizadas por inferência.
- [x] Verifique espaço livre antes dos builds. Rode a suíte completa sozinha, sem outra compilação simultânea. Execute os comandos abaixo um por vez. Confirme código de saída e resumo de cada etapa. Use os caminhos locais equivalentes se o PC mudou.

```powershell
dotnet build PKHeX.Modern.Desktop -c Release
pwsh -NoProfile -File Tools/PKHeX.Modern.Tests/run-tests.ps1
dotnet build PKHeX.Modern.Android -c Debug -f net10.0-android -m:1 "-p:AndroidSdkDirectory=$env:LOCALAPPDATA/Android/Sdk" "-p:JavaSdkDirectory=$((Resolve-Path ../../.tools/jdk-21).Path)"
git diff --check
git status -sb
git diff --stat
git diff HEAD -- PKHeX.Core PKHeX.WinForms 'PKHeX.Drawing*' Tests
```

- [x] Referência anterior de 83 suítes aprovadas, incluindo seis que precisaram de uma pasta temporária gravável. Se houver falhas em operações de arquivo, registre o erro original e repita isoladamente em diretório permitido. Informe testes pulados, erros, avisos e motivo de cada repetição. Não confunda build Android Debug com validação em aparelho ou pacote de produção.
- [x] Confira arquivos não rastreados relevantes, alcance do diff e ausência de alterações no upstream. Não apague arquivos do usuário, faça limpeza ampla, crie commits ou publique. Se faltar espaço, informe o tamanho dos artefatos e aguarde autorização antes de exclusão permanente.

## E. Próxima rodada proposta, fora da execução imediata

1. **Comparar até seis Pokémon.** Partir de `PokemonCompare`, `MainViewModel.Compare.cs` e `Compare`. Permitir 2 a 6 marcações, coluna de referência fixa, filtros de diferenças e escolha de dois por vez no celular. Preservar o fluxo atual para dois.
2. **Controle físico e retrato.** Investigar navegação por foco e equivalentes de confirmar, voltar e trocar de caixa. Avaliar retrato com protótipos reais antes de assumir suporte. Não introduzir dependências novas nesta rodada.

## Material para o Codex revisar

Preencha uma linha por lote. Mantenha o código na worktree para a revisão do diff. O Codex fará revisão independente, sem assumir a implementação.

| Lote | Estado | Arquivos e decisões | Evidência antes/depois | Suítes e resultados | Pendências |
|---|---|---|---|---|---|
| A1–A2 | Concluído | Novo `Services/EntityMatch.cs` (pareamento único: EC/PID/treinador na Gen 3+; Gen 1/2 por grupo de treinador, TID e DVs, com exatos primeiro e depois evolução direta, em emparelhamento máximo). `CoreAdapter.GetSpeciesName` (nome ou `#2000`) no lugar da tabela sem limite em 33 arquivos. `SaveCompare`, `BackupCompare`, `SaveCompareViewModel`. | Antes: `Name` da espécie 2000 lançava `ArgumentOutOfRangeException`; Pikachu × Bulbasaur dava 1 em comum. Depois: `#2000` com ícone neutro; 0 em comum e 1 exclusivo de cada lado. | `SaveCompare` e `BackupCompare`: OK (casos em `SaveCompare/Cases.cs`, usados pelas duas). | Na Gen 1/2, cópias idênticas não se distinguem: a tela avisa. |
| A3–A5 | Concluído | Novos `Services/CollectionReader.cs` (completa, parcial, falhou) e `Services/SaveDelta.cs` (diferenças dos dois sinais, sem mínimo, separadas da linha do tempo). `BackupChanges` por entrada do .zip e por jogo e treinador. Comparação paginada: 60 por lado. | Antes: backup ilegível × save vazio dizia “iguais”; −1/−999 não apareciam. A5 com 1.200 × 1.200: primeira tela de 1.679 para 522 ms; maior espera de 10.219 para 812 ms; cartões na tela de 2.400 para 120; 10 aberturas sem crescer a memória. | 14 suítes, 14 OK (as 8 da saída de A, mais Compare, Home, Search e os 3 idiomas). 17 cópias de saves reais, da Gen 1 à 9, lidas sem lacunas. | Medição headless: não inclui o custo da GPU real. |
| B1–B3 | Concluído | Novo `Services/AdaptiveLayout.cs`: conta pura (janela + modo) que decide celular, trilho, editor ao lado ou resumo. `MainView.Layout.cs` aplica e `MainViewModel.Layout.cs` guarda, sem duplicar o ViewModel. Celular com cabeçalho único e vistas próprias de Caixas e Bank (`FitGrid`). As demais páginas são as do desktop com `PageScale` de 0,7 a 1 e alvos de 48. Decisão: o celular não reduz mais a tela toda (a redução geral só vale abaixo de 640×336). | `evidencias/folha-antes-depois-desktop.png`, `folha-antes-depois-celular.png`, `folha-tamanhos.png`. Em 892×412: antes escala 0,66 e uma fileira e meia da caixa; depois escala 1 e os 30 slots na tela, também em 800×360. | `Adaptive`: 98 verificações, com um pixel abaixo e acima de cada limite, troca de tamanho com edição pendente, Voltar e Esc em camadas, Tab, Shift+Tab e Enter, nomes acessíveis em 14 páginas, alvos e contraste. | Exceções: slots do celular têm largura de 48 ou mais, mas altura menor que 48 em 800×360 (alternativa: Selecionar e o resumo). Modo retrato fica fora. Recortes e teclado virtual só foram conferidos no código. |
| C1–C2 | Concluído | `SaveIdentity` (o menor contexto que distingue dois saves iguais), `SaveShelfViewModel` (recentes e favoritos, sem reler pastas), `HomeView`, `WelcomeView`, `BoxOverviewView`, `BoxFilterView`, `PokemonSummaryView`. Editor recolhível, com largura entre 320 e 560. Os caminhos dos favoritos não vão na exportação. | `inicio-*`, `semsave-*`, `caixas-*`, `equipe-*`, `editor-*` em `evidencias/antes` e `depois`. | `Home`, `SaveManager`, `Tabs`, `SidebarSaves`, `Layout`, `BoxTabs`, `Adaptive`, `AppTransfer`. | Correções extras: apelido digitado no Modo legal era desfeito em silêncio; mover, ordenar, desfazer, excluir e lote descartavam a edição não aplicada. |
| C3–C4 | Concluído | `BoxSwipe` com a prévia `BoxPeek`; `SlotDragController` marca de forma contínua, com trajeto interpolado e o primeiro slot decidindo. Um só reconhecedor por sequência; trocar de página, save ou modo cancela. `PhoneBankView` com Bank, Outro save e Save sempre nomeados; o botão diz o destino. Mover e Copiar também por botões. | `caixas-marcar-*`, `bank-*`, `bank-sel-*`. | `Gestures` (33), `Touch`, `Motion`, `BankDetails`, `Transfers`. | Toque simulado. O arraste equipe → caixa foi confirmado no celular do autor na versão anterior; estes gestos novos ainda não. |
| C5–C6 | Concluído | `TransferPreview` (monta a prévia do resultado real de `CoreAdapter`, sem segundo conversor) e `MainViewModel.TransferGuard` (revalida origem, destino e vagas ao confirmar). Pokédex com filtros avançados em painel e contador; ações que escrevem ficam em linha própria. Comparação alterna os lados em telas estreitas. Backups com “Ver tudo”. | `previa-*`, `pokedex-*`, `pokedex-filtros-*`, `comparar-*`, `backups-*`. | `Transfers` (34), `SaveCompare` (109), `BackupCompare` (57), `ChangePreview`, `LivingDex`, `OriginDex`. | Transferência sem mudanças continua sem pergunta, como antes. |
| C7–C8 | Concluído | `GuideViewModel`/`GuideView` (quatro cartões), `GuideInvite`; perfil novo, existente e ilegível distinguidos no `AppSettings`. `HelpButton` com ID estável de tópico em `HelpContent`. Ferramentas fixadas por ID (`ToolIds`), separadas dos saves favoritos. Decisão: arquivo recebido ou recuperação de falha adiam o guia, e fica só o convite no Início. | `guia1` a `guia4`, `bank-vazio`, `busca-vazia`, `ajuda`. | `FirstSteps` (111, com C9 e C11), `Palette`, `OpenGuard`, `Symbols`. | No Android, a primeira abertura limpa só foi simulada. |
| C9–C10 | Concluído | Alternância no mesmo `PokemonEditorViewModel` (um só estado). “Ir ao campo” abre o Avançado sem mudar a preferência. `FriendlyError` diz o que falhou e o que ficou preservado, com Salvar como e Tentar de novo. Restaurar e salvar ignoram o segundo clique. | `editor-basico-*`, `editor-*`, `erro-*`. | `FirstSteps`, `SaveFocus`, `SaveAndGifts`, `Fixes`, `OpenGuard`. | — |
| C11 | Concluído | `FeedbackViewModel`, `FeedbackTemplates`, `Links.OpenAsync` (espera o resultado do `Launcher` no Android). Destinos só em `UpdateChecker`. Nada é enviado: o app abre o navegador ou copia um modelo sem caminho, treinador, IDs ou exceção. | `relatar-*` em quatro idiomas. | `FirstSteps` com abridor simulado: endereços exatos, um disparo por clique, falha, exceção, cancelamento e cópia. `Updates`, `Diagnostics`. | O retorno real do navegador no Android não foi testado. |
| D | Concluído, com 2 itens pendentes | Suítes novas `Adaptive`, `FirstSteps` e `Transfers` no `run-tests.ps1`. Ajuda, quatro CHANGELOGs (26 itens na próxima versão, mesma ordem), dicionários com as mesmas chaves, `CONTINUAR.md` e roadmap. | 196 imagens e 9 folhas em `evidencias/` (índice em `INDICE.md`), fora do Git, só no PC em que foram geradas. | Suíte completa, sozinha: 86 de 86, nenhuma pulada nem repetida. Desktop Release e Android Debug: 0 erros e 0 avisos. Os 8 avisos antigos dos testes sumiram. `git diff --check` limpo; nenhum arquivo do upstream alterado. | Teste humano; Android, Linux e macOS reais. |

Entregue o SHA de partida, resumo do diff por lote, arquivos novos, decisões que mudaram o plano, reproduções, resultados mensuráveis e links locais para as renderizações. Destaque riscos de perda de dados, regressões desktop, gestos conflitantes e validações nativas ainda ausentes.

### Registro da entrega (26/12/2026)

**Partida:** `82fe1209b`, na `avalonia-12`. O diff para revisar é `82fe1209b..avalonia-12`: 113 arquivos alterados e 54 entradas novas. O commit e o push foram pedidos pelo autor depois do plano, para testar em outro PC. Não houve merge, tag, release nem GitHub Actions.

**Decisões que mudaram o plano**
- O celular tem vistas próprias só em Caixas e Bank. As outras páginas são as do desktop com `PageScale` e alvos de 48, para não duplicar telas.
- Transferência sem perdas continua sem pergunta; a prévia só aparece quando algo muda.
- O guia nunca abre por cima de uma recuperação de falha ou de um arquivo recebido: vira convite no Início.
- Itens 2 do D1.1 (teste humano) e 3 do D2 (sistemas reais) ficaram desmarcados de propósito.

**Defeitos antigos achados no caminho e corrigidos**
- Mover, ordenar, desfazer, refazer, excluir ou editar em lote descartava, sem avisar, a edição ainda não aplicada.
- Apelido digitado no Modo legal voltava ao nome da espécie.
- Na Pesquisa, o painel de resultados ficava com a largura do conteúdo, e não da página.
- “{0} capturados” e “arquivo(s) ignorado(s)” apareciam em português nos outros idiomas.
- Selos de geração e idioma sem contraste no tema claro; quatro pares de cor abaixo de 4,5:1 (corrigidos).

**Resultados medidos (892×412)**

| | Antes | Depois |
|---|---|---|
| Escala da interface | 0,66 | 1 |
| Slots da caixa visíveis | cerca de uma fileira e meia | os 30 (também em 800×360) |
| Alvos menores que 48 em Início, Caixas e Bank | metade com 19 ou menos | nenhum, fora os slots (em Treinador e Jogo havia seis, corrigidos na segunda rodada) |
| Primeira tela da comparação, 1.200 × 1.200 Pokémon | 1.679 ms | 522 ms |

**Onde revisar com mais atenção**
- *Perda de dados:* `MainViewModel.TransferGuard.cs`, `ConfirmDiscardEditAsync` e a ordem gravar no destino → apagar na origem ao mover para o Bank.
- *Regressão no desktop:* `App.axaml` e `MainView.axaml` mudaram bastante; compare `folha-antes-depois-desktop.png`.
- *Gestos em conflito:* `BoxSwipe`, `SlotDragController` e a rolagem disputam o mesmo toque. Só há teste simulado.
- *Tradução:* espanhol e chinês novos não passaram por revisão nativa.

**Ainda sem validação nativa:** celular (gestos, teclado virtual, recorte de câmera, segundo plano, Activity recriada, retorno do navegador), Linux, macOS e seletor de arquivos real no Windows.

### Segunda rodada: correções da revisão do Codex (26/12/2026)

Base: `9abbbcf08`. Relato completo em `RETORNO-REVISAO-AVALONIA-12.md`. Nada foi commitado nem publicado.

| Ponto da revisão | Estado | Onde | Prova |
|---|---|---|---|
| 1. Tela velha apagava o Pokémon atual do Bank | Corrigido | `BankStorage.Probe`, `SlotViewModel.Stamp`, `MainViewModel.IsStale` e `HasStaleMarks` | `BankSafety` |
| 2. Substituição destrutiva quando a gravação falha | Corrigido | `SafeFile`, `BankTransaction`, `BankVault` | `BankSafety`: falha e encerramento em cada passo do disco |
| 3. Desfazer voltava só um lado | Corrigido | `BankVault` (`.guardados`), `SlotHistory`, `MainViewModel`, `OtherSaveViewModel` | `BankSafety`, `Transfers` |
| 4. Destino mal identificado | Corrigido | `MainViewModel.TransferGuard.SaveName` | `Transfers`, seção 9 |
| 5. Alvos de toque, editor e Pokédex | Corrigido | `Styles.axaml`, `App.axaml`, `MainView.axaml`, `PokemonEditorView.axaml` | `Adaptive`, `evidencias/revisao/` |
| Traduções | Conferido | `Assets/lang` | `Language`, `LanguageEs`, `LanguageZh` |

**Resultados:** 87 suítes em Release, quatro por vez: 86 passaram, e a `Home` passou depois de corrigida a espera do próprio teste. Desktop Release e Android Debug com 0 erros e 0 avisos. Nenhum arquivo do upstream alterado.

Continuam abertos o teste com uma pessoa iniciante (D1.1) e a validação em Android, Linux e macOS reais (D2).

### Terceira rodada: gravações interrompidas (27/12/2026)

Relato completo em `RETORNO-SEGUNDA-REVISAO.md`. Nada foi commitado nem publicado.

| Ponto da segunda revisão | Estado | Onde | Prova |
|---|---|---|---|
| 1. Android contava como salvo antes de o documento ser gravado | Corrigido | `MainViewModel.Saving.cs`, `MobileDocuments`, `MainView.axaml.cs` | `SaveSafety`: `doc`, `doc-misto`, `como`, `zip` |
| 2. Queda entre gravar a origem e registrar no `BankVault` | Corrigido | `BankVault` (`SavePass`, `VaultWrite`), `OtherSaveViewModel` | `SaveSafety`: `servico`, `entre*`, `outro-bank` |

**Resultados:** 88 suítes em Release: 87 passaram, e a `FirstSteps` passou depois de corrigida a espera do próprio teste. `SaveSafety` com 69 conferências. Desktop Release e Android Debug com 0 erros e 0 avisos. Nenhum arquivo do upstream alterado. Continua aberta a validação em Android, Linux e macOS reais (D2).

### Referências de produto

- [PKForge 3.3.0](https://github.com/sofianeelhor/PKForge/releases/tag/v3.3.0) e [3.3.1](https://github.com/sofianeelhor/PKForge/releases/tag/v3.3.1) — organização para toque e identificação de saves semelhantes.
- [Relato sobre seleção e ROM hacks](https://github.com/sofianeelhor/PKForge/issues/116), [biblioteca](https://github.com/sofianeelhor/PKForge/wiki/The-Home-Screen) e [caixas](https://github.com/sofianeelhor/PKForge/wiki/The-Box-View) — problemas de uso a considerar.
- As soluções devem seguir os padrões do PKHeX Modern. A avaliação anterior do PKForge foi documental e de código, sem teste do APK em aparelho.
