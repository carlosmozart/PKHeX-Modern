using System;
using System.Collections.Generic;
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

// "Comparar" de um backup no Save Manager: o que so o save atual tem e o que so o backup tem. Saves sinteticos (Black, Red).
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont().With(PKHeX.Modern.Theme.FontFallbacks.Options(android: false)).SetupWithoutStarting();
int fails = 0;
void Pump(int n = 12) { for (int i = 0; i < n; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
// Espera processando a fila da tela: GetResult direto travaria (a continuacao do await volta para a fila do Avalonia)
void Wait(Task task) { for (int i = 0; i < 4000 && !task.IsCompleted; i++) { Pump(1); System.Threading.Thread.Sleep(5); } task.GetAwaiter().GetResult(); }
void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {name} {extra}"); if (!ok) fails++; }
var work = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "pkhex-backupcompare-" + Guid.NewGuid()); Directory.CreateDirectory(work);
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");
CoreAdapter.SetLanguage("en");

PK5 Make(Species species, uint pid, byte level, bool shiny = false)
{
    var pk = new PK5 { Species = (ushort)species, PID = pid, CurrentLevel = level, OriginalTrainerName = "TEST", TID16 = 12345, SID16 = 54321, Language = 2 };
    if (shiny) pk.SetShiny();
    pk.Heal(); pk.RefreshChecksum();
    return pk;
}

// Antes: Charizard na equipe e Pikachu na caixa, 1h de jogo, $1.000
var sav = BlankSaveFile.Get(GameVersion.B);
sav.SetPartySlotAtIndex(Make(Species.Charizard, 0x11111111, 40), 0);
sav.SetBoxSlotAtIndex(Make(Species.Pikachu, 0x22222222, 12), 0, 0);
sav.PlayedHours = 1; sav.Money = 1000;
var path = Path.Combine(work, "Black.sav");
File.WriteAllBytes(path, sav.Write().ToArray());
var backupPath = SaveBackup.BeforeOverwrite(path, "Teste");
Check("backup criado", backupPath is not null && File.Exists(backupPath));

// Depois: Charizard subiu de nivel, Pikachu saiu, Eevee shiny entrou, +2h de jogo, $9.000
var charizard = Make(Species.Charizard, 0x11111111, 55);
sav.SetPartySlotAtIndex(charizard, 0);
sav.SetBoxSlotAtIndex(sav.BlankPKM, 0, 0);
sav.SetBoxSlotAtIndex(Make(Species.Eevee, 0x33333333, 30, shiny: true), 0, 1);
sav.PlayedHours = 3; sav.Money = 9000;
File.WriteAllBytes(path, sav.Write().ToArray());

var old = CoreAdapter.LoadSave(backupPath!)!; var now = CoreAdapter.LoadSave(path)!;
var result = BackupCompare.Compare(old, now);
Console.WriteLine("  atual: " + string.Join(" | ", result.OnlyCurrent));
Console.WriteLine("  backup: " + string.Join(" | ", result.OnlyBackup));
Check("só no atual: horas, shiny novo, dinheiro e o Eevee", result.OnlyCurrent.Contains("+2h00 de jogo") && result.OnlyCurrent.Contains("★ Shiny novo: Eevee")
    && result.OnlyCurrent.Contains("+$8.000") | result.OnlyCurrent.Contains("+$8,000") && result.OnlyCurrent.Any(l => l == "Pokémon que o backup não tem: ★ Eevee Nv. 30"));
Check("só no backup: o Pikachu", result.OnlyBackup.Any(l => l == "Pokémon que só o backup tem: Pikachu Nv. 12"));
Check("lado do backup sem o espelho do outro (−$8.000, espécies novas)", result.OnlyBackup.Count == 1, string.Join(" | ", result.OnlyBackup));
Check("Charizard que subiu de nível não aparece como diferente", !result.OnlyCurrent.Concat(result.OnlyBackup).Any(l => l.Contains("Charizard")));
Check("save igual a ele mesmo: nenhuma diferença", BackupCompare.Compare(now, CoreAdapter.LoadSave(path)!).Same);

// Muitos Pokemon: no maximo 12 nomes e "e mais N"
var many = BlankSaveFile.Get(GameVersion.B);
for (int i = 0; i < 15; i++) many.SetBoxSlotAtIndex(Make(Species.Bulbasaur, 0x40000000u + (uint)i, 5), 0, i);
var lots = BackupCompare.Compare(BlankSaveFile.Get(GameVersion.B), many).OnlyCurrent.First(l => l.StartsWith("Pokémon que o backup"));
Check("lista longa: 12 nomes e “e mais 3”", lots.EndsWith(" e mais 3") && lots.Split(", ").Length == 12, lots);

// Gen 1: identidade pelo treinador e DVs, igual depois de evoluir
var pk1 = new PK1 { Species = (ushort)Species.Charmander, TID16 = 1, OriginalTrainerName = "RED", IV_ATK = 9, IV_DEF = 4, IV_SPE = 12, IV_SPA = 7 };
var evolved = (PK1)pk1.Clone(); evolved.Species = (ushort)Species.Charmeleon;
var other = (PK1)pk1.Clone(); other.IV_ATK = 3;
Check("Gen 1: a mesma identidade depois de evoluir; DVs diferentes, outro Pokémon",
    BackupCompare.Key(pk1) == BackupCompare.Key(evolved) && BackupCompare.Key(pk1) != BackupCompare.Key(other));

// Save Manager: botao Comparar abre a janela com as duas listas e segue para o Restaurar so se pedir
string? title = null, message = null; IReadOnlyList<string> lines = []; bool offered = false;
var vm = new SaveManagerViewModel(new AppSettings(), _ => { }, (_, _, _) => Task.FromResult(false))
{
    ShowComparison = (t, m, l, canRestore) => { title = t; message = m; lines = l; offered = canRestore; return Task.FromResult(false); },
};
var info = SaveBackup.List().First();
Wait(vm.CompareAsync(new BackupEntryViewModel(info, null)));
Check("janela do Comparar com as duas listas", title == "Comparar com o save atual" && lines.Contains("Só no save atual (perde ao restaurar):")
    && lines.Contains("Só no backup (volta ao restaurar):") && lines.Contains("• Pokémon que só o backup tem: Pikachu Nv. 12") && offered, string.Join(" | ", lines));
Check("restaurar não acontece sem pedir", CoreAdapter.LoadSave(path)!.Money == 9000);

// Na janela do app: cartao do backup com o Comparar e a janela com as listas (capturas para conferir)
var main = new MainViewModel(new AppSettings { CheckForUpdates = false, SavesFolder = work });
var win = new MainWindow { DataContext = main, Width = 1440, Height = 900 }; win.Show();
main.CurrentPage = main.SaveManager; main.SaveManager.OpenBackupsCommand.Execute(null);
for (int i = 0; i < 400 && main.SaveManager.IsLoading; i++) { Pump(); System.Threading.Thread.Sleep(5); }
Pump(20); win.CaptureRenderedFrame()?.Save(Path.Combine(work, "backups.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
var shown = main.SaveManager.CompareAsync(new BackupEntryViewModel(info, null));
for (int i = 0; i < 400 && main.Dialog is null; i++) { Pump(); System.Threading.Thread.Sleep(5); }
Pump(20); win.CaptureRenderedFrame()?.Save(Path.Combine(work, "compare.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
Check("janela do app aberta com o botão Restaurar", main.Dialog is { } dlg && dlg.ConfirmText.Contains("Restaurar"));
main.Dialog?.Complete(false); Wait(shown);
Check("Fechar não restaura", CoreAdapter.LoadSave(path)!.Money == 9000);

// O que mudou em cada backup, nos cartoes
main.SaveManager.BackToSavesCommand.Execute(null);
var many2 = Path.Combine(work, "outra"); Directory.CreateDirectory(many2); var twin = Path.Combine(many2, "Black.sav"); // mesmo nome, outra pasta e outro treinador
var rival = BlankSaveFile.Get(GameVersion.B); rival.OT = "RIVAL"; rival.PlayedHours = 50; File.WriteAllBytes(twin, rival.Write().ToArray()); SaveBackup.BeforeOverwrite(twin, "Teste");
SaveBackup.BeforeOverwrite(path, "Teste"); // 3h, Eevee shiny, $9.000
SaveBackup.BeforeOverwrite(path, "Teste"); // igual ao anterior
for (int i = 0; i < 6; i++) sav.SetBoxSlotAtIndex(Make(Species.Snivy, 0x50000000u + (uint)i, 5, shiny: true), 1, i);
sav.PlayedHours = 4; File.WriteAllBytes(path, sav.Write().ToArray()); SaveBackup.BeforeOverwrite(path, "Teste"); // 6 shinies de uma vez
File.WriteAllText(Path.Combine(work, "lixo.sav"), "nada"); SaveBackup.BeforeOverwrite(Path.Combine(work, "lixo.sav"), "Teste");
main.SaveManager.ShowBackups = true; Wait(main.SaveManager.RefreshBackupsAsync()); Wait(main.SaveManager.ChangesTask); Pump(20);
var cards = main.SaveManager.BackupGroups.SelectMany(g => g.Items).ToList();
var mine = cards.Where(c => c.Source == Path.GetFullPath(path)).OrderBy(c => c.Info.Created).ThenBy(c => c.Info.Path.Length).ThenBy(c => c.Info.Path).ToList();
foreach (var c in mine) Console.WriteLine($"  {c.When} {Path.GetFileName(c.Info.Path)}: {c.ChangeTitle} {c.ChangeText}");
Check("primeiro backup", mine.Count == 4 && mine[0].Change is { IsFirst: true } && mine[0].ChangeText == "" && mine[0].HasChange);
Check("mudancas desde o anterior", mine[1].ChangeTitle == "Novo desde o backup anterior:" && mine[1].ChangeText.StartsWith("+2h00 de jogo · ★ Shiny novo: Eevee"), mine[1].ChangeText);
Check("mesmo progresso", mine[2].ChangeTitle == "Mesmo progresso do backup anterior" && mine[2].ChangeText == "");
Check("muitas mudancas: iguais juntas, 4 e +N, com todas na dica", mine[3].ChangeText.Contains("Shiny novo: Snivy ×6") && mine[3].ChangeText.EndsWith(" · +1") && mine[3].ChangeTip!.Split('\n').Length == 5, mine[3].ChangeText + " | " + mine[3].ChangeTip);
Check("save de mesmo nome noutra pasta nao se mistura", cards.Single(c => c.Source == Path.GetFullPath(twin)).Change is { IsFirst: true });
Check("arquivo que nao e save fica sem resumo", !cards.Single(c => c.SaveName == "lixo.sav").HasChange);
win.CaptureRenderedFrame()?.Save(Path.Combine(work, "backups-mudancas.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
main.SaveManager.DeleteBackupCommand.Execute(mine[1]); for (int i = 0; i < 200 && main.Dialog is null; i++) { Pump(1); System.Threading.Thread.Sleep(5); }
main.Dialog?.Complete(true); for (int i = 0; i < 300 && File.Exists(mine[1].Info.Path); i++) { Pump(1); System.Threading.Thread.Sleep(5); }
for (int i = 0; i < 400 && main.SaveManager.IsLoading; i++) { Pump(1); System.Threading.Thread.Sleep(5); } Pump(20); Wait(main.SaveManager.ChangesTask); Pump(20);
Check("excluir um: o seguinte passa a comparar com o de antes", main.SaveManager.BackupGroups.SelectMany(g => g.Items).Single(c => c.Info.Path == mine[2].Info.Path).ChangeText.StartsWith("+2h00 de jogo"));

// Em ingles
Check("carrega en", Loc.Load(Loc.English) && Loc.IsTranslating);
var en = BackupCompare.Compare(old, now);
Check("em inglês: frases e nível traduzidos", en.OnlyCurrent.Contains("New shiny: Eevee") | en.OnlyCurrent.Contains("★ New shiny: Eevee")
    && en.OnlyCurrent.Any(l => l == "Pokémon the backup doesn't have: ★ Eevee Lv. 30") && en.OnlyBackup.Any(l => l == "Pokémon only the backup has: Pikachu Lv. 12"),
    string.Join(" | ", en.OnlyCurrent.Concat(en.OnlyBackup)));

Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
return fails == 0 ? 0 : 1;
