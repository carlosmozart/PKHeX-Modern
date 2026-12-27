// Nenhuma operação pode fazer um Pokémon sumir: Bank mudado por fora, gravação que falha, desfazer e refazer, fechar sem
// salvar, app encerrado no meio, lote, pasta externa, anexados e variantes. Só dados sintéticos, em pastas temporárias.
using System;
using System.Collections.Generic;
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

// Sem a parte no segundo argumento: divide os cenários em seis processos ao mesmo tempo (cada um na sua pasta) e soma.
if (args.Length == 1)
{
    var children = Enumerable.Range(0, 6).Select(i =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(args[0], $"p{i}")).FullName;
        var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [folder, $"{i}/6"]) { RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 })!;
        return (Process: p, Output: p.StandardOutput.ReadToEndAsync());
    }).ToArray();
    int bad = 0, passed = 0;
    foreach (var (p, output) in children)
    {
        var text = output.GetAwaiter().GetResult(); p.WaitForExit(); Console.WriteLine(text.TrimEnd());
        passed += text.Split('\n').Count(l => l.StartsWith("OK ")); if (p.ExitCode != 0 || !text.Contains("TUDO OK")) bad++;
    }
    Console.WriteLine(bad == 0 ? $"TUDO OK: {passed} conferências em 6 partes" : $"{bad} PARTE(S) COM FALHA");
    return bad;
}
Console.OutputEncoding = System.Text.Encoding.UTF8;

AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var root = args[0];
int fails = 0, count = 0;
void Check(string name, bool ok, string detail = "") { count++; Console.WriteLine($"{(ok ? "OK" : "FAIL")} {name}{(ok || detail.Length == 0 ? "" : " | " + detail)}"); if (!ok) fails++; }
void Pump() { for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }

MainViewModel vm = null!;
BankPageViewModel bank = null!;
string work = "", savePath = "";
BankBox box = null!;
var asked = new List<ConfirmDialogViewModel>();
void Run(Func<Task> start, params object[] answers)
{
    asked.Clear(); int next = 0; var t = start(); var end = DateTime.UtcNow.AddSeconds(30);
    while (DateTime.UtcNow < end)
    {
        Pump();
        if (vm.Dialog is { } d)
        {
            asked.Add(d); var a = next < answers.Length ? answers[next++] : true;
            if (a is Func<bool> f) d.Complete(f()); else d.Complete((bool)a);
            Pump(); continue;
        }
        if (t.IsCompleted) break;
        System.Threading.Thread.Sleep(2);
    }
    if (!t.IsCompleted) throw new TimeoutException();
    t.GetAwaiter().GetResult(); Pump();
}
void Undo() => Run(() => { vm.UndoCommand.Execute(null); return Task.CompletedTask; });
void Redo() => Run(() => { vm.RedoCommand.Execute(null); return Task.CompletedTask; });

// Gen 4 com item, golpe de HM e fitas: o que a conversão para a Gen 5 perde precisa voltar igual
PK4 Old(ushort species, uint pid, ushort move = 15, int item = 1)
{
    var pk = new PK4 { Species = species, PID = pid, Version = GameVersion.Pt, OriginalTrainerName = "DEMO", TID16 = 7, Language = 2, Ball = 4, MetLevel = 5, MetLocation = 20, CurrentLevel = 10, Move1 = 33, Move2 = move, HeldItem = item, ShinyLeaf = 3 };
    pk.Nickname = SpeciesName.GetSpeciesNameGeneration(species, 2, 4); pk.HealPP(); pk.RefreshChecksum(); return pk;
}
PK5 New(ushort species, uint pid)
{
    var pk = new PK5 { Species = species, PID = pid, Version = GameVersion.B, OriginalTrainerName = "DEMO", TID16 = 9, Language = 2, Ball = 4, MetLevel = 5, MetLocation = 20, CurrentLevel = 12, Move1 = 33 };
    pk.Nickname = SpeciesName.GetSpeciesNameGeneration(species, 2, 5); pk.HealPP(); pk.RefreshChecksum(); return pk;
}
string MakeSave(string folder, string file, GameVersion version = GameVersion.B)
{
    var sav = BlankSaveFile.Get(version); sav.OT = "DEMO";
    if (sav is SAV5)
    {
        sav.SetBoxSlotAtIndex(New(25, 0xA1), 0, 0); sav.SetBoxSlotAtIndex(New(133, 0xA2), 0, 1); sav.SetBoxSlotAtIndex(New(143, 0xA3), 0, 2);
        sav.SetPartySlotAtIndex(New(498, 0xA4), 0);
    }
    Directory.CreateDirectory(Path.Combine(work, folder));
    var path = Path.Combine(work, folder, file); File.WriteAllBytes(path, sav.Write().ToArray()); return path;
}
void Boot(AppSettings? settings = null)
{
    vm = new MainViewModel(settings ?? new AppSettings { CheckForUpdates = false, AskLegalizeOnClick = false }) { LegalMode = false };
    bank = vm.Bank;
}
void OpenBank(string path) { vm.Open(path); vm.CurrentPage = bank; Pump(); box = bank.Boxes[0]; }
// Bank com quatro Pokémon da Gen 4 nas posições 1 a 4
void Fill() { for (int i = 0; i < 4; i++) BankStorage.WriteSlot(box, i, Old((ushort)(16 + (i * 3)), 0x11110000u + (uint)i)); bank.LoadBox(); Pump(); }
int number = 0;
// "1/4" no segundo argumento roda só uma parte dos cenários (para rodar as partes em paralelo)
var part = args.Length > 1 && args[1].Split('/') is [var pn, var pm] ? (N: int.Parse(pn), M: int.Parse(pm)) : (N: 0, M: 1);
void T(string name, Action body)
{
    if (++number % part.M != part.N) return;
    work = Path.Combine(root, $"{number:00}"); Directory.CreateDirectory(work);
    SaveBackup.Folder = Path.Combine(work, "app", "backups"); BankStorage.Root = Path.Combine(work, "app", "bank"); BankLinks.Reset();
    try { savePath = MakeSave("saves", "Black.sav"); Boot(); OpenBank(savePath); Fill(); body(); }
    catch (Exception ex) { Check(name + ": sem exceção", false, ex.GetType().Name + " " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("PKHeX.Modern"))?.Trim()); }
}
// O Bank que o usuário vê: caminho → bytes (sem as pastas internas, que começam com ponto)
Dictionary<string, byte[]> Files(string? folder = null) => Directory.EnumerateFiles(folder ?? BankStorage.Root, "*", SearchOption.AllDirectories)
    .Select(f => (Rel: Path.GetRelativePath(folder ?? BankStorage.Root, f), f)).Where(x => !x.Rel.StartsWith('.') && x.Rel.Contains(".p"))
    .ToDictionary(x => x.Rel, x => File.ReadAllBytes(x.f));
