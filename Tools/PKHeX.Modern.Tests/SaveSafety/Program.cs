// O app encerrado em cada passo da gravação de um save: nenhum Pokémon a caminho entre o Bank, o save aberto e o outro save
// pode ficar sem uma cópia recuperável. Cada encerramento é um processo de verdade, morto sem fechar nem compensar nada, e
// quem confere é outro processo. Só dados sintéticos, em pastas temporárias.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

// Sem o cenário no segundo argumento: roda todos, cada um num processo e na sua pasta, oito por vez.
if (args.Length == 1)
{
    int next = 0, bad = 0, passed = 0; bool ended = false; var gate = new object();
    var workers = Enumerable.Range(0, Math.Min(8, Environment.ProcessorCount)).Select(_ => Task.Run(() =>
    {
        while (true)
        {
            int n; lock (gate) { if (ended) return; n = ++next; }
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [args[0], $"#{n}"]) { RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 })!;
            var text = p.StandardOutput.ReadToEnd(); p.WaitForExit();
            lock (gate)
            {
                if (text.Contains("SEM CENÁRIO")) { ended = true; return; }
                passed += text.Split('\n').Count(l => l.StartsWith("OK ")); if (p.ExitCode != 0 || !text.Contains("TUDO OK")) bad++;
                Console.WriteLine(string.Join('\n', text.TrimEnd().Split('\n').Where(l => !l.StartsWith("TUDO OK"))));
            }
        }
    })).ToArray();
    Task.WaitAll(workers);
    Console.WriteLine(bad == 0 ? $"TUDO OK: {passed} conferências" : $"{bad} CENÁRIO(S) COM FALHA, {passed} conferências certas");
    return bad;
}
Console.OutputEncoding = System.Text.Encoding.UTF8;
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();

int fails = 0, count = 0;
void Check(string name, bool ok, string detail = "") { count++; Console.WriteLine($"{(ok ? "OK" : "FAIL")} {name}{(ok || detail.Length == 0 ? "" : " | " + detail)}"); if (!ok) fails++; }
void Pump() { for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }

string work = "";
MainViewModel vm = null!;
BankPageViewModel bank = null!;
Window? window = null;
MainView? view = null;
var store = new Store();
string Local(string name) => Path.Combine(work, "saves", name);
string Doc(string name) => Path.Combine(work, "provedor", name);

void Wait(Func<bool> done, bool answer = true)
{
    var end = DateTime.UtcNow.AddSeconds(30);
    while (DateTime.UtcNow < end)
    {
        Pump();
        if (vm?.Dialog is { } d) { d.Complete(answer); Pump(); continue; }
        if (done()) return;
        System.Threading.Thread.Sleep(2);
    }
    throw new TimeoutException();
}
void Run(Func<Task> start, bool answer = true) { var t = start(); Wait(() => t.IsCompleted, answer); t.GetAwaiter().GetResult(); Pump(); }

