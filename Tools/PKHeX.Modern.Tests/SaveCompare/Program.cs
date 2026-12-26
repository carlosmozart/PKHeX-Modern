// Comparar dois saves (pagina Saves, ⚖ em dois cartoes): tabela, Pokemon que so um tem, janela, Voltar do Android e ingles.
using System; using System.Diagnostics; using System.IO; using System.Linq; using System.Threading.Tasks; using Avalonia; using Avalonia.Controls; using Avalonia.Headless; using Avalonia.Input; using Avalonia.Threading; using Avalonia.VisualTree;
using PKHeX.Core; using PKHeX.Modern; using PKHeX.Modern.Services; using PKHeX.Modern.ViewModels; using PKHeX.Modern.Views;
using Comparer = PKHeX.Modern.Services.SaveCompare;
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().With(PKHeX.Modern.Theme.FontFallbacks.Options(android: false)).SetupWithoutStarting();
var work = Path.GetFullPath(args[0]); int fails = 0;
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");
void Check(string name, bool ok, string extra = "") { Console.WriteLine($"{(ok ? "OK  " : "FAIL")} {name} {(ok ? "" : extra)}"); if (!ok) fails++; }
void Pump(int n = 8) { for (int i = 0; i < n; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
void Wait(Task t) { for (int i = 0; i < 4000 && !t.IsCompleted; i++) { Pump(1); System.Threading.Thread.Sleep(5); } t.GetAwaiter().GetResult(); Pump(); }
void Shot(TopLevel w, string name) => w.CaptureRenderedFrame()?.Save(Path.Combine(work, name), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
CoreAdapter.SetLanguage("en");
PK5 Make(Species species, uint pid, byte level, bool shiny = false)
{
    var pk = new PK5 { Species = (ushort)species, PID = pid, CurrentLevel = level, OriginalTrainerName = "TEST", TID16 = 12345, SID16 = 54321, Language = 2 };
    if (shiny) pk.SetShiny();
    pk.Heal(); pk.RefreshChecksum(); return pk;
}
var lib = Path.Combine(work, "library"); Directory.CreateDirectory(lib);
string Put(string name, SaveFile s) { var p = Path.Combine(lib, name); File.WriteAllBytes(p, s.Write().ToArray()); return p; }

// Black: Charizard Nv. 40, Pikachu e 70 Bulbasaur; Black 2: o mesmo Charizard Nv. 55 (noutro lugar) e um Eevee shiny
var a = BlankSaveFile.Get(GameVersion.B); a.OT = "ANA"; a.PlayedHours = 1; a.Money = 1000;
a.SetPartySlotAtIndex(Make(Species.Charizard, 0x11111111, 40), 0); a.SetBoxSlotAtIndex(Make(Species.Pikachu, 0x22222222, 12), 0, 0);
for (int i = 0; i < 70; i++) a.SetBoxSlotAtIndex(Make(Species.Bulbasaur, 0x40000000u + (uint)i, 5), 1 + i / 30, i % 30);
var b = BlankSaveFile.Get(GameVersion.B2); b.OT = "LEO"; b.PlayedHours = 3; b.Money = 9000;
b.SetBoxSlotAtIndex(Make(Species.Charizard, 0x11111111, 55), 4, 7); b.SetBoxSlotAtIndex(Make(Species.Eevee, 0x33333333, 30, shiny: true), 2, 4);
var pa = Put("ana.sav", a); var pb = Put("leo.sav", b);
var bytes = (File.ReadAllBytes(pa), File.ReadAllBytes(pb));

var r = Comparer.Compare(CoreAdapter.LoadSave(pa)!, CoreAdapter.LoadSave(pb)!);
foreach (var row in r.Rows) Console.WriteLine($"     {row.Field}: {row.Left} | {row.Right}");
SaveCompareRow Row(string f) => r.Rows.Single(x => x.Field == f);
Check("tempo, dinheiro e shinies", Row("Tempo de jogo") is { Left: "1h 00m", Right: "3h 00m", Differs: true } && Row("Shinies") is { Left: "0", Right: "1" } && Row("Dinheiro").Differs);
Check("insignias iguais nao destacam", !Row("Insígnias").Differs);
Check("especies que so um tem", Row("Espécies que o outro não tem") is { Left: "2: Bulbasaur, Pikachu", Right: "1: Eevee" });
Check("Charizard e o mesmo, com outro nivel e noutro lugar", r.Both == 1 && !r.OnlyLeft.Concat(r.OnlyRight).Any(e => e.Pkm.Species == (ushort)Species.Charizard));
Check("Pokemon que so um tem, com o local", r.OnlyLeft.Count == 71 && r.OnlyRight is [{ Where: "Box 3 · 5" } only] && only.Pkm.IsShiny, r.OnlyRight.FirstOrDefault()?.Where ?? "");
var self = Comparer.Compare(CoreAdapter.LoadSave(pa)!, CoreAdapter.LoadSave(pa)!);
Check("save igual a ele mesmo", self.OnlyLeft.Count + self.OnlyRight.Count == 0 && self.Rows.All(x => !x.Differs) && self.Both == 72);

// Saves grandes de geracoes diferentes
var watch = Stopwatch.StartNew(); var big = Comparer.Compare(CoreAdapter.LoadSave(Path.Combine(work, "sh.sav"))!, CoreAdapter.LoadSave(Path.Combine(work, "hg.sav"))!);
Check($"Shield x HeartGold: {big.OnlyLeft.Count} e {big.OnlyRight.Count} em {watch.ElapsedMilliseconds} ms", big.Rows.Count == 8 && watch.ElapsedMilliseconds < 15000);

// No app
var vm = new MainViewModel(new AppSettings { SavesFolder = lib, CheckForUpdates = false }); var win = new MainWindow { DataContext = vm, Width = 1440, Height = 900 }; win.Show();
var mgr = vm.SaveManager; vm.CurrentPage = mgr; Wait(mgr.RefreshAsync()); for (int i = 0; i < 400 && mgr.IsLoading; i++) { Pump(); System.Threading.Thread.Sleep(5); }
SaveEntryViewModel Entry(string n) => mgr.Entries.Single(e => e.FileName == n);
Button Scale(TopLevel t, string n) => t.GetVisualDescendants().OfType<Button>().Single(x => x.Content as string == "⚖" && x.DataContext is SaveEntryViewModel e && e.FileName == n);
void Click(TopLevel t, Button x) { var p = x.TranslatePoint(new Point(x.Bounds.Width / 2, x.Bounds.Height / 2), t)!.Value; t.MouseMove(p); t.MouseDown(p, MouseButton.Left); t.MouseUp(p, MouseButton.Left); Pump(); }
Click(win, Scale(win, "ana.sav"));
Check("primeiro ⚖ guarda", mgr.HasComparePin && Entry("ana.sav").IsComparePin && mgr.ComparePinText.Contains("ana.sav") && !vm.HasSaveCompare, mgr.ComparePinText);
Shot(win, "savecompare-guardado.png");
Click(win, Scale(win, "ana.sav")); Check("⚖ no mesmo save solta, e dois cliques nao abrem o save", !mgr.HasComparePin && !Entry("ana.sav").IsComparePin && !vm.HasTabs);
Click(win, Scale(win, "ana.sav")); Wait(mgr.RefreshAsync()); Check("atualizar a lista mantem o guardado", mgr.HasComparePin && Entry("ana.sav").IsComparePin);
Click(win, Scale(win, "leo.sav")); for (int i = 0; i < 1000 && !vm.HasSaveCompare; i++) { Pump(1); System.Threading.Thread.Sleep(5); }
Pump(20); Check("segundo ⚖ compara", vm.SaveCompare is { } c && c.Left.Save.FileName == "ana.sav" && c.Right.Save.FileName == "leo.sav" && mgr.HasComparePin);
Shot(win, "savecompare.png");
var cmp = vm.SaveCompare!;
Check("lista longa mostra os primeiros e o botao", cmp.Left.Only.Count == SaveCompareSideViewModel.FirstCount && cmp.Left.HasMore && !cmp.Right.HasMore);
cmp.Left.ShowAllCommand.Execute(null); Pump(); Check("Mostrar todos", cmp.Left.Only.Count == 71 && !cmp.Left.HasMore);
cmp.SwapCommand.Execute(null); Pump(); Check("Trocar lados", cmp.Left.Save.FileName == "leo.sav" && cmp.Rows[0].Left == "3h 00m" && cmp.Left.Count == 1);
win.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); Pump(); Check("Esc fecha so a comparacao", !vm.HasSaveCompare && vm.CurrentPage == mgr);
mgr.ClearComparePin(); Check("nada foi gravado", File.ReadAllBytes(pa).SequenceEqual(bytes.Item1) && File.ReadAllBytes(pb).SequenceEqual(bytes.Item2));

// Um save que some da pasta e um arquivo ilegivel
Wait(mgr.CompareOrPinAsync(Entry("ana.sav"))); File.Move(pa, pa + ".bak"); Wait(mgr.CompareOrPinAsync(Entry("leo.sav")));
Check("arquivo que sumiu: avisa, sem abrir nada", !vm.HasSaveCompare && vm.Status.Contains("Não foi possível ler os dois saves"), vm.Status);
Wait(mgr.RefreshAsync()); Check("guardado que saiu da pasta e solto", !mgr.HasComparePin); File.Move(pa + ".bak", pa); Wait(mgr.RefreshAsync());
win.Close();

// Celular, com o save aberto, e o botao Voltar
App.ShowShortcuts = false; vm.IsTouchUI = true; vm.Open(pb); vm.CurrentPage = mgr;
var phone = new Window { Width = 892, Height = 412, Content = new MobileShell(vm) }; phone.Show(); Pump(20);
Wait(mgr.CompareOrPinAsync(Entry("ana.sav"))); Pump(); Shot(phone, "savecompare-celular-guardado.png"); Wait(mgr.CompareOrPinAsync(Entry("leo.sav"))); Pump(20);
Check("save aberto: lembra que vale o arquivo gravado", vm.SaveCompare!.Summary.Contains("ficam de fora"));
Shot(phone, "savecompare-celular.png");
vm.Back(); Pump(); Check("Voltar fecha a comparacao de saves", !vm.HasSaveCompare && vm.CurrentPage == mgr);
vm.CurrentPage = vm.Boxes; vm.CompareOrPin(CoreAdapter.GetBoxSlot(vm.ActiveTab!.Sav, 4, 7), "x"); vm.CompareOrPin(CoreAdapter.GetBoxSlot(vm.ActiveTab!.Sav, 2, 4), "y"); Pump();
bool was = vm.HasCompare; vm.Back(); Pump(); Check("Voltar fecha a comparacao de Pokemon", was && !vm.HasCompare && vm.CurrentPage == vm.Boxes);

// Ingles, espanhol e chines: nada em portugues na janela (montada de novo, como ao trocar o idioma no app)
phone.Close(); vm.CurrentPage = mgr;
foreach (var (code, word) in new[] { (Loc.English, "Play time"), ("es", "Tiempo de juego"), ("zh-Hans", "游戏时间") })
{
    Check($"carrega {code}", Loc.Load(code)); Loc.Hook(); phone = new Window { Width = 892, Height = 412, Content = new MobileShell(vm) }; phone.Show(); Pump(20);
    mgr.ClearComparePin(); Wait(mgr.CompareOrPinAsync(Entry("ana.sav"))); Wait(mgr.CompareOrPinAsync(Entry("leo.sav"))); Pump(20);
    var view = phone.GetVisualDescendants().OfType<SaveCompareView>().Single(); var texts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToArray();
    string[] portuguese = ["Tempo de jogo", "Dinheiro", "Insígnias", "Espécies", "SÓ NESTE", "Mostrar", "Fechar", "Trocar", "Alterações", "que estão", "Salvo em", "Comparar saves"];
    var left = texts.Where(t => portuguese.Any(p => t.Contains(p)) && !(code == "es" && t.StartsWith("Mostrar"))).ToArray();
    Check($"janela em {code}", texts.Contains(word) && left.Length == 0, string.Join(" | ", left)); Shot(phone, $"savecompare-{code}.png"); vm.CloseSaveCompare(); phone.Close(); Pump();
}
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS"); return fails == 0 ? 0 : 1;
