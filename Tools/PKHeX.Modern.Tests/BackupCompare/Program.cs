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
    EntityMatch.Match([pk1], [evolved]).Both == 1 && EntityMatch.Match([pk1], [other]).Both == 0);
foreach (var c in Cases.Pairs().Where(c => c.Both >= 0))
{
    var x = BackupCompare.Compare(c.A, c.B);
    Check($"{c.Name}", x.OnlyBackup.Any(l => l.StartsWith("Pokémon que só o backup tem")) == c.OnlyA > 0 && x.OnlyCurrent.Any(l => l.StartsWith("Pokémon que o backup não tem")) == c.OnlyB > 0, string.Join(" | ", x.OnlyBackup.Concat(x.OnlyCurrent)));
}
Check("espécie fora do catálogo e desconhecido, pelo nome", BackupCompare.Compare(Cases.Odd(), new SAV4HGSS()).OnlyBackup.Any(l => l.Contains("#2000")) && BackupCompare.Compare(Cases.Unknown(), new SAV3FRLG()).OnlyBackup.Any(l => l.Contains("Desconhecido")));

// Diferencas de todos os tamanhos, nos dois sentidos
var zero = SaveTimeline.Capture(new SAV5BW()) with { Money = 5000, Caught = 50, PlayMinutes = 600, Pokemon = 3, Species = [1, 2], Shinies = ["1:0000000100000001", "1:0000000100000001"], Badges = ["Unova: Trio"] };
string Delta(SaveSnapshot to) => string.Join(" | ", SaveDelta.Between(zero, to).Select(SaveDelta.Text));
foreach (var n in new[] { 1, 999, 1000 })
    Check($"dinheiro +{n} e -{n}", Delta(zero with { Money = 5000 + n }) == $"+${n:N0}" && Delta(zero with { Money = 5000 - n }) == $"−${n:N0}", Delta(zero with { Money = 5000 - n }));
