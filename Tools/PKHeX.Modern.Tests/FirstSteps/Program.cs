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

// ---- 0. Dicas de gestos: só na primeira visita, só as do aparelho, e a página continua utilizável
foreach (var phone in new[] { false, true })
{
    var on = phone ? "celular" : "desktop"; File.Delete(AppSettings.FilePath);
    var s = AppSettings.Load(); s.GuideState = AppSettings.GuideDone;
    var (m, w) = Start(s, phone, path); Until(() => m.HasSave); m.CurrentPage = m.Boxes; Pump();
    string[] expected = phone ? ["Toque", "Segure e arraste", "Deslize na grade", "Selecionar"] : ["Clique", "Arraste", "Ctrl+clique", "Nome da caixa"];
    Check($"{on}: Caixas ensina os gestos deste aparelho", m.HasHint && m.Hints.Select(h => h.Title).SequenceEqual(expected) && expected.All(e => Shows(w, e)));
    Check($"{on}: com a dica na tela dá para abrir um Pokémon", Click(w, Seen<Button>(w).First(b => b.Classes.Contains("slot") && b.DataContext is SlotViewModel { IsParty: false, Pkm.Species: 25 }))); Until(() => m.Editor is not null);
    m.CloseEditorCommand.Execute(null); Until(() => m.Editor is null);
    Check($"{on}: Entendi dispensa e grava", Click(w, ButtonOf(w, "Entendi")) && !m.HasHint && AppSettings.Load().HintsSeen.Count == 1);
    m.CurrentPage = m.Bank; Pump();
    Check($"{on}: o Bank explica Mover e Copiar", m.HasHint && Shows(w, "tira do lugar de origem") && Shows(w, "deixa o original onde está"));
    Click(w, ButtonOf(w, "Entendi")); m.CurrentPage = m.Boxes; Pump(); Check($"{on}: dispensada não volta", !m.HasHint); w.Close();
    (m, w) = Start(AppSettings.Load(), phone, path); Until(() => m.HasSave); m.CurrentPage = m.Boxes; Pump(); bool boxes = m.HasHint; m.CurrentPage = m.Bank; Pump();
    Check($"{on}: nem ao abrir o app de novo", !boxes && !m.HasHint); w.Close();
}
{
    File.Delete(AppSettings.FilePath); var s = AppSettings.Load(); s.GuideState = null;
    var (m, w) = Start(s, true, path); Until(() => m.HasSave); m.CurrentPage = m.Boxes; Pump();
    Check("quem já usava o app não recebe dicas", !m.HasHint); w.Close();
    Check("os gestos continuam na Ajuda", HelpContent.Sections.SelectMany(x => x.Items).Any(x => x.Title == "Gestos"));
    File.Delete(AppSettings.FilePath);
}