bool Same(Dictionary<string, byte[]> a, Dictionary<string, byte[]> b) => a.Count == b.Count && a.All(x => b.TryGetValue(x.Key, out var y) && y.SequenceEqual(x.Value));
string List(Dictionary<string, byte[]>? a = null) => string.Join(", ", (a ?? Files()).Keys.Select(Path.GetFileName));
int Has(byte[] data) => Files().Values.Count(v => v.SequenceEqual(data));
string SaveData(SaveFile s) => string.Join(",", Enumerable.Range(0, s.BoxCount * s.BoxSlotCount).Select(i => s.GetBoxSlotAtIndex(i / s.BoxSlotCount, i % s.BoxSlotCount)).Concat(s.PartyData)
    .Select(p => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(p.Data[..p.SIZE_STORED]))[..8]));
SaveFile Sav() => vm.ActiveTab!.Sav;
byte[] Bytes(int slot) => File.ReadAllBytes(BankStorage.GetSlotFile(box, slot)!);
SlotViewModel S(int i) => vm.Boxes.Slots[i];
string Links() => File.Exists(Path.Combine(BankStorage.Root, "anexados.json")) ? string.Join(";", BankLinks.All.Select(l => $"{l.Id}>{Path.GetFileName(l.SavePath)}:{string.Join('+', l.Variants)}")) : "";
string Variants() => Directory.Exists(Path.Combine(BankStorage.Root, ".variantes")) ? string.Join(";", Directory.GetFiles(Path.Combine(BankStorage.Root, ".variantes"), "*", SearchOption.AllDirectories).Order().Select(f => Path.GetFileName(f) + Convert.ToHexString(File.ReadAllBytes(f))[..40])) : "";
const DropMode Move = DropMode.Move, Copy = DropMode.Copy, Over = DropMode.Overwrite;

if (args.Length > 1 && args[1] == "janela")
{
    work = args[0]; SaveBackup.Folder = Path.Combine(work, "app", "backups"); BankStorage.Root = Path.Combine(work, "app", "bank"); Boot(); Run(() => vm.StartupAsync(null, null, openLast: false), false); Console.WriteLine("abriu"); return 0;
}
// Processo filho: faz a operação e morre sem fechar nada, como o sistema encerrando o app
if (args.Length > 1 && args[1] == "crash")
{
    work = args[0]; SaveBackup.Folder = Path.Combine(work, "app", "backups"); BankStorage.Root = Path.Combine(work, "app", "bank");
    Boot(); OpenBank(Path.Combine(work, "saves", "Black.sav"));
    if (args.Length > 3) { int left = int.Parse(args[3]); BankVault.Checkpoint = _ => { if (--left == 0) Process.GetCurrentProcess().Kill(); }; } // morre no meio da gravação
    switch (args[2])
    {
        case "anexar": bank.AttachMode = true; Run(() => vm.MoveSlotAsync(bank.Slots[0], S(1), Over)); break;
        case "bank": Run(() => vm.MoveSlotAsync(bank.Slots[0], bank.Slots[1], Move)); break;
        case "ordenar": BankStorage.SortBox(box, CoreAdapter.GetBoxSortOptions(null)[0]); break;
        case "lote": foreach (var i in new[] { 0, 1, 2 }) vm.ToggleMark(bank.Slots[i], false); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); break;
        case "trazer": Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); break;
        case "trocar": Run(() => vm.MoveSlotAsync(bank.Slots[0], S(1), Move)); break;
        case "guardar": Run(() => vm.MoveSlotAsync(S(0), bank.Slots[8], Move)); break;
        case "salvo": Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); vm.QuickSave(); break;
        case "salvo-desfeito": Run(() => vm.MoveSlotAsync(S(0), bank.Slots[8], Move)); vm.QuickSave(); Undo(); break;
    }
    Console.WriteLine("feito " + vm.Status + (args.Length > 3 ? " fim" : "")); Console.Out.Flush();
    Process.GetCurrentProcess().Kill();
}
bool Crash(string what, int step = 0)
{
    vm = null!;
    using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, step == 0 ? [work, "crash", what] : [work, "crash", what, step.ToString()]) { RedirectStandardOutput = true })!;
    var output = p.StandardOutput.ReadToEnd(); p.WaitForExit();
    if (step == 0 && !output.Contains("feito")) throw new InvalidOperationException("o processo filho não chegou ao fim: " + output);
    BankLinks.Reset(); Boot(); Run(() => vm.StartupAsync(null, null, openLast: false), false); OpenBank(savePath);
    return output.Contains("fim"); // passou do último passo
}

