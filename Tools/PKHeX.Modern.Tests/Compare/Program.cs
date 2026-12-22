using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

// Comparar dois Pokemon: o servico (campos, tipos, atributos calculados), dois marcados (save + Bank), o ⚖ do editor
// (guardar, comparar, soltar) e o da consulta do Bank. Save e Bank sinteticos; capturas em pt e en na pasta de trabalho.
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont().With(PKHeX.Modern.Theme.FontFallbacks.Options(android: false)).SetupWithoutStarting();
int fails = 0;
void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {name} {extra}"); if (!ok) fails++; }
void Pump(int n = 12) { for (int i = 0; i < n; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
MainViewModel? main = null;
// Responde "nao" as perguntas do app (ex.: legalizar ao clicar num Pokemon ilegal) para nao travar.
void Wait(Task task)
{
    var sw = Stopwatch.StartNew();
    while (!task.IsCompleted && sw.ElapsedMilliseconds < 20000) { main?.Dialog?.Complete(false); Pump(1); System.Threading.Thread.Sleep(5); }
    if (!task.IsCompleted) throw new TimeoutException("operação não terminou");
    task.GetAwaiter().GetResult(); Pump();
}
var work = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "pkhex-compare-" + Guid.NewGuid()); Directory.CreateDirectory(work);
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");

PK5 Mon(Species species, int level, Nature nature, int ivAtk)
{
    var pk = new PK5 { Species = (ushort)species, Version = GameVersion.B, CurrentLevel = (byte)level, Nature = nature, OriginalTrainerName = "DEMO", TID16 = 12345, SID16 = 54321,
        IV_HP = 31, IV_ATK = ivAtk, IV_DEF = 31, IV_SPA = 31, IV_SPD = 31, IV_SPE = 31, Move1 = 85, Ball = 4, Language = 2 };
    pk.ClearNickname(); pk.RefreshChecksum();
    return pk;
}
var a = Mon(Species.Pikachu, 50, Nature.Modest, 0);
var b = Mon(Species.Pikachu, 50, Nature.Jolly, 31);

// Servico
var rows = PokemonCompare.Rows(a, b);
string[] differs = [.. rows.Where(r => r.Differs).Select(r => r.Field)];
Check("campos diferentes: natureza, IVs e atributos", differs.Contains("Natureza") && differs.Contains("IVs") && differs.Contains("Atributos") && !differs.Contains("Espécie/forma") && !differs.Contains("Golpes"),
    string.Join(", ", differs));
Check("tipos logo depois da espécie e atributos antes dos IVs",
    rows.ToList().FindIndex(r => r.Field == "Tipos") == rows.ToList().FindIndex(r => r.Field == "Espécie/forma") + 1
    && rows.ToList().FindIndex(r => r.Field == "Atributos") == rows.ToList().FindIndex(r => r.Field == "IVs") - 1);
Check("atributos calculados no nível 50", rows.First(r => r.Field == "Atributos").Left.Split(" / ").Length == 6 && rows.First(r => r.Field == "Tipos").Left == "Electric",
    rows.First(r => r.Field == "Atributos").Left + " x " + rows.First(r => r.Field == "Atributos").Right);
Check("iguais: nenhuma diferença", PokemonCompare.Rows(a, a.Clone()).All(r => !r.Differs));

// Save aberto (Black) com dois Pokemon na caixa 1 e um no Bank
var sav = BlankSaveFile.Get(GameVersion.B); sav.OT = "DEMO";
sav.SetBoxSlotAtIndex(a, 0, 0); sav.SetBoxSlotAtIndex(b, 0, 1);
var path = Path.Combine(work, "Black.sav"); File.WriteAllBytes(path, sav.Write().ToArray());
var bankBox = BankStorage.GetBoxes(BankStorage.GetBanks()[0])[0];
var inBank = Mon(Species.Snivy, 12, Nature.Timid, 20); BankStorage.WriteSlot(bankBox, 0, inBank);
var vm = new MainViewModel(new AppSettings { CheckForUpdates = false }); main = vm;
var win = new MainWindow { DataContext = vm, Width = 1440, Height = 950 }; win.Show();
vm.Open(path); vm.CurrentPage = vm.Boxes; Pump();

// Dois marcados
vm.ToggleMark(vm.Boxes.Slots[0], false);
Check("um marcado: sem Comparar", !vm.CanCompareMarks);
vm.ToggleMark(vm.Boxes.Slots[1], false);
Check("dois marcados: Comparar aparece", vm.CanCompareMarks);
vm.CompareMarkedCommand.Execute(null); Pump();
Check("compara os dois marcados", vm.Compare is { } c1 && c1.Left.Pkm.Nature == Nature.Modest && c1.Right.Pkm.Nature == Nature.Jolly && c1.DifferenceCount == differs.Length,
    vm.Compare?.Summary ?? "");
var cmp = vm.Compare!;
cmp.OnlyDifferences = true;
Check("Só as diferenças", cmp.Rows.Count == differs.Length && cmp.Rows.All(r => r.Differs));
Pump(20); win.CaptureRenderedFrame()?.Save(Path.Combine(work, "compare-pt.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
cmp.SwapCommand.Execute(null);
Check("trocar lados", cmp.Left.Pkm.Nature == Nature.Jolly && cmp.Rows.First(r => r.Row.Field == "Natureza").Left.Contains("Jolly"));
cmp.CloseCommand.Execute(null);
Check("fechar", !vm.HasCompare);
vm.ToggleMark(vm.Boxes.Slots[0], false); vm.ToggleMark(vm.Boxes.Slots[1], false);

// ⚖ do editor: guarda, compara com outro, solta clicando no mesmo
Wait(vm.SelectSlotAsync(vm.Boxes.Slots[0]));
var editor = vm.Editor!;
Check("editor com ⚖ e nada guardado", editor.CanCompare && !editor.HasComparePin);
editor.CompareCommand.Execute(null);
Check("primeiro ⚖ guarda", editor.HasComparePin && vm.ComparePinLabel!.StartsWith("Pikachu") && !vm.HasCompare, vm.ComparePinLabel ?? "");
Wait(vm.SelectSlotAsync(vm.Boxes.Slots[1]));
Check("o outro editor mostra o guardado", vm.Editor!.HasComparePin && vm.Editor.ComparePinText.Contains("Pikachu"));
Pump(20); win.CaptureRenderedFrame()?.Save(Path.Combine(work, "editor-pin.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
vm.Editor.CompareCommand.Execute(null);
Check("segundo ⚖ compara o guardado com o aberto", vm.Compare is { } c2 && c2.Left.Pkm.Nature == Nature.Modest && c2.Right.Pkm.Nature == Nature.Jolly);
vm.CloseCompare();

// Bank: o ⚖ da consulta compara com o guardado
vm.CurrentPage = vm.Bank; Pump();
Wait(vm.SelectSlotAsync(vm.Bank.Slots[0]));
Check("consulta do Bank com ⚖", vm.Bank.Details is { CanCompare: true } d && d.CompareTip.Contains("Pikachu"));
vm.Bank.Details!.CompareCommand!.Execute(null);
Check("Bank x guardado", vm.Compare is { } c3 && c3.Left.Pkm.Species == (ushort)Species.Pikachu && c3.Right.Pkm.Species == (ushort)Species.Snivy
    && c3.Rows.First(r => r.Row.Field == "Espécie/forma").Differs);
vm.CloseCompare();

// Soltar: ⚖ no mesmo Pokemon guardado
vm.CurrentPage = vm.Boxes; Pump();
Wait(vm.SelectSlotAsync(vm.Boxes.Slots[0]));
vm.Editor!.CompareCommand.Execute(null);
Check("⚖ no próprio guardado solta", vm.ComparePinLabel is null && !vm.Editor.HasComparePin && !vm.HasCompare);
vm.Editor.CompareCommand.Execute(null); vm.Editor.ClearComparePinCommand.Execute(null);
Check("✕ solta", vm.ComparePinLabel is null);

// Em ingles: campos e resumo traduzidos
Check("carrega en", Loc.Load(Loc.English));
vm.ToggleMark(vm.Boxes.Slots[0], false); vm.ToggleMark(vm.Boxes.Slots[1], false);
vm.CompareMarked(); Pump(20);
Check("em inglês", vm.Compare!.Summary.Contains("fields differ") && vm.Compare.Rows.Any(r => r.Field == "Nature") && vm.Compare.Rows.Any(r => r.Field == "Stats"),
    vm.Compare.Summary + " | " + string.Join(", ", vm.Compare.Rows.Take(6).Select(r => r.Field)));
Check("Shiny Sim/Não traduzido", Loc.T("Sim") == "Yes" && Loc.T("Não") == "No");
win.CaptureRenderedFrame()?.Save(Path.Combine(work, "compare-en.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
Loc.Load(Loc.Portuguese);
App.ShowShortcuts = false;
var phone = new Avalonia.Controls.Window { Width = 892, Height = 412, Content = new MobileShell(vm) }; phone.Show(); Pump(20);
phone.CaptureRenderedFrame()?.Save(Path.Combine(work, "compare-mobile.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); phone.Close();

Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
return fails == 0 ? 0 : 1;