PK4 Old(ushort species, uint pid)
{
    var pk = new PK4 { Species = species, PID = pid, Version = GameVersion.Pt, OriginalTrainerName = "DEMO", TID16 = 7, Language = 2, Ball = 4, MetLevel = 5, MetLocation = 20, CurrentLevel = 10, Move1 = 33, Move2 = 15, HeldItem = 1, ShinyLeaf = 3 };
    pk.Nickname = SpeciesName.GetSpeciesNameGeneration(species, 2, 4); pk.HealPP(); pk.RefreshChecksum(); return pk;
}
PK5 New(ushort species, uint pid)
{
    var pk = new PK5 { Species = species, PID = pid, Version = GameVersion.B, OriginalTrainerName = "DEMO", TID16 = 9, Language = 2, Ball = 4, MetLevel = 5, MetLocation = 20, CurrentLevel = 12, Move1 = 33 };
    pk.Nickname = SpeciesName.GetSpeciesNameGeneration(species, 2, 5); pk.HealPP(); pk.RefreshChecksum(); return pk;
}
byte[] MakeSave(GameVersion version, uint first)
{
    var sav = BlankSaveFile.Get(version); sav.OT = "DEMO";
    for (int i = 0; i < 3; i++) sav.SetBoxSlotAtIndex(New((ushort)(25 + (i * 27)), first + (uint)i), 0, i);
    sav.SetPartySlotAtIndex(New(498, first + 5), 0);
    return sav.Write().ToArray();
}
var clock = Stopwatch.StartNew();
void Lap(string what) { if (Environment.GetEnvironmentVariable("PKHEX_TEMPOS") is not null) Console.WriteLine($"{clock.ElapsedMilliseconds,6} ms {what}"); }
void Folders()
{
    SaveBackup.Folder = Path.Combine(work, "app", "backups"); BankStorage.Root = Path.Combine(work, "app", "bank"); BankLinks.Reset();
}
// Um save local (Black), outro (White), os mesmos dois como documentos do provedor, um zip e quatro Pokémon da Gen 4 no Bank
void Setup()
{
    Directory.CreateDirectory(Path.Combine(work, "saves")); Directory.CreateDirectory(Path.Combine(work, "provedor")); Folders();
    foreach (var (name, version, first) in new[] { ("Black.sav", GameVersion.B, 0xA0u), ("White.sav", GameVersion.W, 0xB0u) })
    {
        var data = MakeSave(version, first); File.WriteAllBytes(Local(name), data); File.WriteAllBytes(Doc(name), data);
    }
    var zip = Doc("jksv.zip");
    using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
    {
        using (var o = archive.CreateEntry("main").Open()) o.Write(File.ReadAllBytes(Local("Black.sav")));
        using (var o = archive.CreateEntry("notas.txt").Open()) o.Write("preservar"u8);
        using (var o = archive.CreateEntry("segundo/main").Open()) o.Write(File.ReadAllBytes(Local("White.sav")));
    }
    File.Copy(zip, Local("jksv.zip"));
    var box = BankStorage.GetBoxes(BankStorage.GetBanks()[0])[0];
    for (int i = 0; i < 4; i++) BankStorage.WriteSlot(box, i, Old((ushort)(16 + (i * 3)), 0x11110000u + (uint)i));
}
void SetDocuments(Func<string, Func<byte[], Task>?> find) => vm.DocumentFor = vm.OtherSave.DocumentFor = find;
void Boot(bool withView)
{
    Folders();
    MainView.Documents = new MobileDocuments(Path.Combine(work, "app", "privado"));
    vm = new MainViewModel(new AppSettings { CheckForUpdates = false, AskLegalizeOnClick = false }) { LegalMode = false };
    bank = vm.Bank;
    window?.Close(); window = null; view = null;
    // A mesma ligação da MainView, sem montar a tela em cada processo (os cenários "doc" e "como" usam a tela de verdade).
    if (!withView) { SetDocuments(path => MainView.Documents.Find(path) is { } doc ? data => MainView.Documents.SaveAsync(doc, data, store.Provider) : null); return; }
    // Presa à janela, mas sem desenhar: é o mesmo código de Salvar, sem os segundos de montar a tela em cada processo.
    view = new MainView { DataContext = vm, IsVisible = false };
    window = new Window { Width = 1100, Height = 720, Content = view };
    store.Attach(window); window.Show(); Pump(); Lap("janela");
}
string Import(string name)
{
    var t = MainView.Documents!.ImportAsync(store.File(Doc(name))); Wait(() => t.IsCompleted); return t.Result.Path;
}
void Open(string path) { Lap("abrir"); vm.Open(path); vm.CurrentPage = bank; Pump(); Lap("aberto"); }
SlotViewModel S(int i) => vm.Boxes.Slots[i];
void MoveBank(int to, params int[] from) { Mark(from.Select(i => bank.Slots[i])); Run(() => vm.MoveSlotAsync(bank.Slots[from[0]], S(to), DropMode.Move)); }
void Mark(IEnumerable<SlotViewModel> slots) { vm.ClearMarks(); if (slots.Count() > 1) foreach (var s in slots) vm.ToggleMark(s, false); }
void Key(Key key) { view!.HandleKey(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = KeyModifiers.Control }); Pump(); }
bool ViewBusy() => (bool)typeof(MainView).GetField("_saving", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
void Save() { if (view is null) { Run(() => vm.SaveToSourceAsync(vm.QuickSavePath!)); return; } Key(Avalonia.Input.Key.S); Wait(() => !ViewBusy()); }
void SaveAs(string name) { store.NextSave = store.File(Doc(name), create: true); Key(Avalonia.Input.Key.E); Wait(() => !ViewBusy(), answer: true); }
OtherSaveViewModel Other(string path) { Run(() => vm.OtherSave.OpenAsync(path, vm.OtherSave.MainPath)); Pump(); return vm.OtherSave; }

// O que está guardado de verdade: os arquivos do usuário (nunca a cópia privada nem temporários) e o Bank que ele vê
Dictionary<uint, int> InFile(string path)
{
    var found = new Dictionary<uint, int>();
    SaveFile? sav = null;
    try { sav = path.EndsWith(".zip") ? ZipSaves.Load(ZipSaves.Combine(path, "main")) : CoreAdapter.LoadSave(path); } catch (Exception) { }
    if (sav is null || !sav.ChecksumsValid) return found;
    foreach (var pk in Enumerable.Range(0, sav.BoxCount * sav.BoxSlotCount).Select(i => sav.GetBoxSlotAtIndex(i / sav.BoxSlotCount, i % sav.BoxSlotCount)).Concat(sav.PartyData).Where(p => p.Species != 0))
        found[pk.PID] = found.GetValueOrDefault(pk.PID) + 1;
    return found;
}
List<(string Name, byte[] Data)> BankFiles() => [.. Directory.EnumerateFiles(BankStorage.Root, "*.pk*", SearchOption.AllDirectories).Where(f => !ForeignTemp.Is(f)) // Isolation.cs: registra o que ignora
    .Where(f => !Path.GetRelativePath(BankStorage.Root, f).StartsWith('.') && !SafeFile.IsTemp(f)).Select(f => (Path.GetRelativePath(BankStorage.Root, f), File.ReadAllBytes(f)))];
uint PidOf(byte[] data) => EntityFormat.GetFromBytes(data)?.PID ?? 0;

// ---- Processo filho: faz a operação e morre no passo pedido, como o sistema encerrando o app
int left = -1;
string last = "";
void Step(string at)
{
    if (left < 0 || --left != 0) return;
    Console.WriteLine("morto em " + at); Console.Out.Flush(); Process.GetCurrentProcess().Kill(); System.Threading.Thread.Sleep(-1);
}
void Arm(int step)
{
    Lap("pronto para salvar");
    left = step; store.Step = Step; BankVault.Checkpoint = Step;
    typeof(SafeFile).GetProperty("Checkpoint")?.SetValue(null, (Action<string>)Step);
}
if (args.Length > 1 && args[1] == "filho")
{
    work = args[0]; int step = int.Parse(args[3]); Lap("inicio");
    switch (args[2])
    {
        case "doc": case "doc-misto":
            Boot(args[2] == "doc"); Open(Import("Black.sav")); Transfer(args[2][3..].TrimStart('-')); Arm(step); Save(); break;
        case "como": Boot(true); Open(Local("Black.sav")); Transfer(""); Arm(step); SaveAs("Copia.sav"); break;
        case "zip": Boot(false); Open(ZipSaves.Combine(Import("jksv.zip"), "main")); Transfer(""); Arm(step); Save(); break;
        case "local": case "local-misto": Boot(false); Open(Local("Black.sav")); Transfer(args[2][5..].TrimStart('-')); Arm(step); vm.QuickSave(); break;
        case "local-zip": Boot(false); Open(ZipSaves.Combine(Local("jksv.zip"), "main")); Transfer(""); Arm(step); vm.QuickSave(); break;
        case "desfeito": Boot(false); Open(Local("Black.sav")); Transfer("guardar"); vm.QuickSave(); Run(() => { vm.UndoCommand.Execute(null); return Task.CompletedTask; }); Arm(step); vm.QuickSave(); break;
        // Entre dois saves: do aberto para o outro, do outro para o aberto e em lote; grava a origem e depois o destino
        case "entre": Boot(false); Open(Local("Black.sav")); { var o = Other(Local("White.sav")); Run(() => vm.MoveSlotAsync(S(0), o.Slots[10], DropMode.Move)); Arm(step); vm.QuickSave(); Run(o.SaveAsync); } break;
        case "entre-volta": Boot(false); Open(Local("Black.sav")); { var o = Other(Local("White.sav")); Run(() => vm.MoveSlotAsync(o.Slots[0], S(10), DropMode.Move)); Arm(step); Run(o.SaveAsync); vm.QuickSave(); } break;
        case "entre-lote": Boot(false); Open(Local("Black.sav")); { var o = Other(Local("White.sav")); Mark([S(0), S(1)]); Run(() => vm.MoveSlotAsync(S(0), o.Slots[10], DropMode.Move)); Arm(step); vm.QuickSave(); Run(o.SaveAsync); } break;
        case "entre-trocar": Boot(false); Open(Local("Black.sav")); { var o = Other(Local("White.sav")); Run(() => vm.MoveSlotAsync(S(0), o.Slots[1], DropMode.Move)); Arm(step); vm.QuickSave(); Run(o.SaveAsync); } break;
        case "entre-doc": Boot(false); Open(Import("Black.sav")); { var o = Other(Import("White.sav")); Run(() => vm.MoveSlotAsync(o.Slots[0], S(10), DropMode.Move)); Arm(step); Run(o.SaveAsync); Save(); } break;
        case "outro-bank": Boot(false); Open(Local("Black.sav")); { var o = Other(Local("White.sav")); Mark([bank.Slots[0], bank.Slots[1]]); Run(() => vm.MoveSlotAsync(bank.Slots[0], o.Slots[10], DropMode.Move)); Arm(step); Run(o.SaveAsync); } break;
        // Só os serviços, como no roteiro da segunda revisão: a origem vai para o disco e o app morre antes da confirmação
        case "servico": Folders(); Service(confirm: false); break;
        case "servico-confirmado": Folders(); Service(confirm: true); break;
        case "abrir": Folders(); Arm(step); BankVault.Recover(); break;
    }
    Console.WriteLine("fim"); Console.Out.Flush(); Process.GetCurrentProcess().Kill();
}
void Transfer(string kind)
{
    switch (kind)
    {
        // Lote do Bank para o save, troca entre os dois e do save para o Bank, tudo na mesma gravação
        case "misto": MoveBank(10, 0, 1); MoveBank(1, 2); Transfer("guardar"); break;
        case "guardar": Run(() => vm.MoveSlotAsync(S(0), bank.Slots[8], DropMode.Move)); break;
        default: MoveBank(10, 0); break;
    }
}
void Service(bool confirm)
{
    var (a, b) = (CoreAdapter.LoadSave(Local("Black.sav"))!, CoreAdapter.LoadSave(Local("White.sav"))!);
    var (ha, hb) = (new SlotHistory(a), new SlotHistory(b));
    var pk = a.GetBoxSlotAtIndex(0, 0);
    typeof(BankVault).GetMethod("BetweenSaves", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, ["mover", new PKM[] { pk }, ha, hb]);
    b.SetBoxSlotAtIndex(pk.Clone(), 0, 10); a.SetBoxSlotAtIndex(a.BlankPKM, 0, 0);
    var settle = BankVault.Saving(ha);
    CoreAdapter.ExportSave(a, Local("Black.sav"));
    if (confirm) settle();
}
bool Child(string scenario, int step)
{
    using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [work, "filho", scenario, step.ToString()]) { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8 })!;
    var err = p.StandardError.ReadToEndAsync(); var output = p.StandardOutput.ReadToEnd(); p.WaitForExit();
    bool finished = output.Contains("fim");
    if (!finished && !output.Contains("morto em")) throw new InvalidOperationException($"{scenario} passo {step}: o filho falhou: {output} {err.Result}");
    last = output.Trim().Split('\n')[^1].Trim();
    return finished;
}

