// Primeiros passos, ajuda da tela, editor Básico/Avançado e os canais de contato. Sem rede: o abridor de links é simulado.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Controls;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var dir = args[0];
SaveBackup.Folder = Path.Combine(dir, "backups");
BankStorage.Root = Path.Combine(dir, "bank");
AppSettings.FilePath = Path.Combine(dir, "settings.json");
int fails = 0;
void Check(string name, bool ok, string detail = "") { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {name}{(ok || detail.Length == 0 ? "" : " | " + detail)}"); if (!ok) fails++; }
void Pump() { for (int i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
void Until(Func<bool> done) { var end = DateTime.UtcNow.AddSeconds(15); while (!done() && DateTime.UtcNow < end) { Pump(); System.Threading.Thread.Sleep(5); } }
MainViewModel? current = null;
void Wait(Task t) { Until(() => t.IsCompleted || current?.Dialog is not null); if (!t.IsCompleted) throw new TimeoutException("pergunta inesperada: " + current?.Dialog?.Title + " " + current?.Dialog?.Message); t.GetAwaiter().GetResult(); Pump(); }
var unhandled = new List<string>();
Dispatcher.UIThread.UnhandledException += (_, e) => { unhandled.Add(e.Exception.ToString()); e.Handled = true; };

// Nada pode abrir o navegador sozinho: cada abertura fica registrada
var opened = new List<string>(); Func<string, Task<bool>> answer = _ => Task.FromResult(true);
var previousOpener = Links.Opener;
Task<bool> Fake(string url) { opened.Add(url); return answer(url); }
Links.Opener = Fake;

// Saves sintéticos
PKM Make(SaveFile s, ushort species) => EncounterDatabase.SearchEncounters(s, species, true).Where(e => e.Species == species && e is not MysteryGift)
    .Select(e => EncounterDatabase.ToEntity(s, e, out _)).First(p => p is { IsEgg: false } && new LegalityAnalysis(p).Valid)!;
var lib = Path.Combine(dir, "saves"); Directory.CreateDirectory(lib);
var sav = BlankSaveFile.Get(GameVersion.B); sav.OT = "SEGREDO"; sav.TID16 = 54321; CoreAdapter.Activate(sav);
sav.SetBoxSlotAtIndex(Make(sav, 133), 0, 0); sav.SetBoxSlotAtIndex(Make(sav, 25), 0, 3); sav.SetPartySlotAtIndex(Make(sav, 495), 0);
var path = Path.Combine(lib, "MeuSavePrivado.sav"); File.WriteAllBytes(path, sav.Write().ToArray());
var oldPath = Path.Combine(dir, "y.sav"); // cópia de um Yellow (um save em branco da Gen 1 não é reconhecido)

(MainViewModel Vm, Window Win) Start(AppSettings s, bool phone = false, string? file = null, OpenMarker? leftover = null, bool wait = true)
{
    s.CheckForUpdates = false; s.SavesFolder = lib; App.ShowShortcuts = !phone;
    var m = current = new MainViewModel(s);
    Window w = phone ? new Window { Content = new MobileShell(m), Width = 892, Height = 412 } : new MainWindow { DataContext = m, Width = 1440, Height = 900 };
    if (phone) m.IsTouchUI = true;
    w.Show(); Pump(); Links.Opener = Fake; // o MobileShell liga o abridor do sistema
    var t = m.StartupAsync(file, leftover, openLast: false);
    if (wait) Wait(t); else Pump();
    return (m, w);
}
IEnumerable<T> Seen<T>(Visual root) where T : Control => root.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
Button? ButtonOf(Visual root, string text) => Seen<Button>(root).LastOrDefault(b => Texts(b).Any(t => t.Contains(text)));
IEnumerable<string> Texts(Visual v) => (v is Button { Content: string s } ? [s] : Enumerable.Empty<string>()).Concat(v.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? ""));
bool Shows(Visual root, string text) => Seen<TextBlock>(root).Any(t => t.Text?.Contains(text) == true);
// Clique de verdade, no ponto do botão: falha se algo estiver por cima
bool Click(Window w, Button? b)
{
    if (b is null || !b.IsEffectivelyEnabled) return false;
    b.BringIntoView(); Pump();
    if (b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), w) is not { } at) return false;
    int n = 0; string at0 = $"{at}"; void On(object? s, RoutedEventArgs e) => n++;
    b.Click += On; w.MouseMove(at); w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); Pump(); b.Click -= On;
    if (n != 1) Console.WriteLine($"   clique em {at0} pegou {w.InputHitTest(at)} ({n})"); return n == 1;
}
void Key(Window w, PhysicalKey k) { w.KeyPressQwerty(k, RawInputModifiers.None); w.KeyReleaseQwerty(k, RawInputModifiers.None); Pump(); }

