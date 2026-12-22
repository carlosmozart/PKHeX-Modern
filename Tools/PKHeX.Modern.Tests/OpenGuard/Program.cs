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

// Abrir o save sem travar a interface e saber quando o app fechou no meio de uma abertura (Services/OpenGuard.cs).
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
var work = args[0]; int fails = 0;
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");
CrashLog.Folder = Path.Combine(work, "appdata");
void Check(string n, bool ok) { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {n}"); if (!ok) fails++; }
void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }

// Sem o Install (as outras suites): nada de crash.log nem marcador
Check("sem Install, Info não grava", Run(() => { CrashLog.Info("teste"); return !File.Exists(CrashLog.FilePath); }));
Check("sem Install, marcador não grava", Run(() => { OpenGuard.Begin(Path.Combine(work, "x.sav")); return !File.Exists(OpenGuard.FilePath); }));
CrashLog.Install(_ => { });

// Save "real" numa pasta com nome secreto; o leitor e trocado por um lento que devolve um save em branco
var dir = Path.Combine(work, "PASTA_SECRETA");
Directory.CreateDirectory(dir);
var savePath = Path.Combine(dir, "teste.sav");
File.WriteAllBytes(savePath, new byte[300_000]);
string? markerDuringLoad = null;
MainViewModel.SaveLoader = path =>
{
    markerDuringLoad = File.Exists(OpenGuard.FilePath) ? File.ReadAllText(OpenGuard.FilePath) : null;
    System.Threading.Thread.Sleep(2000);
    return BlankSaveFile.Get(GameVersion.SL, "TREINADOR_SECRETO");
};

var savType = BlankSaveFile.Get(GameVersion.SL).GetType().Name;
var settings = new AppSettings { CheckForUpdates = false, UiLanguage = "pt-BR" };
var vm = new MainViewModel(settings);
var win = new MainWindow { DataContext = vm, Width = 1280, Height = 800 }; win.Show(); Pump();

var open = vm.OpenAsync(savePath);
bool otherJobRan = false, sawOpening = false, sawBusy = false, sawOverlay = false;
Dispatcher.UIThread.Post(() => otherJobRan = true);
var sw = Stopwatch.StartNew();
while (!open.IsCompleted && sw.ElapsedMilliseconds < 20000)
{
    Pump();
    if (!open.IsCompleted)
    {
        sawOpening |= vm.Status.StartsWith("Abrindo teste.sav") && vm.IsOpening;
        sawOverlay |= vm.OpeningText.Contains("teste.sav");
        if (otherJobRan && !sawBusy)
        {
            _ = vm.OpenAsync(Path.Combine(dir, "outro.sav"));
            sawBusy = vm.Status.Contains("ainda está abrindo");
        }
    }
    System.Threading.Thread.Sleep(10);
}
Check("abertura terminou", open.IsCompleted && !open.IsFaulted);
Check("interface respondeu durante a leitura", otherJobRan && sawOpening);
Check("aviso Abrindo… com o nome", sawOverlay);
Check("segundo save ignorado enquanto um abre", sawBusy);
Check("marcador gravado antes da leitura", markerDuringLoad is not null && markerDuringLoad.Contains("\"teste.sav\"") && markerDuringLoad.Contains(OpenGuard.StageLoading));
Check("marcador sem caminho", markerDuringLoad is not null && !markerDuringLoad.Contains("PASTA_SECRETA") && !markerDuringLoad.Contains(work.Replace("\\", "\\\\")));
Check("save aberto", vm.HasSave && vm.OpenSaves.Count == 1 && !vm.IsOpening);
for (int i = 0; i < 20 && File.Exists(OpenGuard.FilePath); i++) { Pump(); System.Threading.Thread.Sleep(10); }
Check("marcador apagado depois de desenhar", !File.Exists(OpenGuard.FilePath));
var log = File.Exists(CrashLog.FilePath) ? File.ReadAllText(CrashLog.FilePath) : "";
Check("etapa lenta no crash.log", log.Contains($"[info] Abrir save ({savType}, 293 KB): LoadSave 2.") && log.Contains("LoadSave 2."));
Check("crash.log sem caminho nem treinador", !log.Contains("PASTA_SECRETA") && !log.Contains("teste.sav") && !log.Contains("TREINADOR_SECRETO"));
var diag = DiagnosticReport.Build(settings);
Check("diagnóstico mantém a linha informativa", diag.Contains($"[info] Abrir save ({savType}"));