int number = 0;
int wanted = args.Length > 1 && args[1].StartsWith('#') ? int.Parse(args[1][1..]) : 0;
var root = args[0];
void T(string name, Action body)
{
    if (++number != wanted) return;
    work = Path.Combine(root, $"{number:00}");
    try { body(); }
    catch (Exception ex) { Check(name + ": sem exceção", false, ex.GetType().Name + " " + ex.Message + " " + ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("PKHeX.Modern"))?.Trim()); }
}
void Fresh()
{
    if (Directory.Exists(work)) Directory.Delete(work, true);
    var model = work + "-modelo"; // montado uma vez por cenário
    if (!Directory.Exists(model)) { var to = work; work = model; Setup(); work = to; }
    foreach (var f in Directory.GetFiles(model, "*", SearchOption.AllDirectories)) { var to = Path.Combine(work, Path.GetRelativePath(model, f)); Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(f, to); }
    Folders();
}

// Morre em cada passo; outro processo (este) abre e confere. files: os arquivos do usuário que a gravação toca.
void Sweep(string scenario, uint[] pids, string[] files, bool exact, int min)
    => T("morto na gravação: " + scenario, () =>
    {
        var bad = new List<string>(); int step = 1, steps = 0; bool finished = false;
        for (; step < 90 && !finished; step++, steps++)
        {
            Fresh();
            var originals = BankFiles(); var before = files.ToDictionary(f => f, f => File.Exists(Path.Combine(work, f)) ? File.ReadAllBytes(Path.Combine(work, f)) : null);
            Lap("pronto"); finished = Child(scenario, step); Folders(); Lap("filho " + step);
            bool Damaged(string f) => File.Exists(Path.Combine(work, f)) && InFile(Path.Combine(work, f)).Count == 0;
            for (int round = 1; round <= 2; round++)
            {
                BankVault.Recover();
                var stored = BankFiles(); var inFiles = files.Select(f => InFile(Path.Combine(work, f))).ToList();
                foreach (var pid in pids)
                {
                    int inSaves = inFiles.Sum(f => f.GetValueOrDefault(pid)), inBank = stored.Count(s => PidOf(s.Data) == pid);
                    if (inSaves == 0 && inBank == 0)
                    {
                        // O documento morto no meio da gravação fica ilegível: o anterior inteiro tem de estar nos backups.
                        bool backup = files.Where(Damaged).Any(f => before[f] is { } old && Directory.EnumerateFiles(Path.Combine(work, "app"), "*", SearchOption.AllDirectories).Any(b => b.Contains("backups") && File.ReadAllBytes(b).AsSpan().SequenceEqual(old)) && MemoryHas(old, pid));
                        if (!backup) bad.Add($"passo {step} ({last}), abertura {round}: {pid:X} sumiu");
                    }
                    if (originals.FirstOrDefault(o => PidOf(o.Data) == pid) is { Data: { } data } && inSaves == 0 && !stored.Any(s => s.Data.AsSpan().SequenceEqual(data)))
                        bad.Add($"passo {step} ({last}), abertura {round}: {pid:X} voltou diferente do original");
                    bool untouched = files.All(f => before[f] is { } old && File.ReadAllBytes(Path.Combine(work, f)).AsSpan().SequenceEqual(old));
                    // O que o usuário guardou no Bank fica lá: enquanto o arquivo do save não muda, ele está nos dois.
                    bool kept = untouched && originals.All(o => PidOf(o.Data) != pid) && files.Any(f => MemoryHas(before[f]!, pid)) && inBank == 1;
                    if ((exact || finished || untouched) && inSaves + inBank != 1 && !kept)
                        bad.Add($"passo {step} ({last}), abertura {round}: {pid:X} tem {inSaves} no(s) save(s) e {inBank} no Bank");
                    else if (inSaves + inBank > 2) bad.Add($"passo {step} ({last}): {pid:X} repetido {inSaves + inBank} vezes");
                }
                foreach (var o in originals.Where(o => !pids.Contains(PidOf(o.Data)))) if (!stored.Any(s => s.Data.AsSpan().SequenceEqual(o.Data))) bad.Add($"passo {step}: {o.Name} do Bank mudou");
            }
            if (Leftovers() is { Length: > 0 } left) bad.Add($"passo {step} ({last}): sobrou temporário no Bank: {left}");
            Lap("conferido");
        }
        Check($"app morto em cada um dos {steps} passos ({scenario}): nada some e o que terminou não se repete", bad.Count == 0 && finished && steps >= min, $"{steps} passos, {bad.Count} problema(s): " + string.Join("; ", bad.Take(5)));
    });