// ---- 1. Guia
Check("instalação nova: guia pendente e editor básico", AppSettings.Load() is { Origin: AppSettings.Source.NewInstall, GuideState: AppSettings.GuidePending, AdvancedEditor: false });
foreach (var phone in new[] { false, true })
{
    var on = phone ? "celular" : "desktop"; File.Delete(AppSettings.FilePath);
    var (m, w) = Start(AppSettings.Load(), phone);
    Check($"{on}: o guia aparece na primeira abertura, sem abrir seletor nem navegador", m.HasGuide && m.Guide!.Step == 0 && opened.Count == 0 && !m.HasSave);
    var view = Seen<GuideView>(w).Single();
    Check($"{on}: o foco entra no guia", TopLevel.GetTopLevel(w)!.FocusManager!.GetFocusedElement() is Visual f && (f.IsVisualAncestorOf(view) && f is Border { Classes: var c } && c.Contains("dialogBackdrop") || view.IsVisualAncestorOf(f)), $"{TopLevel.GetTopLevel(w)!.FocusManager!.GetFocusedElement()}");
    bool all = true;
    for (int i = 0; i < 3; i++) all &= Click(w, ButtonOf(view, "Avançar")) && m.Guide?.Step == i + 1;
    Check($"{on}: Avançar percorre os quatro cartões", all && m.Guide!.IsLast);
    Check($"{on}: Voltar volta um", Click(w, ButtonOf(view, "Voltar")) && m.Guide!.Step == 2);
    Click(w, ButtonOf(view, "Avançar"));
    Check($"{on}: Concluir fecha e fica gravado", Click(w, ButtonOf(view, "Concluir")) && !m.HasGuide && AppSettings.Load().GuideState == AppSettings.GuideDone);
    w.Close();
    (m, w) = Start(AppSettings.Load(), phone);
    Check($"{on}: concluído não volta nem deixa convite", !m.HasGuide && !m.ShowGuideInvite);
    m.OpenGuideCommand.Execute(null); Pump();
    Check($"{on}: dá para rever quando quiser", m.HasGuide && m.Guide!.Step == 0);
    m.SkipGuide();
    Check($"{on}: fechar a revisão não desfaz o concluído", AppSettings.Load().GuideState == AppSettings.GuideDone);
    w.Close();
}
{
    File.Delete(AppSettings.FilePath);
    var (m, w) = Start(AppSettings.Load());
    Check("Pular fecha e não insiste", Click(w, ButtonOf(Seen<GuideView>(w).Single(), "Pular")) && !m.HasGuide && !m.ShowGuideInvite && AppSettings.Load().GuideState == AppSettings.GuideSkipped);
    w.Close();
    File.Delete(AppSettings.FilePath);
    (m, w) = Start(AppSettings.Load()); w.Close(); // fechou o app no meio
    (m, w) = Start(AppSettings.Load());
    Check("guia interrompido: na volta só o convite", !m.HasGuide && m.ShowGuideInvite);
    m.OpenGuide(); Pump(); Key(w, PhysicalKey.Escape);
    Check("Esc fecha o guia", !m.HasGuide);
    w.Close();
    // Quem já usava o app
    File.WriteAllText(AppSettings.FilePath, "{ \"LegalMode\": true }");
    var old = AppSettings.Load();
    (m, w) = Start(old);
    Check("preferências antigas: sem guia por cima, convite e editor completo", !m.HasGuide && m.ShowGuideInvite && old.Origin == AppSettings.Source.Existing && m.AdvancedEditor);
    w.Close();
    File.WriteAllText(AppSettings.FilePath, "{ quebrado");
    var broken = AppSettings.Load();
    (m, w) = Start(broken);
    Check("preferências corrompidas: abre no padrão, sem guia por cima, com cópia guardada", !m.HasGuide && m.AdvancedEditor && broken.Origin == AppSettings.Source.Unreadable && File.ReadAllText(AppSettings.FilePath + ".unreadable") == "{ quebrado");
    w.Close();
    // Outra coisa vem antes
    File.Delete(AppSettings.FilePath);
    (m, w) = Start(AppSettings.Load(), file: path);
    Check("arquivo recebido abre primeiro: só o convite", m.HasSave && !m.HasGuide && m.ShowGuideInvite);
    w.Close();
    File.Delete(AppSettings.FilePath);
    (m, w) = Start(AppSettings.Load(), leftover: new OpenMarker("x.sav", 1, DateTime.Now, "1", "read"), wait: false);
    Check("recuperação de falha vem antes do guia", m.Dialog is not null && !m.HasGuide);
    m.Dialog!.Complete(false); Until(() => m.ShowGuideInvite);
    Check("depois da recuperação fica só o convite", !m.HasGuide && m.ShowGuideInvite);
    w.Close();
    // Seletor
    File.Delete(AppSettings.FilePath);
    (m, w) = Start(AppSettings.Load());
    int picks = 0; m.PickSave = () => picks++;
    m.Guide!.NextCommand.Execute(null); Pump();
    Check("Abrir save do guia chama o seletor uma vez", Click(w, ButtonOf(Seen<GuideView>(w).Single(), "Abrir save")) && picks == 1);
    Check("seletor cancelado: o guia continua no mesmo cartão, sem erro", m.HasGuide && m.Guide!.Step == 1 && !m.HasNotice);
    Wait(m.OpenAsync(path));
    Check("save aberto: o guia vira a dica do passo seguinte", !m.HasGuide && m.ShowGuideHint && m.Guide!.Step == 2 && m.HasSave);
    Wait(m.SelectSlotAsync(m.Boxes.Slots[3])); m.Editor!.Nickname = "Pendente";
    m.OpenGuide(); Pump(); m.FinishGuide(); Pump();
    Check("rever o guia com edição pendente não perde nada", m.Editor is { Nickname: "Pendente", IsModified: true }, $"{m.Editor?.Nickname} {m.Editor?.IsModified} {m.Dialog?.Title}");
    w.Close();
}
AppSettings Known(bool advanced = true) { File.WriteAllText(AppSettings.FilePath, $"{{ \"GuideState\": \"{AppSettings.GuideDone}\", \"AdvancedEditor\": {(advanced ? "true" : "false")} }}"); return AppSettings.Load(); }