// Marcador apos a leitura: tem o jogo, mas nao o treinador
string? markerActivating = null;
MainViewModel.SaveLoader = path => BlankSaveFile.Get(GameVersion.SL, "TREINADOR_SECRETO");
var probe = new MainViewModel(new AppSettings { CheckForUpdates = false });
OpenGuard.Begin(savePath); OpenGuard.Loaded(BlankSaveFile.Get(GameVersion.SL, "TREINADOR_SECRETO"));
markerActivating = File.ReadAllText(OpenGuard.FilePath);
Check("marcador com jogo e etapa ativando", markerActivating.Contains("\"SL\"") && markerActivating.Contains(OpenGuard.StageActivating) && markerActivating.Contains(UpdateChecker.CurrentText));
Check("marcador sem treinador", !markerActivating.Contains("TREINADOR_SECRETO"));
OpenGuard.End();

// Marcador que sobrou: o app fechou ao abrir este save na ultima vez
File.Delete(CrashLog.FilePath);
OpenGuard.Begin(savePath); OpenGuard.Loaded(BlankSaveFile.Get(GameVersion.SL));
var leftover = OpenGuard.TakeLeftover();
Check("marcador que sobrou é lido", leftover is { File: "teste.sav", Stage: OpenGuard.StageActivating });
Check("linha do fechamento no crash.log", File.Exists(CrashLog.FilePath) && File.ReadAllText(CrashLog.FilePath).Contains($"O app fechou ao abrir um save: {savType} (SL"));
var s2 = new AppSettings { CheckForUpdates = false, OpenLastSaveOnStartup = true, LastSavePath = savePath };
var vm2 = new MainViewModel(s2);
string? sent = null; string? warning = null; int dialogs = 0;
vm2.Help.SendDiagnostic = text => { sent = text; return Task.FromResult(true); };
var start = vm2.StartupAsync(null, leftover, openLast: true);
sw.Restart();
while (!start.IsCompleted && sw.ElapsedMilliseconds < 20000)
{
    Pump();
    if (vm2.Dialog is { } d)
    {
        dialogs++;
        warning ??= d.Message;
        d.Complete(true); // "Compartilhar diagnóstico" e depois o envio da previa
    }
    System.Threading.Thread.Sleep(10);
}
Check("inicialização terminou", start.IsCompleted && !start.IsFaulted);
Check("aviso com o arquivo e o jogo", warning is not null && warning.Contains("teste.sav") && warning.Contains(CoreAdapter.GetVersionName(GameVersion.SL)));
Check("compartilhar envia o diagnóstico com a linha", dialogs == 2 && sent is not null && sent.Contains("O app fechou ao abrir um save"));
Check("último save não abriu sozinho", !vm2.HasSave && vm2.OpenSaves.Count == 0 && vm2.Status.Contains("não foi aberto sozinho"));
Check("marcador apagado depois do aviso", !File.Exists(OpenGuard.FilePath));

// "Agora não": nao envia; outro save (nao o que derrubou) abre normalmente
OpenGuard.Begin(Path.Combine(dir, "outro.sav"));
var other = OpenGuard.TakeLeftover();
Check("jogo não identificado na etapa carregando", other is { Stage: OpenGuard.StageLoading, Game: null } && other.GameName == "jogo não identificado");
var vm3 = new MainViewModel(new AppSettings { CheckForUpdates = false, OpenLastSaveOnStartup = true, LastSavePath = savePath });
sent = null;
vm3.Help.SendDiagnostic = text => { sent = text; return Task.FromResult(true); };
start = vm3.StartupAsync(null, other, openLast: true);
sw.Restart();
while (!start.IsCompleted && sw.ElapsedMilliseconds < 20000)
{
    Pump();
    vm3.Dialog?.Complete(false);
    System.Threading.Thread.Sleep(10);
}
Check("agora não: nada enviado", start.IsCompleted && sent is null);
Check("outro save abre normalmente", vm3.HasSave);

// Marcador corrompido ou vazio: apagado em silencio
foreach (var bad in new[] { "{lixo", "", "null", "{}" })
{
    Directory.CreateDirectory(CrashLog.Folder);
    File.WriteAllText(OpenGuard.FilePath, bad);
    var m = OpenGuard.TakeLeftover();
    Check($"marcador inválido '{bad}' ignorado e apagado", m is null && !File.Exists(OpenGuard.FilePath));
}

win.Close(); Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS"); return fails == 0 ? 0 : 1;

static bool Run(Func<bool> f) => f();
