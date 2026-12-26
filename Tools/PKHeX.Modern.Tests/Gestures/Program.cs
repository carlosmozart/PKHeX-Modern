using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Controls;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

// Gestos de toque (0.5.0): deslizar entre caixas e puxar para reler os saves. O headless nao gera toque, entao o
// teste confere a classificacao do movimento e a acao de cada area com a tela de verdade (celular e desktop).
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var work = args[0]; int fails = 0;
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");
void Check(string n, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {n} {extra}"); if (!ok) fails++; }
void Pump() { for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }

var fast = TimeSpan.FromMilliseconds(200);
Check("esquerda = próxima", BoxSwipe.Classify(new Vector(-120, 10), fast) == 1);
Check("direita = anterior", BoxSwipe.Classify(new Vector(120, -15), fast) == -1);
Check("curto não troca", BoxSwipe.Classify(new Vector(-40, 0), fast) == 0);
Check("lento (segurar) não troca", BoxSwipe.Classify(new Vector(-150, 0), TimeSpan.FromMilliseconds(700)) == 0);
Check("diagonal/vertical (rolar) não troca", BoxSwipe.Classify(new Vector(-90, 80), fast) == 0);

var sav = BlankSaveFile.Get(GameVersion.B); sav.OT = "DEMO";
sav.SetBoxSlotAtIndex(new PK5 { Species = 504, Version = GameVersion.B, CurrentLevel = 10, OriginalTrainerName = "DEMO" }, 0, 0);
var path = Path.Combine(work, "Black.sav"); File.WriteAllBytes(path, sav.Write().ToArray());
var library = Path.Combine(work, "lib"); Directory.CreateDirectory(library); File.Copy(path, Path.Combine(library, "Black.sav"));
var vm = new MainViewModel(new AppSettings { CheckForUpdates = false, SavesFolder = library }); vm.Open(path); vm.CurrentPage = vm.Boxes;

void SwipeChecks(string where, TopLevel top)
{
    top.UpdateLayout(); Pump();
    var slot = top.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == vm.Boxes.Slots[5]);
    var area = BoxSwipe.AreaAt(slot);
    Check($"{where}: slot fica numa área de deslizar", area is not null);
    vm.Boxes.CurrentBox = 0; Pump();
    Check($"{where}: deslizar para a esquerda vai para a caixa 2", area is not null && BoxSwipe.Swipe(area, 1) && vm.Boxes.CurrentBox == 1);
    Check($"{where}: deslizar para a direita volta", area is not null && BoxSwipe.Swipe(area, -1) && vm.Boxes.CurrentBox == 0);
    var sidebarItem = top.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault();
    Check($"{where}: fora da caixa (barra lateral) não desliza", sidebarItem is null || BoxSwipe.AreaAt(sidebarItem) is null);
}

var desktop = new MainWindow { DataContext = vm, Width = 1440, Height = 950 }; desktop.Show(); Pump();
SwipeChecks("desktop", desktop);
// Bank: o painel do save aberto troca a caixa do save; o do bank troca a do bank
vm.CurrentPage = vm.Pages.OfType<BankPageViewModel>().First(); desktop.UpdateLayout(); Pump();
var saveSlot = desktop.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext == vm.Boxes.Slots[5]);
vm.Boxes.CurrentBox = 0; Pump();
var saveArea = saveSlot is null ? null : BoxSwipe.AreaAt(saveSlot);
Check("Bank: painel do save troca a caixa do save", saveArea is not null && BoxSwipe.Swipe(saveArea, 1) && vm.Boxes.CurrentBox == 1);
var bankAreas = desktop.GetVisualDescendants().OfType<Control>().Where(c => c.Classes.Contains("boxSwipe") && c.IsEffectivelyVisible).ToList();
Check("Bank: painéis do bank e do save são áreas separadas", bankAreas.Count >= 2, $"({bankAreas.Count})");
vm.Boxes.CurrentBox = 0; vm.CurrentPage = vm.Boxes; desktop.Close();

App.ShowShortcuts = false; vm.IsTouchUI = true;
var phone = new Window { Width = 892, Height = 412, Content = new MobileShell(vm) }; phone.Show(); Pump();
SwipeChecks("celular", phone);