// ---- 2. Ajuda da tela
{
    var ids = HelpContent.Sections.Select(s => s.Id).ToArray();
    Check("todos os tópicos têm ID único", ids.All(i => i.Length > 0) && ids.Distinct().Count() == ids.Length);
    var (m, w) = Start(Known(), file: path);
    Check("toda página tem um tópico que existe", m.Pages.All(p => ids.Contains(HelpContent.TopicFor(ToolIds.Of(p)))));
    m.CurrentPage = m.Boxes; Wait(m.SelectSlotAsync(m.Boxes.Slots[3])); m.Editor!.Nickname = "Rascunho"; Pump();
    var help = Seen<HelpButton>(w).First(h => h.Topic == HelpContent.Boxes);
    Check("? das Caixas abre só o tópico das Caixas", Click(w, help) && m.IsHelpOpen && m.Help.Topic == HelpContent.Boxes && m.Help.Sections is [{ Id: HelpContent.Boxes }]);
    m.Help.ShowAllCommand.Execute(null);
    Check("Ver toda a ajuda mostra o resto", !m.Help.HasTopic && m.Help.Sections.Count >= HelpContent.Sections.Count - 1 /* a do Android só aparece no Android */, $"{m.Help.Sections.Count}/{HelpContent.Sections.Count} {m.Help.Topic}");
    Key(w, PhysicalKey.Escape);
    Check("Voltar devolve a mesma página, com a edição", !m.IsHelpOpen && m.CurrentPage == m.Boxes && m.Editor is { Nickname: "Rascunho", IsModified: true }, $"{m.IsHelpOpen} {m.CurrentPage.Title} {m.Editor?.Nickname}");
    foreach (var language in new[] { Loc.English, Loc.Spanish, Loc.ChineseSimplified })
    {
        Loc.Load(language); m.OpenHelpTopic(HelpContent.Bank);
        Check($"tópico pelo ID em {language}", m.Help.Sections is [{ Id: HelpContent.Bank }]);
    }
    Loc.Load(Loc.Portuguese); m.CloseHelpCommand.Execute(null);
    w.Close();
}

