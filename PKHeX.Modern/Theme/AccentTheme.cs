using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace PKHeX.Modern.Theme;

/// <summary>Uma cor de destaque, com a versao para o tema escuro e para o claro.</summary>
public sealed record AccentPreset(string Key, string Name, Color Dark, Color Light)
{
    public IBrush Brush { get; } = new SolidColorBrush(Dark);
}

/// <summary>
/// Cor de destaque configuravel. Sobrescreve Accent, AccentSoft e SystemAccentColor* nos dicionarios de tema
/// do Application (que tem prioridade sobre Palette.axaml), entao tudo que usa DynamicResource muda na hora.
/// </summary>
public static class AccentTheme
{
    public static IReadOnlyList<AccentPreset> Presets { get; } =
    [
        new("red", "Vermelho (Pokébola)", Color.Parse("#E5484D"), Color.Parse("#D93D42")),
        new("cyan", "Ciano", Color.Parse("#22B8CF"), Color.Parse("#0C8599")),
        new("blue", "Azul", Color.Parse("#4C8DF6"), Color.Parse("#2563EB")),
        new("purple", "Roxo", Color.Parse("#8E6CEF"), Color.Parse("#6D4AD8")),
        new("green", "Verde", Color.Parse("#3DBE6B"), Color.Parse("#2F8A42")),
        new("orange", "Laranja", Color.Parse("#F59E3B"), Color.Parse("#D97706")),
        new("lime", "Lima (Z-A)", Color.Parse("#B8E62E"), Color.Parse("#5E8A00")),
        new("teal", "Água (ORAS)", Color.Parse("#2EC4B6"), Color.Parse("#0F8F84")),
    ];

    public static AccentPreset Default => Presets[0];

    /// <summary>Chave da opção “Cor do jogo do save”: o destaque segue a cor da versão aberta (Services/GameArt).</summary>
    public const string GameKey = "game";
    /// <summary>A opção no seletor (bolinha em arco-íris); sem save aberto, vale o vermelho padrão.</summary>
    public static AccentPreset GameOption { get; } = new(GameKey, "Cor do jogo do save", Default.Dark, Default.Light);

    /// <summary>
    /// Destaque a partir da cor de uma versão, ajustada para dar leitura: no escuro, cores muito escuras clareiam;
    /// no claro, cores muito claras (Yellow, Gold, X) escurecem.
    /// </summary>
    public static AccentPreset ForGame(uint argb)
    {
        var c = Color.FromUInt32(argb | 0xFF000000);
        double lum = ((0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B)) / 255;
        // O texto dos botões sai do ColorContrast; aqui é só o brilho. Mistura o bastante para chegar ao brilho-alvo (misturar com preto
        // multiplica o brilho; com branco, aproxima de 1): no escuro, entre 0,42 e 0,62; no claro, até 0,46.
        var dark = lum < 0.38 ? ColorContrast.Mix(c, Colors.White, Math.Max(0.18, (0.42 - lum) / (1 - lum)))
            : lum > 0.72 ? ColorContrast.Mix(c, Colors.Black, 1 - (0.62 / lum)) : c;
        var light = lum > 0.5 ? ColorContrast.Mix(c, Colors.Black, 1 - (0.46 / lum)) : c;
        return new(GameKey, GameOption.Name, dark, light);
    }

