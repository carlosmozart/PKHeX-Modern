using System;
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;

namespace PKHeX.Modern.Android;

/// <summary>Inicializa o Avalonia quando o Android cria o processo; a tela vem depois, pela <see cref="MainActivity"/>.</summary>
[Application]
public sealed class MainApplication(IntPtr javaReference, JniHandleOwnership transfer)
    : AvaloniaAndroidApplication<App>(javaReference, transfer)
{
    // Simbolos e emoji que a Inter nao tem vem de fontes embutidas (Noto, OFL): a busca na fonte de emoji do sistema
    // desenhava "≣" no lugar de ♂/♀ e dos icones dos botoes.
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) => base.CustomizeAppBuilder(builder).WithInterFont()
        .With(PKHeX.Modern.Theme.FontFallbacks.Options(android: true));
}
