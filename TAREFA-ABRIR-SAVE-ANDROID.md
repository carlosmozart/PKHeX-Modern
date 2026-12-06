# Tarefa para o outro PC: abrir o save sem travar e saber quando o app fechou

Anotado em 06/12/2026, depois da 0.5.9. Vale para quem pegar o trabalho (Claude em outro PC ou conta). Leia antes o `CLAUDE.md`, o `PKHeX.Modern/CONTINUAR.md` e os commits recentes. Ao terminar, apague este arquivo; o histórico fica no Git e no CHANGELOG.

## Por que

- O Android é o maior público: nos downloads da 0.5.7 foram 187 APKs contra 99 zips do Windows, e na 0.5.9 foram 73 contra 36.
- A [issue 4](https://github.com/carlosmozart/PKHeX-Modern/issues/4) (usuário chinês: o app fecha ao abrir um save) provavelmente vinha do Legends: Z-A, que levava 30 s para abrir. A 0.5.9 corrigiu esse caso: `GameEditors.LoadZA` lia o `CountUsed` dentro do laço, uma vez para cada uma das 17 mil flags.
- A causa de fundo continua: **o save inteiro abre na thread da interface.** No Android, a thread da interface parada por uns 5 s gera o aviso “O app não está respondendo” (ANR), e o sistema mata o app. O `CrashLog` não registra isso, porque não acontece exceção.
- Hoje, quando isso acontece, não sabemos o que houve: o usuário só diz “fechou”. As duas tarefas abaixo atacam esses dois lados.

## Tarefa 1: abrir o save fora da thread da interface

### Como é hoje

- **`ViewModels/MainViewModel.cs`**
  - `OpenAsync(string path)` (por volta da linha 945) troca para a aba se o save já estiver aberto. Senão, chama `ConfirmDiscardEditAsync()` e, depois, o `Open(path)` **síncrono**.
  - `Open(string path)` (por volta da linha 1135) faz tudo na thread da interface:
    1. abre o zip (`ZipSaves.ReadAll`) quando o arquivo escolhido é um `.zip`;
    2. procura uma aba já aberta (`FindTab`);
    3. carrega o save com `CoreAdapter.LoadSave(path)`, que chama `SaveUtil.TryGetSaveFile` ou `ZipSaves.Load` e depois `SaveNameHint.Apply`;
    4. cria `new SaveTabViewModel(sav, path)`, faz `OpenSaves.Add(tab)` e chama `ActivateTab(tab)`;
    5. faz `OpenToken++` (a Pokébola abrindo);
    6. atualiza `Settings.LastSavePath` e `RecentSaves` e grava com `Settings.Save()`.
  - `ActivateTab(tab)` (por volta da linha 1037) fica com o grosso do tempo:
    - chama `CoreAdapter.Activate(tab.Sav)`, que mexe em estado global do Core: legalidade, sprites e listas;
    - roda `foreach (var page in AllPages) page.Load(tab.Sav);`, que carrega todas as páginas;
    - faz `SaveTimeline.Record` e `Home.Load`;
    - dispara os `Raise` e chama `OfferShinyFoundAsync()`.
- **Quem chama:**
  - pela interface, sempre o `OpenAsync`:
    - `OpenLastCommand`;
    - o callback do `SaveManager` (linha 53);
    - o callback da linha 122 (saves recentes);
    - as linhas 785 e 1108;
    - `Views/MainView.axaml.cs:273` (escolher arquivo e arrastar);
    - `Views/SlotDragController.cs:222`.
  - na inicialização do desktop, o `Open` síncrono: `App.axaml.cs` linhas 51 e 53 (argumento da linha de comando e `OpenLastSaveOnStartup`);
  - nos testes, também o `vm.Open(path)` síncrono: 55 `Program.cs` em `Tools/PKHeX.Modern.Tests/` o usam. **Não quebre o `Open` síncrono.**
- `ViewModels/OtherSaveViewModel.cs` tem seu próprio `OpenAsync` (linha 147), para o “outro save” da comparação. Confira se ele também carrega o save na thread da interface e aplique o mesmo tratamento.

### O que fazer

1. **Medir primeiro.** Em `ActivateTab`, cronometre cada `page.Load` (com `Stopwatch`).
   - Escreva no `crash.log` cada etapa com mais de 500 ms, numa linha informativa e não de erro. Exemplo: `[data] Abrir save (SAV9ZA, 2,1 MB): LoadSave 0,8 s; BoxesPage 1,2 s`.
   - Assim o “📋 Compartilhar diagnóstico” já mostra onde está a demora.
   - Use o nome do tipo da página e do save, **nunca o caminho nem o nome do treinador.** O `DiagnosticReport` já limpa caminhos, mas não conte com isso.
   - Rode com os saves de `saves/`, copiados antes (são somente leitura), sobretudo Z-A, SV, SwSh e Legends: Arceus, e anote os tempos no `CONTINUAR.md`.
2. **Tirar da thread da interface o que é só cálculo.**
   - `CoreAdapter.LoadSave(path)` (e o `ZipSaves.ReadAll` do zip) não toca na interface: rode-o em `Task.Run` dentro do `OpenAsync`.
   - Antes, mostre “Abrindo {nome}…” e deixe a interface desenhar um quadro. Use `Status` e um indicador; no celular, um aviso por cima da tela, no estilo dos que o `MobileShell` já tem.
   - `CoreAdapter.Activate`, `new SaveTabViewModel` e o `page.Load` de cada página continuam na thread da interface, porque mexem em propriedades ligadas à tela e em estado global do Core.
   - Se a medição mostrar uma página lenta, separe o cálculo pesado dela, como o caso do `GameEditors.LoadZA`. Calcule-o em segundo plano e preencha a página depois, ou deixe o cálculo para quando a página for aberta. Faça isso só nas páginas que a medição apontar.
3. **Dividir o `Open`.** Separe uma parte pura (resolver o zip e carregar o save, devolvendo o `SaveFile`) de uma parte de interface (`AddAndActivate(sav, path, zipNote)`, com a aba, a ativação, a Pokébola e os recentes).
   - O `Open(path)` síncrono continua chamando as duas em sequência, para os testes.
   - O `OpenAsync` roda a parte pura em `Task.Run`, volta para a thread da interface e chama a parte de interface.
   - Evite abrir duas vezes: se o usuário tocar em outro save enquanto um abre, ignore ou enfileire.
4. **Inicialização.** Em `App.axaml.cs`, o desktop abre o último save com `vm.Open(...)` antes de a janela aparecer.
   - Passe a usar o caminho assíncrono depois que a janela abrir, por exemplo no `Opened` da janela ou com `Dispatcher.UIThread.Post`.
   - O celular (`ISingleViewApplicationLifetime`, linha 56) não abre save sozinho hoje; se um dia abrir, que seja pelo mesmo caminho.
5. **Teste no celular.** Compile o Android, instale o APK no aparelho e abra os saves maiores (Z-A, SV). A interface tem de continuar respondendo, com o aviso “Abrindo…”, e sem aparecer o “não está respondendo”.

## Tarefa 2: saber que o app fechou ao abrir um save

### Como é hoje

- **`Services/CrashLog.cs`**
  - Grava em `%APPDATA%/PKHeX.Modern/crash.log` (`Environment.SpecialFolder.ApplicationData`). No Android, essa pasta fica dentro dos dados do app.
  - `Install(Action<string> report)` liga `Dispatcher.UIThread.UnhandledException`, `TaskScheduler.UnobservedTaskException` e `AppDomain.UnhandledException`.
  - `Write(Exception)` grava a exceção.
  - **Ele não pega o app morto pelo sistema (ANR) nem falta de memória.**
- **`Services/DiagnosticReport.cs`**
  - `Build(settings, folderCounts, logPath, privateNames)` monta o texto do diagnóstico com versão, sistema, idioma, tema e as últimas 50 linhas do `crash.log`, já limpas (`SafeLogLine` e `Redact`).
  - Em Ajuda › Sobre, o botão “📋 Compartilhar diagnóstico” chama `HelpPageViewModel.ShareDiagnosticAsync` / `DiagnosticCommand`.
- **`App.axaml.cs`, no desktop:** com `OpenLastSaveOnStartup` ligado, o último save abre sozinho ao iniciar. **Se esse save derruba o app, ele fecha toda vez que abre** (laço de travamento).

### O que fazer

1. **Marcador “abrindo”**: um serviço novo, por exemplo `Services/OpenGuard.cs`, com um arquivo `opening.json` na mesma pasta do `crash.log`.
   - **Grave** antes do `LoadSave`, com:
     - **só o nome do arquivo** (nunca o caminho inteiro, por privacidade);
     - o tamanho em bytes;
     - a data e hora;
     - a versão do app (`UpdateChecker.CurrentText`);
     - a etapa (`carregando`).
   - **Atualize** depois da leitura, com o jogo reconhecido (`sav.Version` / `GameInfo`) e a etapa `ativando`.
   - **Apague** depois que o `ActivateTab` terminar e a tela desenhar. Por exemplo, num `Dispatcher.UIThread.Post` com prioridade baixa, ou depois de um quadro; no Avalonia, `TopLevel.RequestAnimationFrame` serve.
   - Grave e apague com `try/catch`: uma falha no marcador nunca pode impedir o save de abrir.
2. **Na abertura seguinte**, antes de qualquer abertura automática (desktop e celular), em `App.axaml.cs`, logo depois do `CrashLog.Install`:
   - Se o `opening.json` existir, o app fechou no meio da última abertura.
   - Escreva uma linha no `crash.log`, para o diagnóstico pegar. Exemplo: `[data] O app fechou ao abrir um save: arquivo.sav (Legends: Z-A, 2,1 MB, etapa ativando, versão 0.5.9)`.
   - **Não abra esse save sozinho** dessa vez: pule o `OpenLastSaveOnStartup` se o `LastSavePath` for o mesmo arquivo. Isso quebra o laço de travamento.
   - Mostre um aviso com dois botões: “Na última vez, o PKHeX Modern fechou ao abrir *{arquivo}* ({jogo}). Quer compartilhar o diagnóstico para ajudar a corrigir?” → “Compartilhar diagnóstico” (que chama `vm.Help.ShareDiagnosticAsync`, o mesmo do botão em Ajuda) e “Agora não”.
   - Apague o marcador depois de mostrar o aviso.
   - Use o diálogo de confirmação que o app já tem (`ConfirmAsync`, que funciona no desktop e no celular).
3. **Testes**: uma suíte headless nova, por exemplo `Tools/PKHeX.Modern.Tests/OpenGuard/`, registrada no `run-tests.ps1` (com `'OpenGuard' = @{}` na tabela, como a `Diagnostics`). Use como base o `Tools/PKHeX.Modern.Tests/Diagnostics/Program.cs`, que já usa uma pasta temporária, o `crash.log` falso e o `Help.SendDiagnostic` falso. Ela confere:
   - um save normal: o marcador é criado durante a abertura e some no fim;
   - um marcador que sobrou de antes: na abertura seguinte, aparece o aviso, a linha vai para o `crash.log`, o último save **não** abre sozinho, e “Compartilhar” chama o envio com o texto contendo a linha;
   - o marcador não tem caminho completo nem nome de treinador;
   - um marcador corrompido ou vazio não derruba o app (é apagado em silêncio);
   - o `OpenAsync` mantém a interface respondendo: um `LoadSave` lento, simulado (por exemplo com um gancho de teste que espera 2 s), deixa o `Dispatcher` processar outros trabalhos no meio, e o `Status` mostra “Abrindo…”.
   - Para o `CrashLog` gravar na pasta temporária, ele precisa de um caminho configurável, como já existe no `BankStorage.Root` e no `SaveBackup.Folder`. Acrescente um `CrashLog.Folder`, ou equivalente.

## Regras de sempre (do `CLAUDE.md`)

- Não mexa em `PKHeX.Core`, `PKHeX.WinForms`, `PKHeX.Drawing*` nem em nenhum projeto do upstream.
- **Três lugares:**
  - `Services/HelpContent.cs`: na seção de problemas ou diagnóstico, explique o aviso “o app fechou ao abrir…” e que o save não abre sozinho depois disso;
  - os quatro CHANGELOG, em `## Próxima versão`: “🔧 Correções” para a abertura sem travar no Android e “🛟 Diagnóstico” (ou a seção que já existir) para o aviso;
  - `en.json`, `es.json` e `zh-Hans.json`, com as chaves acrescentadas **no fim**, sem reformatar, e `{0}` / `{1}` nos textos com nome do arquivo e jogo.
- Rode as suítes `Language`, `LanguageEs` e `LanguageZh`, a suíte nova e depois a suíte inteira **sozinha**, sem outro build rodando junto.
- Compile o Android:

  ```powershell
  dotnet build PKHeX.Modern.Android -f net10.0-android -p:AndroidSdkDirectory='C:\Users\uchih\AppData\Local\Android\Sdk' -p:JavaSdkDirectory="C:\Program Files\Eclipse Adoptium\jdk-21.0.12.101-hotspot"
  ```

  Os caminhos do SDK e do JDK são os do PC `E:\GitHub\pkhex`; ajuste-os no outro.
- Faça commit, push, tag e release **só quando o usuário pedir**. Ao soltar a versão, responda na [issue 4](https://github.com/carlosmozart/PKHeX-Modern/issues/4), em chinês e em inglês, pedindo para o usuário testar a versão nova e, se fechar de novo, tocar em “Compartilhar diagnóstico” no aviso.

## Depois disso (fila, em ordem)

1. **Conferir no celular do usuário** (tema ORAS + fonte Pokémon GB). A lista completa está no `CLAUDE.md`, em “Pendências em aberto”. O principal:
   - a busca de saves dos emuladores e o pedido de “acesso a todos os arquivos” (0.4.28);
   - os gestos da 0.5.0;
   - o toque longo e o segurar-e-arrastar;
   - a fonte chinesa.
2. **Exportar e importar tudo num arquivo**, em Ajustes: o Bank, as preferências, as caçadas shiny (`shiny-hunt.json`) e os conjuntos da mochila, num `.zip`.
   - Ajuda quem troca de celular, que é o maior público.
   - A importação mostra o que vai substituir e faz backup antes.
3. **Speed tiers na página Equipe** (ideia do PKForge 3.2.x, detalhes no `CLAUDE.md`).
4. **Equipe aleatória legal** (pelo `EncounterDatabase`; tem apelo para o X).
5. **Modelo de issue “save não encontrado”**, em `.github/ISSUE_TEMPLATE/`, pedindo o emulador, a pasta e a versão do Android, para conferir a busca de `Services/EmulatorSaves.cs`.
