// Arranjo da tela: contas do AdaptiveLayout e o comportamento real da MainView e do MobileShell em cada tamanho.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var dir = args[0];
SaveBackup.Folder = Path.Combine(dir, "backups");
BankStorage.Root = Path.Combine(dir, "bank");
int fails = 0;
void Check(string name, bool ok, string detail = "") { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {name}{(ok || detail.Length == 0 ? "" : " | " + detail)}"); if (!ok) fails++; }
void Pump() { for (int i = 0; i < 4; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
void Wait(Task t) { var end = DateTime.UtcNow.AddSeconds(15); while (!t.IsCompleted && DateTime.UtcNow < end) { Pump(); } if (!t.IsCompleted) throw new TimeoutException(); t.GetAwaiter().GetResult(); }

// ---- 1. Contas
AdaptiveLayout At(double w, double h, bool touch = false, InterfaceMode mode = InterfaceMode.Auto, double editor = 0) => AdaptiveLayout.For(w, h, touch, mode, editor);
var wide = AdaptiveLayout.WideWidth;
Check("janela larga: menu inteiro e editor ao lado", At(wide, 800) is { Navigation: NavigationMode.Full, Editor: EditorPlacement.Side, Phone: false, PageScale: 1, ShellScale: 1 });
Check("um pixel antes: trilho", At(wide - 1, 800) is { Navigation: NavigationMode.Rail, Editor: EditorPlacement.Side });
var sideAt = AdaptiveLayout.Rail + AdaptiveLayout.MinContent + AdaptiveLayout.MinEditor;
Check("editor ao lado no limite", At(sideAt, 800).Editor == EditorPlacement.Side && At(sideAt - 1, 800).Editor == EditorPlacement.Expandable);
Check("altura do desktop no limite", !At(1400, AdaptiveLayout.MinDesktopHeight).Phone && At(1400, AdaptiveLayout.MinDesktopHeight - 1).Phone);
Check("largura do desktop no limite", !At(AdaptiveLayout.MinDesktopWidth, 900).Phone && At(AdaptiveLayout.MinDesktopWidth - 1, 900).Phone);
var pane = AdaptiveLayout.TouchRail + 2 * AdaptiveLayout.MinPane + 24;
Check("duas grades do Bank no limite", !At(pane, 800).SinglePane && At(pane - 1, 800).SinglePane);
Check("celular 892x412: sem reduzir a tela", At(892, 412, true) is { Phone: true, Touch: true, ShellScale: 1, SinglePane: false or true });
Check("celular 800x360 sem reduzir a tela", At(800, 360, true).ShellScale == 1);
Check("abaixo do minimo reduz tudo", At(560, 300, true).ShellScale is > 0.8 and < 0.9);
Check("tablet 1280x800: toque com o menu inteiro", At(1280, 800, true) is { Phone: false, Touch: true, Navigation: NavigationMode.Full });
Check("modo compacto usa o trilho em tela larga", At(1920, 1080, false, InterfaceMode.Compact) is { Navigation: NavigationMode.Rail, Touch: false, Phone: false });
Check("modo por toque no desktop", At(1440, 900, false, InterfaceMode.Touch) is { Touch: true, Phone: false });
Check("toque nao muda os pontos de quebra", Enumerable.Range(1000, 500).Where(w => w != 0).All(w => At(w, 800).Phone == At(w, 800, true).Phone && (At(w, 800).Navigation == At(w, 800, true).Navigation)));
Check("sem medida ainda nao quebra", At(0, 0) is { Phone: false } && At(double.NaN, 5) is { Phone: false });
bool sane = true; string bad = "";
for (double w = 480; w <= 2600; w += 1)
    foreach (var h in new[] { 330.0, 412, 519, 520, 800 })
        foreach (var pref in new[] { 0.0, 320, 560, 9000 })
            foreach (var t in new[] { false, true })
            {
                var l = At(w, h, t, InterfaceMode.Auto, pref); var width = w / l.ShellScale;
                var content = width - l.NavigationWidth - (l.Editor == EditorPlacement.Side ? l.EditorWidth : 0);
                if (l.Editor == EditorPlacement.Side && (content < AdaptiveLayout.MinContent - 0.01 || l.EditorWidth < AdaptiveLayout.MinEditor) || l.EditorWidth > AdaptiveLayout.MaxEditor || l != At(w, h, t, InterfaceMode.Auto, pref))
                { sane = false; bad = $"{w}x{h} {l}"; }
            }
Check("em toda largura sobra o minimo da pagina", sane, bad);

// Conteudo mais alto que a area rolavel: a pessoa nao alcanca o que ficou embaixo (o trilho do celular ja parou de rolar assim).
static string Stale(Visual root) => string.Join("; ", root.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible)
    .Select(v => (v, child: v.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault()?.Child))
    .Where(t => t.child is not null && t.child.DesiredSize.Height > t.v.Extent.Height + 1 && t.v.VerticalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled)
    .Select(t => $"{t.v.Name}/{t.v.TemplatedParent?.GetType().Name} pede {t.child!.DesiredSize.Height:0}, rola {t.v.Extent.Height:0}"));

// ---- 2. Telas
var sav = (SAV5BW)BlankSaveFile.Get(GameVersion.B, "DEMO");
PK5 Make(ushort species, byte level)
{
    var pk = new PK5 { Species = species, PID = 0x1234567u + species, CurrentLevel = level, OriginalTrainerName = "DEMO", ID32 = sav.ID32, Version = GameVersion.B, Language = 2, Ball = 4, MetLevel = 5, Move1 = 33 };
    pk.Nickname = SpeciesName.GetSpeciesNameGeneration(species, 2, 5); pk.RefreshAbility(0); pk.HealPP(); pk.RefreshChecksum(); return pk;
}
ushort[] species = [133, 25, 175, 447, 42, 113, 1, 4, 7, 129];
for (int i = 0; i < species.Length; i++) sav.SetBoxSlotAtIndex(Make(species[i], 20), i);
for (int i = 0; i < 5; i++) sav.SetPartySlotAtIndex(Make(species[i], 20), i);
var file = Path.Combine(dir, "Black.sav");
File.WriteAllBytes(file, sav.Write().ToArray());

var vm = new MainViewModel { AskLegalizeOnClick = false };
vm.Settings.InterfaceMode = 0; vm.Settings.EditorWidth = 0; vm.Settings.EditorCollapsed = false;
var win = new MainWindow { DataContext = vm, Width = 1440, Height = 900 }; win.Show(); Pump();
Wait(vm.OpenAsync(file)); Pump();
vm.CurrentPage = vm.Boxes; Pump();
void Size(double w, double h) { win.Width = w; win.Height = h; Pump(); Pump(); }
T Named<T>(Visual root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
bool Shown(Visual root, string name) => root.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);
SlotViewModel Slot(int i) => vm.Boxes.Slots[i];

// O topo do menu cresce ao abrir o save (cartao e busca) e a grade precisa acompanhar
var top = Named<ScrollViewer>(win, "SideTop"); var search = Named<TextBox>(win, "SearchBox");
Check("abrir o save mostra o cartao e a busca no menu", top.Bounds.Height >= top.Extent.Height - 1 && search.TranslatePoint(new Point(0, search.Bounds.Height), top) is { } foot && foot.Y <= top.Bounds.Height + 1, $"visor {top.Bounds.Height:0} x conteudo {top.Extent.Height:0}");
Check("1440: menu inteiro, sem trilho", vm.ShowSidebar && !vm.IsRail && !Shown(win, "Rail"));
Wait(vm.SelectSlotAsync(Slot(1))); Pump();
Check("1440: editor completo ao lado", vm.ShowFullEditor && !vm.ShowSummary);
vm.Editor!.Nickname = "Teste"; Pump();
Check("edicao pendente", vm.Editor.IsModified);
var editor = vm.Editor;
// O mesmo estado atravessa todos os arranjos.
foreach (var (w, h) in new[] { (1024.0, 600.0), (900, 700), (892, 412), (700, 500), (1440, 900) })
{
    Size(w, h);
    Check($"{w}x{h}: mesma edicao, caixa e pagina", ReferenceEquals(vm.Editor, editor) && editor.IsModified && editor.Nickname == "Teste" && vm.CurrentPage == vm.Boxes && Slot(1).IsSelected);
    Check($"{w}x{h}: resumo ou editor, nunca os dois", vm.ShowFullEditor != vm.ShowSummary);
    Check($"{w}x{h}: todo conteudo que rola tem a altura inteira", Stale(win) is "", Stale(win));
}
// Abrir o save ja no tamanho do celular: o trilho precisa rolar ate a ultima pagina
{
    var cell = new MainViewModel { AskLegalizeOnClick = false };
    var tiny = new MainWindow { DataContext = cell, Width = 892, Height = 412 }; tiny.Show(); Pump();
    Wait(cell.OpenAsync(file)); Pump();
    var rail = Named<Border>(tiny, "Rail").GetVisualDescendants().OfType<ScrollViewer>().First(); rail.Offset = new Vector(0, 10000); Pump();
    var last = Named<Border>(tiny, "Rail").GetVisualDescendants().OfType<ListBoxItem>().Last();
    Check("celular: o trilho rola ate a ultima pagina", cell.IsRail && last.TranslatePoint(new Point(0, last.Bounds.Height), rail) is { } low && low.Y <= rail.Bounds.Height + 1, $"visor {rail.Bounds.Height:0}, rola {rail.Extent.Height:0}, {Stale(tiny)}");
    tiny.DataContext = null; tiny.Close(); Pump();
}
// Voltar e Esc: do mais de cima para baixo.
Size(900, 700);
Check("900: resumo com Editar", vm.ShowSummary && vm.Summary is { } s0 && s0.Actions.Any(a => a.IsPrimary));
vm.ExpandEditorCommand.Execute(null); Pump();
Check("Editar expande", vm.IsEditorExpanded && vm.ShowFullEditor);
vm.ToggleMenuCommand.Execute(null); Pump();
Check("menu abre por cima", vm.IsMenuOpen && vm.ShowSidebar);
vm.Back(); Pump(); Check("1o Voltar fecha o menu", !vm.IsMenuOpen && vm.IsEditorExpanded);
vm.Back(); Pump(); Check("2o Voltar volta ao resumo sem descartar", !vm.IsEditorExpanded && vm.Editor is { IsModified: true });
vm.Back(); Pump(); Check("3o Voltar pergunta antes de descartar", vm.Dialog is not null);
vm.Dialog!.Complete(false); Pump();
Check("Continuar editando preserva", vm.Editor is { IsModified: true, Nickname: "Teste" });
vm.DiscardEditCommand.Execute(null); Pump();
if (vm.Dialog is { } ask) { ask.Complete(true); Pump(); }
Check("Descartar volta ao que esta no slot", vm.Editor is { IsModified: false } e0 && e0.Nickname != "Teste");
// Esc de verdade
vm.ToggleMenuCommand.Execute(null); Pump();
win.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
Check("Esc fecha o menu primeiro", !vm.IsMenuOpen && vm.HasEditor);
// Recolher e largura do editor
Size(1440, 900);
var grid = Named<ItemsControl>(win, "BoxSlots").Bounds;
vm.ToggleEditorCommand.Execute(null); Pump();
Check("recolher o editor da espaco a caixa", vm.IsEditorCollapsed && !vm.ShowFullEditor && vm.ShowEditorStrip && Named<ItemsControl>(win, "BoxSlots").Bounds.Width > grid.Width + 100);
vm.ToggleEditorCommand.Execute(null); Pump(); Pump();
Check("restaurar o editor devolve a grade", Near(Named<ItemsControl>(win, "BoxSlots").Bounds, grid), $"{Named<ItemsControl>(win, "BoxSlots").Bounds} x {grid}");
vm.SetEditorWidth(5000); Pump();
Check("largura do editor tem limite", vm.Layout.EditorWidth <= AdaptiveLayout.MaxEditor && Named<ItemsControl>(win, "BoxSlots").Bounds.Width >= 400);
vm.ResetEditorWidthCommand.Execute(null); Pump(); Pump();
Check("restaurar a largura", vm.Settings.EditorWidth == 0 && Near(Named<ItemsControl>(win, "BoxSlots").Bounds, grid));
for (int i = 0; i < 3; i++) { Size(1920, 1080); vm.ToggleEditorCommand.Execute(null); Size(1000, 640); vm.ToggleEditorCommand.Execute(null); vm.ToggleEditorCommand.Execute(null); Size(1180, 620); vm.ToggleEditorCommand.Execute(null); }
vm.IsEditorCollapsed = false; Size(1440, 900);
Check("abrir, fechar e redimensionar em sequencia nao deforma os slots", Near(Named<ItemsControl>(win, "BoxSlots").Bounds, grid), $"{Named<ItemsControl>(win, "BoxSlots").Bounds} x {grid}");
bool Near(Rect a, Rect b) => Math.Abs(a.Width - b.Width) < 1.5 && Math.Abs(a.Height - b.Height) < 1.5;
// Filtros da caixa: so mudam a enfase
var order = vm.Boxes.Slots.ToArray();
vm.BoxFilter.Type = vm.BoxFilter.Types.First(t => t.Value == (int)MoveType.Electric); Pump();
Check("filtro por tipo apaga os outros sem mover", vm.Boxes.Slots.SequenceEqual(order) && !Slot(1).IsDimmed && Slot(0).IsDimmed);
Check("filtro conta os que combinam", vm.BoxFilter.ActiveCount == 1 && vm.BoxFilter.Summary.Contains('1'));
vm.BoxFilter.ClearCommand.Execute(null); Pump();
Check("limpar filtros", vm.Boxes.Slots.All(s => !s.IsDimmed) && !vm.BoxFilter.IsActive);
Check("tipos do jogo (Gen 5 sem Fairy)", vm.BoxFilter.Types.All(t => t.Value != (int)MoveType.Fairy) && vm.BoxFilter.Types.Count > 10);
// Visao geral
vm.Boxes.RefreshOverviewCommand.Execute(null);
Check("visao geral lista as caixas", vm.Boxes.Overview.Count == sav.BoxCount && vm.Boxes.Overview[0] is { IsCurrent: true, Filled: 10 });
vm.Boxes.Overview[3].GoCommand.Execute(null); Pump();
Check("visao geral salta para a caixa", vm.Boxes.CurrentBox == 3);
vm.Boxes.CurrentBox = 0; Pump();
// Modo compacto e por toque, pela preferencia
vm.InterfaceModeIndex = 1; Pump(); Check("preferencia Compacta", vm.IsRail && !vm.IsTouchLayout);
vm.InterfaceModeIndex = 2; Pump(); Check("preferencia Por toque", vm.IsTouchLayout && vm.IsTouchUI);
vm.InterfaceModeIndex = 0; Pump(); Check("de volta a automatica", !vm.IsTouchLayout && !vm.IsTouchUI && !vm.IsRail);
// Navegacao igual nos dois menus
Check("trilho e menu tem as mesmas paginas", vm.RailPages.Skip(1).SequenceEqual(vm.Pages));
Check("botoes so de icone tem nome acessivel", Unnamed(win).Count == 0, string.Join(", ", Unnamed(win).Take(12)));
// Pokedex: filtros avancados com a conta dos ligados e Limpar filtros
vm.CurrentPage = vm.Pokedex; Pump(); Wait(vm.Pokedex.RefreshAsync());
for (var end = DateTime.UtcNow.AddSeconds(20); vm.Pokedex.VisibleCards.Count == 0 && DateTime.UtcNow < end;) Pump();
int dexCount = vm.Pokedex.VisibleCards.Count;
vm.Pokedex.TypeIndex = 3; vm.Pokedex.GenerationFilter = 1; vm.Pokedex.Search = "a"; Pump();
Check("Pokedex: conta os filtros avancados", vm.Pokedex is { AdvancedFilterCount: 2, HasFilters: true } && vm.Pokedex.AdvancedFilterText.Contains('2') && vm.Pokedex.VisibleCards.Count < dexCount);
vm.Pokedex.Search = "zzzz"; Pump(); Check("Pokedex: filtro sem resultado", vm.Pokedex.VisibleCards.Count == 0);
vm.Pokedex.ClearFiltersCommand.Execute(null); Pump(); Check("Pokedex: Limpar filtros devolve a lista", !vm.Pokedex.HasFilters && vm.Pokedex.VisibleCards.Count == dexCount, $"{vm.Pokedex.VisibleCards.Count} x {dexCount}");

// Teclado: Tab percorre controles visiveis sem prender o foco; Shift+Tab volta; Enter escolhe o slot; Esc fecha.
if (vm.Dialog is null)
{
    Size(1440, 900); vm.CurrentPage = vm.Boxes; Pump(); Pump();
    var fm = TopLevel.GetTopLevel(win)!.FocusManager!;
    void Tab(bool back = false) { win.KeyPressQwerty(PhysicalKey.Tab, back ? RawInputModifiers.Shift : RawInputModifiers.None); win.KeyReleaseQwerty(PhysicalKey.Tab, back ? RawInputModifiers.Shift : RawInputModifiers.None); Pump(); }
    var visited = new List<Control>(); var hidden = new List<string>();
    for (int i = 0; i < 160; i++)
    {
        Tab();
        if (fm.GetFocusedElement() is not Control c) continue;
        if (!visited.Contains(c)) visited.Add(c);
        if (!c.IsEffectivelyVisible || c.Bounds.Width <= 0) hidden.Add(Label(c));
    }
    Check("Tab percorre a pagina sem prender", visited.Count > 40, $"{visited.Count} controles");
    Check("Tab so para em controles visiveis", hidden.Count == 0, string.Join(", ", hidden.Distinct().Take(6)));
    Check("Tab chega aos slots, ao editor e ao Salvar", visited.Any(c => c.DataContext is SlotViewModel) && visited.Any(c => c.GetVisualAncestors().OfType<PokemonEditorView>().Any())
        && visited.Any(c => c.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Contains("Salvar"))), string.Join(", ", visited.Select(Label).Take(12)));
    Tab(); var here = fm.GetFocusedElement(); Tab(); Tab(true); Check("Shift+Tab volta ao anterior", ReferenceEquals(fm.GetFocusedElement(), here));
    var target = win.GetVisualDescendants().OfType<Button>().First(b => b.DataContext is SlotViewModel { IsEmpty: false, IsParty: false, IsSelected: false } && b.IsEffectivelyVisible);
    target.Focus(NavigationMethod.Tab); Pump();
    Check("foco visivel no slot", target.Classes.Contains(":focus-visible"));
    win.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); win.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
    for (int i = 0; i < 40; i++) { Pump(); if (target.DataContext is SlotViewModel { IsSelected: true }) break; System.Threading.Thread.Sleep(10); }
    Check("Enter escolhe o slot com foco", target.DataContext is SlotViewModel { IsSelected: true });
}
else Check("teclado: sem dialogo aberto", false, vm.Dialog.Title);