Action languages;
// ---- 0b. A faixa mostra os gestos do jeito que a pessoa está usando agora, e "Entendi" dispensa só o que ela leu.
// Tudo é conferido no texto desenhado na HintStrip, e não só no modelo.
{
    string[] mouse = ["Clique", "Arraste", "Ctrl+clique", "Nome da caixa"], touch = ["Toque", "Segure e arraste", "Deslize na grade", "Selecionar"], bank = ["Bank", "Mover", "Copiar"], none = [];
    // Os títulos à vista na faixa (cada dica tem título e texto); vazio = faixa escondida
    string[] Strip(Window w) => w.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HintStrip") is { IsEffectivelyVisible: true } strip
        ? [.. strip.GetVisualDescendants().OfType<ItemsControl>().Single().GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Height > 0).Select(t => t.Text ?? "").Where((_, i) => i % 2 == 0)] : [];
    void Same(string name, Window w, MainViewModel m, string[] want)
    {
        var got = Strip(w);
        Check(name, got.SequenceEqual(want) && m.HasHint == want.Length > 0 && m.Hints.Select(h => h.Title).SequenceEqual(want), $"na tela [{string.Join(", ", got)}], no modelo [{string.Join(", ", m.Hints.Select(h => h.Title))}], esperado [{string.Join(", ", want)}]");
    }
    string Seen0() => string.Join(",", AppSettings.Load().HintsSeen.Order());
    (MainViewModel, Window) Fresh(int mode = 0, string[]? seen = null, string? guide = AppSettings.GuideDone, bool phone = false)
    {
        File.Delete(AppSettings.FilePath); var s = AppSettings.Load();
        s.InterfaceMode = mode; s.GuideState = guide; s.HintsSeen = [.. seen ?? []]; s.AskLegalizeOnClick = false; s.Save();
        return Again(phone);
    }
    (MainViewModel, Window) Again(bool phone = false) { var (m, w) = Start(AppSettings.Load(), phone, path); Until(() => m.HasSave && !m.IsOpening); m.CurrentPage = m.Boxes; Pump(); return (m, w); }
    Point Mid(Window w, Visual v) => v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), w)!.Value;
    void Tap(Window w, Visual v) { var at = Mid(w, v); var f = w.TouchBegin(at); Pump(); w.TouchEnd(f, at); Pump(); }
    Button Slot(Window w, ushort species) => Seen<Button>(w).First(b => b.Classes.Contains("slot") && b.DataContext is SlotViewModel { IsParty: false, IsBank: false } s && s.Pkm?.Species == species);
    Button Ok(Window w) => ButtonOf(w, "Entendi")!;
    SlotViewModel? Chosen(MainViewModel m) => m.Boxes.Slots.SingleOrDefault(s => s.IsSelected);
    Visual Page(Window w) => w.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "PageHost").Presenter!.Child!;

    { // Mouse → toque → mouse, sem sair de Caixas
        var (m, w) = Fresh(); Same("mouse → toque: começa com as dicas de mouse", w, m, mouse);
        m.InterfaceModeIndex = 2; Pump(); Same("mouse → toque: a faixa troca na hora", w, m, touch);
        Check("mouse → toque: Entendi dispensa só a de toque", Click(w, Ok(w)) && Seen0() == "boxes-touch", Seen0()); Same("mouse → toque: dispensada some", w, m, none);
        m.InterfaceModeIndex = 0; Pump(); Same("toque → mouse: a de mouse, ainda não lida, aparece na hora", w, m, mouse);
        m.InterfaceModeIndex = 2; Pump(); Same("a de toque dispensada não volta", w, m, none);
        m.InterfaceModeIndex = 1; Pump(); Same("“Mouse e teclado” também mostra as de mouse", w, m, mouse);
        Check("toque → mouse: Entendi dispensa a de mouse", Click(w, Ok(w)) && Seen0() == "boxes-mouse,boxes-touch", Seen0()); w.Close();
        foreach (var mode in new[] { 0, 1, 2 }) { var s = AppSettings.Load(); s.InterfaceMode = mode; s.Save(); (m, w) = Again(); Same($"reabrir com as duas dispensadas (modo {mode})", w, m, none); w.Close(); }
    }
    { // Partida com a preferência salva
        var (m, w) = Fresh(2); Same("toque salvo: já abre com as dicas de toque", w, m, touch); Check("toque salvo: modelo e arranjo concordam", m.IsTouchUI && m.IsTouchLayout, $"{m.IsTouchUI} {m.IsTouchLayout}");
        Check("toque salvo: um clique não muda a escolha", Click(w, Slot(w, 25)) && m.IsTouchUI); Same("toque salvo: nem as dicas", w, m, touch);
        Check("toque salvo: Entendi registra a de toque", Click(w, Ok(w)) && Seen0() == "boxes-touch", Seen0()); m.InterfaceModeIndex = 0; Pump(); Same("toque salvo → automático", w, m, mouse); w.Close();
        var before = new MainViewModel(new AppSettings { CheckForUpdates = false, InterfaceMode = 2 }); Check("toque salvo: vale antes mesmo de a tela existir", before.IsTouchUI && before.IsTouchLayout);
        foreach (var mode in new[] { 0, 1 }) { (m, w) = Fresh(mode); Same($"modo {mode} salvo: abre com as dicas de mouse", w, m, mouse); Check($"modo {mode} salvo: modelo e arranjo concordam", !m.IsTouchUI && !m.IsTouchLayout); w.Close(); }
    }
    { // O primeiro toque da vida do app é no próprio Entendi
        var (m, w) = Fresh(); var at = Mid(w, Ok(w)); var f = w.TouchBegin(at); Pump(); Same("primeiro toque em Entendi: a faixa não muda sob o dedo", w, m, mouse);
        w.TouchEnd(f, at); Pump(); Check("primeiro toque em Entendi: dispensa a de mouse, que estava na tela", Seen0() == "boxes-mouse", Seen0());
        Same("primeiro toque em Entendi: agora ensina o toque", w, m, touch); Check("primeiro toque: a interface passou a ser de toque", m.IsTouchUI);
        Tap(w, Ok(w)); Check("segundo toque em Entendi: dispensa a de toque", Seen0() == "boxes-mouse,boxes-touch", Seen0()); Same("as duas dispensadas", w, m, none); w.Close();
    }
    { // Aparelho híbrido: a faixa acompanha o último jeito usado
        var (m, w) = Fresh(); Tap(w, Slot(w, 25)); Until(() => m.Editor is not null);
        Check("híbrido: o primeiro toque num Pokémon não se perde", m.Editor is not null && Chosen(m)?.Pkm?.Species == 25); Same("híbrido: tocou, ensina o toque", w, m, touch);
        Click(w, Slot(w, 133)); Same("híbrido: clicou, ensina o mouse", w, m, mouse);
        Tap(w, Slot(w, 25)); Same("híbrido: tocou de novo", w, m, touch);
        Click(w, Ok(w)); Check("híbrido: clicar em Entendi dispensa a de toque, que estava na tela", Seen0() == "boxes-touch", Seen0()); Same("híbrido: e o clique traz a de mouse", w, m, mouse);
        Tap(w, Slot(w, 25)); Same("híbrido: a de toque não volta", w, m, none);
        Click(w, Slot(w, 133)); Same("híbrido: a de mouse ainda não foi lida", w, m, mouse);
        Click(w, Ok(w)); Tap(w, Slot(w, 25)); Click(w, Slot(w, 133)); Same("híbrido: depois de dispensar as duas, nenhuma volta", w, m, none); Check("híbrido: histórico separado", Seen0() == "boxes-mouse,boxes-touch", Seen0()); w.Close();
    }
    { // O primeiro toque rola a página em vez de tocar
        var (m, w) = Fresh(); w.Height = 640; Pump(); var from = Mid(w, Slot(w, 133)); var f = w.TouchBegin(from); Pump();
        for (int i = 1; i <= 12; i++) { w.TouchMove(f, from - new Point(0, i * 12)); Pump(); }
        w.TouchEnd(f, from - new Point(0, 144)); Until(() => m.IsTouchUI); Same("o primeiro toque foi uma rolagem: ensina o toque", w, m, touch); w.Close();
    }
    { // Caixas, Bank e Início; o Bank tem a dica dele em qualquer modalidade
        var (m, w) = Fresh(); m.CurrentPage = m.Bank; Pump(); Same("Bank com mouse", w, m, bank); m.InterfaceModeIndex = 2; Pump(); Same("Bank com toque: a mesma dica", w, m, bank);
        m.CurrentPage = m.Home; Pump(); Same("Início não tem dica", w, m, none); m.CurrentPage = m.Boxes; Pump(); Same("de volta às Caixas, no toque", w, m, touch);
        m.CurrentPage = m.Bank; Pump(); Check("Bank: Entendi dispensa só a do Bank", Click(w, Ok(w)) && Seen0() == "bank", Seen0()); Same("Bank dispensado", w, m, none);
        m.InterfaceModeIndex = 0; Pump(); Same("Bank dispensado vale para o mouse também", w, m, none); m.CurrentPage = m.Boxes; Pump(); Same("Caixas continua com a dela", w, m, mouse);
        m.IsHelpOpen = true; Pump(); Same("com a Ajuda aberta a faixa sai", w, m, none); m.IsHelpOpen = false; Pump(); Same("e volta", w, m, mouse);
        _ = m.CloseTabAsync(m.ActiveTab!); Until(() => !m.HasSave); Pump(); Same("sem save aberto não há dica", w, m, none); w.Close();
    }
    { // Edição pendente e grade rolada: nem as dicas nem a troca de modo mexem nelas
        var (m, w) = Fresh(); w.Height = 640; Pump(); Click(w, Slot(w, 25)); Until(() => m.Editor is not null); m.Editor!.Nickname = "Faisca"; Pump();
        var page = Page(w); var editor = m.Editor; var slot = Chosen(m); var scroll = Seen<ScrollViewer>(page).OrderByDescending(s => s.Extent.Height - s.Viewport.Height).First();
        scroll.Offset = new Vector(0, 60); Pump(); var offset = scroll.Offset.Y; Visual Faixa() => w.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HintStrip");
        string Lost() => string.Join(", ", new[] { (m.Editor == editor && editor.IsModified && editor.Nickname == "Faisca", "edição"), (slot is not null && Chosen(m) == slot, "seleção"), (m.CurrentPage == m.Boxes, "página") }.Where(x => !x.Item1).Select(x => x.Item2));
        string LostView() => Lost() + (Page(w) == page ? "" : " tela refeita") + (offset > 0 && Math.Abs(scroll.Offset.Y - offset) < 1 ? "" : $" rolagem {offset} → {scroll.Offset.Y}");
        Tap(w, Faixa()); Same("edição pendente: tocou, ensina o toque", w, m, touch); Check("edição pendente: o toque não refaz a tela nem perde nada", LostView() == "", LostView());
        var at = Mid(w, Faixa()); w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); Pump(); Same("edição pendente: voltou ao mouse", w, m, mouse); Check("edição pendente: voltar ao mouse também não", LostView() == "", LostView());
        Click(w, Ok(w)); Same("edição pendente: dispensada", w, m, none); Check("edição pendente: Entendi não mexe em nada", LostView() == "", LostView());
        foreach (var mode in new[] { 2, 0, 1, 0 }) { m.InterfaceModeIndex = mode; Pump(); Same($"edição pendente: modo {mode}", w, m, mode == 2 ? touch : none); Check($"edição pendente: o modo {mode} mantém edição, seleção e página", Lost() == "", Lost()); }
        w.Close();
    }
    { // Quem já usava o app
        foreach (var (who, seen, guide) in new[] { ("usava antes do guia", none, (string?)null), ("já dispensou tudo", ["boxes-touch", "boxes-mouse", "bank"], AppSettings.GuideDone) })
        {
            var (m, w) = Fresh(0, seen, guide); bool any = Strip(w).Length > 0;
            foreach (var mode in new[] { 2, 1, 0 }) { m.InterfaceModeIndex = mode; Pump(); any |= Strip(w).Length > 0; }
            Tap(w, Slot(w, 25)); any |= Strip(w).Length > 0; m.CurrentPage = m.Bank; Pump(); Check($"{who}: nenhuma dica, em modo nenhum", !any && Strip(w).Length == 0); w.Close();
        }
        var (o, x) = Fresh(0, ["boxes-mouse"]); Same("dispensou só a de mouse: não volta", x, o, none); o.InterfaceModeIndex = 2; Pump(); Same("dispensou só a de mouse: a de toque é nova", x, o, touch); x.Close();
    }
    { // Celular: um mouse ligado ao aparelho não troca as dicas
        var (m, w) = Fresh(phone: true); Same("celular: dicas de toque", w, m, touch); Click(w, Slot(w, 25)); Until(() => m.Editor is not null); m.CloseEditorCommand.Execute(null); Until(() => m.Editor is null); Pump(); Same("celular: continuam de toque", w, m, touch);
        Tap(w, Ok(w)); Check("celular: Entendi com o dedo", Seen0() == "boxes-touch", Seen0()); w.Close(); (m, w) = Again(true); Same("celular: não volta ao reabrir", w, m, none); w.Close();
    }

    void Languages()
    {
        foreach (var code in new[] { Loc.Portuguese, Loc.English, Loc.Spanish, Loc.ChineseSimplified })
        {
            Loc.Load(code); Loc.Hook(); var (m, w) = Fresh();
            bool Told(string[] titles) { var got = Strip(w); return got.SequenceEqual(titles.Select(Loc.T)) && (code == Loc.Portuguese || titles.Where(t => t is not ("Bank" or "Copiar" or "Mover")).All(t => !got.Contains(t) || code == Loc.Spanish && Loc.T(t) == t)); }
            var log = string.Join(", ", Strip(w)); bool ok = Told(mouse); m.InterfaceModeIndex = 2; Pump(); log += " | " + string.Join(", ", Strip(w)); ok &= Told(touch);
            ok &= Click(w, ButtonOf(w, Loc.T("Entendi"))) && Seen0() == "boxes-touch"; m.InterfaceModeIndex = 0; Pump(); ok &= Told(mouse); m.CurrentPage = m.Bank; Pump(); log += " | " + string.Join(", ", Strip(w)); ok &= Told(bank);
            Check($"{code}: as dicas trocam no idioma da interface", ok, log); Console.WriteLine($"   {code}: {log}"); w.Close();
        }
        Loc.Load(Loc.Portuguese);
    }
    languages = Languages; // no fim da suíte: a tradução da tela não se desliga e deixaria o resto mais lento
    File.Delete(AppSettings.FilePath);
}

