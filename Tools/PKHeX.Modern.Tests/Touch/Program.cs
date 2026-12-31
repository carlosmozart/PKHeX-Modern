using System.Collections.Generic;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Controls;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var work = args[0]; int fails = 0;
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");
void Check(string n, bool ok, string detail = "") { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {n}{(ok ? "" : " | " + detail)}"); if (!ok) fails++; }
void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
void Wait(Func<bool> done) { var sw = Stopwatch.StartNew(); while (!done() && sw.ElapsedMilliseconds < 10000) { Pump(); System.Threading.Thread.Sleep(10); } Check("operação terminou", done()); Pump(); }
var sav = BlankSaveFile.Get(GameVersion.B); sav.OT = "DEMO";
for (int i = 0; i < 3; i++) sav.SetBoxSlotAtIndex(new PK5 { Species = (ushort)(504+i), Version = GameVersion.B, CurrentLevel = 10, OriginalTrainerName = "DEMO" }, 0, i);
var path = Path.Combine(work, "Black.sav"); File.WriteAllBytes(path, sav.Write().ToArray());
var vm = new MainViewModel(new AppSettings { CheckForUpdates = false }); vm.Open(path); vm.LegalMode = false; vm.CurrentPage = vm.Boxes;
var desktop = new MainWindow { DataContext = vm, Width = 1440, Height = 950 }; desktop.Show(); Pump();
Check("desktop mantém tooltips e templates", desktop.GetVisualDescendants().OfType<Button>().Any(b => b.Content is string && ToolTip.GetTip(b) is string && b.ContentTemplate is null));
Check("desktop sem barra de toque", !vm.ShowTouchToolbar);
var ctrlSlot = desktop.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == vm.Boxes.Slots[0]);
var point = ctrlSlot.TranslatePoint(new Point(ctrlSlot.Bounds.Width / 2, ctrlSlot.Bounds.Height / 2), desktop)!.Value;
desktop.MouseDown(point, MouseButton.Left, RawInputModifiers.Control); desktop.MouseUp(point, MouseButton.Left, RawInputModifiers.Control); Pump();
Check("Ctrl+clique marca sem editor", vm.MarkedCount == 1 && vm.Editor is null); vm.ClearMarks(); desktop.Close();