// Todo “*.tmp” do Bank depois da recuperação, com o que ajuda a saber de quem é.
string Leftovers() => string.Join(", ", Directory.GetFiles(BankStorage.Root, "*.tmp", SearchOption.AllDirectories).Select(f => { var i = new FileInfo(f); return $"{Path.GetRelativePath(BankStorage.Root, f)} ({(SafeFile.IsTemp(f) ? "do app" : "alheio")}, {(i.Exists ? $"{i.Length} bytes, criado {i.CreationTime:HH:mm:ss.fff}, agora {DateTime.Now:HH:mm:ss.fff}" : "já sumiu")})"; }));
bool MemoryHas(byte[] save, uint pid) { var f = Path.Combine(work, "conferir.sav"); File.WriteAllBytes(f, save); if (save is [0x50, 0x4B, ..]) File.Move(f, f = f + ".zip", true); return InFile(f).ContainsKey(pid); }

#pragma warning disable CS0219
const string BlackDoc = "provedor/Black.sav", WhiteDoc = "provedor/White.sav", Black = "saves/Black.sav", White = "saves/White.sav";
const uint B0 = 0x11110000;
// ---- 1. Documentos do Android, pela tela de verdade (Ctrl+S e Ctrl+E) com um provedor simulado
Sweep("doc", [B0], [BlackDoc], exact: false, min: 5);
Sweep("doc-misto", [B0, B0 + 1, B0 + 2, 0xA1, 0xA0], [BlackDoc], exact: false, min: 5);
Sweep("como", [B0], ["provedor/Copia.sav"], exact: false, min: 5);
Sweep("zip", [B0], ["provedor/jksv.zip"], exact: false, min: 5);
// ---- 2. Entre dois saves: o roteiro da revisão, só com os serviços
foreach (var confirm in new[] { false, true })
    T("serviço entre dois saves", () =>
    {
        Fresh(); Child(confirm ? "servico-confirmado" : "servico", 0); Folders(); var returned = BankVault.Recover();
        int source = InFile(Local("Black.sav")).GetValueOrDefault(0xA0u), destination = InFile(Local("White.sav")).GetValueOrDefault(0xA0u);
        Check($"origem no disco e destino não ({(confirm ? "confirmada" : "morto antes de confirmar")}): o Pokémon volta para o Bank", source == 0 && destination == 0 && returned.Count == 1 && BankFiles().Count(f => PidOf(f.Data) == 0xA0) == 1, $"origem {source}, destino {destination}, voltaram {returned.Count}");
        Check("e não volta de novo na abertura seguinte", BankVault.Recover().Count == 0);
    });