// ---- 3. Editor Básico e Avançado
{
    var (m, w) = Start(Known(advanced: false), file: path);
    m.CurrentPage = m.Boxes; Wait(m.SelectSlotAsync(m.Boxes.Slots[3]));
    var e = m.Editor!;
    var editor = Seen<PokemonEditorView>(w).Single();
    int Tabs() => Seen<TabItem>(editor).Count();
    Check("Básico mostra só Visão geral e Golpes", e.IsBasic && Tabs() == 2, $"{Tabs()}");
    var iv = e.Snapshot().IV_ATK;
    e.Nickname = "Raio"; Check("Avançado troca pelo botão", Click(w, ButtonOf(editor, "Avançado")) && e.IsAdvanced && Tabs() > 2 && m.Settings.AdvancedEditor == true);
    e.Friendship = 77;
    Check("Modo legal aceita o apelido e marca o Pokémon como apelidado", m.LegalMode && e.Snapshot() is { Nickname: "Raio", IsNicknamed: true });
    e.Nickname = "";
    Check("campo vazio tira o apelido, sem inventar texto no campo", e.Nickname == "" && e.Snapshot() is { Nickname: "Pikachu", IsNicknamed: false } && e.IsLegal);
    e.Nickname = "Pikachu";
    Check("digitar o nome da espécie não conta como apelido", !e.Snapshot().IsNicknamed);
    e.Nickname = "Raio";
    Check("Básico de novo: nada se perde", Click(w, ButtonOf(editor, "Básico")) && m.Editor == e && e.Nickname == "Raio" && e.Friendship == 77 && e.IsModified && AppSettings.Load().AdvancedEditor == false, $"{e.Nickname} {e.Friendship} {e.IsModified} {m.Editor == e}");
    e.SelectedTab = 3;
    Check("aba escondida não fica selecionada no Básico", e.SelectedTab == 0);
    e.GoToTab(3); Pump();
    Check("Ir ao campo abre o Avançado sem mudar a preferência", e.IsAdvanced && e.SelectedTab == 3 && m.Settings.AdvancedEditor == false);
    e.IsAdvanced = false;
    e.ApplyCommand.Execute(null); Until(() => m.Editor?.IsModified != true); Pump();
    var saved = m.Boxes.Slots[3].Pkm!;
    Check("Aplicar no Básico grava as mudanças dos dois modos e nada além", saved.Nickname == "Raio" && saved.CurrentFriendship == 77 && saved.IV_ATK == iv && saved.Species == 25, $"{saved.Nickname} {saved.CurrentFriendship} {saved.IV_ATK}/{iv} {m.Dialog?.Title} {m.Status}");
    Check("depois de Aplicar o app diz que falta salvar", m.IsDirty && m.EditorStateText.Contains("falta salvar no arquivo") && CoreAdapter.LoadSave(path)!.GetBoxSlotAtIndex(0, 3).Nickname != "Raio", m.EditorStateText);
    Wait(m.OpenAsync(oldPath)); m.CurrentPage = m.Boxes; var pick = m.SelectSlotAsync(m.Party.Slots[0]); Until(() => pick.IsCompleted || m.Dialog is not null);
    m.Dialog?.Complete(false); Wait(pick); // recusa o Legalizar, se for oferecido
    Check("Gen 1: sem campos que o jogo não tem", m.ActiveTab?.Path == oldPath && m.Editor is { IsBasic: true, HasNature: false, HasAbility: false, HasHeldItem: false } && Seen<TabItem>(Seen<PokemonEditorView>(w).Single()).Count() == 2, $"{m.Editor?.IsBasic} {m.Editor?.HasNature} {m.Editor?.HasAbility} {m.Editor?.HasHeldItem} {m.ActiveTab?.Path} {m.Status} {m.Dialog?.Title}");
    m.Editor!.IsAdvanced = true; Pump(); m.Editor.IsAdvanced = false; Pump();
    Check("Gen 1: ir e voltar não altera o Pokémon", !m.Editor.IsModified);
    w.Close();
}

// ---- 4. Contato
Check("destinos exatos, por HTTPS e sem parâmetros", UpdateChecker.IssuesUrl == "https://github.com/carlosmozart/PKHeX-Modern/issues/new/choose"
    && UpdateChecker.IdeasUrl == "https://github.com/carlosmozart/PKHeX-Modern/discussions/categories/ideas" && UpdateChecker.DiscussionsUrl == "https://github.com/carlosmozart/PKHeX-Modern/discussions");