// ---- 1. O Bank mudou por fora e a tela ainda mostra o antigo
T("tela velha", () =>
{
    var other = Old(19, 0x33333333); BankStorage.WriteSlot(box, 0, other); var was = Files(); var save = SaveData(Sav());
    Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move));
    Check("origem trocada por fora: nada é movido nem apagado", Same(Files(), was) && SaveData(Sav()) == save, List());
    Check("origem trocada por fora: avisa antes de qualquer pergunta e relê", asked.Count == 0 && vm.HasNotice && bank.Slots[0].Pkm!.Species == 19, string.Join("/", asked.Select(a => a.Title)));
});
T("destino ocupado por fora", () =>
{
    BankStorage.WriteSlot(box, 9, Old(19, 0x33333333)); var was = Files(); var save = SaveData(Sav());
    Run(() => vm.MoveSlotAsync(S(0), bank.Slots[9], Move));
    Check("destino ocupado por fora: o de lá não é apagado e o do save fica", Same(Files(), was) && SaveData(Sav()) == save && vm.HasNotice, List());
});
T("Bank → Bank com tela velha", () =>
{
    BankStorage.WriteSlot(box, 9, Old(19, 0x33333333)); var was = Files();
    Run(() => vm.MoveSlotAsync(bank.Slots[0], bank.Slots[9], Move));
    Check("Bank → Bank, destino ocupado por fora: nada some", Same(Files(), was), List());
    vm.CloseNotice(); BankStorage.WriteSlot(box, 0, Old(23, 0x44444444)); was = Files();
    Run(() => vm.MoveSlotAsync(bank.Slots[0], bank.Slots[12], Move));
    Check("Bank → Bank, origem trocada por fora: nada some", Same(Files(), was), List());
});
T("substituir com a pergunta aberta", () =>
{
    var other = Old(19, 0x33333333); var bytes = Array.Empty<byte>();
    Run(() => vm.MoveSlotAsync(S(0), bank.Slots[1], Over), (Func<bool>)(() => { BankStorage.WriteSlot(box, 1, other); bytes = Bytes(1); return true; }));
    Check("destino trocado enquanto a pergunta estava aberta: o novo não é apagado", Has(bytes) == 1 && S(0).Pkm!.Species == 25, List());
});
T("arquivo que o app não lê", () =>
{
    var junk = Path.Combine(box.Folder, "08 Futuro.pk4"); File.WriteAllBytes(junk, [1, 2, 3, 4, 5]); bank.LoadBox(); Pump();
    Run(() => vm.MoveSlotAsync(S(0), bank.Slots[7], Move));
    Check("arquivo ilegível ocupa o slot: não é apagado por cima", File.Exists(junk) && File.ReadAllBytes(junk).Length == 5 && S(0).Pkm!.Species == 25, List());
    Check("arquivo ilegível aparece como ocupado", !bank.Slots[7].IsFree);
    File.WriteAllBytes(Path.Combine(box.Folder, "01 Lixo.pk4"), [9]); File.Delete(BankStorage.GetSlotFile(box, 1)!);
});
T("leitura com erro", () =>
{
    var file = BankStorage.GetSlotFile(box, 0)!; var was = Files(); var save = SaveData(Sav());
    using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move));
    Check("origem que não dá para ler: duas falhas não valem como igualdade", Same(Files(), was) && SaveData(Sav()) == save && vm.HasNotice, vm.Status);
});
T("lote com tela velha", () =>
{
    foreach (var i in new[] { 0, 1 }) vm.ToggleMark(bank.Slots[i], false);
    BankStorage.WriteSlot(box, 1, Old(19, 0x33333333)); var was = Files(); var save = SaveData(Sav());
    Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move));
    Check("lote: um marcado mudou por fora, nada é movido", Same(Files(), was) && SaveData(Sav()) == save && vm.HasNotice, List());
    vm.CloseNotice(); bank.LoadBox(); vm.ClearMarks(); vm.ToggleMark(bank.Slots[0], false); vm.ToggleMark(bank.Slots[1], false);
    BankStorage.WriteSlot(box, 0, Old(23, 0x44444444)); was = Files();
    Run(() => { vm.DeleteMarkedCommand.Execute(null); return Task.CompletedTask; });
    Check("excluir marcados com a tela velha: não apaga outro Pokémon", Same(Files(), was), List());
});
T("excluir com tela velha", () =>
{
    Run(() => vm.SelectSlotAsync(bank.Slots[0])); BankStorage.WriteSlot(box, 0, Old(23, 0x44444444)); var was = Files();
    Run(() => vm.DeleteSelectedAsync());
    Check("excluir com a tela velha: não apaga outro Pokémon", Same(Files(), was), List());
});
T("importar com tela velha", () =>
{
    var file = Path.Combine(work, "novo.pk5"); CoreAdapter.ExportEntity(New(147, 0xB1), file);
    BankStorage.WriteSlot(box, 9, Old(23, 0x44444444)); var was = Files();
    Run(() => vm.ImportFileAsync(bank.Slots[9], file));
    Check("importar para um slot ocupado por fora: não substitui sem perguntar", Same(Files(), was), List());
});

// ---- 2. A gravação falha: o que estava guardado continua
T("substituição que falha", () =>
{
    var was = Files(); var name = CoreAdapter.GetSpeciesName(19);
    Directory.CreateDirectory(Path.Combine(box.Folder, $"01 {name}.pk4"));
    string? error = null; try { BankStorage.WriteSlot(box, 0, Old(19, 0x33333333)); } catch (Exception ex) { error = ex.GetType().Name; }
    Check("substituir com a gravação negada: o anterior continua no lugar", error is not null && Same(Files(), was) && !BankStorage.IsSlotFree(box, 0), error + " " + List());
});
T("troca que falha na segunda gravação", () =>
{
    var was = Files(); Directory.CreateDirectory(Path.Combine(box.Folder, $"01 {CoreAdapter.GetSpeciesName(19)}.pk4"));
    Run(() => vm.MoveSlotAsync(bank.Slots[0], bank.Slots[1], Move));
    Check("Bank ↔ Bank: a segunda gravação falha e os dois originais continuam", Same(Files(), was), List());
});
T("save ↔ Bank que falha", () =>
{
    var was = Files(); var save = SaveData(Sav()); Directory.CreateDirectory(Path.Combine(box.Folder, $"01 {CoreAdapter.GetSpeciesName(133)}.pk5"));
    Run(() => vm.MoveSlotAsync(bank.Slots[0], S(1), Move));
    Check("Bank ↔ save: a gravação do Bank falha e os dois lados continuam iguais", Same(Files(), was) && SaveData(Sav()) == save, List());
});
T("lote que falha no meio", () =>
{
    var was = Files(); var save = SaveData(Sav());
    foreach (var i in new[] { 0, 1, 2 }) vm.ToggleMark(S(i), false);
    Directory.CreateDirectory(Path.Combine(box.Folder, $"10 {CoreAdapter.GetSpeciesName(133)}.pk5"));
    Run(() => vm.MoveSlotAsync(S(0), bank.Slots[8], Move));
    Check("lote save → Bank: a segunda gravação falha e nada muda", Same(Files(), was) && SaveData(Sav()) == save, List());
});
T("lote na mesma caixa que falha", () =>
{
    var was = Files(); foreach (var i in new[] { 0, 1, 2 }) vm.ToggleMark(bank.Slots[i], false);
    Directory.CreateDirectory(Path.Combine(box.Folder, $"12 {CoreAdapter.GetSpeciesName(19)}.pk4"));
    Run(() => vm.MoveSlotAsync(bank.Slots[0], bank.Slots[10], Move));
    Check("lote na mesma caixa do Bank: a segunda gravação falha e todos os originais continuam", Same(Files(), was), List());
});
T("ordenar que falha", () =>
{
    var was = Files(); Directory.CreateDirectory(Path.Combine(box.Folder, $"02 {CoreAdapter.GetSpeciesName(22)}.pk4"));
    var option = CoreAdapter.GetBoxSortOptions(null).First();
    BankStorage.DeleteSlot(box, 1); was = Files();
    try { BankStorage.SortBox(box, option); } catch (Exception) { }
    Check("ordenar a caixa do Bank com falha no meio: ninguém some", Files().Count == was.Count && was.Values.All(v => Has(v) == 1), List());
});
T("pasta externa que falha", () =>
{
    var folder = Path.Combine(work, "externa"); Directory.CreateDirectory(folder); BankStorage.ExternalFolders = [folder];
    var ext = new BankBox(folder, "Arquivos", 0);
    BankStorage.WriteSlot(ext, 0, Old(16, 0x1)); BankStorage.WriteSlot(ext, 1, Old(19, 0x2)); var was = Files(folder);
    Directory.CreateDirectory(Path.Combine(folder, CoreAdapter.GetEntityFileName(Old(23, 0x3))));
    try { BankStorage.WriteSlot(ext, 0, Old(23, 0x3)); } catch (Exception) { }
    Check("pasta externa: a substituição falha e o arquivo anterior continua", was.All(w => Files(folder).Values.Any(v => v.SequenceEqual(w.Value))), List(Files(folder)));
});