// ---- 3. Arquivos locais e zip: o conteúdo do arquivo diz se a gravação aconteceu, então nada se repete em nenhum passo
Sweep("local", [B0], [Black], exact: true, min: 5);
Sweep("local-misto", [B0, B0 + 1, B0 + 2, 0xA1, 0xA0], [Black], exact: true, min: 5);
Sweep("local-zip", [B0], ["saves/jksv.zip"], exact: true, min: 5);
Sweep("desfeito", [0xA0], [Black], exact: true, min: 5);
// ---- 4. Entre dois saves, nos dois sentidos, em lote, em troca, com documentos, e do Bank para o outro save
Sweep("entre", [0xA0], [Black, White], exact: true, min: 9);
Sweep("entre-volta", [0xB0], [Black, White], exact: true, min: 9);
Sweep("entre-lote", [0xA0, 0xA1], [Black, White], exact: true, min: 9);
Sweep("entre-trocar", [0xA0, 0xB1], [Black, White], exact: false, min: 9);
Sweep("entre-doc", [0xB0], [BlackDoc, WhiteDoc], exact: false, min: 9);
Sweep("outro-bank", [B0, B0 + 1], [White], exact: true, min: 5);
// ---- 5. Cair de novo enquanto recupera: em cada passo, e várias vezes seguidas
foreach (var (scenario, pid) in new[] { ("servico", 0xA0u), ("local", B0) })
    T("cair recuperando: " + scenario, () =>
    {
        var bad = new List<string>(); int step = 1; bool finished = false;
        int Copies() => BankFiles().Count(f => PidOf(f.Data) == pid);
        for (; step < 60 && !finished; step++)
        {
            Fresh(); Child(scenario, 1); finished = Child("abrir", step); Folders(); BankVault.Recover(); BankVault.Recover();
            if (Leftovers() is { Length: > 0 } left) bad.Add($"passo {step} ({last}): sobrou temporário: {left}");
            if (Copies() != 1) bad.Add($"passo {step} ({last}): {Copies()} cópia(s)");
        }
        Check($"cair em cada um dos {step - 1} passos da recuperação ({scenario}) e abrir de novo: uma cópia, nem zero nem duas", bad.Count == 0 && finished && step > 4, string.Join("; ", bad.Take(5)));
        Fresh(); Child(scenario, 1); int falls = 0; for (int i = 1; i <= 8; i++) if (!Child("abrir", i)) falls++;
        Folders(); BankVault.Recover();
        Check($"cair {falls} vezes seguidas recuperando ({scenario}): uma cópia", Copies() == 1 && falls > 2, $"{Copies()} cópia(s)");
    });
// ---- 6. Falhas sem encerrar
void Live(string name, Action body) => T(name, () => { Fresh(); store = new Store(); try { Boot(true); body(); } finally { BankVault.Checkpoint = null; SafeFile.Checkpoint = null; } });
void CloseTab() { Run(() => vm.CloseTabAsync(vm.ActiveTab!)); }
bool Same(string a, byte[] b) => File.ReadAllBytes(a).AsSpan().SequenceEqual(b);
bool InBank(byte[] data) => BankFiles().Count(f => f.Data.AsSpan().SequenceEqual(data)) == 1;
int Reopened() { BankVault.CloseAll(); return BankVault.Recover().Count; }
Exception Full() => new IOException("There is not enough space on the disk", unchecked((int)0x80070070));

foreach (var document in new[] { false, true })
    Live("registro da intenção falha", () =>
    {
        var file = document ? Doc("Black.sav") : Local("Black.sav"); Open(document ? Import("Black.sav") : file);
        var original = BankFiles().First(f => PidOf(f.Data) == B0).Data; var disk = File.ReadAllBytes(file); Transfer("");
        BankVault.Checkpoint = at => { if (at == "intencao") throw Full(); }; Save(); BankVault.Checkpoint = null;
        Check($"sem conseguir registrar a intenção, o {(document ? "documento" : "save")} nem é tocado", Same(file, disk) && vm.IsDirty && vm.Notice is { IsError: true } n && n.Text.Contains("continua como estava"), vm.Notice?.Text ?? "sem aviso");
        Check("e o motivo aparece em palavras comuns", vm.Notice!.Text.Contains("espaço livre"), vm.Notice.Text);
        CloseTab(); Check("fechando sem salvar, o original volta byte a byte", InBank(original));
    });