// ---- 1. Guia
Check("instalação nova: guia pendente e editor básico", AppSettings.Load() is { Origin: AppSettings.Source.NewInstall, GuideState: AppSettings.GuidePending, AdvancedEditor: false });
foreach (var phone in new[] { false, true })
{
    var on = phone ? "celular" : "desktop"; File.Delete(AppSettings.FilePath);
    var (m, w) = Start(AppSettings.Load(), phone);
    Check($"{on}: o guia aparece na primeira abertura, sem abrir seletor nem navegador", m.HasGuide && m.Guide!.Step == 0 && opened.Count == 0 && !m.HasSave);
    var view = Seen<GuideView>(w).Single();
    Check($"{on}: o foco entra no guia", TopLevel.GetTopLevel(w)!.FocusManager!.GetFocusedElement() is Visual f && (f.IsVisualAncestorOf(view) && f is Border { Classes: var c } && c.Contains("dialogBackdrop") || view.IsVisualAncestorOf(f)), $"{TopLevel.GetTopLevel(w)!.FocusManager!.GetFocusedElement()}");
    // A pergunta da interface: visível onde faz diferença, com a automática marcada, e vale na hora
    var choices = Seen<Button>(view).Where(b => b.Classes.Contains("choice")).ToList();
    if (phone) Check("celular: sem pergunta de interface (as opções dariam a mesma tela)", choices.Count == 0 && !Shows(view, "Como você prefere"));
    else
    {
        Check("desktop: três opções explicadas, com a automática marcada e recomendada", choices.Count == 3 && Shows(view, "Como você prefere usar o PKHeX Modern?") && choices[0].Classes.Contains("on") && Texts(choices[0]).Contains("Recomendado") && choices.Count(c => c.Classes.Contains("on")) == 1);
        Check("desktop: escolher muda na hora e fica gravado", Click(w, choices[1]) && m.InterfaceMode == InterfaceMode.Compact && m.IsRail && choices[1].Classes.Contains("on") && !choices[0].Classes.Contains("on") && AppSettings.Load().InterfaceMode == 1 && m.HasGuide && m.Guide!.Step == 0);
        Check("desktop: tela sensível ao toque liga os botões grandes", Click(w, choices[2]) && m.IsTouchUI && m.IsTouchLayout);
        Check("desktop: a automática volta ao de antes", Click(w, choices[0]) && m.InterfaceMode == InterfaceMode.Auto && !m.IsTouchUI && !m.IsRail);
    }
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
languages();
Links.Opener = previousOpener;
Check("nenhuma exceção no caminho", unhandled.Count == 0, unhandled.FirstOrDefault() ?? "");
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHA(S)");
return fails;
