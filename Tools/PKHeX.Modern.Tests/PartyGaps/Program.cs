// Equipe com vaga no meio e Pokemon de especie desconhecida (ROM modificada): nada some, e a vaga pode ser ocupada.
using System; using System.IO; using System.Linq; using Avalonia; using Avalonia.Headless; using Avalonia.Threading;
using PKHeX.Core; using PKHeX.Modern; using PKHeX.Modern.Services; using PKHeX.Modern.ViewModels;
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var work = Path.GetFullPath(args[0]); int fails = 0;
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups"); App.ShowShortcuts = false;
void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name} {(ok ? "" : extra)}"); if (!ok) fails++; }

PK3 Mk(ushort species) => new() { Species = species, Version = GameVersion.FR, CurrentLevel = 20, OriginalTrainerName = "DEMO", PID = 1000u + species };
PK3 Unknown() { var pk = Mk(1); pk.SpeciesInternal = 700; pk.RefreshChecksum(); return pk; }
void Raw(SaveFile sav, PKM pk, int slot) { var d = new byte[pk.SIZE_PARTY]; pk.WriteEncryptedDataParty(d); sav.SetPartySlotRaw(d, slot, false); }
int[] Order(SaveFile sav) => [.. Enumerable.Range(0, sav.PartyCount).Select(i => (int)((PK3)sav.GetPartySlotAtIndex(i)).SpeciesInternal)];
string Show(SaveFile sav) => "[" + string.Join(",", Order(sav)) + "]";
int n = 0;
(MainViewModel Vm, SaveFile Sav) Open(Action<SaveFile> prepare)
{
    var sav = CoreAdapter.LoadSave(Path.Combine(work, "fr.sav"))!; CoreAdapter.Activate(sav);
    for (int i = 5; i >= 0; i--) sav.SetPartySlotAtIndex(sav.BlankPKM, i, SlotWrite.Exact);
    for (int i = 0; i < sav.BoxSlotCount; i++) sav.SetBoxSlotAtIndex(sav.BlankPKM, 0, i, SlotWrite.Exact);
    prepare(sav);
    var path = Path.Combine(work, $"t{n++}.sav"); File.WriteAllBytes(path, sav.Write().ToArray());
    var vm = new MainViewModel(new AppSettings { CheckForUpdates = false }); vm.LegalMode = false; vm.Open(path); vm.Boxes.CurrentBox = 0; Dispatcher.UIThread.RunJobs();
    return (vm, vm.ActiveTab!.Sav);
}
void Do(MainViewModel vm, System.Threading.Tasks.Task t)
{
    for (int i = 0; i < 400 && !t.IsCompleted; i++) { vm.Dialog?.Complete(true); Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(5); }
    if (!t.IsCompleted) throw new TimeoutException(); t.GetAwaiter().GetResult(); Dispatcher.UIThread.RunJobs();
}
void Party(SaveFile sav, params PK3[] list) { for (int i = 0; i < list.Length; i++) { sav.SetPartySlotAtIndex(Mk(1), i); Raw(sav, list[i], i); } }
PK3 blank = new();

// 1) Vaga na posicao 1
var (vm, s) = Open(x => Party(x, blank, Mk(25), Mk(12), Mk(18), Mk(6)));
Check("a equipe abre com a vaga", vm.Party.Slots[0].IsFree && s.PartyCount == 5, Show(s));
Do(vm, vm.MoveSlotAsync(vm.Party.Slots[2], vm.Party.Slots[0], DropMode.Move));
Check("arrastar da equipe ocupa a vaga", Order(s).SequenceEqual([12, 25, 18, 6]), Show(s));
vm.UndoCommand.Execute(null);
Check("desfazer volta a equipe", Order(s).SequenceEqual([0, 25, 12, 18, 6]), Show(s));
(vm, s) = Open(x => { Party(x, blank, Mk(25), Mk(12)); x.SetBoxSlotAtIndex(Mk(7), 0, 0); });
Do(vm, vm.MoveSlotAsync(vm.Boxes.Slots[0], vm.Party.Slots[0], DropMode.Move));
Check("arrastar da caixa ocupa a vaga", Order(s).SequenceEqual([7, 25, 12]) && vm.Boxes.Slots[0].IsFree, Show(s));
(vm, s) = Open(x => Party(x, Mk(6), Mk(25), Mk(12)));
Do(vm, vm.MoveSlotAsync(vm.Party.Slots[0], vm.Party.Slots[5], DropMode.Move));
Check("soltar depois do ultimo continua indo para o fim", Order(s).SequenceEqual([25, 12, 6]), Show(s));