foreach (var (what, at, error) in new (string, string, Func<Exception>)[] { ("sem espaço no meio da gravação", "metade", Full), ("o provedor recusou abrir para gravar", "abrir", () => new IOException("negado")) })
    foreach (var restores in new[] { true, false })
        Live("documento: " + what, () =>
        {
            Open(Import("Black.sav")); var original = BankFiles().First(f => PidOf(f.Data) == B0).Data; var disk = File.ReadAllBytes(Doc("Black.sav")); Transfer("");
            (store.FailAt, store.Error, store.Times) = (at, error, restores ? 1 : int.MaxValue); Save(); store.FailAt = null;
            bool same = Same(Doc("Black.sav"), disk), damaged = at == "metade" && !restores;
            Check($"{what}{(restores ? "" : ", e nem o anterior volta")}: continua por salvar e avisa", vm.IsDirty && vm.Notice is { IsError: true } && same == !damaged, $"igual {same}; {vm.Notice?.Text}");
            if (damaged) Check("o documento anterior inteiro está nos backups", Directory.EnumerateFiles(Path.Combine(work, "app", "privado", "document-backups"), "*", SearchOption.AllDirectories).Any(f => Same(f, disk)));
            if (restores) { Save(); Check("salvar de novo depois da falha funciona", !vm.IsDirty && InFile(Doc("Black.sav")).ContainsKey(B0), vm.Status); CloseTab(); Check("e o original não volta repetido", !InBank(original) && Reopened() == 0); }
            else { CloseTab(); Check("fechando sem salvar, o original volta byte a byte", InBank(original) && Reopened() == 0); }
        });