win.Close();

// ---- 3. Celular
App.ShowShortcuts = false;
vm.IsTouchUI = true;
var shell = new MobileShell(vm);
var phone = new Window { Width = 892, Height = 412, Content = shell }; phone.Show(); Pump(); Pump();
Check("celular: arranjo proprio", vm.IsPhone && vm.ShowPhoneBar && !vm.ShowActionBar && !vm.ShowTabsBar);
vm.CurrentPage = vm.Boxes; Pump(); Pump();
Check("celular: 30 slots inteiros na tela", phone.GetVisualDescendants().OfType<Button>().Count(b => b.DataContext is SlotViewModel { IsParty: false } && b.IsEffectivelyVisible && Inside(b)) == 30);
bool Inside(Control c) => c.TranslatePoint(default, phone) is { } p && c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), phone) is { } q && p.X >= -1 && p.Y >= -1 && q.X <= phone.Width + 1 && q.Y <= phone.Height + 1;
var small = new SortedDictionary<string, int>();
foreach (var page in new PageViewModel[] { vm.Home }.Concat(vm.Pages))
{
    vm.CurrentPage = page; Pump(); Pump();
    Check($"celular: {page.Title} cabe na largura", shell.View.Bounds.Width <= 893 && Overflow(phone).Count == 0, string.Join(", ", Overflow(phone).Take(4)));
    var list = Small(phone); small[page.Title] = list.Count;
    if (list.Count > 0) Console.WriteLine($"   {page.Title}: {list.Count} alvo(s) < 48: {string.Join(", ", list.Distinct().Take(8))}");
    var names = Unnamed(phone); Check($"celular: nomes acessiveis em {page.Title}", names.Count == 0, string.Join(", ", names.Take(8)));
}
Check("alvos de toque em todas as páginas", small.Count >= 10 && small.Values.All(n => n == 0), string.Join(", ", small.Where(s => s.Value > 0).Select(s => $"{s.Key}: {s.Value}")));
// Exceção: os slots das grades densas (30 na tela de uma vez). Não chegam a 48 em 360 de altura, mas nunca ficam menores que isto.
foreach (var (w, h, min) in new[] { (892.0, 412.0, 40.0), (800.0, 360.0, 32.0) })
{
    phone.Width = w; phone.Height = h; vm.CurrentPage = vm.Boxes; Pump(); Pump();
    var tiles = phone.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is SlotViewModel { IsParty: false } && b.IsEffectivelyVisible).ToList();
    Check($"{w}x{h}: slots compactos com pelo menos {min} de altura e 48 de largura", tiles.Count == 30 && tiles.All(b => b.Bounds.Height + b.Margin.Top + b.Margin.Bottom >= min && b.Bounds.Width >= 48), $"{tiles.Min(b => b.Bounds.Width):0}x{tiles.Min(b => b.Bounds.Height):0}");
}
// Ao abrir, sem rolar: o conteúdo da página já aparece
bool Seen(Control c, Control? area = null) => c.IsEffectivelyVisible && c.Bounds.Height > 0 && c.TranslatePoint(default, phone) is { } p && p.Y >= 47 && p.Y + c.Bounds.Height <= (area is null ? phone.Height : area.TranslatePoint(new Point(0, area.Bounds.Height), phone)!.Value.Y) + 1;
void Until(Func<bool> done) { for (int i = 0; i < 800 && !done(); i++) { Pump(); System.Threading.Thread.Sleep(10); } Pump(); Pump(); }
foreach (var (w, h) in new[] { (892.0, 412.0), (800.0, 360.0) })
{
    phone.Width = w; phone.Height = h;
    vm.CurrentPage = vm.Pokedex; Until(() => !vm.Pokedex.IsBusy && vm.Pokedex.VisibleCards.Count > 0);
    int cards = phone.GetVisualDescendants().OfType<Button>().Count(b => b.DataContext is DexCardViewModel && Seen(b));
    Check($"{w}x{h}: Pokédex abre com espécies à vista", cards >= 7, $"{cards}");
    vm.CurrentPage = vm.Search; Wait(vm.Search.RefreshAsync()); Until(() => !vm.Search.IsBusy);
    int rows = phone.GetVisualDescendants().OfType<Button>().Count(b => b.DataContext is DbResultViewModel && b.Classes.Contains("searchRow") && Seen(b));
    Check($"{w}x{h}: Pesquisa abre com resultados à vista", rows >= 2, $"{rows}");
    vm.CurrentPage = vm.Pages.First(p => p is GamePageViewModel); Pump(); Pump();
    int flags = phone.GetVisualDescendants().OfType<CheckBox>().Count(c => c.Classes.Contains("bare") && Seen(c));
    Check($"{w}x{h}: Jogo abre com a lista à vista", flags >= 3, $"{flags}");
    vm.CurrentPage = vm.Boxes; Pump(); Wait(vm.SelectSlotAsync(Slot(2))); vm.Editor!.IsAdvanced = false; vm.IsEditorExpanded = true; Pump(); Pump();
    var basic = phone.GetVisualDescendants().OfType<PokemonEditorView>().First(v => v.IsEffectivelyVisible); var scroll = basic.FindAncestorOfType<ScrollViewer>()!;
    int fields = basic.GetVisualDescendants().OfType<TextBox>().Count(t => Seen(t, scroll));
    Check($"{w}x{h}: editor básico abre com campo editável à vista", scroll.Offset.Y == 0 && fields >= 1, $"{fields}");
    var smallEditor = Small(phone); Check($"{w}x{h}: alvos de toque no editor", smallEditor.Count == 0, string.Join(", ", smallEditor.Take(8)));
    var more = basic.FindControl<ToggleButton>("HeroMore")!; more.IsChecked = true; Pump();
    Check($"{w}x{h}: Ficha abre a bola, os tipos e o Showdown", basic.GetVisualDescendants().OfType<Button>().Count(b => b.IsEffectivelyVisible && (b.Classes.Contains("cardBall") || b.Content is string t && t.Contains("Showdown"))) >= 2); more.IsChecked = false;
    vm.IsEditorExpanded = false; Pump();
}
phone.Width = 892; phone.Height = 412; Pump(); Pump();
// Activity recriada: outra vista, o mesmo estado
vm.CurrentPage = vm.Boxes; Pump();
Wait(vm.SelectSlotAsync(Slot(2))); vm.Editor!.Nickname = "Girou"; vm.ExpandEditorCommand.Execute(null); Pump();
phone.Content = null; Pump();
shell = new MobileShell(vm); phone.Content = shell; Pump(); Pump();
Check("vista recriada: edicao, pagina e slot continuam", vm.Editor is { Nickname: "Girou", IsModified: true } && vm.CurrentPage == vm.Boxes && vm.IsEditorExpanded && Slot(2).IsSelected);
Check("vista recriada mostra o editor", phone.GetVisualDescendants().OfType<PokemonEditorView>().Any(v => v.IsEffectivelyVisible));
vm.Back(); Pump(); Check("celular: Voltar fecha o editor primeiro", !vm.IsEditorExpanded && vm.HasEditor);
phone.Width = 800; phone.Height = 360; Pump(); Pump();
Check("800x360: caixa inteira", phone.GetVisualDescendants().OfType<Button>().Count(b => b.DataContext is SlotViewModel { IsParty: false } && b.IsEffectivelyVisible && Inside(b)) == 30);
phone.Close();