// Puxar para reler: a lista do Save Manager fica dentro de um RefreshContainer que relê a pasta
vm.CurrentPage = vm.SaveManager; phone.UpdateLayout(); Pump();
var refresh = phone.GetVisualDescendants().OfType<RefreshContainer>().FirstOrDefault(r => r.IsEffectivelyVisible);
Check("Save Manager tem puxar para reler", refresh is not null);
File.Copy(path, Path.Combine(library, "Black2.sav"));
refresh?.RequestRefresh();
var sw = Stopwatch.StartNew();
while (sw.ElapsedMilliseconds < 10000 && !vm.SaveManager.Entries.Any(e => e.Path.EndsWith("Black2.sav"))) { Pump(); System.Threading.Thread.Sleep(10); }
Check("puxar relê a pasta (save novo aparece)", vm.SaveManager.Entries.Any(e => e.Path.EndsWith("Black2.sav")));
// Toque de verdade: um reconhecedor so decide entre arrastar, trocar de caixa, rolar e marcar.
// O laco de verdade: sem ele, os temporizadores (segurar, animacao do deslize) nao disparam.
void Spin(int ms) { using (var stop = new System.Threading.CancellationTokenSource(ms)) Dispatcher.UIThread.MainLoop(stop.Token); Pump(); }
Window top = phone;
Point At(SlotViewModel s) { top.UpdateLayout(); var b = top.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == s && b.IsEffectivelyVisible); return b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), top)!.Value; }
void Stroke(Point from, Point to, int steps, int stepMs, Action? during = null, bool release = true)
{
    var f = top.TouchBegin(from);
    for (int i = 1; i <= steps; i++) { top.TouchMove(f, from + (to - from) * ((double)i / steps)); Spin(stepMs); }
    during?.Invoke();
    if (release) { top.TouchEnd(f, to); Spin(260); }
}
TranslateTransform? Shift() => top.GetVisualDescendants().OfType<ItemsControl>().First(c => c.Classes.Contains("swipeContent") && c.IsEffectivelyVisible).RenderTransform as TranslateTransform;
BoxPeek Peek() => top.GetVisualDescendants().OfType<BoxPeek>().Single();
var full = vm.ActiveTab!.Sav;
for (int i = 0; i < 30; i++) if (i != 8) full.SetBoxSlotAtIndex(new PK5 { Species = (ushort)(504 + i % 20), Version = GameVersion.B, CurrentLevel = 10, OriginalTrainerName = "DEMO" }, 0, i);
vm.CurrentPage = vm.Boxes; vm.Boxes.CurrentBox = 1; vm.Boxes.CurrentBox = 0; Spin(60);
int changes = 0; vm.Boxes.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Boxes.CurrentBox)) changes++; };
double seen = 0; bool peeked = false;
Stroke(At(vm.Boxes.Slots[4]), At(vm.Boxes.Slots[1]), 8, 8, () => { seen = Shift()?.X ?? 0; peeked = Peek().IsVisible && Peek().Offset > 0; });
Check("deslize: a grade acompanha o dedo com a caixa seguinte ao lado", seen < -100 && peeked, $"({seen:0})");
Check("deslize: trocou uma vez so e nada ficou preso", vm.Boxes.CurrentBox == 1 && changes == 1 && Shift() is null && !Peek().IsVisible, $"(caixa {vm.Boxes.CurrentBox}, {changes} trocas)");
changes = 0; Stroke(At(vm.Boxes.Slots[1]), At(vm.Boxes.Slots[4]), 8, 8);
Check("deslize para a direita volta", vm.Boxes.CurrentBox == 0 && changes == 1);
changes = 0; Stroke(At(vm.Boxes.Slots[1]), At(vm.Boxes.Slots[1]) + new Vector(45, 0), 6, 8);
Check("deslize curto volta ao lugar", vm.Boxes.CurrentBox == 0 && changes == 0 && Shift() is null && vm.Editor is null);
Stroke(At(vm.Boxes.Slots[1]), At(vm.Boxes.Slots[4]), 8, 8, () => seen = Shift()?.X ?? 0);
Check("na primeira caixa, a grade so cede um pouco", vm.Boxes.CurrentBox == 0 && changes == 0 && seen is > 5 and < 120 && !vm.HasEditor, $"({seen:0})");
Stroke(At(vm.Boxes.Slots[2]), At(vm.Boxes.Slots[26]), 10, 8);
Check("movimento vertical nao troca, marca nem abre", vm.Boxes.CurrentBox == 0 && !vm.TouchSelectionMode && vm.MarkedCount == 0 && !vm.HasEditor);
// Perder a captura, trocar de pagina e abrir uma janela no meio
Stroke(At(vm.Boxes.Slots[4]), At(vm.Boxes.Slots[1]), 6, 8, () => { vm.CurrentPage = vm.Pages.OfType<TrainerPageViewModel>().First(); Pump(); }); vm.CurrentPage = vm.Boxes; Pump();
Check("trocar de pagina no meio do deslize larga o gesto", vm.Boxes.CurrentBox == 0 && changes == 0 && !Peek().IsVisible && Shift() is null);
// Selecao continua
vm.TouchSelectionMode = true;
Stroke(At(vm.Boxes.Slots[0]), At(vm.Boxes.Slots[5]), 2, 8); // rapido: dois eventos para seis slots
Check("passar o dedo rapido marca todos, sem pular", vm.Boxes.Slots.Take(6).All(s => s.IsMarked) && vm.MarkedCount == 6, $"({vm.MarkedCount})");
Stroke(At(vm.Boxes.Slots[0]), At(vm.Boxes.Slots[2]), 6, 8, () => { });
Check("comecar num marcado desmarca o trajeto", vm.MarkedCount == 3 && !vm.Boxes.Slots[1].IsMarked && vm.Boxes.Slots[3].IsMarked, $"({vm.MarkedCount})");
{
    vm.ClearMarks(); var a = At(vm.Boxes.Slots[12]); var b = At(vm.Boxes.Slots[14]); var f = top.TouchBegin(a);
    foreach (var p in new[] { b, a, b, a }) for (int i = 1; i <= 4; i++) { top.TouchMove(f, a + (p - a) * (i / 4.0)); Spin(4); }
    top.TouchEnd(f, a); Spin(40);
    Check("passar de novo pelo mesmo slot nao inverte", vm.MarkedCount == 3 && vm.Boxes.Slots.Skip(12).Take(3).All(s => s.IsMarked), $"({vm.MarkedCount})");
}
vm.ClearMarks(); Stroke(At(vm.Boxes.Slots[6]), At(vm.Boxes.Slots[11]), 5, 8);
Check("slot vazio no caminho e ignorado", vm.MarkedCount == 5 && !vm.Boxes.Slots[8].IsMarked && vm.Boxes.CurrentBox == 0, $"({vm.MarkedCount})");
Check("soltar o dedo nao executa nada", vm.Dialog is null && vm.Boxes.FilledCount == 29 && !vm.HasEditor);
vm.TouchSelectionMode = false; Check("sair da selecao limpa", vm.MarkedCount == 0);
// Animacoes desligadas: troca, sem mover a grade
PKHeX.Modern.Theme.Motion.Enabled = false;
Stroke(At(vm.Boxes.Slots[4]), At(vm.Boxes.Slots[1]), 8, 8, () => seen = Shift()?.X ?? 0);
Check("sem animacoes: troca de caixa sem mover a grade", seen == 0 && vm.Boxes.CurrentBox == 1); PKHeX.Modern.Theme.Motion.Enabled = true;
vm.Boxes.CurrentBox = 0;
phone.Close();
// Tablet no Bank: duas grades independentes que rolam
var tablet = new Window { Width = 1280, Height = 800, Content = new MobileShell(vm) }; top = tablet; tablet.Show(); vm.CurrentPage = vm.Bank; Spin(80);
var scroller = tablet.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == vm.Boxes.Slots[0] && b.IsEffectivelyVisible).FindAncestorOfType<ScrollViewer>()!;
bool scrolls = scroller.Extent.Height > scroller.Viewport.Height + 5;
Stroke(At(vm.Boxes.Slots[7]), At(vm.Boxes.Slots[7]) - new Vector(0, 80), 12, 70); // devagar: mais que o tempo de segurar
Check("Bank no tablet: rolar devagar rola, sem marcar nem arrastar", (!scrolls || scroller.Offset.Y > 0) && vm.MarkedCount == 0 && !vm.TouchSelectionMode && !vm.DragPreview.IsVisible, $"(rola: {scrolls}, {scroller.Offset.Y:0})");
scroller.Offset = default; Spin(300); int bankBox = vm.Bank.BoxIndex;
Stroke(At(vm.Boxes.Slots[4]), At(vm.Boxes.Slots[1]), 8, 8);
Check("Bank no tablet: deslizar no save troca so a caixa do save", vm.Boxes.CurrentBox == 1 && vm.Bank.BoxIndex == bankBox);
tablet.Close();
Console.WriteLine(fails == 0 ? "TUDO OK" : $"FALHAS: {fails}");
return fails == 0 ? 0 : 1;