App.ShowShortcuts = false; vm.IsTouchUI = true;
var shell = new MobileShell(vm); var phone = new Window { Width = 892, Height = 412, Content = shell }; phone.Show(); Pump();
void Tap(SlotViewModel slot, bool hold = false, bool scroll = false)
{
    phone.UpdateLayout(); Pump();
    var b = phone.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == slot);
    var p = b.TranslatePoint(new Point(b.Bounds.Width/2, 12), phone)!.Value;
    phone.MouseDown(p, MouseButton.Left);
    if (hold) { using var stop = new System.Threading.CancellationTokenSource(650); Dispatcher.UIThread.MainLoop(stop.Token); }
    if (scroll) phone.MouseMove(p + new Vector(0, 35));
    phone.MouseUp(scroll ? p + new Vector(0, 35) : p, MouseButton.Left); Pump();
}
Check("cabeçalho do celular no lugar da barra de toque", vm.ShowPhoneBar && !vm.ShowTouchToolbar);
vm.TouchSelectionMode = true;
for (int i = 0; i < 3; i++) Tap(vm.Boxes.Slots[i]);
Check("três slots por toque", vm.MarkedCount == 3 && vm.Boxes.Slots.Take(3).All(s => s.IsMarked));
phone.UpdateLayout(); Pump(); phone.CaptureRenderedFrame()?.Save(Path.Combine(work, "touch-selection.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
vm.SelectionBoxIndex = 1; vm.TouchDropIndex = 1; vm.MoveTouchSelectionCommand.Execute(null);
Wait(() => vm.Boxes.Slots.Count(s => !s.IsEmpty) == 3);
Check("ação de grupo recebeu os três", vm.Boxes.CurrentBox == 1 && vm.Boxes.Slots.Count(s => !s.IsEmpty) == 3 && vm.ActiveTab!.Sav.GetBoxSlotAtIndex(0,0).Species != 0);
vm.TouchSelectionMode = false; Check("sair limpa marcas", vm.MarkedCount == 0);
Tap(vm.Boxes.Slots[0], hold: true); Check("toque longo liga e marca", vm.TouchSelectionMode && vm.MarkedCount == 1);
vm.TouchSelectionMode = false; Tap(vm.Boxes.Slots[0], scroll: true);
Check("rolagem não marca nem abre editor", vm.MarkedCount == 0 && vm.Editor is null);
vm.CurrentPage = vm.Bank; Pump(); vm.TouchDropIndex = 1;
vm.CurrentPage = vm.Boxes; vm.TouchSelectionMode = true; for (int i = 0; i < 3; i++) Tap(vm.Boxes.Slots[i]);
vm.BankTouchSelectionCommand.Execute(null); Wait(() => vm.Bank.Slots.Count(s => !s.IsEmpty) == 3);
vm.CurrentPage = vm.Bank; Pump(); vm.ClearMarks(); for (int i = 0; i < 3; i++) Tap(vm.Bank.Slots[i]);
Check("seleção no Bank", vm.MarkedCount == 3); vm.TouchSelectionMode = false; Check("sair do Bank limpa marcas", !vm.HasMarks);

var prefs = shell.View.FindControl<Button>("PrefsButton")!; prefs.Flyout!.ShowAt(prefs); Pump();
var flyoutContent = ((Flyout)prefs.Flyout).Content as Control;
Check("descrições disponíveis sem hover", flyoutContent!.GetVisualDescendants().OfType<TouchHint>().Any());
phone.UpdateLayout(); for (int i=0;i<8;i++) Pump(); phone.CaptureRenderedFrame()?.Save(Path.Combine(work, "touch-preferences.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); prefs.Flyout.Hide();
vm.CurrentPage = vm.Boxes; Pump(); phone.UpdateLayout(); Pump();
var toggle = phone.GetVisualDescendants().OfType<Button>().First(t => t.IsEffectivelyVisible && t.Content as string == "Selecionar");
var tp = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), phone)!.Value;
phone.MouseDown(tp, MouseButton.Left);
using (var stop = new System.Threading.CancellationTokenSource(650)) Dispatcher.UIThread.MainLoop(stop.Token);
phone.MouseUp(tp, MouseButton.Left); Pump();
Check("toque longo num botão mostra a descrição sem executar", TouchHelp.LastDescription?.Contains("passe o dedo") == true && !vm.TouchSelectionMode);
phone.MouseDown(tp, MouseButton.Left); phone.MouseUp(tp, MouseButton.Left); Pump(); // o primeiro toque fecha a explicação
phone.MouseDown(tp, MouseButton.Left); phone.MouseUp(tp, MouseButton.Left); Pump();
Check("toque curto continua executando", vm.TouchSelectionMode); vm.TouchSelectionMode = false;
Check("botões sem ⓘ automático", !phone.GetVisualDescendants().OfType<Button>().Any(x => x is not TouchHint && x.ContentTemplate is not null && x.GetVisualDescendants().OfType<TouchHint>().Any()));
// Segurar e arrastar um slot: a seleção ligada pelo próprio toque longo é desfeita (o próximo toque abre o editor).
phone.UpdateLayout(); Pump();
var held = phone.GetVisualDescendants().OfType<Button>().First(x => x.DataContext == vm.Boxes.Slots.First(s => !s.IsEmpty));
var hp = held.TranslatePoint(new Point(held.Bounds.Width / 2, 12), phone)!.Value;
phone.MouseDown(hp, MouseButton.Left);
using (var stop = new System.Threading.CancellationTokenSource(650)) Dispatcher.UIThread.MainLoop(stop.Token);
phone.MouseMove(hp + new Vector(40, 0)); Pump();
Check("segurar e arrastar não deixa a seleção ligada", !vm.TouchSelectionMode && vm.MarkedCount == 0);
phone.MouseUp(hp + new Vector(40, 0), MouseButton.Left); Pump();
Check("listas com inércia e barra visível", phone.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsVisible).All(s => ScrollViewer.GetIsScrollInertiaEnabled(s) && !s.AllowAutoHide));

// Espécie e item pela lista, tocando ou clicando no nome: no Avalonia 12, o foco voltava ao campo e a escolha se perdia.
foreach (var finger in new[] { true, false })
{
    var pickSav = BlankSaveFile.Get(GameVersion.B); pickSav.OT = "DEMO";
    pickSav.SetBoxSlotAtIndex(new PK5 { Species = 1, Version = GameVersion.B, CurrentLevel = 10, OriginalTrainerName = "DEMO", HeldItem = 1 }, 0, 0);
    var pickPath = Path.Combine(work, "Pick.sav"); File.WriteAllBytes(pickPath, pickSav.Write().ToArray());
    var pvm = new MainViewModel(new AppSettings { CheckForUpdates = false }) { IsTouchUI = finger };
    var win = new Window { Width = 892, Height = 412, Content = new MobileShell(pvm) }; win.Show();
    void Rest(int ms) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Pump(); System.Threading.Thread.Sleep(5); } }
    void Press(Control c) { var p = c.TranslatePoint(new Point(60, c.Bounds.Height / 2), win)!.Value; if (finger) { var f = win.TouchBegin(p); Rest(60); win.TouchEnd(f, p); } else { win.MouseDown(p, MouseButton.Left); Rest(60); win.MouseUp(p, MouseButton.Left); } Rest(250); }
    Pump(); pvm.Open(pickPath); pvm.LegalMode = false; pvm.CurrentPage = pvm.Boxes; Pump();
    // A pergunta "Pokémon ilegal" depende de uma busca em segundo plano (~450 ms na primeira vez): com espera fixa, abria depois e cobria os campos.
    _ = pvm.SelectSlotAsync(pvm.Boxes.Slots[0]); Wait(() => pvm.Dialog is not null); pvm.Dialog?.Complete(false); Rest(250); pvm.ExpandEditorCommand.Execute(null); Rest(250);
    var how = finger ? "toque" : "clique"; var editor = pvm.Editor!;
    var fields = win.GetVisualDescendants().OfType<PKHeX.Modern.Controls.FullListAutoComplete>().Where(b => b.IsEffectivelyVisible).ToList();
    foreach (var (typed, want) in new[] { ("pika", "Pikachu"), ("chu", "Raichu") })
    {
        // Espera o resultado, e não um tempo fixo: a busca roda em segundo plano e demora mais com o computador ocupado.
        Press(fields[0]); win.KeyTextInput(typed);
        ListBoxItem? Item() => win.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault(i => i.IsEffectivelyVisible && i.Bounds.Height > 0 && i.DataContext as string == want);
        var search = Stopwatch.StartNew(); double seenAt = double.NaN; while (search.ElapsedMilliseconds < 10000) { Pump(); System.Threading.Thread.Sleep(5); if (Item() is { } i && i.TranslatePoint(default, win) is { } p) { if (p.Y == seenAt) break; seenAt = p.Y; } }
        Check($"a busca por “{typed}” mostra {want} ({how})", Item() is not null, $"venceu o prazo de {search.ElapsedMilliseconds} ms; campo “{fields[0].Text}”, lista {(fields[0].IsDropDownOpen ? "aberta" : "fechada")}: {string.Join(", ", win.GetVisualDescendants().OfType<ListBoxItem>().Where(i => i.IsEffectivelyVisible).Select(i => i.DataContext).Take(8))}");
        if (Item() is not { } found) continue;
        Press(found);
        Check($"escolher {want} na lista ({how})", editor.SpeciesName == want && !fields[0].IsDropDownOpen, editor.SpeciesName);
    }
    Press(fields[0]);
    Check($"reabrir a lista mantém o nome escolhido ({how})", fields[0].Text == "Raichu" && fields[0].IsDropDownOpen, fields[0].Text ?? "");
    fields[0].IsDropDownOpen = false; Rest(100);
    var heldItem = editor.SelectedItem?.ToString(); fields[1].BringIntoView(); Rest(150); Press(fields[1]);
    Check($"abrir a lista de itens não tira o item segurado ({how})", heldItem is not null && editor.SelectedItem?.ToString() == heldItem && fields[1].IsDropDownOpen, editor.SelectedItem?.ToString() ?? "");
    win.Close();
}

