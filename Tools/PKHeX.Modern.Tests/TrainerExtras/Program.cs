using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

// Pagina Treinador: insignias (Gen 1 a 8), genero, moedas do Game Corner, BP e datas da Gen 4/5. Copias dos saves
// reais + BD/SP sintetico; grava, reabre e confere.
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
int fails = 0;
void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name} {extra}"); if (!ok) fails++; }
var work = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "pkhex-trainer-" + Guid.NewGuid()); Directory.CreateDirectory(work);
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");

var vm = new MainViewModel(new AppSettings { CheckForUpdates = false });
var win = new MainWindow { DataContext = vm, Width = 1440, Height = 900 }; win.Show();
void Pump(int k = 10) { for (int i = 0; i < k; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
void Shot(string name) { Pump(15); win.UpdateLayout(); Pump(5); win.CaptureRenderedFrame()?.Save(Path.Combine(work, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); }
SaveFile Reopen(string file)
{
    var output = Path.Combine(work, "out-" + file);
    Check($"[{file}] exportou", vm.Export(output));
    var sav = CoreAdapter.LoadSave(output)!;
    Check($"[{file}] checksums válidos depois de gravar", sav.ChecksumsValid, sav.ChecksumInfo);
    return sav;
}
var trainer = (TrainerPageViewModel)vm.Pages.First(p => p is TrainerPageViewModel);

var bd = (SAV8BS)BlankSaveFile.Get(GameVersion.BD); bd.OT = "Demo";
File.WriteAllBytes(Path.Combine(work, "bd.sav"), bd.Write().ToArray());

// arquivo, regioes esperadas, moedas?, BP?, datas?
var cases = new (string File, string[] Regions, bool Coins, bool BP, bool Dates)[]
{
    ("red.sav", ["Kanto"], true, false, false),
    ("cr.sav", ["Johto", "Kanto"], true, false, false),
    ("em.sav", ["Hoenn"], true, true, false),
    ("fr.sav", ["Kanto"], true, false, false),
    ("hg.sav", ["Johto", "Kanto"], true, true, true),
    ("bw.sav", ["Unova"], false, true, true),
    ("y.sav", ["Kalos"], false, true, false),
    ("or.sav", ["Hoenn"], false, true, false),
    ("moon.sav", [], false, true, false),
    ("sh.sav", ["Galar"], false, true, false),
    ("bd.sav", ["Sinnoh"], false, false, false),
};
foreach (var (file, regions, coins, bp, dates) in cases)
{
    if (!File.Exists(Path.Combine(work, file))) { Console.WriteLine($"     [{file}] sem o save: pulado"); continue; }
    vm.Open(Path.Combine(work, file)); Pump();
    vm.CurrentPage = trainer; Pump();
    Check($"[{file}] seções certas", trainer.BadgeGroups.Select(g => g.Region).SequenceEqual(regions) && trainer.HasCoins == coins && trainer.HasBP == bp && trainer.HasDates == dates,
        $"insígnias [{string.Join(", ", trainer.BadgeGroups.Select(g => g.Region))}] moedas {trainer.HasCoins} BP {trainer.HasBP} datas {trainer.HasDates}");
    foreach (var g in trainer.BadgeGroups) g.NoneCommand.Execute(null);
    if (trainer.BadgeGroups.Count > 0)
    {
        trainer.BadgeGroups[0].Badges[0].Has = true; // a primeira da primeira regiao
        trainer.BadgeGroups[^1].AllCommand.Execute(null); // todas da ultima
    }
    if (coins) trainer.Coins = 1234;
    if (bp) trainer.BP = 777;
    if (trainer.HasGender) trainer.GenderIndex = 1;
    var start = new DateTime(2010, 3, 14);
    if (dates) { trainer.AdventureStart = start; Console.WriteLine($"     [{file}] início na tela: {trainer.AdventureStart:g}"); }
    if (file == "hg.sav") Shot("trainer-hg");
    var saved = Reopen(file);
    var groups = TrainerExtras.GetBadges(saved);
    bool badgesOk = groups.Count == regions.Length && (groups.Count == 0 || (groups[^1].Names.Select((_, i) => groups[^1].Get(i)).All(x => x)
        && (groups.Count == 1 || (groups[0].Get(0) && Enumerable.Range(1, 7).All(i => !groups[0].Get(i))))));
    Check($"[{file}] insígnias gravadas", badgesOk);
    if (coins) Check($"[{file}] moedas gravadas", TrainerExtras.GetCoins(saved) == 1234, $"{TrainerExtras.GetCoins(saved)}");
    if (bp) Check($"[{file}] BP gravados", TrainerExtras.GetBP(saved) == 777, $"{TrainerExtras.GetBP(saved)}");
    if (TrainerExtras.HasGender(saved)) Check($"[{file}] gênero gravado", saved.Gender == 1);
    if (dates) Check($"[{file}] início da aventura gravado", TrainerExtras.GetDate(saved.SecondsToStart).Date == start, $"{TrainerExtras.GetDate(saved.SecondsToStart):d}");
}

// Crystal tem genero; Red nao.
vm.Open(Path.Combine(work, "red.sav")); Pump(); vm.CurrentPage = trainer; Pump();
Check("[Red] sem escolha de gênero", !trainer.HasGender);

// TID/SID como o jogo mostra (sinteticos, em memoria): Gen 7 em diante com 6 + 4 digitos, no editor e no Treinador
var sun = BlankSaveFile.Get(GameVersion.SN);
var pk7 = new PK7 { Species = (ushort)Species.Pikachu, CurrentLevel = 5, Version = GameVersion.SN, ID32 = 1234_567890 };
var ed7 = new PokemonEditorViewModel(pk7, "Teste", _ => { }, _ => { }, sav: sun);
Check("[editor Gen 7] TID de 6 dígitos e SID de 4", ed7.TID == 567890 && ed7.SID == 1234 && ed7.TIDFormat == "000000" && ed7.SIDFormat == "0000" && ed7.HasSID,
    $"TID {ed7.TID} SID {ed7.SID}");
ed7.TID = 1;
Check("[editor Gen 7] mudar o TID mantém o SID", ed7.TID == 1 && ed7.SID == 1234);
ed7.SID = 9999;
Check("[editor Gen 7] SID limitado a 4294", ed7.SID == 4294 && ed7.TID == 1, $"SID {ed7.SID}");
ed7.TID = 999999;
Check("[editor Gen 7] TID + SID não passam de 32 bits", ed7.TID == 967295 && ed7.SID == 4294 && ed7.TIDMax == 967295, $"TID {ed7.TID} SID {ed7.SID}");
var fromGen3 = new PK8 { Species = (ushort)Species.Pikachu, CurrentLevel = 5, Version = GameVersion.E, TID16 = 12345, SID16 = 54321 };
var ed3 = new PokemonEditorViewModel(fromGen3, "Teste", _ => { }, _ => { }, sav: BlankSaveFile.Get(GameVersion.SW));
Check("[editor] Pokémon da Gen 3 num save de Sword continua com 5 dígitos", ed3.TID == 12345 && ed3.SID == 54321 && ed3.TIDFormat == "00000" && ed3.TIDMax == 65535);
var ed2 = new PokemonEditorViewModel(new PK2 { Species = (ushort)Species.Pikachu, CurrentLevel = 5, TID16 = 777 }, "Teste", _ => { }, _ => { }, sav: BlankSaveFile.Get(GameVersion.C));
Check("[editor Gen 2] sem SID", ed2.TID == 777 && !ed2.HasSID);
trainer.Load(sun);
Check("[Treinador Gen 7] TID de 6 dígitos", trainer.TIDFormat == "000000" && trainer.SIDFormat == "0000" && trainer.TIDMax == 999999);
trainer.TID = 5_000_000;
Check("[Treinador Gen 7] TID limitado a 999999", trainer.TID == 999999 && sun.GetTrainerTID7() == 999999, $"{trainer.TID}");
trainer.Load(BlankSaveFile.Get(GameVersion.B));
Check("[Treinador Gen 5] TID e SID de 5 dígitos", trainer.TIDFormat == "00000" && trainer.TIDMax == 65535 && trainer.SIDMax == 65535);

Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
return fails == 0 ? 0 : 1;
