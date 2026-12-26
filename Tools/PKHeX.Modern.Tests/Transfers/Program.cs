// Prévia da transferência, revalidação, desfazer e a proteção da edição ainda não aplicada (só dados sintéticos).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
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
MainViewModel vm = null!;
// Responde às perguntas na ordem dada; a lista guarda o que foi perguntado
var asked = new List<ConfirmDialogViewModel>();
void Run(Func<Task> start, params object[] answers)
{
    asked.Clear(); int next = 0; var t = start(); var end = DateTime.UtcNow.AddSeconds(30);
    while (DateTime.UtcNow < end)
    {
        Pump();
        if (vm.Dialog is { } d)
        {
            asked.Add(d); var a = next < answers.Length ? answers[next++] : false;
            if (a is Func<bool> f) d.Complete(f()); else d.Complete((bool)a);
            Pump(); continue;
        }
        if (t.IsCompleted) break;
        System.Threading.Thread.Sleep(2);
    }
    if (!t.IsCompleted) throw new TimeoutException();
    t.GetAwaiter().GetResult(); Pump();
}
string Asked() => string.Join(" | ", asked.Select(a => a.Title));

var sav = BlankSaveFile.Get(GameVersion.B); sav.OT = "DEMO"; CoreAdapter.Activate(sav);
PKM Make(SaveFile s, ushort species) => EncounterDatabase.SearchEncounters(s, species, true).Where(e => e.Species == species)
    .Select(e => EncounterDatabase.ToEntity(s, e, out _)).First(p => p is { IsEgg: false } && new LegalityAnalysis(p).Valid)!;
sav.SetBoxSlotAtIndex(Make(sav, 25), 0, 0); sav.SetBoxSlotAtIndex(Make(sav, 133), 0, 1); sav.SetBoxSlotAtIndex(Make(sav, 495), 0, 2);
sav.SetPartySlotAtIndex(Make(sav, 498), 0);
var path = Path.Combine(dir, "Black.sav"); File.WriteAllBytes(path, sav.Write().ToArray());
// Gen 4 com item e golpe de HM: ao subir para a Gen 5, os dois ficam para trás
PK4 Old(ushort species, uint pid, ushort move = 15, int item = 1)
{
    var pk = new PK4 { Species = species, PID = pid, Version = GameVersion.Pt, OriginalTrainerName = "DEMO", TID16 = 7, Language = 2, Ball = 4, MetLevel = 5, MetLocation = 20, CurrentLevel = 10, Move1 = 33, Move2 = move, HeldItem = item };
    pk.Nickname = SpeciesName.GetSpeciesNameGeneration(species, 2, 4); pk.HealPP(); pk.RefreshChecksum(); return pk;
}
var settings = new AppSettings { CheckForUpdates = false };
vm = new MainViewModel(settings) { LegalMode = false };
var win = new MainWindow { DataContext = vm, Width = 1440, Height = 900 }; win.Show();
vm.Open(path); Pump();
var bank = vm.Bank; vm.CurrentPage = bank; Pump();
var box = bank.Boxes[0];
void Fill() { for (int i = 0; i < BankStorage.SlotsPerBox; i++) BankStorage.DeleteSlot(box, i); BankStorage.WriteSlot(box, 0, Old(16, 0x11111111)); BankStorage.WriteSlot(box, 1, Old(16, 0x22222222, 98, 0)); bank.BoxIndex = 0; bank.LoadBox(); Pump(); }
Fill();
string BankHash() => string.Join(",", Directory.GetFiles(BankStorage.Root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => Path.GetFileName(f) + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));
string SaveHash() => string.Join(",", vm.Boxes.Slots.Select(s => s.Pkm is { } p && !s.IsEmpty ? $"{s.Slot}:{p.Species}:{p.PID:X}" : ""));
(string, string, bool, bool) State() => (BankHash(), SaveHash(), vm.IsDirty, vm.UndoCommand.CanExecute(null));

