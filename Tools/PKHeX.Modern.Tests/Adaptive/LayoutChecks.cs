// Menus que avisam que continuam, linhas que quebram em vez de cortar e botões que não cobrem textos.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using PKHeX.Modern;
using PKHeX.Modern.Controls;
using PKHeX.Modern.Services;
using PKHeX.Modern.Theme;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

internal static class LayoutChecks
{
    private static IEnumerable<T> Seen<T>(Visual root) where T : Control => root.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible);
    private static Rect In(Visual v, Visual root) => new(v.TranslatePoint(default, root)!.Value, v.TranslatePoint(new Point(v.Bounds.Width, v.Bounds.Height), root)!.Value);
    private static bool Cut(TextBlock t) => t.TextLayout.TextLines.Any(l => l.HasCollapsed || l.HasOverflowed) || t.DesiredSize.Width > t.Bounds.Width + t.Margin.Left + t.Margin.Right + 1;
    /// <summary>Textos que não aparecem inteiros dentro de <paramref name="root"/>.</summary>
    private static List<string> CutTexts(Visual root) => [.. Seen<TextBlock>(root).Where(t => t.Bounds.Width > 0 && Cut(t)).Select(t => t.Text ?? "?")];

    public static void Run(string savePath, string dir, Action<string, bool, string> check, Action pump, Action<Func<bool>> until)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

        // FlowPanel: quebra sem perder largura e divide a sobra
        {
            Border Box(double width, double grow = 0) { var b = new Border { Height = 10 }; FlowPanel.SetBasis(b, width); FlowPanel.SetGrow(b, grow); return b; }
            var panel = new FlowPanel { Spacing = 10, LineSpacing = 5 }; foreach (var b in new[] { Box(100, 1), Box(50), Box(80) }) panel.Children.Add(b);
            void Lay(double w) { panel.Measure(new Size(w, double.PositiveInfinity)); panel.Arrange(new Rect(0, 0, w, panel.DesiredSize.Height)); }
            Lay(300); Check("FlowPanel: cabe numa linha e a sobra vai para quem cresce", panel.DesiredSize.Height == 10 && panel.Children[0].Bounds.Width == 150 && panel.Children[2].Bounds.Right == 300, $"{panel.Children[0].Bounds} {panel.Children[2].Bounds}");
            Lay(200); Check("FlowPanel: o que não cabe desce inteiro", panel.DesiredSize.Height == 25 && panel.Children[2].Bounds is { X: 0, Y: 15, Width: 80 }, $"{panel.Children[2].Bounds}");
            Lay(60); Check("FlowPanel: mais estreito que o filho, um por linha sem passar da borda", panel.DesiredSize.Height == 40 && panel.Children.All(c => c.Bounds.Right <= 60.01));
            panel.Children[1].IsVisible = false; Lay(200); Check("FlowPanel: escondido não ocupa espaço nem intervalo", panel.DesiredSize.Height == 10 && panel.Children[2].Bounds.Right == 200);
        }

        {
            var count = new TextBlock { Text = "21 espécies" }; FlowPanel.SetGrow(count, 0.001); var box = new Border { Height = 20 }; FlowPanel.SetBasis(box, 100); FlowPanel.SetGrow(box, 3);
            var panel = new FlowPanel { Spacing = 8, Children = { box, count } }; var win = new Window { Width = 420, Height = 100, Content = panel }; win.Show(); pump();
            count.Text = "1025 espécie(s) na lista"; pump(); var text = count.TextLayout.WidthIncludingTrailingWhitespace;
            Check("FlowPanel: texto que cresce depois ganha o espaço de que precisa", count.Bounds.Width >= text - 0.5 && count.Bounds.Right <= panel.Bounds.Width + 0.5, $"{count.Bounds} para {text:0.#}"); win.Close();
        }

        // Menus: a setinha segue a rolagem
        foreach (var (w, h) in new[] { (800, 360), (892, 412) })
        {
            var vm = new MainViewModel(new AppSettings { CheckForUpdates = false }) { IsTouchUI = true };
            var win = new Window { Width = w, Height = h, Content = new MobileShell(vm) }; win.Show(); pump();
            vm.Open(savePath); until(() => vm.HasSave); vm.CurrentPage = vm.Boxes; pump(); pump();
            var hint = Seen<ScrollHint>(win).Single(); var list = hint.Target!; var scroll = Seen<ScrollViewer>(list).First();
            double end = scroll.Extent.Height - scroll.Viewport.Height;
            Check($"{w}x{h}: no começo só a seta de baixo", hint.Above == 0 && hint.Below > 0, $"{hint.Above} {hint.Below}");
            var covered = new List<string>(); bool both = true;
            for (double y = 0; y <= end; y += 7)
            {
                scroll.Offset = new Vector(0, y); pump();
                if (y > 2 && y < end - 2) both &= hint.Above > 0 && hint.Below > 0;
                // Os traços ficam na faixa do indicador; nenhum ícone ou nome que está inteiro na tela pode entrar nela
                foreach (var item in Seen<ListBoxItem>(list))
                    foreach (var v in item.GetVisualDescendants().Where(v => v is LineIcon or TextBlock))
                    {
                        var r = In(v, scroll); if (r.Top < 0 || r.Bottom > scroll.Bounds.Height) continue;
                        if (r.Top < hint.Above - 3 || r.Bottom > scroll.Bounds.Height - hint.Below + 3) covered.Add($"y={y} {(v as TextBlock)?.Text ?? "ícone"} {r.Top:0}-{r.Bottom:0} ({hint.Above:0}/{hint.Below:0})");
                    }
            }
            Check($"{w}x{h}: no meio, as duas", both);
            Check($"{w}x{h}: o indicador não cobre ícone nem nome inteiro", covered.Count == 0, string.Join("; ", covered.Take(3)));
            scroll.Offset = new Vector(0, end); pump();
            Check($"{w}x{h}: no fim só a de cima", hint.Above > 0 && hint.Below == 0, $"{hint.Above} {hint.Below}");
            Check($"{w}x{h}: não tira área da lista nem recebe toque", hint.Bounds.Size == list.Bounds.Size && !hint.IsHitTestVisible && win.InputHitTest(In(hint, win).Center) is Visual hit && !hit.GetVisualAncestors().Contains(hint) && hit != hint);
            Check($"{w}x{h}: nomes do trilho inteiros", Seen<TextBlock>(list).Where(t => t.Classes.Contains("railLabel")).All(t => !Cut(t)), string.Join(", ", CutTexts(list)));
            int layouts = 0; void Count(object? s, EventArgs e) => layouts++;
            win.LayoutUpdated += Count; for (int i = 0; i < 20; i++) pump(); win.LayoutUpdated -= Count;
            Check($"{w}x{h}: parado, nada pede novo arranjo", layouts == 0, $"{layouts}");
            win.Close(); pump();
        }
        {
            var vm = new MainViewModel(new AppSettings { CheckForUpdates = false }); var win = new Window { Width = 1100, Height = 1300, Content = new MainView { DataContext = vm } }; win.Show(); pump();
            vm.Open(savePath); until(() => vm.HasSave); vm.CurrentPage = vm.Boxes; pump(); pump();
            Check("menu que cabe inteiro não mostra seta", Seen<ScrollHint>(win).All(x => x is { Above: 0, Below: 0 }) && Seen<ScrollHint>(win).Any());
            win.Close();
        }

        // Pokédex, saves, backups e caçada, com a fonte do tema e a Pokémon GB (a mais larga)
        var folder = Path.Combine(dir, "saves-arranjo"); Directory.CreateDirectory(folder); File.Copy(savePath, Path.Combine(folder, "Black.sav"), true);
        SaveBackup.BeforeOverwrite(Path.Combine(folder, "Black.sav"));
        foreach (var font in new[] { "theme", "pokemongb" })
        {
            AppTheme.SetFont(font);
            var vm = new MainViewModel(new AppSettings { CheckForUpdates = false, SavesFolder = folder }); var win = new Window { Width = 960, Height = 768, Content = new MainView { DataContext = vm } }; win.Show(); pump();
            vm.Open(savePath); until(() => vm.HasSave);
            foreach (var width in new[] { 960, 1100, 1180, 1366 })
            {
                var at = $"{width} px, fonte {font}"; win.Width = width; pump();
                vm.SaveManager.ShowBackups = false; vm.Pokedex.ShowAdvancedFilters = false; vm.Pokedex.ShowForms = false; vm.CurrentPage = vm.Pokedex; until(() => !vm.Pokedex.IsBusy && vm.Pokedex.VisibleCards.Count > 0); pump(); pump();
                var filters = Seen<FlowPanel>(win).Single(p => p.Name == "DexFilters"); var cut = CutTexts(filters);
                var outside = filters.Children.Where(c => c.IsVisible && c.Bounds.Right > filters.Bounds.Width + 0.5).Select(c => $"{c.GetType().Name} {c.Bounds} em {filters.Bounds.Width:0.##}").ToList();
                Check($"Pokédex em {at}: filtros inteiros", cut.Count == 0 && outside.Count == 0, string.Join(", ", cut.Concat(outside)));
                var side = Seen<Border>(win).Single(b => b.Classes.Contains("dexSide")); var bar = In(side, win);
                var over = Seen<TextBlock>(side).Where(t => t.Text is { Length: > 0 }).Where(t => In(t, win) is var r && r.Width > 0 && r.Right > bar.Right - 14).Select(t => t.Text!).ToList();
                Check($"Pokédex em {at}: contadores do resumo longe da barra", over.Count == 0 && CutTexts(side).Count == 0, string.Join(", ", over.Concat(CutTexts(side))));
                vm.Pokedex.ShowAdvancedFilters = true; vm.Pokedex.ShowForms = true; pump(); pump();
                var cards = Seen<ItemsRepeater>(win).First(); var area = cards.GetVisualAncestors().OfType<ScrollViewer>().First();
                Check($"Pokédex em {at}: com tudo aberto, a lista ainda rola em mais de 250 px", area.Viewport.Height > 250, $"{area.Viewport.Height:0}");
                vm.CurrentPage = vm.SaveManager; var t1 = vm.SaveManager.RefreshAsync(); until(() => t1.IsCompleted && Seen<Border>(win).Any(b => b.Classes.Contains("saveCard"))); pump();
                var card = Seen<Border>(win).First(b => b.Classes.Contains("saveCard") && b.DataContext is SaveEntryViewModel); var when = Seen<TextBlock>(card).Single(t => t.Text == ((SaveEntryViewModel)card.DataContext!).LastWrite);
                Check($"Saves em {at}: data e hora inteiras, sem botão por cima", !Cut(when) && Seen<Button>(card).All(b => !In(b, card).Intersects(In(when, card))));
                vm.SaveManager.ShowBackups = true; var t2 = vm.SaveManager.RefreshBackupsAsync(); until(() => t2.IsCompleted && Seen<Border>(win).Any(b => b.DataContext is BackupEntryViewModel)); pump();
                var copy = Seen<Border>(win).First(b => b.Classes.Contains("saveCard") && b.DataContext is BackupEntryViewModel); var date = Seen<TextBlock>(copy).Single(t => t.Text == ((BackupEntryViewModel)copy.DataContext!).When);
                Check($"Backups em {at}: a lixeira não cobre a data", !Cut(date) && Seen<Button>(copy).All(b => !In(b, copy).Intersects(In(date, copy))));
            }
            win.Close(); pump();

            // Rodapé do menu: no toque, os cinco botões não cabem numa linha de 200 px
            var keyboard = App.ShowShortcuts;
            foreach (var (device, w, h, mode, desktop) in new[] { ("mouse", 1440, 900, 0, true), ("computador por toque", 1280, 720, 2, true), ("computador por toque, menu aberto", 1000, 720, 2, true), ("tablet", 1280, 800, 0, false), ("tablet, menu aberto", 1000, 700, 0, false), ("celular, menu aberto", 892, 412, 0, false) })
            {
                App.ShowShortcuts = desktop; var side = new MainViewModel(new AppSettings { CheckForUpdates = false, InterfaceMode = mode }); var menu = new Window { Width = w, Height = h, Content = desktop ? new MainView { DataContext = side } : new MobileShell(side) }; menu.Show(); pump();
                side.Open(savePath); until(() => side.HasSave); side.IsMenuOpen = true; pump(); pump();
                var help = Seen<Button>(menu).Single(b => b.Classes.Contains("helpNav")); var foot = (Panel)help.Parent!; bool finger = side.IsTouchLayout || side.IsPhone; var wrong = new List<string>();
                foreach (var (name, code) in new[] { ("Ajuda", "PT"), ("Help", "EN"), ("Ayuda", "ES"), ("帮助", "中") })
                {
                    help.Content = name; Seen<Button>(menu).Single(b => b.Name == "LanguageButton").Content = "🌐 " + code; pump(); var all = Seen<Button>(foot).ToList();
                    wrong.AddRange(CutTexts(foot).Select(t => $"{name}: “{t}” cortado")); wrong.AddRange(all.Where(b => b.Bounds.X < -0.5 || b.Bounds.Right > foot.Bounds.Width + 0.5).Select(b => $"{name}: {b.Content} fora ({b.Bounds} em {foot.Bounds.Width:0})"));
                    wrong.AddRange(all.SelectMany((a, i) => all.Skip(i + 1).Where(b => a.Bounds.Intersects(b.Bounds)).Select(b => $"{name}: {a.Content} sobre {b.Content}"))); if (finger) wrong.AddRange(all.Where(b => b.Bounds.Width < 47.5 || b.Bounds.Height < 47.5).Select(b => $"{name}: {b.Content} pequeno ({b.Bounds.Size})"));
                    if (!finger && all.Any(b => Math.Abs(b.Bounds.Center.Y - help.Bounds.Center.Y) > 1)) wrong.Add($"{name}: com mouse deveria ficar numa linha só");
                }
                Check($"rodapé do menu ({device}, fonte {font}): inteiro, sem sobreposição", wrong.Count == 0 && Seen<Button>(foot).Count() == (desktop ? 5 : 4), string.Join("; ", wrong.Take(4))); menu.Close(); pump();
            }
            App.ShowShortcuts = keyboard;
        }
        AppTheme.SetFont("theme"); pump();
    }
}