// ---- 3. Desfazer e refazer dos dois lados
void RoundTrip(string name, Action act, bool redo = true)
{
    var files = Files(); var save = SaveData(Sav()); var links = Links(); var variants = Variants();
    act(); var after = Files(); var afterSave = SaveData(Sav()); var afterLinks = Links();
    Check(name + ": a operação aconteceu", afterSave != save || !Same(after, files), vm.Status);
    Undo();
    Check(name + ": desfazer devolve o save", SaveData(Sav()) == save);
    Check(name + ": desfazer devolve o Bank byte a byte", Same(Files(), files), List() + " x " + List(files));
    Check(name + ": desfazer devolve vínculos e variantes", Links() == links && Variants() == variants, Links() + " x " + links);
    if (!redo) return;
    Redo();
    Check(name + ": refazer repete os dois lados", SaveData(Sav()) == afterSave && Same(Files(), after) && Links() == afterLinks, List() + " x " + List(after));
    Undo();
    Check(name + ": desfazer de novo devolve tudo", SaveData(Sav()) == save && Same(Files(), files) && Links() == links && Variants() == variants, List());
}
T("Bank → save vazio", () => RoundTrip("Bank → slot vazio", () => Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move))));
T("Bank ↔ save", () => RoundTrip("Bank ↔ save (troca)", () => Run(() => vm.MoveSlotAsync(bank.Slots[0], S(1), Move))));
T("Bank → save sobrescrevendo", () => RoundTrip("Bank → save (sobrescrever)", () => Run(() => vm.MoveSlotAsync(bank.Slots[0], S(1), Over))));
T("Bank → save copiando", () => RoundTrip("Bank → save (copiar)", () => Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Copy))));
T("save → Bank vazio", () => RoundTrip("save → Bank", () => Run(() => vm.MoveSlotAsync(S(0), bank.Slots[8], Move))));
T("save → Bank sobrescrevendo", () => RoundTrip("save → Bank (sobrescrever)", () => Run(() => vm.MoveSlotAsync(S(0), bank.Slots[1], Over))));
T("equipe → Bank", () => { Run(() => vm.MoveSlotAsync(S(2), vm.Party.Slots[1], Copy)); RoundTrip("equipe → Bank", () => Run(() => vm.MoveSlotAsync(vm.Party.Slots[1], bank.Slots[8], Move))); });
T("lote Bank → save", () => { foreach (var i in new[] { 0, 1, 3 }) vm.ToggleMark(bank.Slots[i], false); RoundTrip("lote Bank → save", () => Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move))); });
T("lote save → Bank", () => { foreach (var i in new[] { 0, 1, 2 }) vm.ToggleMark(S(i), false); RoundTrip("lote save → Bank", () => Run(() => vm.MoveSlotAsync(S(0), bank.Slots[8], Move))); });
T("anexar", () => { bank.AttachMode = true; RoundTrip("anexar", () => Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move))); });
T("anexado com variante", () =>
{
    var pk = BankStorage.ReadSlot(box, 0)!; BankLinks.Attach(pk, savePath, "Black"); var v = Path.Combine(BankStorage.Root, ".variantes", PathUtil.CleanFileName(BankLinks.IdOf(pk)));
    Directory.CreateDirectory(v); CoreAdapter.ExportEntity(New(18, 0x77), Path.Combine(v, "Pidgeot.pk5")); BankLinks.Find(pk)!.Variants.Add("pk5"); bank.LoadBox(); Pump();
    RoundTrip("anexado com variante sai do Bank", () => Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)));
    Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move));
    Check("a variante não é apagada quando o original vai para um save", Variants().Contains("Pidgeot"), Variants());
});
T("pasta externa: desfazer", () =>
{
    var folder = Path.Combine(work, "externa"); Directory.CreateDirectory(folder); vm.Settings.ExternalBankFolders.Add(folder); bank.Reload();
    var ext = new BankBox(folder, "Arquivos 1–30", 0);
    for (int i = 0; i < 4; i++) { BankStorage.WriteSlot(ext, i, Old((ushort)(16 + (i * 3)), 0x10u + (uint)i)); System.Threading.Thread.Sleep(20); }
    bank.SelectedBank = BankStorage.GetExternalBankName(folder); Pump();
    string Order() => string.Join(",", BankStorage.ReadBox(ext).Select(p => p?.Species ?? 0).TakeWhile(s => s != 0));
    var files = Files(folder); var order = Order(); var save = SaveData(Sav());
    Run(() => vm.MoveSlotAsync(bank.Slots[1], S(10), Move)); Check("pasta externa: saiu da pasta", Files(folder).Count == 3 && !S(10).IsEmpty, vm.Status);
    Undo(); Check("pasta externa: desfazer devolve o arquivo e a ordem", Same(Files(folder), files) && Order() == order && SaveData(Sav()) == save, Order() + " x " + order);
    foreach (var i in new[] { 0, 2 }) vm.ToggleMark(bank.Slots[i], false);
    Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); Check("pasta externa: o lote saiu", Files(folder).Count == 2, vm.Status);
    Undo(); Check("pasta externa: desfazer o lote devolve arquivos e ordem", Same(Files(folder), files) && Order() == order, Order() + " x " + order);
    Run(() => vm.MoveSlotAsync(bank.Slots[0], S(1), Move)); Undo();
    Check("pasta externa: desfazer a troca devolve arquivos e ordem", Same(Files(folder), files) && Order() == order, Order() + " x " + order);
});
T("desfazer com o lugar ocupado", () =>
{
    var gone = Bytes(0); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move));
    BankStorage.WriteSlot(box, 0, Old(23, 0x44444444)); var newer = Bytes(0); bank.LoadBox();
    Undo();
    Check("desfazer com o slot ocupado por outro: o outro fica e o original volta em outro slot", Has(newer) == 1 && Has(gone) == 1 && S(10).IsEmpty, List());
    Check("desfazer com o slot ocupado: avisa onde ficou", vm.HasNotice, vm.Status);
    Redo(); Check("refazer depois disso não duplica nem perde", Has(gone) == 0 && Has(newer) == 1 && !S(10).IsEmpty, List());
});
T("caixa excluída antes de desfazer", () =>
{
    var gone = Bytes(0); BankStorage.CreateBox(bank.SelectedBank!, "Outra"); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move));
    BankStorage.DeleteBox(box); bank.Reload(); Undo();
    Check("desfazer com a caixa apagada: o original volta para algum lugar do Bank", Has(gone) == 1, List());
});
T("caixa renomeada antes de desfazer", () =>
{
    var gone = Bytes(0); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); BankStorage.RenameBox(box, "Novo nome"); bank.Reload(); Undo();
    Check("desfazer com a caixa renomeada: volta para a mesma caixa", Has(gone) == 1 && bank.Boxes.Count == 1, List());
});
T("desfazer com o Bank travado", () =>
{
    Run(() => vm.MoveSlotAsync(S(0), bank.Slots[8], Move)); var files = Files(); var save = SaveData(Sav());
    using (new FileStream(BankStorage.GetSlotFile(box, 8)!, FileMode.Open, FileAccess.Read, FileShare.None)) Undo();
    Check("desfazer que não consegue mexer no Bank: os dois lados ficam como estavam", Same(Files(), files) && SaveData(Sav()) == save && vm.HasNotice, vm.Status);
    Undo(); Check("desfazer de novo, com o arquivo livre, funciona", BankStorage.IsSlotFree(box, 8) && !S(0).IsEmpty);
});
T("bytes intactos entre caixas do Bank", () =>
{
    var file = BankStorage.GetSlotFile(box, 0)!; var raw = File.ReadAllBytes(file); raw[6] ^= 0x5A; File.WriteAllBytes(file, raw); bank.LoadBox(); Pump(); // checksum que o jogo gravou diferente
    Run(() => vm.MoveSlotAsync(bank.Slots[0], bank.Slots[20], Move));
    Check("Bank → Bank leva o arquivo sem reescrever os dados", Has(raw) == 1 && BankStorage.IsSlotFree(box, 0), List());
});