// ---- 1. Só a conta
var before = Old(16, 0x11111111); var after = CoreAdapter.ConvertForSave(sav, before, out _)!;
Check("conversão de verdade: o golpe de HM não passa", after is PK5 && !after.Moves.Contains((ushort)15) && after.HeldItem == before.HeldItem);
var noItem = after.Clone(); noItem.HeldItem = 0;
var losses = TransferPreview.Losses(before, after);
Check("perdas listam o golpe e o item pelo nome", losses is [var l1] && l1.Contains("Cut") && TransferPreview.Losses(after, noItem) is [var l2] && l2.Contains("Master Ball"), string.Join(" / ", losses));
Check("detalhes dizem o que continua igual, sem inventar", TransferPreview.Details([(before, after)]) is [.., var last] && last.StartsWith("Continua igual:") && last.Contains("PID") && last.Contains("Item") && !last.Contains("Golpes"));
Check("Pokémon idêntico não pede conferência", !TransferPreview.NeedsReview(after, after.Clone()) && TransferPreview.Losses(after, after.Clone()).Count == 0);
var shiny = (PK5)after.Clone(); shiny.SetShiny(); var plain = shiny.Clone(); plain.PID ^= 0x10000000;
Check("shiny perdido aparece", TransferPreview.Losses(shiny, plain).Contains("Deixa de ser shiny"));

// ---- 2. Bank → save
var clean = State();
Run(() => vm.MoveSlotAsync(bank.Slots[0], vm.Boxes.Slots[10], DropMode.Move), false);
Check("prévia: origem, destino, Mover e as perdas", asked is [{ Title: "Prévia da transferência", ConfirmText: "Mover", HasHighlights: true } d1] && d1.Message.Contains("Mover. Origem: Bank") && d1.Message.Contains("Save aberto") && d1.Highlights.Count == 1, Asked() + string.Join("/", asked.SelectMany(a => a.Highlights)));
Check("cancelar não muda save, Bank, vínculos nem histórico", State() == clean && !vm.HasNotice);
Run(() => vm.MoveSlotAsync(bank.Slots[0], vm.Boxes.Slots[10], DropMode.Copy), false);
Check("cópia é anunciada como cópia", asked is [{ ConfirmText: "Copiar" } d2] && d2.Message.Contains("Copiar. Origem: Bank"), Asked());
Run(() => vm.MoveSlotAsync(bank.Slots[0], vm.Boxes.Slots[10], DropMode.Move), true);
Check("mover: chega ao save, sai do Bank e falta salvar", vm.Boxes.Slots[10].Pkm is { Species: 16, PID: 0x11111111 } && BankStorage.IsSlotFree(box, 0) && vm.IsDirty);
Check("o que chegou é exatamente o que a prévia mostrou", vm.Boxes.Slots[10].Pkm!.HeldItem == after.HeldItem && vm.Boxes.Slots[10].Pkm!.Moves.SequenceEqual(after.Moves), string.Join(",", vm.Boxes.Slots[10].Pkm!.Moves) + " x " + string.Join(",", after.Moves));
Run(() => { vm.UndoCommand.Execute(null); return Task.CompletedTask; });
Check("desfazer tira do save", vm.Boxes.Slots[10].IsEmpty);
Fill();

// ---- 3. Revalidação
clean = State();
Run(() => vm.MoveSlotAsync(bank.Slots[0], vm.Boxes.Slots[10], DropMode.Move), (Func<bool>)(() => { BankStorage.WriteSlot(box, 0, Old(19, 0x33333333)); return true; }));
Check("a origem mudou durante a prévia: nada é transferido e o app avisa", vm.Boxes.Slots[10].IsEmpty && BankStorage.ReadSlot(box, 0) is { Species: 19 } && vm.Notice is { } n1 && n1.Text.Contains("Nada foi transferido"));
vm.CloseNotice(); Fill();
Run(() => vm.MoveSlotAsync(bank.Slots[0], vm.Boxes.Slots[10], DropMode.Move), (Func<bool>)(() => { vm.MoveSlot(vm.Boxes.Slots[0], vm.Boxes.Slots[10], DropMode.Copy); return true; }));
Check("o destino foi ocupado durante a prévia: não sobrescreve", vm.Boxes.Slots[10].Pkm!.Species == 25 && BankStorage.ReadSlot(box, 0) is { Species: 16 } && vm.HasNotice);
vm.CloseNotice(); Run(() => { vm.UndoCommand.Execute(null); return Task.CompletedTask; });