Check("shiny repetido a menos", Delta(zero with { Shinies = ["1:0000000100000001"] }) == "★ Shiny a menos: Bulbasaur", Delta(zero with { Shinies = ["1:0000000100000001"] }));
Check("shiny que evoluiu não é outro shiny", Delta(zero with { Shinies = ["2:0000000100000001", "1:0000000100000001"] }) == "");
Check("Pokédex, tempo e insígnia a menos", Delta(zero with { Caught = 40, PlayMinutes = 540, Badges = [] }) == "−1h00 de jogo | Insígnia a menos: Trio | Pokédex −10 (40 capturados)", Delta(zero with { Caught = 40, PlayMinutes = 540, Badges = [] }));
Check("mesma contagem, outra espécie", Delta(zero with { Species = [1, 3] }) == "Espécies novas: Venusaur | Espécies a menos: Ivysaur", Delta(zero with { Species = [1, 3] }));
Check("indicador ilegível fica de fora", Delta(zero with { Money = 0, Gaps = SnapshotGaps.Money }) == "" && Delta(zero with { Pokemon = 0, Species = [], Shinies = [], Gaps = SnapshotGaps.Entities }) == "");
Check("a linha do tempo continua enxuta", SaveTimeline.Diff(zero, zero with { Money = 5999, Caught = 40 }).Changes.Count == 0);
var half = Cases.Many(40, 1); var partial = BackupCompare.Compare(BrokenSave.From(half, 35), half);
Check("backup lido pela metade não parece igual nem vazio", partial is { Same: false, IsConclusive: false, BackupRead: false, CurrentRead: true, OnlyCurrent.Count: 0, OnlyBackup.Count: 0 });
Check("backup ilegível contra save vazio não é “igual”", !BackupCompare.Compare(BrokenSave.From(half, 0), new SAV5BW()).Same);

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
Check("mudancas desde o anterior", mine[1].ChangeTitle == "Mudou desde o backup anterior:" && mine[1].ChangeText.StartsWith("+2h00 de jogo · ★ Shiny novo: Eevee"), mine[1].ChangeText);
Check("mesmo progresso", mine[2].ChangeTitle == "Nada mudou nos indicadores acompanhados" && mine[2].ChangeText == "");
Check("muitas mudancas: iguais juntas, 4 e +N, com todas na dica", mine[3].ChangeText.Contains("Shiny novo: Snivy ×6") && mine[3].ChangeText.EndsWith(" · +1") && mine[3].ChangeTip!.Split('\n').Length == 5, mine[3].ChangeText + " | " + mine[3].ChangeTip);
Check("save de mesmo nome noutra pasta nao se mistura", cards.Single(c => c.Source == Path.GetFullPath(twin)).Change is { IsFirst: true });
Check("arquivo que nao e save fica sem resumo", !cards.Single(c => c.SaveName == "lixo.sav").HasChange);
win.CaptureRenderedFrame()?.Save(Path.Combine(work, "backups-mudancas.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
main.SaveManager.DeleteBackupCommand.Execute(mine[1]); for (int i = 0; i < 200 && main.Dialog is null; i++) { Pump(1); System.Threading.Thread.Sleep(5); }
main.Dialog?.Complete(true); for (int i = 0; i < 300 && File.Exists(mine[1].Info.Path); i++) { Pump(1); System.Threading.Thread.Sleep(5); }
for (int i = 0; i < 400 && main.SaveManager.IsLoading; i++) { Pump(1); System.Threading.Thread.Sleep(5); } Pump(20); Wait(main.SaveManager.ChangesTask); Pump(20);
Check("excluir um: o seguinte passa a comparar com o de antes", main.SaveManager.BackupGroups.SelectMany(g => g.Items).Single(c => c.Info.Path == mine[2].Info.Path).ChangeText.StartsWith("+2h00 de jogo"));

// Backup anterior ilegivel, cancelamento, troca de treinador no mesmo arquivo e .zip com dois saves
var dir = Path.Combine(work, "casos"); Directory.CreateDirectory(dir);
BackupChange[] Changes(string source) { var l = new System.Collections.Generic.List<BackupChange>(); BackupChanges.Build([.. SaveBackup.List().Where(x => x.Source == Path.GetFullPath(source))], l.Add); return [.. l]; }
void Store(string file, uint money, string ot = "ANA") { var s = BlankSaveFile.Get(GameVersion.B); s.OT = ot; s.Money = money; File.WriteAllBytes(file, s.Write().ToArray()); }
var seq = Path.Combine(dir, "seq.sav"); Store(seq, 100); SaveBackup.BeforeOverwrite(seq); Store(seq, 200); var broken2 = SaveBackup.BeforeOverwrite(seq)!; Store(seq, 99); SaveBackup.BeforeOverwrite(seq);
File.WriteAllText(broken2, "estragado");
var seqChanges = Changes(seq);
Check("backup anterior ilegível: compara com o último legível e avisa", seqChanges is [{ State: BackupChangeState.Changed, SkippedUnreadable: true } n0, { IsFirst: true }] && n0.Changes.Select(SaveDelta.Text).SequenceEqual(["−$1"]), string.Join(" | ", seqChanges.Select(x => x.State)));
var turns = Path.Combine(dir, "turnos.sav"); Store(turns, 100); SaveBackup.BeforeOverwrite(turns); Store(turns, 5000, "LEO"); SaveBackup.BeforeOverwrite(turns); Store(turns, 101); SaveBackup.BeforeOverwrite(turns);
Check("outro treinador no mesmo arquivo não se mistura, e o primeiro continua o dele", Changes(turns) is [{ State: BackupChangeState.Changed } t0, { IsFirst: true }, { IsFirst: true }] && t0.Changes.Select(SaveDelta.Text).SequenceEqual(["+$1"]));
using (var stop = new System.Threading.CancellationTokenSource())
{
    int got = 0; bool canceled = false;
    try { BackupChanges.Build([.. SaveBackup.List()], _ => { got++; stop.Cancel(); }, stop.Token); } catch (OperationCanceledException) { canceled = true; }
    Check("atualização cancelada para no meio", canceled && got == 1);
}
byte[] Bytes(uint money, string ot) { var s = BlankSaveFile.Get(GameVersion.B); s.OT = ot; s.Money = money; return s.Write().ToArray(); }
var zip = Path.Combine(dir, "dois.zip");
void Zip(uint one, uint two) { File.Delete(zip); using var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create); foreach (var (n, m, o) in new[] { ("a/main.sav", one, "ANA"), ("b/main.sav", two, "LEO") }) { using var st = z.CreateEntry(n).Open(); st.Write(Bytes(m, o)); } }
Zip(100, 100); var zipOld = SaveBackup.BeforeOverwrite(zip)!; Zip(100, 700); SaveBackup.BeforeOverwrite(zip);
var zipped = Changes(zip);
Check(".zip com dois saves: diz em qual deles mudou", zipped is [{ State: BackupChangeState.Changed } z0, { IsFirst: true }] && z0.Changes.Select(SaveDelta.Text).SequenceEqual(["b/main.sav: +$600"]), string.Join(" | ", zipped.SelectMany(x => x.Changes).Select(SaveDelta.Text)));
Check(".zip com dois saves: comparar olha os dois", BackupCompare.CompareFiles(zipOld, zip) is { Same: false } zr && zr.OnlyCurrent.SequenceEqual(["b/main.sav: +$600"]), string.Join(" | ", BackupCompare.CompareFiles(zipOld, zip)?.OnlyCurrent ?? []));
// "Ver tudo": o cartao resume, e o resto abre no proprio cartao (sem depender da dica do mouse)
var manyCard = new BackupEntryViewModel(SaveBackup.List()[0], null) { Change = new BackupChange(seqChanges[0].Path, BackupChangeState.Changed, [.. seqChanges[0].Changes.Concat(seqChanges[0].Changes).Concat(seqChanges[0].Changes).Concat(seqChanges[0].Changes).Concat(seqChanges[0].Changes).Concat(seqChanges[0].Changes)]) };
Check("Ver tudo: resumo com a conta do resto", manyCard is { HasMoreChanges: true, MoreText: "Ver tudo" } && manyCard.ChangeText.EndsWith("+2") && !manyCard.ChangeText.Contains('\n'), manyCard.ChangeText);
manyCard.ToggleChangesCommand.Execute(null);
Check("Ver tudo: abre todas e fecha de novo", manyCard is { ShowAllChanges: true, MoreText: "Mostrar menos" } && manyCard.ChangeText.Split('\n').Length == 6, manyCard.ChangeText);
manyCard.ToggleChangesCommand.Execute(null); Check("Mostrar menos volta ao resumo", manyCard.ChangeText.EndsWith("+2"));
// Previa incompleta nao oferece Restaurar; a restauracao direta continua perguntando antes
bool askedRestore = false; var guard = new SaveManagerViewModel(new AppSettings(), _ => { }, (_, _, _) => { askedRestore = true; return Task.FromResult(false); }); var before = File.ReadAllBytes(seq);
Wait(guard.RestoreToAsync(new BackupEntryViewModel(SaveBackup.List().First(x => x.Source == Path.GetFullPath(seq)), null), seq));
Check("restaurar continua exigindo confirmação", askedRestore && File.ReadAllBytes(seq).SequenceEqual(before));

// Em ingles
Check("carrega en", Loc.Load(Loc.English) && Loc.IsTranslating);
var en = BackupCompare.Compare(old, now);
Check("em inglês: frases e nível traduzidos", en.OnlyCurrent.Contains("New shiny: Eevee") | en.OnlyCurrent.Contains("★ New shiny: Eevee")
    && en.OnlyCurrent.Any(l => l == "Pokémon the backup doesn't have: ★ Eevee Lv. 30") && en.OnlyBackup.Any(l => l == "Pokémon only the backup has: Pikachu Lv. 12"),
    string.Join(" | ", en.OnlyCurrent.Concat(en.OnlyBackup)));

Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
return fails == 0 ? 0 : 1;
