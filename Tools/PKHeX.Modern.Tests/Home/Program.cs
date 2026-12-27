using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Core;
using PKHeX.Modern;
using PKHeX.Modern.Services;
using PKHeX.Modern.Theme;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

// Tela inicial (Inicio) e temas completos, com saves sinteticos.
AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting();
int fails = 0;
void Check(string name, bool ok) { Console.WriteLine($"{(ok ? "OK" : "FAIL")} {name}"); if (!ok) fails++; }
var work = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "pkhex-home-" + Guid.NewGuid()); Directory.CreateDirectory(work);
BankStorage.Root = Path.Combine(work, "bank"); SaveBackup.Folder = Path.Combine(work, "backups");
PKM Make(SaveFile sav, ushort species)
{
    foreach (var enc in EncounterDatabase.SearchEncounters(sav, species, true).Where(e => e.Species == species))
        if (EncounterDatabase.ToEntity(sav, enc, out _) is { IsEgg: false } pk && new LegalityAnalysis(pk).Valid) return pk;
    throw new Exception("Sem encontro legal: " + species);
}
var lib = Path.Combine(work, "saves"); Directory.CreateDirectory(lib);
var sav = BlankSaveFile.Get(GameVersion.B); sav.OT = "Demo"; CoreAdapter.Activate(sav);
int slot = 0;
foreach (ushort sp in new ushort[] { 495, 498, 501, 25, 570, 349 }) { var pk = Make(sav, sp); sav.SetPartySlotAtIndex(pk, slot); sav.SetBoxSlotAtIndex(pk.Clone(), 0, slot++); }
var black = Path.Combine(lib, "Black.sav"); File.WriteAllBytes(black, sav.Write().ToArray());
var white = Path.Combine(lib, "White.sav"); var w = BlankSaveFile.Get(GameVersion.W); w.OT = "Demo"; File.WriteAllBytes(white, w.Write().ToArray());

