// Sair do app (idioma, importação, atualização, fechar), a pasta externa do Bank antes de reiniciar e a troca de Activity.
// Nada aqui reinicia de verdade: a chamada ao sistema é um contador.
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

if (args[0] == BankFolderCases.ChildArg) return await BankFolderCases.ChildAsync(args);
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var dir = args[0];
SaveBackup.Folder = Path.Combine(dir, "backups"); BankStorage.Root = Path.Combine(dir, "bank"); AppSettings.FilePath = Path.Combine(dir, "settings.json");
ThreadPool.SetMinThreads(64, 64); // os casos da pasta externa esperam o provedor em várias threads ao mesmo tempo
// Sem segundo argumento roda tudo; "bank", "guardas" ou "resto" roda só uma das partes (dá para rodar as três ao mesmo tempo).
var part = args.Length > 1 ? args[1] : ""; bool only = part is "bank" or "guardas", rest = part == "resto";
int fails = 0;
void Check(string name, bool ok, string detail = "") { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {name}{(ok || detail.Length == 0 ? "" : " | " + detail)}"); if (!ok) fails++; }
void Pump() { for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
bool Until(Func<bool> done, double seconds = 15) { var end = DateTime.UtcNow.AddSeconds(seconds); while (!done() && DateTime.UtcNow < end) { Pump(); Thread.Sleep(5); } return done(); }
T Await<T>(Task<T> t) { if (!Until(() => t.IsCompleted)) throw new TimeoutException(); return t.GetAwaiter().GetResult(); }
void Wait(Task t) { if (!Until(() => t.IsCompleted)) throw new TimeoutException(); t.GetAwaiter().GetResult(); }
// O RunJobs não dispara temporizadores: este usa o laço de eventos de verdade.
bool Loop(Func<bool> done) { for (int i = 0; i < 50 && !done(); i++) { using var cts = new CancellationTokenSource(100); Dispatcher.UIThread.MainLoop(cts.Token); } return done(); }
// Responde às perguntas na ordem e devolve os títulos; sem mais respostas, uma pergunta nova é uma falha.
List<string> Answer(MainViewModel m, Task? run, params bool[] answers)
{
    var titles = new List<string>(); int quiet = 0;
    var end = DateTime.UtcNow.AddSeconds(20);
    while (DateTime.UtcNow < end)
    {
        Pump();
        if (m.Dialog is { } d)
        {
            quiet = 0;
            if (titles.Count >= answers.Length) { titles.Add("INESPERADA: " + d.Title); d.Complete(false); continue; }
            titles.Add(d.Title); d.Complete(answers[titles.Count - 1]);
            continue;
        }
        if (run is not null ? run.IsCompleted : !m.IsWaiting && ++quiet > 5) break;
        Thread.Sleep(3);
    }
    if (run is { IsFaulted: true }) throw run.Exception!;
    return titles;
}
PKM Make(SaveFile s, ushort species) => EncounterDatabase.SearchEncounters(s, species, true).Where(e => e.Species == species && e is not MysteryGift)
    .Select(e => EncounterDatabase.ToEntity(s, e, out _)).First(p => p is { IsEgg: false } && new LegalityAnalysis(p).Valid)!;
var lib = Path.Combine(dir, "saves"); Directory.CreateDirectory(lib);
string NewSave(string name)
{
    var s = BlankSaveFile.Get(GameVersion.B); s.OT = "TESTE"; CoreAdapter.Activate(s);
    s.SetBoxSlotAtIndex(Make(s, 25), 0, 0); s.SetBoxSlotAtIndex(Make(s, 133), 0, 1); s.SetPartySlotAtIndex(Make(s, 495), 0);
    var p = Path.Combine(lib, name); File.WriteAllBytes(p, s.Write().ToArray()); return p;
}
var one = NewSave("um.sav"); var two = NewSave("dois.sav");
int restarts = 0; Action restart = () => restarts++;
MainViewModel NewVm() { File.Delete(AppSettings.FilePath); var s = AppSettings.Load(); s.CheckForUpdates = false; s.SavesFolder = lib; s.UiLanguage = "pt-BR"; s.LegalMode = false; return new MainViewModel(s); }
(MainViewModel, Window) Phone() { App.ShowShortcuts = false; App.MobileRestart = restart; restarts = 0; var m = NewVm(); m.IsTouchUI = true; var w = new Window { Content = new MobileShell(m), Width = 892, Height = 412 }; w.Show(); Pump(); return (m, w); }
void Edit(MainViewModel m, string nick = "EDITADO") { m.CurrentPage = m.Boxes; Wait(m.SelectSlotAsync(m.Boxes.Slots[0])); m.Editor!.Nickname = nick; Pump(); }
void Language(MainViewModel m, string code) => m.LanguageOptions.Single(l => l.Code == code).SelectCommand.Execute(null);
void EndWindow(Window w) { w.Content = null; w.Close(); BankVault.CloseAll(); }
const string Discard = "Descartar edição?", Unsaved = "Alterações não salvas";

// ---- 1. Edição não aplicada
if (!only)
{
    var (m, w) = Phone();
    Wait(m.OpenAsync(one)); Edit(m); m.OpenGuide(); m.Guide!.Step = 1; m.Settings.GuideState = "offered"; Pump();
    var (editor, tab, page, bytes) = (m.Editor, m.ActiveTab, m.CurrentPage, File.ReadAllBytes(one));
    Check("cenário: edição pendente com o save limpo", editor!.IsModified && !m.IsDirty && m.HasUnfinishedWork);
    Language(m, "en"); var asked = Answer(m, null, true, false);
    Check("idioma: pergunta pela edição antes de reiniciar", asked.Count == 2 && asked[1] == Discard, string.Join(" / ", asked));
    Check("cancelar: não reinicia e mantém a edição, a aba e a página", restarts == 0 && m.Editor == editor && editor.IsModified && editor.Nickname == "EDITADO" && m.ActiveTab == tab && m.CurrentPage == page);
    Check("cancelar: o guia fica como estava", m.HasGuide && m.Guide!.Step == 1 && m.Settings.GuideState == "offered" && AppSettings.Load().GuideState != AppSettings.GuidePending);
    Check("cancelar: o status diz que o idioma vale na próxima vez", m.Status == Loc.Find("en").Saved, m.Status);
    Language(m, "es"); asked = Answer(m, null, true, true);
    Check("aceitar: reinicia uma vez, e o guia volta no idioma novo", restarts == 1 && asked.SequenceEqual([asked[0], Discard]) && AppSettings.Load() is { GuideState: AppSettings.GuidePending, UiLanguage: "es" }, string.Join(" / ", asked));
    Check("o arquivo do save não foi tocado", File.ReadAllBytes(one).SequenceEqual(bytes));
    EndWindow(w);

    (m, w) = Phone(); Wait(m.OpenAsync(one)); m.CurrentPage = m.Boxes; Wait(m.SelectSlotAsync(m.Boxes.Slots[0]));
    Language(m, "en"); asked = Answer(m, null, true);
    Check("editor aberto sem mudança: nenhuma pergunta a mais", asked.Count == 1 && restarts == 1, string.Join(" / ", asked));
    EndWindow(w);

    (m, w) = Phone(); Wait(m.OpenAsync(one)); m.CurrentPage = m.Boxes; m.MoveSlot(m.Boxes.Slots[1], m.Boxes.Slots[5], false); Edit(m); editor = m.Editor;
    Language(m, "en"); asked = Answer(m, null, true, true, false);
    Check("save alterado e edição: as duas perguntas, e voltar na segunda mantém a edição", asked.Skip(1).SequenceEqual([Discard, Unsaved]) && restarts == 0 && m.Editor == editor && editor!.IsModified && m.IsDirty, string.Join(" / ", asked));
    bool? inner = null; var outer = m.ConfirmLeaveAsync(); Pump(); var second = m.ConfirmLeaveAsync(); Until(() => second.IsCompleted, 2); if (second.IsCompleted) inner = second.Result;
    Check("pedido repetido não derruba a pergunta aberta", inner == false && m.Dialog?.Title == Discard && !outer.IsCompleted);
    m.Dialog?.Complete(false); Check("e a primeira resposta vale", !Await(outer));
    // Atualização no Android: o instalador encerra o app
    int installs = 0; bool Install(string _) { installs++; return true; }
    Check("instalador ligado à confirmação", AutoUpdater.BeforeHandoff is not null); AutoUpdater.BeforeHandoff = m.ConfirmLeaveAsync;
    var hand = AutoUpdater.HandOffAsync("x.apk", Install); asked = [];
    while (!hand.IsCompleted) { Pump(); if (m.Dialog is { } d) { asked.Add(d.Title); d.Complete(false); } }
    Check("atualização: voltar não abre o instalador", hand.IsCanceled && installs == 0 && asked.SequenceEqual([Discard]) && m.Editor == editor && editor!.IsModified);
    hand = AutoUpdater.HandOffAsync("x.apk", Install); Answer(m, hand, true, true);
    Check("atualização: confirmar abre o instalador", installs == 1 && m.Editor == editor);
    AutoUpdater.BeforeHandoff = null; EndWindow(w);
}
{
    // Importar o backup do app
    var (m, w) = Phone(); m.Settings.Hardcore = true; var zip = AppTransfer.Export(m.Settings).Zip; m.Settings.Hardcore = false;
    var package = Path.Combine(dir, "pacote.zip"); File.WriteAllBytes(package, zip); m.PickTransferFile = () => Task.FromResult<string?>(package);
    Wait(m.OpenAsync(one)); Edit(m); var editor = m.Editor;
    var asked = Answer(m, m.ImportAppDataAsync(), true, false, true, false);
    Check("importar: o Hardcore do arquivo não derruba a edição, e reiniciar pergunta de novo", asked.Count == 4 && asked[1] == Discard && asked[3] == Discard && restarts == 0 && m.Editor == editor && editor!.IsModified && editor.Nickname == "EDITADO" && !m.Hardcore && !AppSettings.Load().Hardcore, string.Join(" / ", asked));
    m.Settings.Hardcore = false; zip = AppTransfer.Export(m.Settings).Zip; File.WriteAllBytes(package, zip);
    asked = Answer(m, m.ImportAppDataAsync(), true, true, true);
    Check("importar sem mudar o Hardcore: confirmar reinicia", asked.Count == 3 && asked[2] == Discard && restarts == 1, string.Join(" / ", asked));
    EndWindow(w);
}
{
    // Desktop: fechar a janela e reiniciar
    App.ShowShortcuts = true; App.MobileRestart = null; var m = NewVm(); var w = new MainWindow { DataContext = m, Width = 1200, Height = 800 }; bool closed = false; w.Closed += (_, _) => closed = true; w.Show(); Pump();
    Wait(m.OpenAsync(one)); Edit(m); var editor = m.Editor;
    w.Close(); var asked = Answer(m, null, false);
    Check("desktop: fechar com edição pendente pergunta, e voltar mantém", !closed && asked.SequenceEqual([Discard]) && m.Editor == editor && editor!.IsModified, string.Join(" / ", asked));
    Language(m, "en"); asked = Answer(m, null, true, false);
    Check("desktop: trocar o idioma também pergunta", asked.Count == 2 && asked[1] == Discard && !closed && editor!.IsModified, string.Join(" / ", asked));
    m.Help.RestartRequested!(); asked = Answer(m, null, false);
    Check("desktop: reiniciar na versão nova também pergunta", asked.SequenceEqual([Discard]) && !closed);
    editor!.ApplyCommand.Execute(null); Pump(); Wait(m.OpenAsync(two)); Pump();
    Check("cenário: aba ativa limpa, outra alterada", !m.IsDirty && m.OpenSaves.Count(t => t.IsDirty) == 1);
    w.Close(); asked = Answer(m, null, false);
    Check("desktop: a alteração em outra aba também segura o fechamento", !closed && asked.SequenceEqual([Unsaved]), string.Join(" / ", asked));
    w.Close(); asked = Answer(m, null, true); Check("desktop: confirmar fecha", closed);
}
// Gravação do save que não termina
{
    var (m, w) = Phone(); Wait(m.OpenAsync(one)); m.CurrentPage = m.Boxes; m.MoveSlot(m.Boxes.Slots[1], m.Boxes.Slots[6], false);
    var hold = new TaskCompletionSource(); m.DocumentFor = _ => _ => hold.Task; MainViewModel.LeaveTimeout = TimeSpan.FromSeconds(2); // folga para a máquina ocupada: desenhar a tela também leva tempo
    var saving = m.SaveToSourceAsync(one); Pump();
    var leave = m.ConfirmLeaveAsync(); Pump();
    Check("save no meio da gravação: a tela avisa que espera", m.IsWaiting && !leave.IsCompleted);
    var asked = Answer(m, leave, true, false);
    Check("gravação travada: pergunta em vez de esperar para sempre, e voltar fica no app", asked.Count == 2 && asked.All(t => t == "O save ainda está sendo gravado") && !leave.Result && !m.IsWaiting, string.Join(" / ", asked));
    leave = m.ConfirmLeaveAsync(); Pump(); hold.SetResult(); asked = Answer(m, leave);
    Check("gravação que termina: segue sem perguntar", leave.Result && asked.Count == 0 && Await(saving).Saved, string.Join(" / ", asked));
    EndWindow(w);
}

// ---- 2. Bank em pasta externa
if (!only)
{
    var s = BlankSaveFile.Get(GameVersion.B); CoreAdapter.Activate(s);
    var pk = Make(s, 25); var pkFile = Path.Combine(dir, "p.pk5"); CoreAdapter.ExportEntity(pk, pkFile); var pkBytes = File.ReadAllBytes(pkFile);
    var log = new List<string>(); int made = 0;
    (FakeFolder Remote, MobileBankFolders Folders, string Mirror, BankBox Box, IStorageProvider Provider, string Root) Setup()
    {
        var remote = new FakeFolder($"content://test/tree/{++made}", "Pasta" + made); remote.Add("a.pk5", pkBytes);
        var provider = DispatchProxy.Create<IStorageProvider, ProviderProxy>(); ((ProviderProxy)(object)provider).Folder = remote.Handle;
        var root = Path.Combine(dir, "privado" + made); var folders = new MobileBankFolders(root, log.Add) { Provider = () => provider };
        var mirror = Await(folders.AddAsync(provider))!; BankStorage.ExternalFolders = [mirror];
        return (remote, folders, mirror, new BankBox(mirror, "Caixa 1", 0), provider, root);
    }
    int Remote(FakeFolder f) => f.Files.Count(x => x.Bytes.SequenceEqual(pkBytes));
    var ms = TimeSpan.FromMilliseconds(400);

    var a = Setup(); a.Folders.PushDelay = TimeSpan.FromMinutes(5); BankStorage.ExternalChanged += a.Folders.QueuePush;
    BankStorage.WriteSlot(a.Box, 1, pk);
    Check("temporizador pendente: esperar leva a mudança já", a.Remote.Files.Count == 1 && Await(a.Folders.FlushAsync(TimeSpan.FromSeconds(10))) == BankFlush.Done && Remote(a.Remote) == 2);
    Check("sem nada na fila, não espera", a.Folders.FlushAsync(ms) is { IsCompleted: true, Result: BankFlush.Done });
    a.Folders.PushDelay = TimeSpan.FromMilliseconds(30); BankStorage.WriteSlot(a.Box, 2, pk);
    Check("sem reiniciar, o temporizador leva sozinho", Loop(() => Remote(a.Remote) == 3)); Wait(a.Folders.FlushAsync(ms));
    BankStorage.ExternalChanged -= a.Folders.QueuePush;

    // Lento: a escrita já começou e ainda não terminou
    var b = Setup(); var target = b.Remote.Get("a.pk5")!; var gate = new TaskCompletionSource(); target.HoldWrite = gate.Task;
    var newer = pk.Clone(); newer.Nickname = "NOVO"; newer.IsNicknamed = true; newer.RefreshChecksum(); newer.ResetPartyStats(); var nf = Path.Combine(dir, "n.pk5"); CoreAdapter.ExportEntity(newer, nf); var newBytes = File.ReadAllBytes(nf);
    var local = Path.Combine(b.Mirror, "a.pk5"); File.WriteAllBytes(local, newBytes); b.Folders.PushDelay = TimeSpan.Zero; b.Folders.QueuePush(b.Mirror);
    Check("cenário: envio em andamento, preso no provedor", Until(() => target.Writes == 1));
    var clock = System.Diagnostics.Stopwatch.StartNew(); var stuck = Await(b.Folders.FlushAsync(ms));
    Check("provedor travado: desiste no prazo, com a cópia do app intacta", stuck == BankFlush.TimedOut && clock.ElapsedMilliseconds < 3000 && File.ReadAllBytes(local).SequenceEqual(newBytes), $"{stuck} {clock.ElapsedMilliseconds} ms");
    b.Folders.BusyTimeout = TimeSpan.FromMilliseconds(100); log.Clear(); Wait(b.Folders.SyncAllAsync(b.Provider));
    Check("outra sincronização não fica presa atrás dela", log.Any(l => l.Contains("não respondeu")) && target.Writes == 1, string.Join(" / ", log));
    var late = b.Folders.FlushAsync(TimeSpan.FromSeconds(10)); Pump(); Check("provedor lento: espera o envio que já começou", !late.IsCompleted); gate.SetResult();
    Check("provedor lento: termina e a pasta recebe uma vez", Await(late) == BankFlush.Done && target.Bytes.SequenceEqual(newBytes) && target.Writes == 1);

    // Recusa
    var c = Setup(); var ro = c.Remote.Get("a.pk5")!; ro.ReadOnly = true; File.WriteAllBytes(Path.Combine(c.Mirror, "a.pk5"), newBytes); c.Folders.QueuePush(c.Mirror);
    Check("pasta que recusa: diz que falhou e guarda a cópia", Await(c.Folders.FlushAsync(TimeSpan.FromSeconds(10))) == BankFlush.Failed && File.ReadAllBytes(Path.Combine(c.Mirror, "a.pk5")).SequenceEqual(newBytes) && ro.Bytes.SequenceEqual(pkBytes));
    ro.ReadOnly = false; Check("a falha continua na fila e vai na próxima tentativa", Await(c.Folders.FlushAsync(TimeSpan.FromSeconds(10))) == BankFlush.Done && ro.Bytes.SequenceEqual(newBytes));

    // Teste do Codex (REVISAO-ANDROID-a8c496e48.md): desfazer depois de uma escrita interrompida
    {
        var z = Setup();
        var file = z.Remote.Get("a.pk5")!;
        var localPath = Path.Combine(z.Mirror, "a.pk5");
        file.DieAfter = 100;
        File.WriteAllBytes(localPath, newBytes);
        Check("falha parcial", !Await(z.Folders.PushAsync(z.Mirror, z.Provider)) && file.Bytes.Length == 100);
        file.DieAfter = null;
        File.WriteAllBytes(localPath, pkBytes);
        z.Folders.QueuePush(z.Mirror);
        var pending = Await(z.Folders.FlushAsync(TimeSpan.FromSeconds(10)));
        Check("desfazer repara a pasta", pending == BankFlush.Done && file.Bytes.SequenceEqual(pkBytes));
        Wait(new MobileBankFolders(z.Root, log.Add).SyncAllAsync(z.Provider));
        Check("reabrir conserva os dois arquivos", File.ReadAllBytes(localPath).SequenceEqual(pkBytes)
            && file.Bytes.SequenceEqual(pkBytes));
    }

    // Testes do Codex (REVISAO-CORRECAO-BANK.md): pasta privada ausente, corrompido do mesmo tamanho e saída com reparo pendente
    {
        var h = Setup();
        Directory.Move(h.Mirror, h.Mirror + "-reservada");
        Wait(h.Folders.SyncAllAsync(h.Provider));
        Check("pasta privada ausente preserva a externa", h.Remote.Get("a.pk5")?.Bytes.SequenceEqual(pkBytes) == true);

        var t = Setup();
        var tf = t.Remote.Get("a.pk5")!;
        tf.Bytes = [.. newBytes.AsSpan(0, 7), .. pkBytes.AsSpan(7)];
        Check("cenário com checksum inválido", EntityFormat.GetFromBytes(tf.Bytes.ToArray()) is not { ChecksumValid: true });
        Wait(t.Folders.SyncAllAsync(t.Provider));
        Check("preserva a cópia válida", File.ReadAllBytes(Path.Combine(t.Mirror, "a.pk5")).SequenceEqual(pkBytes));

        var u = Setup();
        var uf = u.Remote.Get("a.pk5")!;
        File.WriteAllBytes(Path.Combine(u.Mirror, "a.pk5"), newBytes);
        var block = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        u.Remote.Step = stage => {
            if (!stage.EndsWith("ler")) return Task.CompletedTask;
            started.TrySetResult();
            return block.Task;
        };
        uf.DieAfter = 100;
        var sync = u.Folders.SyncAllAsync(u.Provider);
        Wait(started.Task);
        var flush = u.Folders.FlushAsync(TimeSpan.FromSeconds(10));
        block.SetResult();
        Wait(sync);
        Check("saída não declara sucesso com arquivo parcial", Await(flush) != BankFlush.Done || uf.Bytes.SequenceEqual(newBytes));
    }

    // O processo morre no meio da escrita (o provedor fica com um pedaço); outra abertura do app sincroniza
    foreach (var cut in new[] { 0, 1, 100 })
    {
        var d = Setup(); var f = d.Remote.Get("a.pk5")!; f.DieAfter = cut; var mine = Path.Combine(d.Mirror, "a.pk5"); File.WriteAllBytes(mine, newBytes);
        Wait(d.Folders.PushAsync(d.Mirror, d.Provider)); Check($"cenário: {cut} byte(s) na pasta", f.Bytes.Length == cut);
        f.DieAfter = null; Wait(new MobileBankFolders(d.Root, log.Add).SyncAllAsync(d.Provider));
        Check($"escrita interrompida em {cut}: vale a cópia do app, e a pasta se recupera", File.ReadAllBytes(mine).SequenceEqual(newBytes) && f.Bytes.SequenceEqual(newBytes));
        f.DieAfter = cut; File.WriteAllBytes(mine, pkBytes); Wait(d.Folders.PushAsync(d.Mirror, d.Provider)); f.DieAfter = null; File.Delete(mine);
        Wait(new MobileBankFolders(d.Root, log.Add).SyncAllAsync(d.Provider));
        Check($"escrita interrompida em {cut} e Pokémon apagado no app: o pedaço não volta para o Bank", !File.Exists(mine) && d.Remote.Get("a.pk5") is null);
    }
    // Mudança de verdade fora do app continua valendo, mesmo depois de uma escrita interrompida
    var e = Setup(); var ef = e.Remote.Get("a.pk5")!; ef.DieAfter = 10; File.WriteAllBytes(Path.Combine(e.Mirror, "a.pk5"), newBytes); Wait(e.Folders.PushAsync(e.Mirror, e.Provider)); ef.DieAfter = null;
    var other = newer.Clone(); other.Nickname = "FORA"; other.RefreshChecksum(); CoreAdapter.ExportEntity(other, nf); ef.Bytes = File.ReadAllBytes(nf); log.Clear();
    Wait(new MobileBankFolders(e.Root, log.Add).SyncAllAsync(e.Provider));
    Check("Pokémon trocado fora do app não é confundido com escrita interrompida", File.ReadAllBytes(Path.Combine(e.Mirror, "a.pk5")).SequenceEqual(File.ReadAllBytes(nf)) && log.Any(l => l.Contains("backups")));

    // Pelo app inteiro: temporizador, provedor travado e recusa no reinício
    var g = Setup(); g.Folders.PushDelay = TimeSpan.FromMinutes(5); MainView.BankFolders = g.Folders;
    var (m, w) = Phone(); g.Folders.Provider = () => g.Provider; MainViewModel.LeaveTimeout = TimeSpan.FromSeconds(10); Wait(g.Folders.FlushAsync(TimeSpan.FromSeconds(10)));
    BankStorage.ExternalFolders = [g.Mirror]; BankStorage.WriteSlot(g.Box, 1, pk);
    Language(m, "en"); var asked = Answer(m, null, true);
    Check("reiniciar com o temporizador pendente: a pasta recebe antes, sem pergunta", restarts == 1 && Remote(g.Remote) == 2 && asked.Count == 1, string.Join(" / ", asked));
    MainViewModel.LeaveTimeout = ms; var gf = g.Remote.Get("a.pk5")!; var hold = new TaskCompletionSource(); gf.HoldWrite = hold.Task; File.WriteAllBytes(Path.Combine(g.Mirror, "a.pk5"), newBytes); g.Folders.QueuePush(g.Mirror);
    Language(m, "es"); asked = Answer(m, null, true, false);
    Check("reiniciar com o provedor travado: avisa, e voltar fica no app", restarts == 1 && asked.Count == 2 && asked[1] == "A pasta do Bank não está em dia" && !m.IsWaiting, string.Join(" / ", asked));
    Language(m, "en"); clock.Restart(); asked = Answer(m, null, true, true);
    Check("continuar mesmo assim reinicia, com a cópia guardada", restarts == 2 && clock.ElapsedMilliseconds < 4000 && File.ReadAllBytes(Path.Combine(g.Mirror, "a.pk5")).SequenceEqual(newBytes), $"{clock.ElapsedMilliseconds} ms");
    hold.SetResult(); Until(() => gf.Bytes.SequenceEqual(newBytes)); EndWindow(w); BankStorage.ExternalChanged -= g.Folders.QueuePush; MainView.BankFolders = null; BankStorage.ExternalFolders = [];

    // Abertura depois de uma queda, com o original no cofre do Bank: a pasta externa não pode perder o arquivo
    {
        var h = Setup(); BankStorage.ExternalFolders = [h.Mirror]; var kept = File.ReadAllBytes(Path.Combine(h.Mirror, "a.pk5"));
        var (hm, hw) = Phone(); Wait(hm.OpenAsync(one)); hm.Settings.ExternalBankFolders = [h.Mirror]; BankStorage.ExternalFolders = [h.Mirror]; hm.CurrentPage = hm.Bank; hm.Bank.Reload(); hm.Bank.SelectedBank = BankStorage.GetExternalBankName(h.Mirror); Pump();
        int free = Enumerable.Range(0, hm.Boxes.Slots.Count).First(i => hm.Boxes.Slots[i].IsEmpty); Wait(hm.MoveSlotAsync(hm.Bank.Slots.First(x => !x.IsEmpty), hm.Boxes.Slots[free], false));
        var held = Directory.GetDirectories(Path.Combine(BankStorage.Root, ".guardados")).First(d => Directory.GetDirectories(d).Length > 0); var copy = Path.Combine(dir, "cofre"); int away = Directory.GetFiles(h.Mirror).Length;
        foreach (var f in Directory.GetFiles(held, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith("sessao.lock"))) { var to = Path.Combine(copy, Path.GetRelativePath(held, f)); Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(f, to); }
        EndWindow(hw); foreach (var f in Directory.GetFiles(h.Mirror)) File.Delete(f); // o estado de quem caiu: arquivo só no cofre
        Directory.CreateDirectory(Path.Combine(BankStorage.Root, ".guardados")); Directory.Move(copy, Path.Combine(BankStorage.Root, ".guardados", Guid.NewGuid().ToString("N")));
        int deletions = 0; h.Remote.Step = x => { if (x.EndsWith("apagar")) deletions++; return Task.CompletedTask; }; MainView.BankFolders = h.Folders;
        (hm, hw) = Phone(); Until(() => false, 1.5); Wait(h.Folders.FlushAsync(TimeSpan.FromSeconds(10)));
        Check("abrir depois de uma queda: o Bank se recupera antes de sincronizar, e nada sai da pasta externa", away == 0 && deletions == 0 && Remote(h.Remote) == 1 && h.Remote.Get("a.pk5")!.Bytes.SequenceEqual(kept) && File.ReadAllBytes(Path.Combine(h.Mirror, "a.pk5")).SequenceEqual(kept), $"saiu {away == 0}, exclusões {deletions}, pasta {Remote(h.Remote)}");
        MainView.BankFolders = null; EndWindow(hw); BankStorage.ExternalFolders = [];
    }
}

// ---- 2b. Pasta externa: gravação interrompida, reparo, conflito e reabertura
if (!rest)
{
    var s = BlankSaveFile.Get(GameVersion.B); CoreAdapter.Activate(s); int hp = 0;
    byte[] File5(string name, int size)
    {
        var x = Make(s, 25); x.Nickname = name; x.IsNicknamed = true; x.RefreshChecksum(); x.ResetPartyStats(); x.Stat_HPCurrent = ++hp; // difere também na parte de equipe
        var f = Path.Combine(dir, $"caso{hp}.pk5"); CoreAdapter.ExportEntity(x, f); return File.ReadAllBytes(f)[..size];
    }
    Check("cenário: .pk5 de 220 bytes, e os 136 primeiros ainda são um Pokémon válido", File5("X", 220).Length == 220 && EntityFormat.GetFromBytes(File5("X", 136)) is { ChecksumValid: true } && EntityFormat.GetFromBytes(File5("X", 100)) is not { ChecksumValid: true });
    if (part != "guardas") BankFolderCases.Run(dir, File5, Check);
    if (part != "bank") BankFolderCases.RunGuards(dir, File5, Check);
}

// ---- 3. Troca de Activity
if (!only)
{
    var panes = new Dictionary<TopLevel, FakePane>(); var old = MobileShell.PaneOf; MobileShell.PaneOf = t => panes.TryGetValue(t, out var p) ? p.Handle : (panes[t] = new FakePane()).Handle;
    var (m, first) = Phone(); var shell = (MobileShell)first.Content!; Wait(m.OpenAsync(one)); m.CurrentPage = m.Boxes; Pump();
    double Lift() => ((TranslateTransform2)new(shell)).Y;
    int Back(Window w) { int n = 0; void On(object? s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(m.Dialog) && m.Dialog is null) n++; } var ask = m.ConfirmAsync("t", "m", "OK"); m.PropertyChanged += On; var a = new RoutedEventArgs(TopLevel.BackRequestedEvent); w.RaiseEvent(a); Pump(); m.PropertyChanged -= On; if (m.Dialog is not null) { m.Dialog.Complete(false); Pump(); return 0; } return a.Handled ? n : -1; }
    void Focus() { Wait(m.SelectSlotAsync(m.Boxes.Slots[0])); m.ExpandEditorCommand.Execute(null); Pump(); shell.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && t.FindAncestorOfType<PokemonEditorView>() is not null && t.FindAncestorOfType<AutoCompleteBox>() is null && t.TranslatePoint(default, shell)!.Value.Y > 200).Focus(); Pump(); }
    Focus(); panes[first].Set(true, 412 - 240); Pump();
    Check("cenário: teclado aberto na primeira Activity sobe a tela", Lift() < 0, $"{Lift()}");
    Check("Voltar age uma vez", Back(first) == 1);
    var current = first;
    for (int i = 2; i <= 3; i++)
    {
        bool open = i == 2; // recriada com o teclado aberto e, depois, fechado
        var before = current; if (!open) { panes[before].Set(false, 412); Pump(); }
        int calls = 0; Action now = () => calls++; App.MobileRestart = now;
        before.Content = null;
        Check($"Activity {i}: ao sair, a tela desce e os eventos da anterior acabam", Lift() == 0 && panes[before].Subscribers == 0);
        var next = new Window { Width = 892, Height = 412, Content = shell }; next.Show(); Pump();
        Check($"Activity {i}: o teclado novo tem um inscrito só", panes[next].Subscribers == 1 && panes[before].Subscribers == 0);
        panes[before].Set(true, 172); Pump(); Check($"Activity {i}: o teclado da anterior não mexe mais na tela", Lift() == 0);
        Focus(); panes[next].Set(true, 172); Pump(); Check($"Activity {i}: o teclado novo sobe a tela", Lift() < 0, $"{Lift()}");
        panes[next].Set(false, 412); Pump(); Check($"Activity {i}: e fechar volta ao lugar", Lift() == 0);
        Check($"Activity {i}: Voltar age uma vez, e o da anterior nenhuma", Back(next) == 1 && Back(before) == 0);
        // O comando de reinício é o da Activity de agora, mesmo trocado depois de a tela aparecer
        int latest = 0; App.MobileRestart = () => latest++; Wait(m.RestartAppRequested!()); Check($"Activity {i}: reinicia pela Activity vigente", latest == 1 && calls == 0 && restarts == 0);
        before.Close(); current = next;
    }
    var opened = panes[current]; opened.Set(true, 172); current.Content = null; var last = new Window { Width = 892, Height = 412 }; panes[last] = new FakePane(); panes[last].Set(true, 172); last.Content = shell; last.Show(); Pump(); Focus();
    Check("Activity nova com o teclado já aberto: a tela sobe sem esperar um evento", Lift() < 0, $"{Lift()}");
    last.Content = null; Pump(); last.Close(); current.Close(); MobileShell.PaneOf = old;

    // Estáticos do app não seguram a Activity destruída, e a antiga não apaga os da nova
    var gone = new FakeActivity(); var alive = new FakeActivity(); gone.Install(); alive.Install(); App.ReleaseMobileHost(gone);
    Check("destruir a anterior mantém os comandos da nova", App.MobileRestart?.Target == alive && App.MobileExit?.Target == alive && AutoUpdater.InstallApk?.Target == alive && EmulatorSaves.HasAccess?.Target == alive);
    App.ReleaseMobileHost(alive);
    Check("destruir a última solta tudo", App.MobileRestart is null && App.MobileExit is null && AutoUpdater.InstallApk is null && DiagnosticReport.ShareText is null && EmulatorSaves.HasAccess is null && EmulatorSaves.RequestAccess is null);
}
// ---- 4. Avisos da pasta do Bank nos outros idiomas (vistos misturados no emulador)
if (!only) foreach (var code in new[] { "en", "es", "zh-Hans" })
{
    Loc.Load(code); const string queued = "As alterações continuam no app e vão na próxima sincronização.";
    string[] notices = [$"Não foi possível sincronizar a pasta pkbank: {FriendlyError.Text(new Exception("x"))}. {queued}", $"A pasta pkbank não respondeu. {queued}",
        "Sem acesso à pasta pkbank. Remova e adicione a pasta de novo no Bank.", "2 arquivo(s) da pasta pkbank mudaram no app e fora dele; ficou a versão da pasta e a do app foi para os backups.",
        "2 arquivo(s) podem não estar na pasta pkbank; a versão do app foi para os backups.", "1 arquivo(s) da pasta pkbank parecem incompletos. A versão do app foi mantida; se continuarem assim na próxima sincronização, ela vai para a pasta.",
        "A pasta pkbank apareceu vazia, e não deu para confirmar. Os Pokémon continuam no app. Se você a esvaziou de propósito, remova a pasta do Bank.", "A cópia da pasta pkbank no app estava incompleta e foi refeita. Nada foi apagado na pasta.", "2 arquivo(s) apagados na pasta pkbank saíram do Bank; a versão do app foi para os backups.", $"A pasta pkbank mudou durante a sincronização. {queued}",
        "não foi possível apagar pkbank.pk5 na pasta", "não foi possível criar a.pk5 na pasta pkbank"];
    var left = notices.Select(t => Loc.T(t)).Where(t => !t.Contains("pkbank") || t.Contains(" pasta ") || t.Contains("As alterações") || t.Contains("não ")).ToList();
    Check($"avisos da pasta do Bank traduzidos ({code})", left.Count == 0, string.Join(" / ", left));
}
Loc.Load(Loc.Portuguese);

Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
return fails == 0 ? 0 : 1;