Check("nada abriu o navegador até aqui", opened.Count == 0, string.Join(", ", opened));
foreach (var phone in new[] { false, true })
{
    var on = phone ? "celular" : "desktop";
    var (m, w) = Start(Known(), phone);
    string? clip = null; m.WriteClipboard = t => { clip = t; return Task.CompletedTask; };
    Check($"{on}: sem save, um clique abre o painel de contato", Click(w, ButtonOf(w, "Relatar erro ou sugerir melhoria")) && m.HasFeedback && opened.Count == 0);
    Check($"{on}: o painel avisa que é público e pode pedir login", Shows(Seen<FeedbackView>(w).Single(), "públicas") && Shows(Seen<FeedbackView>(w).Single(), "login"));
    // Navegador lento: três cliques, uma abertura
    var slow = new TaskCompletionSource<bool>(); answer = _ => slow.Task;
    for (int i = 0; i < 3; i++) m.Feedback!.ReportCommand.Execute(null);
    Check($"{on}: um disparo por clique, no formulário de erro", opened is [UpdateChecker.IssuesUrl] && !m.Feedback!.ReportCommand.CanExecute(null), string.Join(",", opened) + m.Feedback?.ReportCommand.CanExecute(null));
    slow.SetResult(true); Until(() => !m.HasFeedback);
    Check($"{on}: abriu, o painel fecha e o app fica como estava", !m.HasFeedback && !m.HasNotice);
    opened.Clear(); answer = _ => Task.FromResult(false);
    m.OpenFeedback(); Pump();
    Check($"{on}: sugestão vai para Ideas", Click(w, ButtonOf(Seen<FeedbackView>(w).Single(), "Sugerir uma melhoria")) && opened is [UpdateChecker.IdeasUrl], string.Join(",", opened));
    Until(() => m.Feedback?.HasFailed == true);
    Check($"{on}: navegador não abriu: explica e oferece o link", m.Feedback is { HasFailed: true, HasMessage: true } && clip is null);
    Check($"{on}: Copiar link copia só o link", Click(w, ButtonOf(Seen<FeedbackView>(w).Single(), "Copiar link")) && clip == UpdateChecker.IdeasUrl);
    answer = _ => throw new InvalidOperationException("sem navegador");
    var before = opened.Count; m.Feedback!.QuestionCommand.Execute(null); Pump();
    Check($"{on}: exceção do sistema também não derruba", opened.Count == before + 1 && m.Feedback is { HasFailed: true });
    m.CloseFeedback(); opened.Clear(); answer = _ => Task.FromResult(true);
    m.OpenFeedback(); Pump(); Key(w, PhysicalKey.Escape);
    Check($"{on}: cancelar não abre nada nem mostra erro", !m.HasFeedback && opened.Count == 0 && !m.HasNotice);
    w.Close();
}
{
    var (m, w) = Start(Known(), file: path);
    string? clip = null; m.WriteClipboard = t => { clip = t; return Task.CompletedTask; };
    m.CurrentPage = m.Boxes; Wait(m.SelectSlotAsync(m.Boxes.Slots[3])); m.Editor!.Nickname = "NaoVazar";
    foreach (var language in new[] { Loc.Portuguese, Loc.English, Loc.Spanish, Loc.ChineseSimplified })
    {
        Loc.Load(language); m.OpenFeedback(); clip = null; m.Feedback!.CopyBugCommand.Execute(null); Pump(); var bug = clip ?? "";
        m.Feedback!.CopyIdeaCommand.Execute(null); Pump(); var idea = clip ?? "";
        string[] secret = [dir, "MeuSavePrivado", "SEGREDO", "54321", "NaoVazar", Environment.UserName, Environment.MachineName];
        Check($"modelos em {language}: versão, sistema e tela, sem nada privado", bug.Contains(UpdateChecker.CurrentText) && bug.Contains(FeedbackTemplates.Platform) && bug.Contains(Loc.T("Caixas")) && idea.Length > 40
            && secret.All(x => !bug.Contains(x, StringComparison.OrdinalIgnoreCase) && !idea.Contains(x, StringComparison.OrdinalIgnoreCase)), bug);
        if (language != Loc.Portuguese) Check($"modelos traduzidos em {language}", !bug.Contains("Passos para repetir") && !idea.Contains("Que tarefa"), bug.Replace("\n", "/"));
        foreach (var word in new[] { "bug", "feedback", language == Loc.English ? "suggestion" : language == Loc.Spanish ? "sugerencia" : language == Loc.ChineseSimplified ? "建议" : "sugestão" })
        {
            m.CloseFeedback(); m.OpenPalette(); m.Palette!.Query = word; Pump();
            var hit = m.Palette.Results.FirstOrDefault(); m.Palette.RunSelected(); Pump();
            Check($"paleta: “{word}” acha o contato", m.HasFeedback, hit?.Title ?? "nada"); m.ClosePalette();
        }
        m.CloseFeedback();
    }
    Loc.Load(Loc.Portuguese);
    Check("contato preserva a edição", m.Editor is { Nickname: "NaoVazar", IsModified: true });
    m.ReportUnexpected(); Pump();
    Check("falha inesperada: aviso com Relatar este problema, sem abrir nada", m.Notice is { IsError: true, HasAction: true } && opened.Count == 0 && !m.HasFeedback);
    m.Notice!.Action!.Execute(null); Pump();
    Check("Relatar este problema abre o painel e fecha o aviso", m.HasFeedback && !m.HasNotice && opened.Count == 0);
    m.CloseFeedback();
    w.Close();
}