// ---- 4. Fechar sem salvar, trocar de aba, falha ao salvar e reabrir
T("fechar a aba sem salvar", () =>
{
    var files = Files(); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); Run(() => vm.CloseTabAsync(vm.ActiveTab!), true);
    Check("fechar a aba sem salvar: o original volta ao Bank byte a byte", Same(Files(), files), List());
});
T("fechar o app sem salvar", () =>
{
    var files = Files(); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(1), Move)); bool ok = false; Run(async () => ok = await vm.ConfirmCloseAsync(), true);
    Check("fechar o app sem salvar uma troca: o original volta ao Bank", ok && files.Values.All(v => Has(v) == 1), List());
    Boot(); Run(() => vm.StartupAsync(null, null, false), false); OpenBank(savePath);
    Check("reabrir não traz de novo o que já voltou", files.Values.All(v => Has(v) == 1), List());
});
T("cancelar o fechamento", () =>
{
    Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); var files = Files(); Run(() => vm.ConfirmCloseAsync(), false);
    Check("Voltar na pergunta de fechar: nada muda", Same(Files(), files) && !S(10).IsEmpty);
});
T("salvar e fechar", () =>
{
    var gone = Bytes(0); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); Check("salvou", vm.QuickSave(), vm.Status); Run(() => vm.CloseTabAsync(vm.ActiveTab!));
    Check("salvo e fechado: o original não volta duplicado", Has(gone) == 0, List());
    vm.Open(savePath); Check("reaberto: o Pokémon está no save", vm.ActiveTab!.Sav.GetBoxSlotAtIndex(0, 10).Species == 16);
});
T("falha ao salvar", () =>
{
    var files = Files(); var disk = File.ReadAllBytes(savePath); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move));
    // No Unix, so FileShare.None impede outra abertura para gravar (a trava do .NET e um flock, e Read x Read nao conflita)
    using (new FileStream(savePath, FileMode.Open, FileAccess.Read, OperatingSystem.IsWindows() ? FileShare.Read : FileShare.None)) Check("salvar com o arquivo em uso falha e avisa", !vm.QuickSave() && vm.SaveError is not null);
    Check("falha ao salvar: o arquivo continua inteiro", File.ReadAllBytes(savePath).SequenceEqual(disk)); Run(() => vm.CloseTabAsync(vm.ActiveTab!), true);
    Check("falha ao salvar e fechar: o original volta ao Bank", Same(Files(), files), List());
});
T("desfazer depois de salvar e fechar sem salvar", () =>
{
    var gone = StoredPokemon.Bytes(S(0).Pkm!); Run(() => vm.MoveSlotAsync(S(0), bank.Slots[8], Move)); vm.QuickSave(); Undo(); Run(() => vm.CloseTabAsync(vm.ActiveTab!), true);
    var disk = CoreAdapter.LoadSave(savePath)!; bool inSave = Enumerable.Range(0, 30).Any(i => StoredPokemon.Bytes(disk.GetBoxSlotAtIndex(0, i)).SequenceEqual(gone));
    bool inBank = BankStorage.ReadBox(box).Any(p => p is PK5 && StoredPokemon.Bytes(p).SequenceEqual(gone));
    Check("guardar, salvar, desfazer e fechar sem salvar: ele continua em algum lugar", inSave || inBank, List());
});
T("guardar e fechar sem salvar", () =>
{
    Run(() => vm.ImportFileAsync(S(20), Export(New(147, 0xB7)))); Run(() => vm.MoveSlotAsync(S(20), bank.Slots[8], Move)); Run(() => vm.CloseTabAsync(vm.ActiveTab!), true);
    Check("guardado no Bank e save fechado sem salvar: o guardado fica", BankStorage.ReadSlot(box, 8) is { Species: 147 }, List());
    string Export(PKM pk) { var f = Path.Combine(work, "imp.pk5"); CoreAdapter.ExportEntity(pk, f); return f; }
});
T("troca de aba", () =>
{
    var second = MakeSave("saves", "White.sav", GameVersion.W); var files = Files(); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move));
    vm.Open(second); Pump(); Run(() => vm.SwitchToAsync(vm.OpenSaves[0])); vm.CurrentPage = bank; Undo();
    Check("trocar de aba e voltar: desfazer ainda devolve os dois lados", Same(Files(), files) && S(10).IsEmpty, List());
    Redo(); Run(() => vm.SwitchToAsync(vm.OpenSaves[1])); bool ok = false; Run(async () => ok = await vm.ConfirmCloseAsync(), true);
    Check("fechar o app com a mudança em outra aba: o original volta", ok && Same(Files(), files), List());
});
T("recarregar do disco", () =>
{
    var files = Files(); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); Run(() => vm.ReloadAsync(savePath), true);
    Check("recarregar o save do disco: o original volta ao Bank", Same(Files(), files) && S(10).IsEmpty, List());
});
foreach (var what in new[] { "trazer", "trocar" })
    T("encerrado: " + what, () =>
    {
        var files = Files(); Crash(what);
        Check($"app encerrado depois de {what}: o original volta ao abrir", files.Values.All(v => Has(v) == 1), List());
        Check($"app encerrado depois de {what}: avisa o que voltou", vm.HasNotice);
        var again = Files(); Boot(); Run(() => vm.StartupAsync(null, null, false), false); Check($"app encerrado depois de {what}: não repete na abertura seguinte", Same(Files(), again));
    });
T("encerrado: guardar", () => { var files = Files(); Crash("guardar"); Check("app encerrado depois de guardar: o guardado continua no Bank", BankStorage.ReadSlot(box, 8) is { Species: 25 } && files.Values.All(v => Has(v) == 1), List()); });
T("encerrado: salvo", () => { var gone = Bytes(0); Crash("salvo"); Check("app encerrado depois de salvar: sem duplicar", Has(gone) == 0 && Sav().GetBoxSlotAtIndex(0, 10).Species == 16, List()); });
T("encerrado: salvo e desfeito", () => { Crash("salvo-desfeito"); Check("app encerrado depois de salvar e desfazer: o Pokémon continua no Bank ou no save", Sav().GetBoxSlotAtIndex(0, 0).Species == 25 || BankStorage.ReadBox(box).Any(p => p?.Species == 25), List()); });

