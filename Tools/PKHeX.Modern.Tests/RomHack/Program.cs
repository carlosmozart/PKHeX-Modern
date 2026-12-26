// Aviso de ROM modificada: aparece quando o save tem especies ou golpes de fora do jogo, e nunca nos saves originais.
using System; using System.IO; using System.Linq; using Avalonia; using Avalonia.Controls; using Avalonia.Headless; using Avalonia.Threading;
using PKHeX.Core; using PKHeX.Modern; using PKHeX.Modern.Services; using PKHeX.Modern.ViewModels; using PKHeX.Modern.Views;
using Color = Avalonia.Media.Color;
using Detector = PKHeX.Modern.Services.RomHack;
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var work = Path.GetFullPath(args[0]); int fails = 0;
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups"); App.ShowShortcuts = false;
void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name} {(ok ? "" : extra)}"); if (!ok) fails++; }
void Pump(int n = 6) { for (int i = 0; i < n; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); System.Threading.Thread.Sleep(5); } }

// 1) Saves originais: nenhum alarme falso
foreach (var file in Directory.GetFiles(work, "*.sav").Order())
{
    var original = CoreAdapter.LoadSave(file)!;
    Check($"{Path.GetFileName(file)} ({original.Version}): sem aviso", Detector.Detect(original) is null, string.Join("; ", Detector.Detect(original)?.Lines ?? []));
}

// 2) O mesmo FireRed com uma especie e um golpe que o jogo nao tem
string Make(string name, Action<SaveFile> change)
{
    var sav = CoreAdapter.LoadSave(Path.Combine(work, "fr.sav"))!; CoreAdapter.Activate(sav); change(sav);
    var path = Path.Combine(work, name); File.WriteAllBytes(path, sav.Write().ToArray()); return path;
}
PK3 Mk(ushort species) => new() { Species = species, Version = GameVersion.FR, CurrentLevel = 20, OriginalTrainerName = "DEMO", PID = 77 };
var hack = Make("hack.srm", sav => { var pk = Mk(1); pk.SpeciesInternal = 700; pk.RefreshChecksum(); sav.SetBoxSlotAtIndex(pk, 0, 0, SlotWrite.Exact); });
var moves = Make("golpes.srm", sav => { var pk = Mk(25); pk.Move1 = 400; pk.RefreshChecksum(); sav.SetBoxSlotAtIndex(pk, 0, 0, SlotWrite.Exact); });
// Dados corrompidos: estraga o checksum direto nos bytes da caixa (gravar pelo Core refaria o checksum).
var broken = CoreAdapter.LoadSave(hack)!;

((SAV3)broken).Storage[((SAV3)broken).GetBoxSlotOffset(0, 0) + 0x1C] ^= 0xFF;
Check("especie desconhecida: detecta", Detector.Detect(CoreAdapter.LoadSave(hack)!) is { UnknownSpecies: 1, UnknownMoves: 0 });
Check("golpe desconhecido: detecta", Detector.Detect(CoreAdapter.LoadSave(moves)!) is { UnknownSpecies: 0, UnknownMoves: 1 });
Check("dados corrompidos nao contam", !broken.GetBoxSlotAtIndex(0, 0).ChecksumValid && Detector.Detect(broken) is null);

// 3) Aviso no app
var settings = new AppSettings { CheckForUpdates = false }; var vm = new MainViewModel(settings) { IsTouchUI = true };
var phone = new Window { Width = 892, Height = 412, Content = new MobileShell(vm) }; phone.Show();
vm.Open(Path.Combine(work, "fr.sav")); Pump();
Check("save original abre sem pergunta", !vm.HasDialog && vm.Home.Status.All(s => s.Value != "ROM modificada"));
vm.Open(hack); Pump();
Check("save modificado mostra o aviso", vm.Dialog is { Title: "Este save parece ser de uma ROM modificada" } d && d.Details.Count == 1);
phone.CaptureRenderedFrame()?.Save(Path.Combine(work, "romhack-aviso.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
vm.Dialog?.Complete(true); Pump();
phone.CaptureRenderedFrame()?.Save(Path.Combine(work, "romhack-inicio.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
var item = vm.Home.Status.FirstOrDefault(s => s.Value == "ROM modificada");
Check("o Inicio mostra e reabre o aviso", item is { IsWarning: true, HasCommand: true });
item?.Command?.Execute(null); Pump(); Check("o cartao abre o mesmo aviso", vm.HasDialog); vm.Dialog?.Complete(true); Pump();
vm.LegalMode = true; vm.CurrentPage = vm.Boxes; vm.Boxes.CurrentBox = 0; Pump();
var illegal = vm.Boxes.Slots.Concat(vm.Party.Slots).FirstOrDefault(s => s.IsLegalBad);
if (illegal is null) { var bad = Mk(150); vm.ActiveTab!.Sav.SetBoxSlotAtIndex(bad, 0, 5); vm.Boxes.Reload(); illegal = vm.Boxes.Slots[5]; }
var select = vm.SelectSlotAsync(illegal); Pump(20);
Check("tocar num ilegal nao oferece Legalizar", select.IsCompleted && !vm.HasDialog && vm.Editor is not null, vm.Dialog?.Title ?? "");
vm.Dialog?.Complete(false);
var again = new MainViewModel(settings); again.Open(hack); Pump();
Check("o aviso aparece uma vez por arquivo", !again.HasDialog && again.Home.Status.Any(s => s.Value == "ROM modificada"));
var golpes = new MainViewModel(settings); golpes.Open(moves); Pump();
Check("outro arquivo avisa de novo", golpes.HasDialog);

// 4) Cor de destaque: nenhum pincel fica com o azul padrao do Avalonia nem com a cor anterior (roxo: B maior que G)
var purple = PKHeX.Modern.Theme.AccentTheme.Find("purple");
PKHeX.Modern.Theme.AccentTheme.Apply(PKHeX.Modern.Theme.AccentTheme.Default); PKHeX.Modern.Theme.AccentTheme.Apply(purple); // trocar a cor com o app aberto
Color[] blues = [Color.Parse("#0078D7"), Color.Parse("#269FFF"), Color.Parse("#00589E")];
string[] hover = ["AccentButtonBackground", "ToggleButtonBackgroundChecked", "CheckBoxCheckBackgroundFillChecked", "RadioButtonOuterEllipseCheckedFill", "SliderThumbBackground", "ToggleSwitchFillOn", "SplitButtonBackgroundChecked"];
var left = new System.Collections.Generic.List<string>();
foreach (var variant in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
    foreach (var key in hover.SelectMany(k => new[] { k, k + "PointerOver", k + "Pressed" }).Where(k => k != "ToggleButtonBackgroundCheckedPressed")) // esse e cinza no Fluent
        if (Application.Current!.TryGetResource(key, variant, out var v) && v is Avalonia.Media.ISolidColorBrush b && (blues.Contains(b.Color) || b.Color.G >= b.Color.B)) left.Add($"{variant}:{key}");
Check("a cor de destaque vale com o ponteiro em cima e ao apertar", left.Count == 0, string.Join(", ", left));
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
return fails == 0 ? 0 : 1;