// ---- 4. Menus com continuação, filtros que quebram e botões que não cobrem textos (LayoutChecks.cs)
{
    LayoutChecks.Run(file, dir, Check, Pump, done => { var end = DateTime.UtcNow.AddSeconds(15); while (!done() && DateTime.UtcNow < end) { Pump(); System.Threading.Thread.Sleep(5); } });
}

// ---- 5. Contraste (WCAG), com o valor exato, sem arredondar (ContrastChecks.cs)
{
    var (count, weak, worst) = ContrastChecks.Resources(Pump); foreach (var w in weak.Take(40)) Console.WriteLine("   contraste: " + w);
    Check($"textos com 4,5:1 e marcas com 3:1 em todos os temas, destaques e cores de jogo ({count} pares, pior texto {worst:0.000})", weak.Count == 0, $"{weak.Count} abaixo");
    (count, weak) = ContrastChecks.Controls(Pump); foreach (var w in weak.Take(40)) Console.WriteLine("   contraste: " + w);
    Check($"controles normais, com o ponteiro em cima, apertados e selecionados ({count} medidas)", weak.Count == 0, $"{weak.Count} abaixo");
}
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
return fails == 0 ? 0 : 1;

// Controles acionaveis, sem as pecas internas de outros controles.
static IEnumerable<Control> Targets(Visual root) => root.GetVisualDescendants().OfType<Control>()
    .Where(c => c is Button or ToggleButton or TextBox or ComboBox or CheckBox or NumericUpDown or TabItem or ListBoxItem && c.IsEffectivelyVisible && c.IsEffectivelyEnabled
        && (c.TemplatedParent is null || c.TemplatedParent is ContentPresenter) && c.Bounds.Width > 0);