// O app morre em cada passo da gravação: ao reabrir, nenhum original pode faltar nem sobrar arquivo temporário
foreach (var what in new[] { "trazer", "trocar", "guardar", "bank", "lote", "ordenar" })
    T("morto no meio: " + what, () =>
    {
        var files = Files(); var bad = new List<string>(); int step = 1;
        for (; step < 40; step++)
        {
            bool finished = Crash(what, step);
            foreach (var f in files) if (Has(f.Value) == 0) bad.Add($"passo {step}: falta {f.Key}");
            if (Directory.GetFiles(BankStorage.Root, "*.tmp", SearchOption.AllDirectories) is { Length: > 0 } temps) bad.Add($"passo {step}: {temps.Length} temporário(s)");
            if (Sav().GetBoxSlotAtIndex(0, 0).Species != 25) bad.Add($"passo {step}: o save mudou");
            BankVault.CloseAll(); Directory.Delete(BankStorage.Root, true); BankLinks.Reset(); bank.Reload(); box = bank.Boxes[0]; Fill();
            files = Files();
            if (finished) break;
        }
        Check($"app morto em cada um dos {step} passos ({what}): nenhum original falta", bad.Count == 0 && step is > 4 and < 40, string.Join("; ", bad.Take(6)));
    });
// Uma falha em cada passo, sem encerrar: tudo volta na hora
foreach (var what in new[] { "trazer", "trocar", "guardar", "bank", "lote", "anexar" })
    T("falha no meio: " + what, () =>
    {
        bank.AttachMode = what == "anexar"; var files = Files(); var save = SaveData(Sav()); var links = Links(); var bad = new List<string>(); int step = 1;
        for (; step < 40; step++)
        {
            int left = step; bool hit = false; vm.CloseNotice(); vm.ClearMarks();
            BankVault.Checkpoint = at => { if (at is "limpar" or "registrar") return; if (--left == 0) { hit = true; throw new IOException("falha de teste"); } };
            if (what == "lote") foreach (var i in new[] { 0, 1, 2 }) vm.ToggleMark(bank.Slots[i], false);
            int undo = vm.ActiveTab!.History.Count;
            Run(() => vm.MoveSlotAsync(what == "guardar" ? S(0) : bank.Slots[0], what switch { "trocar" => S(1), "guardar" => bank.Slots[8], "bank" => bank.Slots[1], _ => S(10) }, Move));
            BankVault.Checkpoint = null;
            if (!hit) break;
            if (Same(Files(), files) && SaveData(Sav()) == save && Links() == links && vm.ActiveTab!.History.Count == undo && vm.HasNotice) continue;
            bool late = SaveData(Sav()) != save || !Same(Files(), files); // depois de tudo no lugar, falhar ao limpar também tem de voltar
            bad.Add($"passo {step}: {(late ? "ficou pela metade" : "sem aviso ou histórico")} [{List()}] {vm.Status}");
            break;
        }
        Check($"falha em cada passo ({what}): os dois lados voltam", bad.Count == 0 && step > 3, string.Join("; ", bad));
    });
