using System;

namespace PKHeX.Modern.Services;

/// <summary>Escolha do usuário em ⚙ › Interface: automática (pelo espaço e pelo aparelho), sempre compacta ou por toque.</summary>
public enum InterfaceMode { Auto, Compact, Touch }

/// <summary>Navegação: barra lateral inteira ou trilho de ícones (a barra abre por cima, pelo botão Menu).</summary>
public enum NavigationMode { Full, Rail }

/// <summary>Editor: painel ao lado da página, ou resumo ao lado que se expande por cima dela.</summary>
public enum EditorPlacement { Side, Expandable }

/// <summary>
/// Como dividir o espaço da janela. É só conta (sem controles), a partir do tamanho da janela e do modo: a mesma entrada
/// dá sempre a mesma saída, então a tela não oscila entre dois arranjos ao redimensionar. Os pontos de quebra saem da
/// largura mínima de cada painel. Toque aumenta os alvos, mas não muda os pontos de quebra dos painéis.
/// </summary>
/// <param name="Phone">Tela baixa ou estreita demais para as barras do desktop: cabeçalho único e páginas próprias.</param>
/// <param name="Touch">Alvos de 48 e comandos simplificados.</param>
/// <param name="NavigationWidth">Largura ocupada pela barra lateral ou pelo trilho.</param>
/// <param name="EditorWidth">Largura do editor (ou do resumo, quando expansível).</param>
/// <param name="SinglePane">Bank: não cabem duas grades lado a lado; mostra uma por vez.</param>
/// <param name="PageScale">Redução das páginas ainda sem arranjo de celular (1 = nenhuma).</param>
/// <param name="ShellScale">Redução de tudo, só abaixo do menor tamanho suportado (1 = nenhuma).</param>
public sealed record AdaptiveLayout(bool Phone, bool Touch, NavigationMode Navigation, double NavigationWidth, EditorPlacement Editor,
    double EditorWidth, bool SinglePane, double PageScale, double ShellScale)
{
    public const double FullNavigation = 232, Rail = 64, TouchRail = 76;
    /// <summary>Menor largura em que as seis colunas de uma caixa e o cabeçalho dela cabem ao lado do editor.</summary>
    public const double MinContent = 560;
    public const double MinEditor = 320, DefaultEditor = 360, WideEditor = 410, MaxEditor = 560, Summary = 264;
    /// <summary>Abaixo disso, abas, barra de ações e cabeçalho da página tomariam mais da metade da altura.</summary>
    public const double MinDesktopHeight = 520, MinDesktopWidth = 720;
    /// <summary>Menor área em que o arranjo de celular cabe sem reduzir.</summary>
    public const double MinPhoneWidth = 640, MinPhoneHeight = 336;
    /// <summary>Largura para a qual as páginas do desktop foram desenhadas (a janela mínima antiga menos a barra).</summary>
    public const double PageDesignWidth = 860;
    public const double MinPane = 300;
    /// <summary>Lado mínimo de um alvo de toque.</summary>
    public const double TouchTarget = 48;

    /// <summary>A janela em que os três painéis cabem inteiros.</summary>
    public static double WideWidth => FullNavigation + MinContent + DefaultEditor + 28;

    /// <param name="touchDevice">O aparelho é só de toque (Android).</param>
    /// <param name="editorPreference">Largura escolhida arrastando a borda do editor (0 = automática).</param>
    public static AdaptiveLayout For(double width, double height, bool touchDevice, InterfaceMode mode = InterfaceMode.Auto, double editorPreference = 0)
    {
        bool touch = touchDevice || mode == InterfaceMode.Touch;
        if (!(width > 0) || !(height > 0))
            (width, height) = (WideWidth, MinDesktopHeight); // ainda sem medida
        bool phone = height < MinDesktopHeight || width < MinDesktopWidth;
        var shell = phone ? Math.Min(1, Math.Min(width / MinPhoneWidth, height / MinPhoneHeight)) : 1;
        width /= shell;

        bool full = !phone && mode != InterfaceMode.Compact && width >= WideWidth;
        var navigation = full ? FullNavigation : touch || phone ? TouchRail : Rail;
        var free = width - navigation;
        bool side = !phone && free - MinEditor >= MinContent;
        double editor = Summary;
        if (side)
        {
            var wanted = editorPreference > 0 ? editorPreference : width >= 1400 ? WideEditor : DefaultEditor;
            editor = Math.Clamp(wanted, MinEditor, Math.Min(MaxEditor, free - MinContent));
        }
        return new AdaptiveLayout(phone, touch, full ? NavigationMode.Full : NavigationMode.Rail, navigation,
            side ? EditorPlacement.Side : EditorPlacement.Expandable, editor, free < 2 * MinPane + 24,
            phone ? Math.Clamp((free - 16) / PageDesignWidth, 0.7, 1) : 1, shell);
    }
}
