using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace PKHeX.Modern.Theme;

/// <summary>
/// Contraste entre texto e fundo (WCAG 2.x), sem arredondar. Texto comum pede 4,5:1; ícones, bordas e marcas de
/// seleção, 3:1. A cor de destaque (<see cref="AccentTheme"/>), os selos coloridos e a faixa da marca saem daqui.
/// </summary>
public static class ColorContrast
{
    public const double Text = 4.5;
    public const double Mark = 3;
    /// <summary>A partir daqui o branco já é a escolha natural da cor: o preenchimento escurece um pouco até 4,5:1.</summary>
    private const double WhiteFriendly = 3.2;

    public static double Luminance(Color c)
    {
        static double F(byte v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return (0.2126 * F(c.R)) + (0.7152 * F(c.G)) + (0.0722 * F(c.B));
    }

    /// <summary>Contraste entre duas cores opacas, de 1 a 21.</summary>
    public static double Ratio(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>Mistura <paramref name="a"/> com <paramref name="b"/> (amount = quanto de b).</summary>
    public static Color Mix(Color a, Color b, double amount)
    {
        byte M(byte x, byte y) => (byte)Math.Round(x + ((y - x) * amount));
        return Color.FromRgb(M(a.R, b.R), M(a.G, b.G), M(a.B, b.B));
    }

    /// <summary>Leva a cor na direção de <paramref name="end"/> só o necessário para passar em <paramref name="ok"/>.</summary>
    public static Color Toward(Color c, Color end, Func<Color, bool> ok)
    {
        for (int i = 0; i < 100; i++)
        {
            var m = Mix(c, end, i / 100.0);
            if (ok(m))
                return m;
        }
        return end;
    }

    /// <summary>Texto para um fundo que não pode mudar (tipos, faixa da marca): branco se der leitura, senão um tom escuro da própria cor.</summary>
    public static Color On(Color fill)
    {
        if (Ratio(Colors.White, fill) >= Text)
            return Colors.White;
        return Toward(Mix(fill, Colors.Black, 0.82), Colors.Black, c => Ratio(c, fill) >= Text);
    }

    /// <summary>
    /// Preenchimento e texto de um botão de destaque. Vermelho, azul e roxo escurecem um pouco e seguem com texto branco;
    /// nas cores claras (lima, laranja, água, ciano), a cor fica como é e o texto passa para o escuro.
    /// </summary>
    public static (Color Fill, Color Text) Button(Color accent)
    {
        if (Ratio(Colors.White, accent) < WhiteFriendly)
            return (accent, On(accent));
        return (Toward(accent, Colors.Black, c => Ratio(Colors.White, c) >= Text), Colors.White);
    }

    // ---- Selos coloridos (Border.chip): o texto acompanha o fundo, qualquer que seja o tipo, o tema ou a cor do jogo.

    /// <summary>Liga a cor de texto automática num Border com fundo opaco. Herdada pelos textos de dentro.</summary>
    public static readonly AttachedProperty<bool> AutoTextProperty =
        AvaloniaProperty.RegisterAttached<Border, bool>("AutoText", typeof(ColorContrast));
    public static bool GetAutoText(Border b) => b.GetValue(AutoTextProperty);
    public static void SetAutoText(Border b, bool value) => b.SetValue(AutoTextProperty, value);

    static ColorContrast()
    {
        // Tratadores da classe: nenhum selo guarda inscrição, então nada precisa ser desfeito quando ele sai da tela.
        AutoTextProperty.Changed.AddClassHandler<Border>((b, _) => Refresh(b));
        Border.BackgroundProperty.Changed.AddClassHandler<Border>((b, _) => { if (GetAutoText(b)) Refresh(b); });
    }

    private static void Refresh(Border b)
    {
        if (GetAutoText(b) && b.Background is ISolidColorBrush { Color.A: 255, Opacity: >= 1 } s)
            b.SetValue(TextElement.ForegroundProperty, new SolidColorBrush(On(s.Color)));
        else
            b.ClearValue(TextElement.ForegroundProperty);
    }
}