// ---- 5. Percursos de quem está começando, só com botões visíveis
foreach (var phone in new[] { false, true })
{
    var on = phone ? "celular" : "desktop";
    var copy = Path.Combine(lib, $"copia-{(phone ? 1 : 0)}.sav"); File.WriteAllBytes(copy, sav.Write().ToArray());
    var (m, w) = Start(Known(advanced: false), phone);
    m.PickSave = () => _ = m.OpenAsync(copy);
    // No celular, "Abrir save" do topo chama o seletor do Android: aqui o save sai da lista
    bool IsCopy(Button b) => b.DataContext is SaveEntryViewModel { } e && e.Path == copy && Texts(b).Contains("Abrir");
    if (phone) Until(() => Seen<Button>(w).Any(IsCopy)); // a lista é lida em segundo plano
    Check($"{on}: Abrir save", Click(w, phone ? Seen<Button>(w).First(IsCopy) : ButtonOf(w, "Abrir save"))); Until(() => m.HasSave && !m.IsOpening);
    Check($"{on}: Início › Continuar em Caixas", (ButtonOf(w, "Continuar em") is { } go ? Click(w, go) : m.CurrentPage == m.Boxes) && m.CurrentPage == m.Boxes, $"{ButtonOf(w, "Continuar em")?.Bounds} {m.CurrentPage.Title}");
    var slot = Seen<Button>(w).First(b => b.Classes.Contains("slot") && b.DataContext is SlotViewModel { IsParty: false, IsBank: false, Pkm.Species: 25 });
    Check($"{on}: tocar no Pikachu", Click(w, slot)); Until(() => m.Editor is not null);
    if (phone) { Check("celular: o resumo mostra o Pikachu e oferece Editar", Shows(w, "Pikachu") && Click(w, ButtonOf(w, "Editar"))); Until(() => Seen<PokemonEditorView>(w).Any()); }
    var name = Seen<PokemonEditorView>(w).Single().GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && t.Text == m.Editor!.Nickname);
    name.Focus(); name.SelectAll(); w.KeyTextInput("Volt"); Pump();
    Check($"{on}: apelido digitado fica pendente", m.Editor is { Nickname: "Volt", IsModified: true }, $"{m.Editor?.Nickname} {name.Text} {name.MaxLength}");
    Check($"{on}: Aplicar", Click(w, ButtonOf(w, "Aplicar alterações"))); Until(() => m.Editor?.IsModified != true);
    Check($"{on}: a tela diz que falta salvar", Shows(w, "alta salvar no arquivo") && CoreAdapter.LoadSave(copy)!.GetBoxSlotAtIndex(0, 3).Nickname != "Volt");
    // Falha de gravação e nova tentativa
    using (new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        Click(w, ButtonOf(w, "Salvar")); Until(() => m.HasNotice);
        Check($"{on}: falha ao salvar explica e mantém a edição", m.Notice is { IsError: true } && Shows(w, "Não foi possível salvar") && m.IsDirty && m.Boxes.Slots[3].Pkm!.Nickname == "Volt");
    }
    Check($"{on}: Tentar de novo grava", Click(w, ButtonOf(w, "Tentar de novo"))); Until(() => !m.IsDirty);
    Check($"{on}: o arquivo tem o apelido novo", !m.HasNotice && CoreAdapter.LoadSave(copy)!.GetBoxSlotAtIndex(0, 3).Nickname == "Volt");
    w.Close();
}
Links.Opener = previousOpener;
Check("nenhuma exceção no caminho", unhandled.Count == 0, unhandled.FirstOrDefault() ?? "");
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHA(S)");
return fails;
