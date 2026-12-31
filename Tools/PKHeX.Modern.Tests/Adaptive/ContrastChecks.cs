// Contraste dos controles (WCAG 2.x), em todos os temas, cores de destaque e cores de jogo, claro e escuro.
// A conta é própria (não usa o ColorContrast do app) e a comparação é com o valor exato: 4,49 não vira 4,5.
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using PKHeX.Core;
using PKHeX.Modern.Services;
using PKHeX.Modern.Theme;

internal static class ContrastChecks
{
    private const double Text = 4.5, Mark = 3;

    public static double Ratio(Color a, Color b)
    {
        static double L(Color c) { static double F(byte v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B); }
        var (x, y) = (L(a), L(b)); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    public static Color Over(Color top, Color under)
    {
        double a = top.A / 255.0; byte M(byte x, byte y) => (byte)Math.Round(x * a + y * (1 - a));
        return Color.FromRgb(M(top.R, under.R), M(top.G, under.G), M(top.B, under.B));
    }

    private static Color C(IBrush? b) => b is ISolidColorBrush s ? Color.FromArgb((byte)Math.Round(s.Color.A * s.Opacity), s.Color.R, s.Color.G, s.Color.B) : throw new InvalidOperationException($"pincel {b}");

    /// <summary>Cores dos recursos: textos, avisos e destaque sobre os fundos em que aparecem.</summary>
    public static (int Count, List<string> Weak, double Worst) Resources(Action pump)
    {
        var app = Application.Current!; var weak = new List<string>(); int count = 0; double worst = 21;
        var games = Enum.GetValues<GameVersion>().Where(v => v.IsValidSavedVersion()).Select(v => (Name: v.ToString(), Preset: AccentTheme.ForGame(GameArt.Get(v).Color1))).DistinctBy(g => g.Preset.Dark).ToList();
        var accents = AccentTheme.Presets.Select(p => (Name: p.Key, Preset: p)).Concat(games).ToList();
        foreach (var theme in AppTheme.Presets)
        {
            AppTheme.Apply(theme);
            foreach (var (name, preset) in accents)
            {
                foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light })
                {
                    // As mesmas cores que o AccentTheme.Apply grava; o resto (fundos e avisos) vem do tema já aplicado
                    var own = AccentTheme.Resources(preset, theme, variant == ThemeVariant.Dark);
                    Color Of(string key) => own.TryGetValue(key, out var o) && o is IBrush x ? C(x) : app.TryGetResource(key, variant, out var v) && v is IBrush b ? C(b) : throw new InvalidOperationException(key);
                    void Pair(string fg, string bg, double min, string? under = null)
                    {
                        var back = Of(bg); if (back.A < 255) back = Over(back, Of(under!));
                        var r = Ratio(Of(fg), back); count++; if (min == Text) worst = Math.Min(worst, r);
                        if (r < min) weak.Add($"{theme.Key}/{name}/{variant}: {fg} em {bg} {r:0.000}");
                    }
                    string[] backs = ["CardBackground", "AppBackground", "SidebarBackground", "SlotBackground"];
                    foreach (var fill in new[] { "AccentFill", "AccentFillHover", "AccentFillPressed" }) Pair("OnAccent", fill, Text);
                    foreach (var part in new[] { "AccentButton", "ToggleButton", "SplitButton" })
                        foreach (var state in new[] { "", "PointerOver", "Pressed" })
                        {
                            var on = part == "AccentButton" ? "" : "Checked";
                            Pair($"{part}Foreground{on}{state}", $"{part}Background{on}{state}", Text);
                        }
                    foreach (var state in new[] { "", "PointerOver", "Pressed" })
                    {
                        Pair($"ComboBoxItemForegroundSelected{state}", $"ComboBoxItemBackgroundSelected{state}", Text);
                        Pair($"CheckBoxCheckGlyphForegroundChecked{state}", $"CheckBoxCheckBackgroundFillChecked{state}", Mark);
                        Pair($"ToggleSwitchKnobFillOn{state}", $"ToggleSwitchFillOn{state}", Mark);
                    }
                    foreach (var bg in backs) { Pair("AccentText", bg, Text); Pair("Accent", bg, Mark); }
                    Pair("AccentText", "AccentSoft", Text); Pair("TextMuted", "AccentSoft", Text);
                    if (name != accents[0].Name) continue; // o resto não depende da cor de destaque
                    foreach (var bg in backs) Pair("TextMuted", bg, Text);
                    foreach (var tint in new[] { "Good", "Info", "Warn", "Danger" }) { Pair($"Tint{tint}Foreground", $"Tint{tint}Background", Text, "CardBackground"); Pair($"Tint{tint}Foreground", $"Tint{tint}Background", Text, "AppBackground"); }
                    foreach (var fg in new[] { "TextShiny", "TextWarn" }) foreach (var bg in backs) Pair(fg, bg, Text);
                    foreach (var fg in new[] { "TextMale", "TextFemale" }) foreach (var bg in backs) Pair(fg, bg, Mark);
                }
            }
        }
        AppTheme.Apply(AppTheme.Default); AccentTheme.Apply(AccentTheme.Default); pump(); return (count, weak, worst);
    }

    /// <summary>Os controles de verdade, com os estilos do app: normal, ponteiro em cima e apertado.</summary>
    public static (int Count, List<string> Weak) Controls(Action pump)
    {
        var app = Application.Current!; var weak = new List<string>(); int count = 0;
        Button B(string classes) { var b = new Button { Content = "Salvar" }; b.Classes.AddRange(classes.Split(' ')); return b; }
        var tabs = new ListBox { ItemsSource = new[] { "Itens", "Bolas" }, SelectedIndex = 0 }; tabs.Classes.Add("tabs");
        var nav = new ListBox { ItemsSource = new[] { "Caixas", "Equipe" }, SelectedIndex = 0 }; nav.Classes.Add("nav");
        var toggle = new ToggleButton { Content = "Avançado", IsChecked = true }; var menu = new Button { Content = new Path { Data = Geometry.Parse("M0,0 L10,0"), Classes = { "menuLines" } } }; menu.Classes.Add("railMenu");
        var check = new CheckBox { Content = "Formas", IsChecked = true }; var mark = new TextBlock { Text = "✓", Classes = { "markCheck" } };
        var types = Enumerable.Range(0, 18).Select(t => new Border { Classes = { "chip" }, Background = TypeChipBrush((byte)t), Child = new TextBlock { Text = "Tipo" }, Tag = $"tipo {t}" }).ToList();
        var states = new[] { "GoodFill", "BadFill", "CardBorder" }.Select(k => { var b = new Border { Classes = { "chip" }, Child = new TextBlock { Text = "Selo" }, Tag = k }; b.Bind(Border.BackgroundProperty, b.GetResourceObservable(k)); return b; }).ToList();
        var buttons = new[] { "accent", "boxTab current", "soft", "good", "info", "warn", "danger" }.Select(B).ToList();
        var panel = new WrapPanel(); foreach (var c in buttons.Cast<Control>().Concat([tabs, nav, toggle, menu, check, mark]).Concat(types).Concat(states)) panel.Children.Add(c);
        var win = new Window { Width = 900, Height = 700, Content = new Border { Child = panel } }; ((Border)win.Content).Bind(Border.BackgroundProperty, win.GetResourceObservable("CardBackground")); win.Show(); pump();
        ContentPresenter Presenter(Control c) => c.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.TemplatedParent == c);
        void Test(string what, Color fg, Color bg, double min)
        {
            var card = C(((Border)win.Content!).Background); if (bg.A < 255) bg = Over(bg, card);
            var r = Ratio(fg, bg); count++; if (r < min) weak.Add($"{what} {r:0.000}");
        }
        // Só os temas que mudam a cor de destaque sugerida, mais as cores claras apontadas na revisão
        foreach (var (theme, accent) in AppTheme.Presets.Select(t => (t, AccentTheme.Find(t.AccentKey))).Concat(AccentTheme.Presets.Select(a => (AppTheme.Default, a))))
            foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                AppTheme.Apply(theme); AccentTheme.Apply(accent); app.RequestedThemeVariant = variant; pump();
                var at = $"{theme.Key}/{accent.Key}/{variant}";
                foreach (var state in new[] { "", ":pointerover", ":pressed" })
                {
                    void Set(Control c, bool on) { if (state.Length == 0) return; if (state == ":pressed") ((IPseudoClasses)c.Classes).Set(":pointerover", on); ((IPseudoClasses)c.Classes).Set(state, on); }
                    var items = new[] { tabs, nav }.Select(l => (Control)l.ContainerFromIndex(0)!).ToList();
                    foreach (var c in buttons.Cast<Control>().Concat(items).Append(toggle))
                    {
                        Set(c, true); pump(); var p = Presenter(c); var label = c.GetVisualDescendants().OfType<TextBlock>().First();
                        if (p.Opacity < 1 || c.Opacity < 1) weak.Add($"{at} {string.Join('.', c.Classes)}{state}: opacidade tira contraste");
                        Test($"{at} {c.GetType().Name} {string.Join('.', c.Classes)}{state}", C(label.Foreground), C(p.Background), Text); Set(c, false);
                    }
                    Set(menu, true); pump(); Test($"{at} botão do menu{state}", C(menu.GetVisualDescendants().OfType<Path>().First().Stroke), C(Presenter(menu).Background), Mark); Set(menu, false);
                    Set(check, true); pump();
                    var box = check.GetVisualDescendants().OfType<Border>().First(b => b.Name == "NormalRectangle"); var glyph = check.GetVisualDescendants().OfType<Path>().First(b => b.Name == "CheckGlyph");
                    Test($"{at} ✓ da caixa{state}", C(glyph.Fill), C(box.Background), Mark); Set(check, false);
                }
                Test($"{at} slot marcado", C(mark.Foreground), C(mark.Background), Text);
                foreach (var chip in types.Concat(states)) Test($"{at} selo {chip.Tag}", C(((TextBlock)chip.Child!).Foreground), C(chip.Background), Text);
            }
        win.Close(); pump(); return (count, weak);
    }

    private static IBrush TypeChipBrush(byte type) => new SolidColorBrush(Color.FromUInt32((uint)PKHeX.Drawing.PokeSprite.TypeColor.GetTypeSpriteColor(type).ToArgb() | 0xFF000000));
}