Live("permissão revogada", () =>
{
    Open(Import("Black.sav")); var original = BankFiles().First(f => PidOf(f.Data) == B0).Data; var disk = File.ReadAllBytes(Doc("Black.sav")); Transfer("");
    (store.FailAt, store.Error) = ("ler", () => new UnauthorizedAccessException("revogado")); Save(); store.FailAt = null;
    Check("permissão revogada: nada muda, continua por salvar e avisa", Same(Doc("Black.sav"), disk) && vm.IsDirty && vm.Notice?.Text.Contains("sem permissão") == true, vm.Notice?.Text ?? "");
    Check("permissão revogada: a cópia privada também não muda", Same(vm.ActiveTab!.Path, disk));
    CloseTab(); Check("permissão revogada e aba fechada: o original volta byte a byte", InBank(original));
});
Live("Salvar como: cancelar e falhar", () =>
{
    Open(Import("Black.sav")); var gone = BankFiles().First(f => PidOf(f.Data) == B0).Data; Transfer("");
    store.NextSave = null; Key(Avalonia.Input.Key.E); Wait(() => !ViewBusy()); Check("cancelar o Salvar como: continua por salvar, sem aviso de erro", vm.IsDirty && vm.Notice is not { IsError: true });
    Save(); Check("depois de cancelar, Salvar grava", !vm.IsDirty && InFile(Doc("Black.sav")).ContainsKey(B0));
    store.PickerError = new IOException("seletor falhou"); Key(Avalonia.Input.Key.E); Wait(() => !ViewBusy()); store.PickerError = null;
    Check("falha antes de gravar não desfaz a gravação anterior já confirmada", !vm.IsDirty && vm.Notice is { IsError: true });
    var target = Doc("Existe.sav"); File.WriteAllBytes(target, File.ReadAllBytes(Doc("White.sav"))); var disk = File.ReadAllBytes(target);
    store.NextSave = store.File(target); (store.FailAt, store.Times) = ("metade", 1); Key(Avalonia.Input.Key.E); Wait(() => !ViewBusy()); store.FailAt = null;
    Check("Salvar como por cima de outro documento falhou: o conteúdo dele volta", Same(target, disk));
    CloseTab(); Check("e o original não volta repetido", !InBank(gone) && Reopened() == 0);
});
Live("mudar durante a gravação", () =>
{
    Open(Import("Black.sav")); var second = BankFiles().First(f => PidOf(f.Data) == B0 + 1).Data; Transfer("");
    store.Gate = new(); Key(Avalonia.Input.Key.S); Wait(() => ViewBusy());
    Check("enquanto o documento não chega, o save não conta como salvo", vm.IsDirty && !InFile(Doc("Black.sav")).ContainsKey(B0)); MoveBank(11, 1);
    store.Gate.SetResult(); Wait(() => !ViewBusy()); store.Gate = null;
    var disk = InFile(Doc("Black.sav"));
    Check("o que mudou durante a gravação continua por salvar", vm.IsDirty && disk.ContainsKey(B0) && !disk.ContainsKey(B0 + 1) && vm.PendingActions.Count == 1, $"{vm.IsDirty} {vm.PendingActions.Count}");
    CloseTab(); Check("fechando sem salvar, volta só o que não chegou ao documento", InBank(second) && BankFiles().All(f => PidOf(f.Data) != B0) && Reopened() == 0, string.Join(", ", BankFiles().Select(f => f.Name)));
});
Live("desfazer durante a gravação", () =>
{
    Open(Import("Black.sav")); var original = BankFiles().First(f => PidOf(f.Data) == B0).Data; Transfer("");
    store.Gate = new(); Key(Avalonia.Input.Key.S); Wait(() => ViewBusy()); Run(() => { vm.UndoCommand.Execute(null); return Task.CompletedTask; });
    store.Gate.SetResult(); Wait(() => !ViewBusy()); store.Gate = null;
    Check("desfeito durante a gravação: o original está no Bank e o save continua por salvar", InBank(original) && vm.IsDirty);
    Save(); Check("salvando de novo, ele fica só no Bank", InBank(original) && !InFile(Doc("Black.sav")).ContainsKey(B0) && !vm.IsDirty); CloseTab(); Check("e não se repete", InBank(original) && Reopened() == 0);
});
Live("trocar de aba durante a gravação", () =>
{
    Open(Import("Black.sav")); var (first, second) = (BankFiles().First(f => PidOf(f.Data) == B0).Data, BankFiles().First(f => PidOf(f.Data) == B0 + 1).Data); var a = vm.ActiveTab!; Transfer("");
    store.Gate = new(); Key(Avalonia.Input.Key.S); Wait(() => ViewBusy()); Open(Local("White.sav")); var b = vm.ActiveTab!; MoveBank(12, 1);
    store.Gate.SetResult(); Wait(() => !ViewBusy()); store.Gate = null;
    Check("a confirmação vale para a aba gravada, e não para a que está na tela", !a.IsDirty && b.IsDirty && vm.IsDirty && vm.ActiveTab == b, $"a {a.IsDirty} b {b.IsDirty}");
    CloseTab(); Check("fechando a outra aba sem salvar, só o dela volta", InBank(second) && !InBank(first));
    Check("a aba gravada aparece como salva", vm.ActiveTab == a && !vm.IsDirty && vm.PendingActions.Count == 0); CloseTab(); Check("e nada se repete", !InBank(first) && Reopened() == 0);
});
Live("fechar a aba durante a gravação", () =>
{
    Open(Import("Black.sav")); var gone = BankFiles().First(f => PidOf(f.Data) == B0).Data; Transfer("");
    store.Gate = new(); Key(Avalonia.Input.Key.S); Wait(() => ViewBusy()); var closing = vm.CloseTabAsync(vm.ActiveTab!); Pump();
    Check("fechar espera a gravação em andamento", !closing.IsCompleted && vm.OpenSaves.Count == 1); store.Gate.SetResult(); Wait(() => closing.IsCompleted && !ViewBusy());
    Check("depois fecha sem perguntar, e o original não se repete", vm.OpenSaves.Count == 0 && !InBank(gone) && InFile(Doc("Black.sav")).ContainsKey(B0) && Reopened() == 0);
});
Live("zip do provedor", () =>
{
    Open(ZipSaves.Combine(Import("jksv.zip"), "main")); Transfer(""); Key(Avalonia.Input.Key.E); Wait(() => !ViewBusy());
    using var zip = ZipFile.OpenRead(Doc("jksv.zip")); using var notes = new StreamReader(zip.GetEntry("notas.txt")!.Open());
    Check("gravar dentro do .zip chega ao documento e preserva o resto", InFile(Doc("jksv.zip")).ContainsKey(B0) && notes.ReadToEnd() == "preservar" && !vm.IsDirty && zip.Entries.Count == 3, vm.Status);
});
Live("dois saves do mesmo zip", () =>
{
    var zip = Local("jksv.zip"); Open(ZipSaves.Combine(zip, "main")); Transfer(""); var o = Other(ZipSaves.Combine(zip, "segundo/main")); Mark([bank.Slots[1], bank.Slots[2]]); Run(() => vm.MoveSlotAsync(bank.Slots[1], o.Slots[10], DropMode.Move));
    var other = o.SaveAsync(); Key(Avalonia.Input.Key.S); Wait(() => other.IsCompleted && !ViewBusy());
    uint At(string entry, int slot) => ZipSaves.Load(ZipSaves.Combine(zip, entry))!.GetBoxSlotAtIndex(0, slot).PID;
    Check("gravando ao mesmo tempo dois saves do mesmo .zip, os dois ficam", At("main", 10) == B0 && At("segundo/main", 10) == B0 + 1, $"{At("main", 10):X} {At("segundo/main", 10):X}");
});
Live("outro save num documento", () =>
{
    Open(Local("Black.sav")); var o = Other(Import("White.sav")); var pair = BankFiles().Where(f => PidOf(f.Data) is B0 or B0 + 1).Select(f => f.Data).ToArray();
    Mark([bank.Slots[0], bank.Slots[1]]); Run(() => vm.MoveSlotAsync(bank.Slots[0], o.Slots[10], DropMode.Move)); var disk = File.ReadAllBytes(Doc("White.sav"));
    (store.FailAt, store.Times) = ("abrir", 1); Run(o.SaveAsync); store.FailAt = null; Check("o documento do outro save recusou: continua por salvar", o.IsDirty && Same(Doc("White.sav"), disk) && Same(o.FilePath!, disk), vm.Status);
    store.Gate = new(); var saving = o.SaveAsync(); Pump(); Check("o outro save só conta como salvo quando o documento chega", o.IsDirty && !saving.IsCompleted);
    Run(() => vm.MoveSlotAsync(S(0), o.Slots[20], DropMode.Move)); store.Gate.SetResult(); Wait(() => saving.IsCompleted); store.Gate = null;
    var found = InFile(Doc("White.sav")); Check("o documento do outro save foi gravado, e a mudança do meio continua por salvar", found.ContainsKey(B0) && found.ContainsKey(B0 + 1) && !found.ContainsKey(0xA0) && o.IsDirty, vm.Status);
    Check("a pasta sincronizada não troca um save aberto no painel", vm.IsFileOpen(o.FilePath!));
    Run(o.CloseAsync); Check("fechado: o que chegou não volta, e o save de origem continua com o dele", pair.All(p => !InBank(p)) && InFile(Local("Black.sav")).ContainsKey(0xA0));
});
Live("fechar o app durante a gravação do outro save", () =>
{
    Open(Local("Black.sav")); var o = Other(Local("White.sav")); Run(() => vm.MoveSlotAsync(o.Slots[0], S(10), DropMode.Move));
    var saving = o.SaveAsync(); bool ok = false; Run(async () => ok = await vm.ConfirmCloseAsync()); Check("fechar o app espera o outro save", ok && saving.IsCompleted);
    Check("origem gravada e destino descartado: o Pokémon está no Bank uma vez", BankFiles().Count(f => PidOf(f.Data) == 0xB0) == 1 && !InFile(Local("White.sav")).ContainsKey(0xB0) && Reopened() == 0);
});
Live("registro antigo", () =>
{
    // info.json da versão anterior, sem a lista de gravações: continua sendo lido
    Open(Local("Black.sav")); var original = BankFiles().First(f => PidOf(f.Data) == B0).Data; Transfer(""); var info = Directory.GetFiles(Path.Combine(BankStorage.Root, ".guardados"), "info.json", SearchOption.AllDirectories).Single();
    var folder = Path.GetDirectoryName(Path.GetDirectoryName(info))!; var copy = Path.Combine(work, "antigo"); foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".lock"))) { var to = Path.Combine(copy, Path.GetRelativePath(folder, f)); Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(f, to); }
    CloseTab(); foreach (var f in BankFiles().Where(f => PidOf(f.Data) == B0)) File.Delete(Path.Combine(BankStorage.Root, f.Name));
    var target = Path.Combine(BankStorage.Root, ".guardados", "antiga"); Directory.CreateDirectory(Path.GetDirectoryName(target)!); Directory.Move(copy, target);
    foreach (var f in Directory.GetFiles(target, "info.json", SearchOption.AllDirectories)) File.WriteAllText(f, File.ReadAllText(f).Replace(",\"Writes\":[]", ""));
    Check("registro da versão anterior, sem intenções, ainda devolve o original", BankVault.Recover().Count == 1 && InBank(original));
});
if (wanted > number) { Console.WriteLine("SEM CENÁRIO"); return 0; }
Console.WriteLine(fails == 0 ? $"TUDO OK ({count} conferências)" : $"{fails} FALHA(S) de {count}");
return fails;

