using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

// Memória: o que sai da tela é liberado (páginas, saves fechados). Na migração para o Avalonia 12, os estilos que
// dependiam das classes da MainView guardavam cada página aberta, com o save dela, até o app fechar.
var work = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "pkhex-memory-" + Guid.NewGuid()); Directory.CreateDirectory(work);
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
int fails = 0;
void Check(string n, bool ok, string detail = "") { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {n}{(ok || detail == "" ? "" : " | " + detail)}"); if (!ok) fails++; }
void Pump(int n = 3) { for (int i = 0; i < n; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
void Until(Func<bool> done) { var sw = Stopwatch.StartNew(); while (!done() && sw.ElapsedMilliseconds < 30000) { Pump(1); Thread.Sleep(2); } if (!done()) throw new TimeoutException(); }
void Collect() { for (int i = 0; i < 4; i++) { GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); Pump(1); } }

string Save(int i) { var sav = BlankSaveFile.Get(GameVersion.B, "DEMO"); for (int s = 0; s < 6; s++) sav.SetBoxSlotAtIndex(new PK5 { Species = (ushort)(1 + s), Version = GameVersion.B, CurrentLevel = 10, OriginalTrainerName = "DEMO" }, 0, s); var p = Path.Combine(work, $"Save{i}.sav"); File.WriteAllBytes(p, sav.Write().ToArray()); return p; }
var paths = Enumerable.Range(0, 6).Select(Save).ToArray();

// Fora do Main: uma variável local que ficasse na pilha manteria o objeto vivo e falsearia a contagem.
[MethodImpl(MethodImplOptions.NoInlining)]
void OpenAll(MainViewModel vm, List<WeakReference> saves)
{
    foreach (var p in paths)
    {
        var t = vm.OpenAsync(p); Until(() => t.IsCompleted || vm.Dialog is not null); vm.Dialog?.Complete(true); Until(() => t.IsCompleted);
        vm.CurrentPage = vm.Boxes; Pump(); saves.Add(new WeakReference(vm.ActiveTab!.Sav));
    }
}
[MethodImpl(MethodImplOptions.NoInlining)]
void CloseAll(MainViewModel vm)
{
    foreach (var tab in vm.OpenSaves.ToArray()) { var t = vm.CloseTabAsync(tab); Until(() => t.IsCompleted || vm.Dialog is not null); vm.Dialog?.Complete(true); Until(() => t.IsCompleted); }
    vm.CurrentPage = vm.Home; Pump(6);
}
[MethodImpl(MethodImplOptions.NoInlining)]
void Visit(MainViewModel vm, MainView view, List<(string Page, WeakReference View)> views)
{
    foreach (var page in vm.Pages.ToArray())
    {
        vm.CurrentPage = page; Pump();
        foreach (var v in view.GetVisualDescendants().OfType<UserControl>()) if (views.All(x => x.View.Target != v)) views.Add((page.Title, new WeakReference(v)));
    }
}

foreach (var (mode, width, height, touch) in new[] { ("celular", 892, 412, true), ("tablet", 1180, 820, true), ("desktop", 1440, 900, false) })
{
    var vm = new MainViewModel(new AppSettings { CheckForUpdates = false, AskLegalizeOnClick = false, SavesFolder = work }) { IsTouchUI = touch };
    var view = new MainView { DataContext = vm }; var win = new Window { Width = width, Height = height, Content = view, DataContext = vm }; win.Show(); Pump();
    var saves = new List<WeakReference>(); OpenAll(vm, saves); CloseAll(vm); Collect();
    var alive = saves.Count(s => s.IsAlive); // os últimos ainda ficam em caches de tamanho fixo
    Check($"{mode}: saves fechados saem da memória", alive <= 2, $"{alive} de {saves.Count}");

    var one = new List<WeakReference>(); OpenAll(vm, one);
    var views = new List<(string Page, WeakReference View)>(); for (int i = 0; i < 4; i++) Visit(vm, view, views);
    vm.CurrentPage = vm.Home; Pump(6); Collect();
    var kept = views.Where(v => v.View.IsAlive).GroupBy(v => ((v.View.Target as Control)?.GetType().Name ?? "?")).Select(g => (g.Key, Count: g.Count())).ToList();
    Check($"{mode}: páginas trocadas saem da memória ({views.Count} telas abertas)", kept.All(k => k.Count <= 2), string.Join(", ", kept.Where(k => k.Count > 2).Select(k => $"{k.Count}x {k.Key}")));
    CloseAll(vm); win.Close(); Pump();
}

// A regra que causou o vazamento, conferida no texto: nenhum estilo pode depender das classes da MainView.
var dir = AppContext.BaseDirectory; while (dir is not null && !File.Exists(Path.Combine(dir, "PKHeX.Modern", "Theme", "Styles.axaml"))) dir = Path.GetDirectoryName(dir);
if (dir is not null)
{
    var bad = Directory.EnumerateFiles(Path.Combine(dir, "PKHeX.Modern"), "*.axaml", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
        .SelectMany(f => Regex.Matches(File.ReadAllText(f), "Selector=\"[^\"]*(MainView|MainWindow|MobileShell|Window)[.:][^\"]* [^\"]*\"").Select(m => Path.GetFileName(f) + ": " + m.Value)).ToList();
    Check("nenhum estilo depende das classes da tela principal (use Adaptive)", bad.Count == 0, string.Join("; ", bad.Take(3)));
}

Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS");
Environment.Exit(fails == 0 ? 0 : 1);