/// <summary>Quanto a tela está subida.</summary>
sealed class TranslateTransform2(MobileShell shell) { public double Y => ((Avalonia.Media.TranslateTransform)((Control)shell.Content!).RenderTransform!).Y; }
sealed class FakeActivity
{
    void Go() { } bool Has() => true; bool Text(string _) => true;
    public void Install() { App.MobileExit = Go; App.MobileRestart = Go; AutoUpdater.InstallApk = Text; DiagnosticReport.ShareText = Text; EmulatorSaves.HasAccess = Has; EmulatorSaves.RequestAccess = Go; }
}
public class PaneProxy : DispatchProxy
{
    public FakePane State = null!;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case "get_State": return State.Open ? InputPaneState.Open : InputPaneState.Closed;
            case "get_OccludedRect": return State.Rect;
            case "add_StateChanged": State.Changed += (EventHandler<InputPaneStateEventArgs>)args![0]!; return null;
            case "remove_StateChanged": State.Changed -= (EventHandler<InputPaneStateEventArgs>)args![0]!; return null;
            default: throw new NotSupportedException(method.Name);
        }
    }
}
public sealed class FakePane
{
    public IInputPane Handle { get; } public bool Open; public Rect Rect;
    public event EventHandler<InputPaneStateEventArgs>? Changed;
    public int Subscribers => Changed?.GetInvocationList().Length ?? 0;
    public FakePane() { Handle = DispatchProxy.Create<IInputPane, PaneProxy>(); ((PaneProxy)(object)Handle).State = this; }
    public void Set(bool open, double top) { var old = Rect; Open = open; Rect = new Rect(0, top, 892, Math.Max(0, 412 - top)); Changed?.Invoke(Handle, new InputPaneStateEventArgs(open ? InputPaneState.Open : InputPaneState.Closed, old, Rect)); }
}