    /// <summary>
    /// Brilho suave da cor do jogo no alto da área principal (DynamicResource GameTint); null = sem brilho.
    /// </summary>
    public static void ApplyGameTint(uint? argb)
    {
        if (Application.Current is not { } app)
            return;
        if (argb is not { } v)
        {
            app.Resources["GameTint"] = Brushes.Transparent;
            return;
        }
        var c = Color.FromUInt32(v | 0xFF000000);
        app.Resources["GameTint"] = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(0x30, c.R, c.G, c.B), 0), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.32) },
        };
    }

    public static AccentPreset Find(string? key) => Presets.FirstOrDefault(p => p.Key == key) ?? Default;

    /// <summary>Aplica a cor nos dois temas (claro e escuro).</summary>
    public static void Apply(AccentPreset preset)
    {
        if (Application.Current is not { } app)
            return;
        _opacity ??= ReadOpacities(app);
        // O fundo suave do destaque mistura a cor com o cartao do tema atual.
        // SetItems avisa a janela uma vez só por tema (eram mais de cem avisos, um por pincel).
        GetThemeDictionary(app, ThemeVariant.Dark).SetItems(Resources(preset, AppTheme.Current, dark: true));
        GetThemeDictionary(app, ThemeVariant.Light).SetItems(Resources(preset, AppTheme.Current, dark: false));
    }

    /// <summary>Todos os recursos que mudam com a cor de destaque, para uma das variantes do tema.</summary>
    public static Dictionary<object, object?> Resources(AccentPreset preset, AppThemePreset theme, bool dark)
    {
        var d = new Dictionary<object, object?>();
        if (dark) Fill(d, preset.Dark, theme.Dark, 0.22, Colors.White);
        else Fill(d, preset.Light, theme.Light, 0.12, Colors.Black);
        return d;
    }

    /// <summary>As cores de um destaque num tema. Tudo sai de uma cor só, já com o contraste conferido.</summary>
    /// <param name="Accent">Bordas, marcas de seleção e gráficos: 3:1 ou mais sobre os fundos do tema.</param>
    /// <param name="Fill">Fundo dos botões de destaque; Hover e Pressed só se afastam da cor do texto.</param>
    /// <param name="OnFill">Texto e ícones sobre Fill, Hover e Pressed: 4,5:1 ou mais.</param>
    /// <param name="Soft">Fundo suave de item selecionado.</param>
    /// <param name="Text">Destaque usado como texto: 4,5:1 ou mais sobre os fundos do tema e sobre Soft.</param>
    public sealed record AccentShades(Color Accent, Color Fill, Color Hover, Color Pressed, Color OnFill, Color Soft, Color Text);

    /// <param name="away">Para onde a cor vai quando falta contraste: branco no tema escuro, preto no claro.</param>
    public static AccentShades Shades(Color accent, ThemePalette theme, double softAmount, Color away)
    {
        var card = Color.Parse(theme.Card);
        Color[] backs = [card, Color.Parse(theme.Background), Color.Parse(theme.Sidebar), Color.Parse(theme.Slot)];
        var mark = ColorContrast.Toward(accent, away, c => backs.All(b => ColorContrast.Ratio(c, b) >= ColorContrast.Mark));
        var (fill, onFill) = ColorContrast.Button(accent);
        var step = onFill == Colors.White ? Colors.Black : Colors.White;
        // O texto secundário também aparece sobre o fundo suave: a mistura para antes de atrapalhar a leitura dele.
        var muted = Color.Parse(theme.Muted);
        var soft = ColorContrast.Mix(card, accent, softAmount);
        while (softAmount > 0.08 && ColorContrast.Ratio(muted, soft) < ColorContrast.Text)
            soft = ColorContrast.Mix(card, accent, softAmount -= 0.01);
        var text = ColorContrast.Toward(accent, away, c => backs.Append(soft).All(b => ColorContrast.Ratio(c, b) >= ColorContrast.Text));
        return new(mark, fill, ColorContrast.Mix(fill, step, 0.10), ColorContrast.Mix(fill, step, 0.20), onFill, soft, text);
    }

    /// <summary>
    /// Pinceis do Fluent que, no tema claro, guardam a cor de destaque do sistema ao carregar e nao seguem
    /// SystemAccentColor (o seletor de nivel ficava azul). Sobrescrevemos todos com a cor escolhida.
    /// Lista obtida varrendo os recursos do FluentTheme 11.3 (pinceis com a cor de destaque padrao). Na 12.2, os
    /// que entraram sao so do TableView e do TabbedPage, que nao usamos.
    /// </summary>
    private static readonly string[] AccentBrushKeys =
    [
        "SystemControlBackgroundAccentBrush",
        "SystemControlDisabledAccentBrush",
        "SystemControlRevealFocusVisualBrush",
        "SystemControlForegroundAccentBrush",
        "SystemControlHighlightAccentBrush",
        "SystemControlHighlightAltAccentBrush",
        "SystemControlHighlightAltListAccentHighBrush",
        "SystemControlHighlightAltListAccentLowBrush",
        "SystemControlHighlightAltListAccentMediumBrush",
        "SystemControlHighlightListAccentHighBrush",
        "SystemControlHighlightListAccentLowBrush",
        "SystemControlHighlightListAccentMediumBrush",
        "SystemControlHyperlinkTextBrush",
        "SystemControlHighlightAccentRevealBackgroundBrush",
        "SystemControlHighlightAccent3RevealBackgroundBrush",
        "SystemControlHighlightAccent2RevealBackgroundBrush",
        "AccentButtonBackground",
        "ToggleButtonBackgroundChecked",
        "HyperlinkButtonForeground",
        "HyperlinkButtonForegroundPointerOver",
        "ComboBoxItemBackgroundSelected",
        "ComboBoxItemBackgroundSelectedPressed",
        "ComboBoxItemBackgroundSelectedPointerOver",
        "ComboBoxBackgroundUnfocused",
        "TextControlBorderBrushFocused",
        "TextControlSelectionHighlightColor",
        "TextControlButtonBackgroundPressed",
        "TextControlButtonForegroundPointerOver",
        "CheckBoxCheckBackgroundStrokeIndeterminate",
        "CheckBoxCheckBackgroundFillChecked",
        "CheckBoxCheckBackgroundFillIndeterminate",
        "CalendarViewSelectedHoverBorderBrush",
        "CalendarViewSelectedPressedBorderBrush",
        "CalendarViewSelectedBorderBrush",
        "RadioButtonOuterEllipseCheckedStroke",
        "RadioButtonOuterEllipseCheckedFill",
        "SliderThumbBackground",
        "SliderTrackValueFill",
        "SliderTrackValueFillPointerOver",
        "SliderTrackValueFillPressed",
        "ToggleSwitchFillOn",
        "ToggleSwitchStrokeOnPointerOver",
        "DatePickerFlyoutPresenterHighlightFill",
        "TimePickerFlyoutPresenterHighlightFill",
        "TabItemHeaderSelectedPipeFill",
        "TreeViewItemBackgroundSelected",
        "TreeViewItemBackgroundSelectedPointerOver",
        "SplitButtonBackgroundChecked",
        "CalendarDatePickerBackgroundFocused",
    ];

    /// <summary>Fundos com texto ou marca por cima (normal, ponteiro em cima e apertado), nos dois temas.</summary>
    private static readonly string[] FillKeys =
    [
        "AccentButtonBackground", "ToggleButtonBackgroundChecked", "SplitButtonBackgroundChecked", "ComboBoxItemBackgroundSelected",
        "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillIndeterminate", "RadioButtonOuterEllipseCheckedFill",
        "ToggleSwitchFillOn", "TextControlButtonBackgroundPressed",
    ];

    /// <summary>O que vai por cima dos <see cref="FillKeys"/>: texto do botão, ✓ da caixa, bolinha da chave.</summary>
    private static readonly string[] OnFillKeys =
    [
        "AccentButtonForeground", "ToggleButtonForegroundChecked", "SplitButtonForegroundChecked", "ComboBoxItemForegroundSelected",
        "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundIndeterminate", "RadioButtonCheckGlyphFill",
        "ToggleSwitchKnobFillOn", "TextControlButtonForegroundPressed",
    ];

    /// <summary>Destaque usado como texto.</summary>
    private static readonly string[] TextKeys =
    [
        "SystemControlForegroundAccentBrush", "SystemControlHyperlinkTextBrush", "HyperlinkButtonForeground", "HyperlinkButtonForegroundPointerOver",
        "HyperlinkButtonForegroundPressed", "TextControlButtonForegroundPointerOver",
    ];

    /// <summary>
    /// No tema claro, os pinceis de "ponteiro em cima" e "apertado" tambem guardam o azul do sistema: recebem a cor
    /// escolhida. No escuro eles seguiriam SystemAccentColor, mas com os mesmos tons o app fica igual nos dois.
    /// </summary>
    private static readonly string[] MarkKeys =
    [
        "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeIndeterminate", "RadioButtonOuterEllipseCheckedStroke", "SliderThumbBackground",
    ];

    // Opacidade original de cada pincel (as variantes Low/Medium sao translucidas).
    private static Dictionary<string, double>? _opacity;

    private static Dictionary<string, double> ReadOpacities(Application app)
    {
        var result = new Dictionary<string, double>();
        foreach (var key in AccentBrushKeys)
            result[key] = app.TryGetResource(key, ThemeVariant.Light, out var v) && v is IBrush b ? b.Opacity : 1;
        return result;
    }

    internal static ResourceDictionary GetThemeDictionary(Application app, ThemeVariant variant)
    {
        if (app.Resources.ThemeDictionaries.TryGetValue(variant, out var existing) && existing is ResourceDictionary rd)
            return rd;
        var created = new ResourceDictionary();
        app.Resources.ThemeDictionaries[variant] = created;
        return created;
    }

    private static void Fill(Dictionary<object, object?> d, Color preset, ThemePalette theme, double softAmount, Color away)
    {
        var s = Shades(preset, theme, softAmount, away);
        var accent = s.Accent;
        foreach (var key in AccentBrushKeys)
            d[key] = new SolidColorBrush(accent, _opacity?.GetValueOrDefault(key, 1) ?? 1);
        States(FillKeys, s.Fill, s.Hover, s.Pressed);
        States(OnFillKeys, s.OnFill, s.OnFill, s.OnFill);
        States(MarkKeys, accent, accent, accent);
        foreach (var key in TextKeys)
            d[key] = new SolidColorBrush(s.Text);
        d["Accent"] = new SolidColorBrush(accent);
        d["AccentFill"] = new SolidColorBrush(s.Fill);
        d["AccentFillHover"] = new SolidColorBrush(s.Hover);
        d["AccentFillPressed"] = new SolidColorBrush(s.Pressed);
        d["OnAccent"] = new SolidColorBrush(s.OnFill);
        d["AccentText"] = new SolidColorBrush(s.Text);
        d["AccentSoft"] = new SolidColorBrush(s.Soft);
        d["SystemAccentColor"] = accent;
        d["SystemAccentColorDark1"] = ColorContrast.Mix(accent, Colors.Black, 0.12);
        d["SystemAccentColorDark2"] = ColorContrast.Mix(accent, Colors.Black, 0.25);
        d["SystemAccentColorDark3"] = ColorContrast.Mix(accent, Colors.Black, 0.38);
        d["SystemAccentColorLight1"] = ColorContrast.Mix(accent, Colors.White, 0.15);
        d["SystemAccentColorLight2"] = ColorContrast.Mix(accent, Colors.White, 0.30);
        d["SystemAccentColorLight3"] = ColorContrast.Mix(accent, Colors.White, 0.45);

        void States(string[] keys, Color normal, Color hover, Color pressed)
        {
            foreach (var key in keys)
            {
                d[key] = new SolidColorBrush(normal);
                d[key + "PointerOver"] = new SolidColorBrush(hover);
                d[key + "Pressed"] = new SolidColorBrush(pressed);
            }
        }
    }
}