/// <summary>Provedor de documentos simulado: cada documento content:// é um arquivo no disco, gravado como o Android grava.</summary>
public sealed class Store
{
    public Action<string>? Step;
    /// <summary>Passo que falha ("ler", "abrir", "metade", "conferir") e com que erro; Times: quantas vezes.</summary>
    public string? FailAt; public Func<Exception>? Error; public int Times = int.MaxValue;
    /// <summary>Segura a gravação até ser liberada (para editar e trocar de aba no meio).</summary>
    public TaskCompletionSource? Gate;
    public IStorageFile? NextSave; public Exception? PickerError;
    private readonly IStorageProvider _provider; public IStorageProvider Provider => _provider;
    public Store() { _provider = DispatchProxy.Create<IStorageProvider, ProviderProxy>(); ((ProviderProxy)(object)_provider).Store = this; }
    public void Attach(TopLevel top)
    {
        var field = typeof(TopLevel).GetFields(BindingFlags.NonPublic | BindingFlags.Instance).First(f => f.FieldType == typeof(IStorageProvider));
        field.SetValue(top, _provider);
        if (top.StorageProvider != _provider) throw new InvalidOperationException("o provedor simulado não entrou na janela");
    }
    public IStorageBookmarkFile File(string path, bool create = false)
    {
        if (create && !System.IO.File.Exists(path)) System.IO.File.WriteAllBytes(path, []);
        var f = DispatchProxy.Create<IStorageBookmarkFile, DocumentProxy>(); (((DocumentProxy)(object)f).Store, ((DocumentProxy)(object)f).Disk) = (this, path); return f;
    }
    internal void At(string step)
    {
        Step?.Invoke("provedor:" + step);
        if (FailAt != step || Times-- <= 0) return;
        throw Error?.Invoke() ?? new IOException("falha de teste");
    }
}
public class ProviderProxy : DispatchProxy
{
    public Store Store = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        "OpenFileBookmarkAsync" => Task.FromResult<IStorageBookmarkFile?>(Store.File(new Uri((string)args![0]!).LocalPath.TrimStart('/'))),
        "SaveFilePickerAsync" => Store.PickerError is { } e ? Task.FromException<IStorageFile?>(e) : Task.FromResult(Store.NextSave),
        "get_CanSave" or "get_CanOpen" or "get_CanPickFolder" => true,
        _ => throw new NotSupportedException(method?.Name),
    };
}
public class DocumentProxy : DispatchProxy
{
    public Store Store = null!; public string Disk = "";
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        "get_Name" => Path.GetFileName(Disk), "get_Path" => new Uri("content://provedor/" + Disk.Replace('\\', '/')), "get_CanBookmark" => true,
        "SaveBookmarkAsync" => Task.FromResult<string?>("content://provedor/" + Disk.Replace('\\', '/')),
        "OpenReadAsync" => Read(), "OpenWriteAsync" => Write(), "Dispose" => null, _ => throw new NotSupportedException(method?.Name),
    };
    private async Task<Stream> Read() { await Task.Yield(); Store.At("ler"); return new MemoryStream(File.ReadAllBytes(Disk)); }
    private async Task<Stream> Write()
    {
        await Task.Yield();
        if (Store.Gate is { } gate) await gate.Task;
        Store.At("abrir");
        return new HalfStream(Store, File.Create(Disk)); // como o modo "wt" do Android: o documento fica vazio ao abrir
    }
}
/// <summary>Grava metade, passa por um passo e grava o resto.</summary>
public sealed class HalfStream(Store store, FileStream file) : Stream
{
    public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
    public override long Length => file.Length; public override long Position { get => file.Position; set => throw new NotSupportedException(); }
    public override void Flush() => file.Flush(true);
    public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException();
    public override void Write(byte[] b, int o, int c) { store.At("aberto"); file.Write(b, o, c / 2); file.Flush(true); store.At("metade"); file.Write(b, o + (c / 2), c - (c / 2)); file.Flush(true); store.At("gravado"); }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> b, System.Threading.CancellationToken t = default) { Write(b.ToArray(), 0, b.Length); return ValueTask.CompletedTask; }
    protected override void Dispose(bool disposing) { if (disposing) file.Dispose(); base.Dispose(disposing); }
}