// ---- 4. Lote misto: um passa com perda, outro também, e o terceiro não existe na Gen 5
var future = new PK8 { Species = 810, PID = 0x44444444, EncryptionConstant = 1, Version = GameVersion.SW, OriginalTrainerName = "DEMO", Language = 2, Nickname = "Grookey", CurrentLevel = 5, Move1 = 10, Ball = 4 }; future.RefreshChecksum();
BankStorage.WriteSlot(box, 2, future); bank.LoadBox(); Pump();
clean = State();
Run(() => vm.MoveSlotAsync(bank.Slots[2], vm.Boxes.Slots[12], DropMode.Move));
Check("espécie que o jogo não tem: explica e não muda nada", asked.Count == 0 && State() == clean && vm.Status.Contains("Grookey"), vm.Status);
foreach (var i in new[] { 0, 1, 2 }) vm.ToggleMark(bank.Slots[i], false);
Run(() => vm.MoveSlotAsync(bank.Slots[0], vm.Boxes.Slots[10], DropMode.Move), false);
Check("lote: uma prévia só, com as perdas e quem não vai", asked.Count == 1 && asked[0].Highlights.Any(h => h.StartsWith("Não vai:") && h.Contains("Grookey")) && asked[0].Highlights.Any(h => h.Contains("Cut")), Asked());
Check("lote cancelado: tudo igual", State() == clean);
Run(() => vm.MoveSlotAsync(bank.Slots[0], vm.Boxes.Slots[10], DropMode.Move), true, true);
Check("lote confirmado: dois foram e o recusado ficou no Bank", vm.Boxes.Slots.Count(s => s.Pkm?.Species == 16) == 2 && BankStorage.ReadSlot(box, 2) is { Species: 810 } && BankStorage.IsSlotFree(box, 0) && BankStorage.IsSlotFree(box, 1));
Run(() => { vm.UndoCommand.Execute(null); return Task.CompletedTask; });
Check("lote: desfazer é um passo só", vm.Boxes.Slots.All(s => s.Pkm?.Species != 16));
vm.ClearMarks(); Fill();

// ---- 5. Ida e volta sem mudança não pergunta
Run(() => vm.MoveSlotAsync(vm.Boxes.Slots[1], bank.Slots[5], DropMode.Move));
Check("save → Bank: sem pergunta", asked.Count == 0 && BankStorage.ReadSlot(box, 5) is { Species: 133 } && vm.Boxes.Slots[1].IsEmpty, Asked());
Run(() => vm.MoveSlotAsync(bank.Slots[5], vm.Boxes.Slots[1], DropMode.Move));
Check("Bank → mesmo jogo: sem pergunta", asked.Count == 0 && vm.Boxes.Slots[1].Pkm!.Species == 133, Asked());
var details = vm.Boxes.RoomText;
Check("a página diz quantas vagas há", details.Any(char.IsDigit), details);

// ---- 6. Falha do Bank no meio: nada some
Run(() => vm.MoveSlotAsync(vm.Boxes.Slots[1], bank.Slots[6], DropMode.Move)); // cria o arquivo 6
var file6 = BankStorage.GetSlotFile(box, 6)!;
using (new FileStream(file6, FileMode.Open, FileAccess.Read, FileShare.None))
{
    Run(() => vm.MoveSlotAsync(vm.Boxes.Slots[0], bank.Slots[6], DropMode.Overwrite), true, true);
    Check("arquivo do Bank em uso: o Pokémon do save não some", vm.Boxes.Slots[0].Pkm!.Species == 25, vm.Status);
}
Check("arquivo do Bank em uso: o que estava lá continua", BankStorage.ReadSlot(box, 6) is { Species: 133 });
vm.CloseNotice(); bank.LoadBox(); Pump();