static string Label(Control c) => $"{c.GetType().Name}:{c.Name ?? (c as ContentControl)?.Content as string ?? AutomationProperties.GetName(c) ?? "?"}";
static List<string> Small(Visual root) => [.. Targets(root).Where(c => c.DataContext is not SlotViewModel).Select(c =>
{
    var a = c.TranslatePoint(default, root); var b = c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), root);
    return (c, w: b!.Value.X - a!.Value.X, h: b.Value.Y - a.Value.Y);
}).Where(t => t.w < 47 || t.h < 47).Select(t => $"{Label(t.c)} {t.w:0}x{t.h:0}")];
static List<string> Overflow(Visual root) => [.. Targets(root).Where(c => !c.GetVisualAncestors().OfType<ScrollViewer>().Any()
    && c.TranslatePoint(new Point(c.Bounds.Width, 0), root) is { } p && p.X > root.Bounds.Width + 1).Select(Label)];
// Botao cujo conteudo e so simbolo ou imagem precisa de nome ou dica.
static List<string> Unnamed(Visual root) => [.. Targets(root).OfType<Button>().Where(b => string.IsNullOrEmpty(AutomationProperties.GetName(b)) && ToolTip.GetTip(b) is not string
    && !(b.Content is string s && s.Any(char.IsLetter)) && !b.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Any(char.IsLetter) || t.Inlines is { Count: > 0 })).Select(Label)];