T("Gen 1 e 2", () =>
{
    var red = BlankSaveFile.Get(GameVersion.RD); red.OT = "DEMO"; var path = Path.Combine(work, "saves", "Red.sav");
    var pk = new PK1 { Species = 25, OriginalTrainerName = "DEMO", TID16 = 7, CurrentLevel = 20, Move1 = 84, Nickname = "RAIO", DV16 = 0x1234 }; pk.ResetPartyStats(); red.SetBoxSlotAtIndex(pk, 0, 0);
    File.WriteAllBytes(path, red.Write().ToArray()); red.Metadata.SetExtraInfo(path); var load = MainViewModel.SaveLoader; MainViewModel.SaveLoader = _ => red; vm.Open(path); MainViewModel.SaveLoader = load; vm.CurrentPage = bank; Pump(); var save = SaveGb(); var files = Files();
    Run(() => vm.MoveSlotAsync(S(0), bank.Slots[8], Move));
    Check("Gen 1: guardado com apelido e treinador", BankStorage.ReadSlot(box, 8) is PK1 { Species: 25, Nickname: "RAIO", OriginalTrainerName: "DEMO" }, vm.Status + " " + (BankStorage.ReadSlot(box, 8) is { } r ? $"{r.GetType().Name} {r.Species} {r.Nickname} {r.OriginalTrainerName}" : "vazio") + " x " + Sav().GetBoxSlotAtIndex(0, 0).Nickname); var stored = Files();
    Undo(); Check("Gen 1: desfazer devolve os dois lados", SaveGb() == save && Same(Files(), files)); Redo(); Check("Gen 1: refazer repete", Same(Files(), stored));
    Run(() => vm.MoveSlotAsync(bank.Slots[8], S(3), Move)); Check("Gen 1: volta ao save", S(3).Pkm is { Species: 25, Nickname: "RAIO" } && BankStorage.IsSlotFree(box, 8), vm.Status);
    Undo(); bank.AttachMode = true; Run(() => vm.MoveSlotAsync(bank.Slots[8], S(3), Move)); var results = BankLinks.Sync("", Sav()); // save em branco: sem arquivo de origem
    Check("Gen 1: atualizar anexado compara sem erro", results.Count == 1 && !results[0].Lost, string.Join("/", results.Select(r => r.Message)));
    string SaveGb() => string.Join(",", Enumerable.Range(0, 20).Select(i => Convert.ToHexString(StoredPokemon.Bytes(Sav().GetBoxSlotAtIndex(0, i)))));
});
T("Android: o arquivo original recusou", () =>
{
    var files = Files(); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); vm.QuickSave(); vm.MarkNotSaved(); Run(() => vm.CloseTabAsync(vm.ActiveTab!), true);
    Check("gravou só a cópia do app e fechou: o original volta ao Bank", Same(Files(), files), List());
});
T("pasta da operação presa", () =>
{
    // O registro da operação concluída some mesmo com a pasta presa: a próxima abertura não pode devolver um Pokémon que já chegou ao save.
    var gone = Bytes(0); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); var blob = Directory.GetFiles(Path.Combine(BankStorage.Root, ".guardados"), "*", SearchOption.AllDirectories).First(f => !f.EndsWith(".lock") && File.ReadAllBytes(f).SequenceEqual(gone));
    using (new FileStream(blob, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) vm.QuickSave();
    BankVault.CloseAll(); BankLinks.Reset(); Boot(); Run(() => vm.StartupAsync(null, null, openLast: false), false); OpenBank(savePath);
    Check("operação concluída com a pasta presa não volta na próxima abertura", Has(gone) == 0 && S(10).Pkm?.Species == 16, List());
});
T("excluir caixa e banco", () =>
{
    Task Cmd(System.Windows.Input.ICommand c) { c.Execute(null); return Task.CompletedTask; }
    BankStorage.CreateBox(bank.SelectedBank!, "Nova"); bank.Reload(); bank.BoxIndex = bank.Boxes.Count - 1; Pump(); var nova = bank.CurrentBox!;
    var stray = Path.Combine(nova.Folder, "guardado por fora.pk4"); File.WriteAllBytes(stray, Bytes(0));
    Run(() => Cmd(bank.DeleteBoxCommand), false); Check("caixa sem slots ocupados, mas com um arquivo: pergunta antes de apagar", File.Exists(stray), List());
    File.Delete(stray); BankStorage.WriteSlot(nova, 0, BankStorage.ReadSlot(box, 0)!); bank.Reload(); bank.BoxIndex = bank.Boxes.Count - 1; Pump();
    Run(() => Cmd(bank.DeleteBoxCommand), (Func<bool>)(() => { File.Copy(BankStorage.GetSlotFile(box, 1)!, Path.Combine(nova.Folder, "02 Rattata.pk4")); return true; }));
    Check("chegou outro Pokémon durante a pergunta: a caixa não é apagada", Directory.Exists(nova.Folder) && Directory.GetFiles(nova.Folder).Length == 2, List());
    Run(() => Cmd(bank.DeleteBoxCommand), true); Check("sem mudança, a caixa é apagada", !Directory.Exists(nova.Folder));
    BankStorage.CreateBank("Outro"); bank.SelectedBank = "Outro"; bank.Reload(); Pump(); var other = BankStorage.GetBoxes("Outro")[0]; BankStorage.WriteSlot(other, 0, BankStorage.ReadSlot(box, 0)!);
    Run(() => Cmd(bank.DeleteBankCommand), (Func<bool>)(() => { File.Copy(BankStorage.GetSlotFile(box, 1)!, Path.Combine(other.Folder, "02 Rattata.pk4")); return true; }));
    Check("chegou outro Pokémon durante a pergunta: o banco não é apagado", Directory.Exists(other.Folder) && Directory.GetFiles(other.Folder).Length == 2, List());
});
T("cópia passageira de outro programa", () =>
{
    var temp = Path.Combine(box.Folder, "01 AAA.PK4.tmp"); File.WriteAllBytes(temp, [1, 2, 3]); var gone = Bytes(0); bank.LoadBox(); Pump();
    Check("arquivo .tmp de outro programa não vira slot", bank.Slots[0].Pkm?.Species == 16, bank.Slots[0].Title);
    Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); Check("e não atrapalha mover", S(10).Pkm?.Species == 16 && Has(gone) == 0 && File.Exists(temp), vm.Status);
    Undo(); Check("nem desfazer", Has(gone) == 1 && File.Exists(temp), List());
});
T("duas janelas do app", () =>
{
    var gone = Bytes(0); Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move));
    using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [work, "janela"]) { RedirectStandardOutput = true })!; var output = other.StandardOutput.ReadToEnd(); other.WaitForExit();
    Check("outra janela aberta não devolve o que esta ainda tem a caminho", output.Contains("abriu") && Has(gone) == 0, List()); Undo(); Check("e o desfazer desta janela continua valendo", Has(gone) == 1 && S(10).IsEmpty, List());
});