// ---- 7. Edição ainda não aplicada: mover, ordenar, excluir e desfazer perguntam antes
vm.MoveSlot(vm.Boxes.Slots[2], vm.Boxes.Slots[3], DropMode.Move); // algo para desfazer
void Edit() { Run(() => vm.SelectSlotAsync(vm.Boxes.Slots[0]), true); vm.Editor!.Nickname = "Rascunho"; Pump(); }
void Guarded(string what, Func<Task> action)
{
    Edit(); var was = State();
    Run(action, false);
    Check($"{what} com edição pendente: pergunta, e Continuar editando não perde nada", asked is [{ Title: "Descartar edição?" }] && vm.Editor is { Nickname: "Rascunho", IsModified: true } && State() == was, Asked());
}
Guarded("mover", () => vm.MoveSlotAsync(vm.Boxes.Slots[3], vm.Boxes.Slots[4], DropMode.Move));
Guarded("guardar no Bank", () => vm.MoveSlotAsync(vm.Boxes.Slots[0], bank.Slots[8], DropMode.Move));
Guarded("desfazer", () => { vm.UndoCommand.Execute(null); return Task.CompletedTask; });
Edit(); vm.ToggleMark(vm.Boxes.Slots[3], false);
Check("marcar outro não fecha a edição", vm.Editor is { Nickname: "Rascunho" });
Run(() => { vm.DeleteMarkedCommand.Execute(null); return Task.CompletedTask; }, false);
Check("excluir marcados com edição pendente pergunta antes", asked is [{ Title: "Descartar edição?" }] && vm.Editor is { Nickname: "Rascunho" } && !vm.Boxes.Slots[3].IsEmpty, Asked());
vm.ClearMarks();
Run(() => vm.MoveSlotAsync(vm.Boxes.Slots[3], vm.Boxes.Slots[4], DropMode.Move), true);
Check("aceitar descarta e move", vm.Boxes.Slots[4].Pkm!.Species == 495 && vm.Boxes.Slots[3].IsEmpty && vm.Boxes.Slots[0].Pkm!.Nickname != "Rascunho");

// ---- 8. Seleção: vazio, ovo, equipe cheia
vm.ToggleMark(vm.Boxes.Slots[20], false);
Check("slot vazio não entra na seleção", !vm.HasMarks);
Run(() => { vm.DeleteMarkedCommand.Execute(null); return Task.CompletedTask; }, true);
Check("excluir sem seleção não pergunta nem apaga", asked.Count == 0);
var egg = Make(sav, 133); egg.IsEgg = true; egg.EggLocation = 60002; egg.Nickname = "Egg"; egg.IsNicknamed = true;
var full = BlankSaveFile.Get(GameVersion.W); full.OT = "DEMO"; CoreAdapter.Activate(full);
full.SetPartySlotAtIndex(Make(full, 495), 0); for (int i = 1; i < 6; i++) full.SetPartySlotAtIndex(egg.Clone(), i);
full.SetBoxSlotAtIndex(egg.Clone(), 0, 0); full.SetBoxSlotAtIndex(Make(full, 25), 0, 1);
var fullPath = Path.Combine(dir, "White.sav"); File.WriteAllBytes(fullPath, full.Write().ToArray());
Run(() => vm.OpenAsync(fullPath), true);
vm.CurrentPage = vm.Boxes; Pump();
Run(() => vm.MoveSlotAsync(vm.Party.Slots[0], vm.Boxes.Slots[5], DropMode.Move));
Check("o único que não é ovo não sai da equipe", vm.Party.Slots[0].Pkm!.Species == 495 && vm.Boxes.Slots[5].IsEmpty, vm.Status);
Run(() => vm.MoveSlotAsync(vm.Boxes.Slots[1], vm.Party.Slots[3], DropMode.Move));
Check("equipe cheia: troca, sem perder o ovo", vm.Party.Slots[3].Pkm!.Species == 25 && vm.Boxes.Slots[1].Pkm!.IsEgg);
vm.ToggleMark(vm.Boxes.Slots[0], false);
Check("ovo pode ser marcado", vm.HasMarks); vm.ClearMarks();
win.Close();
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHA(S)");
return fails;