var settings = new AppSettings { SavesFolder = lib, CheckForUpdates = false };
var vm = new MainViewModel(settings);
var win = new MainWindow { DataContext = vm, Width = 1440, Height = 900 }; win.Show();
void Pump(int n = 10) { for (int i = 0; i < n; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
void Shot(string name) { Pump(15); win.UpdateLayout(); Pump(5); win.CaptureRenderedFrame()?.Save(Path.Combine(work, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); }

vm.Open(white); Pump();
vm.Open(black); Pump();
Check("save recém-aberto cai no Início", vm.CurrentPage == vm.Home && vm.IsHomeActive && !vm.ShowEditorPanel);
Check("Início: jogo e treinador", vm.Home.GameName.Contains("Black") && vm.Home.Trainer.StartsWith("Demo"));
Check("Início: equipe com 6", vm.Home.Party.Count == 6 && vm.Home.Party[3].Name == "Pikachu");
Check("Início: acesso rápido com as quatro ferramentas de todo dia", vm.Home.Tiles.Select(t => t.Title).SequenceEqual(["Caixas", "Bank", "Pokédex", "Encontros"]) && vm.Home.Tiles[0].Detail.Contains("6 Pokémon"));
vm.Home.IsEditingTools = true;
Check("Personalizar: todas as páginas, com a estrela nas fixadas", vm.Home.Tiles.Count == vm.Pages.Count && vm.Home.Tiles.Count(t => t.IsPinned) == 4);
vm.TogglePin(vm.Pages.First(p => ToolIds.Of(p) == ToolIds.Trainer)); vm.TogglePin(vm.Bank); vm.Home.IsEditingTools = false;
Check("fixar e soltar valem para o Início, na ordem da escolha", vm.Home.Tiles.Select(t => t.Title).SequenceEqual(["Caixas", "Pokédex", "Encontros", "Treinador"]) && settings.FavoriteTools!.Contains(ToolIds.Trainer));
settings.FavoriteTools = [ToolIds.Boxes, "pagina-de-uma-versao-futura", ToolIds.Boxes]; vm.Home.RefreshTools();
Check("IDs desconhecidos e repetidos são ignorados", vm.Home.Tiles.Count == 1);
settings.FavoriteTools = []; vm.Home.RefreshTools();
Check("sem nenhuma fixada: o Início explica", vm.Home.HasNoTools);
settings.FavoriteTools = null; vm.Home.RefreshTools();

// Favoritos: persistem, contam uma vez so e nunca abrem outro arquivo quando somem
vm.Shelf.ToggleFavorite(white);
Check("favorito sai dos recentes e ganha a estrela", vm.Shelf.Items is [{ IsFavorite: true, CanOpen: true } fav] && fav.Path == white && settings.FavoriteSaves is [var fp] && fp == white);
var moved = Path.Combine(lib, "White renomeado.sav"); File.Move(white, moved); vm.Shelf.Refresh(); Pump();
Check("favorito sem arquivo avisa e não abre", vm.Shelf.Items is [{ IsMissing: true, CanOpen: false, Problem.Length: > 0 } gone] && !gone.OpenCommand.CanExecute(null));
File.Move(moved, white); vm.Shelf.Refresh(); Pump();
Check("arquivo de volta: o favorito funciona de novo", vm.Shelf.Items is [{ CanOpen: true }]);
vm.Shelf.ToggleFavorite(white);
Check("tirar dos favoritos devolve aos recentes", vm.Shelf.Items is [{ IsFavorite: false }] && settings.FavoriteSaves.Count == 0);
Check("Início: recente sem o save atual", vm.Shelf.Items.Count == 1 && vm.Shelf.Items[0].Game.Contains("White"));
Check("recentes nas preferências", settings.RecentSaves.Count == 2 && settings.RecentSaves[0].EndsWith("Black.sav"));
vm.Home.Tiles[0].Command.Execute(null); Pump();
Check("atalho abre a página", vm.CurrentPage == vm.Boxes && !vm.IsHomeActive);
vm.GoToPage(-1); Pump();
Check("Ctrl+0 volta ao Início", vm.CurrentPage == vm.Home);
vm.Home.Party[0].OpenCommand.Execute(null); Pump();
Check("clique na equipe abre a Equipe", vm.CurrentPage == vm.Party);
vm.GoToPage(-1); Pump();

// Status do save no Inicio: alteracoes, ultimo backup, vagas e arquivo
string Status(string label) => vm.Home.Status.FirstOrDefault(s => s.Label == label)?.Value ?? "(sem)";
Check("status: tudo salvo, sem backup", Status("Alterações") == "Tudo salvo" && Status("Último backup") == "Nenhum ainda");
Check("status: vagas e arquivo", Status("Vagas nas caixas") == $"{sav.BoxCount * sav.BoxSlotCount - 6}/{sav.BoxCount * sav.BoxSlotCount}" && Status("Arquivo") == "Black.sav");
vm.MoveSlot(vm.Boxes.Slots[0], vm.Boxes.Slots[20], true); Pump();
Check("status: alteração conta na hora (Início aberto)", Status("Alterações") == "1 não salva"
    && vm.Home.Status[0] is { IsWarning: true, HasCommand: true });
Check("salvar grava", vm.QuickSave()); Pump();
Check("status: salvo e backup de hoje", Status("Alterações") == "Tudo salvo" && Status("Último backup").StartsWith("Hoje, "));
vm.Home.Status.First(s => s.Label == "Último backup").Command!.Execute(null); Pump();
Check("status: backup abre a lista de backups", vm.CurrentPage == vm.SaveManager && vm.SaveManager.ShowBackups);
vm.SaveManager.BackToSavesCommand.Execute(null);
vm.GoToPage(-1); Pump();

// Barra lateral: grupos na ordem das paginas (Ctrl+1..9 iguais) e icone vetorial para toda pagina
var pages = vm.Pages;
Check("grupos: títulos só na primeira de cada grupo", string.Join(",", pages.Where(p => p.IsGroupStart).Select(p => p.GroupHeader)) == "POKÉMON,TREINADOR,OBTER,FERRAMENTAS"
    && pages[0].IsGroupStart && pages[0].NavMargin.Top > pages[1].NavMargin.Top);
Check("grupos: atalhos não mudaram", pages[0] == vm.Boxes && pages[0].Shortcut == "Ctrl+1" && pages[3] == vm.Pokedex && pages[3].Shortcut == "Ctrl+4");
Check("ícones: todas as páginas, Início e Ajuda têm desenho", pages.All(p => PKHeX.Modern.Controls.LineIcon.HasPath(p.Icon))
    && PKHeX.Modern.Controls.LineIcon.HasPath(vm.Home.Icon) && PKHeX.Modern.Controls.LineIcon.HasPath("❔"));

// Pokedex sem especie escolhida: resumo, faltam por geracao e "proxima que falta"
var dex = vm.Pokedex;
vm.CurrentPage = dex; _ = dex.RefreshAsync(); Pump(); // abrir a página já começa a ler: espera a leitura terminar
for (var end = DateTime.UtcNow.AddSeconds(30); (dex.IsBusy || dex.Progress.Count == 0) && DateTime.UtcNow < end;) { System.Threading.Thread.Sleep(10); Pump(); }
dex.OnlyOpenSave = true; dex.Selected = null; Pump();
Check("dex: quatro barras", dex.Progress.Count == 4 && dex.Progress[0].Label == "Living dex" && dex.Progress[0].Done == 6 && dex.Progress[0].Total > 600);
Check("dex: faltam por geração", dex.MissingByGeneration.Count > 1 && dex.MissingByGeneration.Sum(g => g.Missing) == dex.Progress[0].Total - 6 && !dex.IsComplete);
dex.NextMissingCommand.Execute(null);
var first = dex.Selected;
dex.NextMissingCommand.Execute(null);
Check("dex: próxima que falta avança", first is { IsOwned: false } && dex.Selected is { IsOwned: false } && dex.Selected != first);
dex.ClearSelectionCommand.Execute(null);
Check("dex: ‹ Resumo limpa a seleção", !dex.HasSelection);
dex.ShowMissingCommand.Execute(5);
Check("dex: clicar na geração filtra as que faltam", dex.GenerationFilter == 5 && dex.StatusIndex == 2 && dex.VisibleCards.Any() && dex.VisibleCards.All(c => c.Entry.Generation == 5 && !c.IsOwned));
Shot("pokedex_summary");
dex.StatusIndex = 0; dex.GenerationFilter = null; dex.OnlyOpenSave = false;
vm.GoToPage(-1); Pump();
Shot("home_default");

// Temas: cada um troca os pinceis, os raios e a fonte; a cor de destaque segue a sugestao do tema.
Color Card() => Application.Current!.TryGetResource("CardBackground", ThemeVariant.Dark, out var v) && v is ISolidColorBrush b ? b.Color : default;
CornerRadius Radius() => Application.Current!.TryGetResource("CardRadius", null, out var v) && v is CornerRadius r ? r : default;
foreach (var opt in vm.ThemeOptions)
{
    opt.SelectCommand.Execute(null); Pump();
    var t = opt.Preset;
    Check($"tema {t.Key}: cartão, raio e destaque", Card() == Color.Parse(t.Dark.Card) && Radius().TopLeft == Math.Round(12 * t.RadiusScale)
        && settings.ThemeKey == t.Key && settings.AccentColor == t.AccentKey && vm.ThemeText.Contains(t.ShortName));
    Shot("home_" + t.Key);
    var snow = win.GetVisualDescendants().OfType<PKHeX.Modern.Controls.HolidaySnow>().Single();
    var art = win.GetVisualDescendants().OfType<PKHeX.Modern.Controls.HolidayScene>().Single();
    var scene = win.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "HolidayCard");
    Check($"tema {t.Key}: cena e neve só no Natal", scene.IsVisible == (t.Key == AppTheme.HolidayKey) && snow.IsRunning == scene.IsVisible && art.IsRunning == scene.IsVisible);
    if (t.Key == AppTheme.HolidayKey)
    {
        // Um quadro por trio de iniciais (natal_trio_N.png) para conferir os gorros
        var frames = new System.Collections.Generic.HashSet<string>();
        for (int i = 0; i < PKHeX.Modern.Controls.HolidayScene.TrioCount; i++)
        {
            art.ShowTrio(i);
            using var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1100, 164)); bmp.Render(art);
            using var ms = new MemoryStream(); bmp.Save(ms, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); frames.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ms.ToArray())));
            bmp.Save(Path.Combine(work, $"natal_trio_{i}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        Check("oito trios de iniciais diferentes na cena", frames.Count == 8);
        PKHeX.Modern.Theme.Motion.Enabled = true; art.ShowTrio(7);
        for (int i = 0; i < 9; i++) art.Step();
        Check("depois do último trio volta o primeiro", art.Trio == 0);
        PKHeX.Modern.Theme.Motion.Enabled = false; art.ShowTrio(3); art.Step();
        Check("animações desligadas: o trio não troca", art.Trio == 3);
        PKHeX.Modern.Theme.Motion.Enabled = true;
        art.ShowTrio(0);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Light; Shot("home_natal_light");
        var phone = new Window { Width = 1536, Height = 650, Content = new MobileShell(vm) }; phone.Show(); Pump(15); phone.UpdateLayout(); Pump(5);
        phone.CaptureRenderedFrame()?.Save(Path.Combine(work, "phone_natal.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default); phone.Content = null; phone.Close();
        Application.Current.RequestedThemeVariant = ThemeVariant.Dark; }
    if (t.Key == "pixel") { Application.Current!.RequestedThemeVariant = ThemeVariant.Light; Shot("home_pixel_light"); Application.Current.RequestedThemeVariant = ThemeVariant.Dark; }
}
vm.ThemeOptions.First(o => o.Preset.Key == "default").SelectCommand.Execute(null); Pump();
Check("sem neve de volta ao Padrão", !win.GetVisualDescendants().OfType<PKHeX.Modern.Controls.HolidaySnow>().Single().IsRunning);
Check("volta ao Padrão", Card() == Color.Parse(AppTheme.Default.Dark.Card) && Radius().TopLeft == 12);
Console.WriteLine("Capturas: " + work);
Console.WriteLine(fails == 0 ? "TUDO OK" : $"{fails} FALHAS"); return fails == 0 ? 0 : 1;