// Arrastar com o dedo de verdade (TouchBegin/Move/End): segurar e mover entre a equipe e a caixa, nos dois sentidos.
var dragSav = BlankSaveFile.Get(GameVersion.B); dragSav.OT = "DEMO";
PK5 Demo(int species) => new() { Species = (ushort)species, Version = GameVersion.B, CurrentLevel = 10, OriginalTrainerName = "DEMO" };
for (int i = 0; i < 3; i++) { dragSav.SetPartySlotAtIndex(Demo(1 + i * 3), i); dragSav.SetBoxSlotAtIndex(Demo(504 + i), 0, i); }
var dragPath = Path.Combine(work, "Drag.sav"); File.WriteAllBytes(dragPath, dragSav.Write().ToArray());
// Tela nova: um balão de dica da parte anterior ficaria por cima dos slots.
phone.Close(); vm = new MainViewModel(new AppSettings { CheckForUpdates = false }) { IsTouchUI = true };
phone = new Window { Width = 892, Height = 412, Content = new MobileShell(vm) }; phone.Show(); Pump();
vm.Open(dragPath); vm.LegalMode = false; vm.CurrentPage = vm.Boxes; vm.Boxes.CurrentBox = 0;
void Spin(int ms) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Pump(); System.Threading.Thread.Sleep(5); } }
void Hold(int ms = 700) { using var stop = new System.Threading.CancellationTokenSource(ms); Dispatcher.UIThread.MainLoop(stop.Token); }
Point Center(Control c) { phone.UpdateLayout(); return c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), phone)!.Value; }
Point At(SlotViewModel slot) => Center(phone.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == slot && b.IsEffectivelyVisible));
int Species(SlotViewModel slot) => slot.Pkm?.Species ?? 0;
bool Finger(Func<SlotViewModel> from, Point to, bool hold = true, Func<bool>? during = null)
{
    var start = At(from()); var finger = phone.TouchBegin(start);
    if (hold) Hold();
    for (int i = 1; i <= 20; i++) { phone.TouchMove(finger, start + (to - start) * (i / 20.0)); Spin(8); }
    bool seen = during?.Invoke() ?? vm.DragPreview.IsVisible;
    phone.TouchEnd(finger, to); Spin(150);
    return seen;
}
Spin(200);
Check("equipe → caixa vazia: a prévia segue o dedo", Finger(() => vm.Party.Slots[2], At(vm.Boxes.Slots[4])));
Check("equipe → caixa vazia: moveu", Species(vm.Boxes.Slots[4]) == 7 && vm.ActiveTab!.Sav.PartyCount == 2 && !vm.DragPreview.IsVisible);
Finger(() => vm.Party.Slots[1], At(vm.Boxes.Slots[0]));
Check("equipe → caixa ocupada: trocou", Species(vm.Boxes.Slots[0]) == 4 && Species(vm.Party.Slots[1]) == 504);
Finger(() => vm.Boxes.Slots[1], At(vm.Party.Slots[2]));
Check("caixa → equipe: a rolagem não rouba o dedo", Species(vm.Party.Slots[2]) == 505 && vm.Boxes.Slots[1].IsEmpty && !vm.TouchSelectionMode && vm.MarkedCount == 0);
Finger(() => vm.Party.Slots[0], At(vm.Party.Slots[1]));
Check("equipe → equipe: trocou", Species(vm.Party.Slots[0]) == 504 && Species(vm.Party.Slots[1]) == 1);
Finger(() => vm.Boxes.Slots[2], At(vm.Boxes.Slots[5]));
Check("caixa → caixa: moveu", Species(vm.Boxes.Slots[5]) == 506 && vm.Boxes.Slots[2].IsEmpty);
Finger(() => vm.Party.Slots[0], new Point(5, 5));
Check("soltar fora de um slot não muda nada", Species(vm.Party.Slots[0]) == 504 && !vm.DragPreview.IsVisible && !vm.Party.Slots[0].IsDimmed);
var next = phone.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("boxArrow") && b.IsEffectivelyVisible && b.Content as string == "›");
{
    var start = At(vm.Party.Slots[0]); var arrowAt = Center(next); var finger = phone.TouchBegin(start); Hold();
    for (int i = 1; i <= 10; i++) { phone.TouchMove(finger, start + (arrowAt - start) * (i / 10.0)); Spin(8); }
    var before = vm.Boxes.CurrentBox; Hold(800); Check("parar na seta troca de caixa durante o arraste", before == 0 && vm.Boxes.CurrentBox == 1);
    var end = At(vm.Boxes.Slots[1]); phone.TouchMove(finger, end); Spin(20);
    phone.CaptureRenderedFrame()?.Save(Path.Combine(work, "touch-drag.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    phone.TouchEnd(finger, end); Spin(150);
    Check("e solta na outra caixa", vm.Boxes.CurrentBox == 1 && Species(vm.Boxes.Slots[1]) == 504 && vm.ActiveTab!.Sav.PartyCount == 2, $"caixa {vm.Boxes.CurrentBox}, slots {string.Join(",", vm.Boxes.Slots.Where(s => !s.IsEmpty).Select(s => $"{s.Slot}:{Species(s)}"))}, equipe {vm.ActiveTab!.Sav.PartyCount}, aviso {vm.HasNotice}, {vm.Status}");
}
vm.Boxes.CurrentBox = 0; Spin(100);
{
    // Aparelho lento: desenhar a caixa nova demora mais que a espera da seta. A próxima troca só conta depois de ela aparecer.
    var clock = Stopwatch.StartNew(); var drawn = new List<long>(); var waits = new List<long>();
    void Slow(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(vm.Boxes.CurrentBox)) return;
        if (drawn.Count > 0) waits.Add(clock.ElapsedMilliseconds - drawn[^1]);
        Dispatcher.UIThread.Post(() => { System.Threading.Thread.Sleep(700); drawn.Add(clock.ElapsedMilliseconds); }, DispatcherPriority.Render);
    }
    vm.Boxes.PropertyChanged += Slow;
    var start = At(vm.Party.Slots[0]); var arrowAt = Center(next); var finger = phone.TouchBegin(start); Hold();
    for (int i = 1; i <= 10; i++) { phone.TouchMove(finger, start + (arrowAt - start) * (i / 10.0)); Spin(8); }
    Hold(5000); vm.Boxes.PropertyChanged -= Slow;
    phone.TouchMove(finger, new Point(5, 5)); phone.TouchEnd(finger, new Point(5, 5)); Spin(150);
    Check("caixa lenta para desenhar: a seta espera ela aparecer antes de passar outra", waits.Count > 0 && waits.All(w => w >= 500), string.Join(", ", waits));
}
vm.Boxes.CurrentBox = 0; Spin(100);
{
    var scroll = phone.GetVisualDescendants().OfType<ScrollViewer>().First(x => x.Name == "GridScroll"); var at = At(vm.Boxes.Slots[0]);
    bool dragged = Finger(() => vm.Boxes.Slots[0], at - new Vector(0, 90), hold: false);
    Spin(300); Hold(); Check("mover para cima sem segurar não arrasta, não marca nem abre", !dragged && scroll.Offset.Y == 0 && vm.Editor is null && Species(vm.Boxes.Slots[0]) == 4 && !vm.TouchSelectionMode);
    scroll.Offset = default; Spin(50);
}
{
    var at = At(vm.Party.Slots[0]); var finger = phone.TouchBegin(at); Hold(); bool lit = vm.Party.Slots[0].IsDropTarget;
    phone.TouchEnd(finger, at); for (int i = 0; i < 40 && vm.Editor is null; i++) { vm.Dialog?.Complete(false); Spin(20); }
    Check("segurar na equipe destaca o slot, e soltar no lugar abre no editor", lit && !vm.Party.Slots[0].IsDropTarget && vm.Editor is not null);
}
phone.Close(); Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS"); return fails == 0 ? 0 : 1;