// ---- 5. Outro save
OtherSaveViewModel Other(string path) { Run(() => vm.OtherSave.OpenAsync(path, vm.OtherSave.MainPath)); bank.ShowOther = true; Pump(); return vm.OtherSave; }
T("lote misturado para o Bank", () =>
{
    var o = Other(MakeSave("outros", "White.sav", GameVersion.W)); var files = Files(); var (a, b) = (SaveData(Sav()), SaveData(o.Sav!));
    vm.ToggleMark(bank.Slots[0], false); vm.ToggleMark(S(0), false); vm.ToggleMark(o.Slots[1], false);
    Run(() => vm.MoveSlotAsync(S(0), bank.Slots[0], Move)); Check("lote do Bank e dos dois saves para o Bank", Files().Count == 6 && S(0).IsEmpty && o.Slots[1].IsEmpty, vm.Status + " " + List());
    Undo(); Run(() => { o.UndoCommand.Execute(null); return Task.CompletedTask; }); Check("desfazer dos dois saves tira os dois do Bank e devolve aos saves", Files().Count == 4 && SaveData(Sav()) == a && SaveData(o.Sav!) == b, List());
    Check("e os do Bank continuam todos", files.Values.All(v => Has(v) == 1), List());
});
T("lote misturado para o save", () =>
{
    var o = Other(MakeSave("outros", "White.sav", GameVersion.W)); var files = Files(); var (a, b) = (SaveData(Sav()), SaveData(o.Sav!)); int step = 1; var bad = new List<string>();
    for (; step < 40; step++)
    {
        int left = step; bool hit = false; vm.CloseNotice(); vm.ClearMarks(); foreach (var s in new[] { bank.Slots[0], bank.Slots[2], o.Slots[1], S(2) }) vm.ToggleMark(s, false);
        BankVault.Checkpoint = at => { if (at is "limpar" or "registrar") return; if (--left == 0) { hit = true; throw new IOException("falha de teste"); } };
        Run(() => vm.MoveSlotAsync(bank.Slots[0], S(10), Move)); BankVault.Checkpoint = null; if (!hit) break;
        if (!Same(Files(), files) || SaveData(Sav()) != a || SaveData(o.Sav!) != b) { bad.Add($"passo {step}: {List()}"); break; }
    }
    Check("lote do Bank e de dois saves: falha em cada passo devolve os três", bad.Count == 0 && step > 4, string.Join(";", bad));
    Check("lote do Bank e de dois saves para o save", Files().Count == 2 && o.Slots[1].IsEmpty && Enumerable.Range(10, 4).All(i => !S(i).IsEmpty), vm.Status);
    Undo(); Run(() => { o.UndoCommand.Execute(null); return Task.CompletedTask; }); Check("desfazer dos dois devolve tudo", Same(Files(), files) && SaveData(Sav()) == a && SaveData(o.Sav!) == b, List());
});
T("troca entre dois saves", () =>
{
    var second = MakeSave("outros", "White.sav", GameVersion.W); var o = Other(second); var back = StoredPokemon.Bytes(o.Slots[1].Pkm!); var went = StoredPokemon.Bytes(S(0).Pkm!);
    Run(() => vm.MoveSlotAsync(S(0), o.Slots[1], Move)); Run(o.SaveAsync); Run(() => vm.CloseTabAsync(vm.ActiveTab!), true);
    var stored = BankStorage.ReadBox(box).Concat(BankStorage.GetBoxes(bank.SelectedBank!).SelectMany(BankStorage.ReadBox)).OfType<PK5>().Select(StoredPokemon.Bytes).ToList();
    Check("troca entre saves, só o destino salvo: o que voltaria à origem vai para o Bank", stored.Any(s => s.SequenceEqual(back)), List());
    Check("troca entre saves, só o destino salvo: o que foi está no destino", CoreAdapter.LoadSave(second)!.GetBoxSlotAtIndex(0, 1).Species == 25);
});
T("mudar durante a gravação do outro save", () =>
{
    var o = Other(MakeSave("outros", "White.sav", GameVersion.W)); void Send(int slot) { vm.ClearMarks(); vm.ToggleMark(bank.Slots[slot], false); vm.ToggleMark(bank.Slots[slot + 1], false); Run(() => vm.MoveSlotAsync(bank.Slots[slot], o.Slots[10 + slot], Move)); }
    Send(0); var saving = o.SaveAsync(); Send(2); Run(() => saving);
    Check("mudança feita enquanto o outro save era gravado continua pendente", o.IsDirty); Run(o.CloseAsync, true);
    Check("e volta ao Bank ao fechar sem salvar", Files().Count == 2 && !BankStorage.IsSlotFree(box, 2) && !BankStorage.IsSlotFree(box, 3), List());
});
T("lote Bank → outro save", () =>
{
    var o = Other(MakeSave("outros", "White.sav", GameVersion.W)); var files = Files(); foreach (var i in new[] { 0, 1 }) vm.ToggleMark(bank.Slots[i], false);
    Run(() => vm.MoveSlotAsync(bank.Slots[0], o.Slots[10], Move)); Check("lote Bank → outro save: foi", !o.Slots[10].IsEmpty && Files().Count == 2, vm.Status);
    Run(() => { o.UndoCommand.Execute(null); return Task.CompletedTask; }); Check("lote Bank → outro save: o desfazer do painel devolve ao Bank", Same(Files(), files) && o.Slots[10].IsEmpty, List());
    Run(() => { o.RedoCommand.Execute(null); return Task.CompletedTask; }); Run(() => { o.CloseCommand.Execute(null); return Task.CompletedTask; }, true);
    Check("lote Bank → outro save: fechar sem salvar devolve ao Bank", Same(Files(), files), List());
});
T("entre dois saves", () =>
{
    var second = MakeSave("outros", "White.sav", GameVersion.W); var o = Other(second); var gone = StoredPokemon.Bytes(S(0).Pkm!);
    Run(() => vm.MoveSlotAsync(S(0), o.Slots[10], Move)); vm.QuickSave(); Run(() => { o.CloseCommand.Execute(null); return Task.CompletedTask; }, true);
    bool found = Enumerable.Range(0, 30).Any(i => StoredPokemon.Bytes(CoreAdapter.LoadSave(second)!.GetBoxSlotAtIndex(0, i)).SequenceEqual(gone)) || Directory.EnumerateFiles(BankStorage.Root, "*.pk5", SearchOption.AllDirectories).Any(f => !Path.GetRelativePath(BankStorage.Root, f).StartsWith('.') && File.ReadAllBytes(f).AsSpan(0, gone.Length).SequenceEqual(gone));
    Check("enviado a outro save, origem salva e destino fechado sem salvar: ele não some", found, List());
});
T("mesmo arquivo nos dois lados", () =>
{
    var second = MakeSave("saves", "White.sav", GameVersion.W); vm.Open(second); Pump(); // Black fica numa aba de trás
    Run(() => vm.OtherSave.OpenAsync(savePath, vm.OtherSave.MainPath));
    Check("um save já aberto em outra aba não abre também no painel (o último a salvar apagaria o outro)", vm.OtherSave.Sav is null, vm.Status);
    var third = MakeSave("outros", "Third.sav"); Other(third); vm.CurrentPage = bank; Run(() => vm.MoveSlotAsync(S(0), vm.OtherSave.Slots[10], Copy)); int tabs = vm.OpenSaves.Count;
    Run(() => vm.OpenAsync(third)); Check("o save do painel, com mudanças, não abre numa aba", vm.OpenSaves.Count == tabs, vm.Status);
});

// ---- 6. Vínculos, atualização e arquivos de apoio
T("anexados.json estragado", () =>
{
    var index = Path.Combine(BankStorage.Root, "anexados.json"); BankLinks.Attach(BankStorage.ReadSlot(box, 0)!, savePath, "Black"); var half = File.ReadAllText(index)[..40]; File.WriteAllText(index, half); BankLinks.Reset();
    BankLinks.Attach(BankStorage.ReadSlot(box, 1)!, savePath, "Black");
    Check("lista de anexados ilegível: a antiga é guardada antes de gravar outra", Directory.GetFiles(BankStorage.Root, "anexados*").Any(f => File.ReadAllText(f) == half));
});
T("atualizar anexados", () =>
{
    BankStorage.WriteSlot(box, 5, New(25, 0xA1)); var pk = BankStorage.ReadSlot(box, 5)!; var before = Bytes(5); BankLinks.Attach(pk, savePath, "Black");
    var played = New(26, 0xA1); played.CurrentLevel = 40; played.RefreshChecksum(); Sav().SetBoxSlotAtIndex(played, 0, 0);
    BankLinks.Sync(savePath, Sav());
    Check("atualizar anexado: a versão do jogo entra", BankStorage.ReadSlot(box, 5) is { Species: 26 });
    Check("atualizar anexado: a versão anterior fica guardada", Directory.EnumerateFiles(BankStorage.Root, "*", SearchOption.AllDirectories).Any(f => File.ReadAllBytes(f).SequenceEqual(before)));
});
T("importação interrompida", () =>
{
    var files = Files(); Directory.Move(BankStorage.Root, BankStorage.Root + ".antiga"); BankLinks.Reset();
    Boot(); Run(() => vm.StartupAsync(null, null, false), false); OpenBank(savePath);
    Check("importação de dados interrompida na troca de pastas: o Bank anterior volta", Same(Files(), files), List());
});
T("gravação do save interrompida", () =>
{
    var link = Path.Combine(work, "leitura"); var disk = File.ReadAllBytes(savePath);
    Run(() => vm.MoveSlotAsync(S(0), S(20), Move)); bool ok = vm.QuickSave();
    Check("salvar não deixa arquivo temporário para trás", ok && Directory.GetFiles(Path.GetDirectoryName(savePath)!).Length == 1, string.Join(", ", Directory.GetFiles(Path.GetDirectoryName(savePath)!)));
    Check("salvar grava o save inteiro", CoreAdapter.LoadSave(savePath)!.GetBoxSlotAtIndex(0, 20).Species == 25);
});
Console.WriteLine(fails == 0 ? $"TUDO OK ({count} conferências)" : $"{fails} FALHA(S) de {count}");
return fails;