// 2) Pokemon desconhecido na equipe
(vm, s) = Open(x => { Party(x, Mk(6), Unknown(), Mk(25), Mk(12)); x.SetBoxSlotAtIndex(Mk(7), 0, 0); });
vm.CurrentPage = vm.Bank; Dispatcher.UIThread.RunJobs();
Do(vm, vm.MoveSlotAsync(vm.Party.Slots[0], vm.Bank.Slots[0], DropMode.Move));
var slot = vm.Party.Slots[0];
Check("depois do deposito, o desconhecido sobe e aparece", Order(s).SequenceEqual([700, 25, 12]) && slot is { IsUnknown: true, IsFree: false, HasLabel: true } && slot.Title.Length > 0, Show(s));
var kept = new byte[s.SIZE_PARTY]; s.GetPartySlotRaw(0, kept);
bool Kept(int i) { var now = new byte[s.SIZE_PARTY]; s.GetPartySlotRaw(i, now); return now.SequenceEqual(kept); }
foreach (var mode in new[] { DropMode.Move, DropMode.Copy, DropMode.Overwrite })
{
    Do(vm, vm.MoveSlotAsync(vm.Boxes.Slots[0], vm.Party.Slots[0], mode));
    Check($"caixa → desconhecido ({mode}): recusado", Kept(0) && !vm.Boxes.Slots[0].IsEmpty && vm.Status.Contains("não reconhece"), Show(s) + vm.Status);
}
Do(vm, vm.MoveSlotAsync(vm.Bank.Slots[0], vm.Party.Slots[0], DropMode.Move));
Check("bank → desconhecido: recusado, e o do bank fica", Kept(0) && !vm.Bank.Slots[0].IsEmpty, Show(s));
Do(vm, vm.SelectSlotAsync(vm.Party.Slots[0]));
Check("tocar no desconhecido nao abre o editor por cima", vm.Editor is null);
Do(vm, vm.MoveSlotAsync(vm.Party.Slots[1], vm.Party.Slots[0], DropMode.Move));
Check("arrastar da equipe troca de lugar, sem mudar um byte", Order(s).SequenceEqual([25, 700, 12]) && Kept(1), Show(s));
Do(vm, vm.MoveSlotAsync(vm.Party.Slots[2], vm.Party.Slots[1], DropMode.Move));
Check("o desconhecido por ultimo continua na equipe", Order(s).SequenceEqual([25, 12, 700]) && Kept(2), Show(s));
Do(vm, vm.MoveSlotAsync(vm.Party.Slots[0], vm.Party.Slots[1], DropMode.Move)); vm.UndoCommand.Execute(null);
Check("desfazer nao perde o desconhecido", Order(s).SequenceEqual([25, 12, 700]) && Kept(2), Show(s));
var again = CoreAdapter.LoadSave(WriteOut(s))!;
Check("salvar e reabrir mantem a equipe", Order(again).SequenceEqual([25, 12, 700]) && again.ChecksumsValid, Show(again));

// 3) Desconhecido nas caixas
(vm, s) = Open(x => { x.SetPartySlotAtIndex(Mk(25), 0); x.SetBoxSlotAtIndex(Unknown(), 0, 0, SlotWrite.Exact); x.SetBoxSlotAtIndex(Mk(7), 0, 1); });
int BoxRaw(int i) => ((PK3)s.GetBoxSlotAtIndex(0, i)).SpeciesInternal;
Check("a caixa mostra o desconhecido", vm.Boxes.Slots[0].IsUnknown && !CoreAdapter.CanWriteBoxSlot(s, 0, 0));
Do(vm, vm.MoveSlotAsync(vm.Boxes.Slots[1], vm.Boxes.Slots[0], DropMode.Move));
Check("arrastar por cima na caixa: recusado", BoxRaw(0) == 700 && BoxRaw(1) == 7, vm.Status);
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
return fails == 0 ? 0 : 1;

string WriteOut(SaveFile sav) { var p = Path.Combine(work, "saida.sav"); File.WriteAllBytes(p, sav.Write().ToArray()); return p; }
