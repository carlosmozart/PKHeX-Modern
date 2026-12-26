using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PKHeX.Modern.Controls;

/// <summary>
/// Janelas por cima do app (dialogBackdrop): ao abrir, o foco entra nelas e o Tab circula só ali dentro; ao fechar, volta
/// para onde estava. O foco vai para a janela, e não para um botão: um Enter apressado não confirma nada.
/// </summary>
public static class ModalFocus
{
    public static readonly AttachedProperty<bool> IsOnProperty = AvaloniaProperty.RegisterAttached<Border, bool>("IsOn", typeof(ModalFocus));
    public static bool GetIsOn(Border b) => b.GetValue(IsOnProperty);
    public static void SetIsOn(Border b, bool value) => b.SetValue(IsOnProperty, value);

    private static readonly AttachedProperty<Control?> ReturnToProperty = AvaloniaProperty.RegisterAttached<Border, Control?>("ReturnTo", typeof(ModalFocus));

    static ModalFocus()
    {
        IsOnProperty.Changed.AddClassHandler<Border>((b, e) =>
        {
            if (e.NewValue is not true) return;
            b.Focusable = true;
            KeyboardNavigation.SetTabNavigation(b, KeyboardNavigationMode.Cycle);
            if (b.IsVisible) Enter(b);
        });
        Visual.IsVisibleProperty.Changed.AddClassHandler<Border>((b, e) =>
        {
            if (!GetIsOn(b)) return;
            if (e.NewValue is true) Enter(b); else Leave(b);
        });
    }

    private static IInputElement? Focused(Visual v) => TopLevel.GetTopLevel(v)?.FocusManager?.GetFocusedElement();
    private static bool Holds(Border b) => Focused(b) is Visual f && (f == b || b.IsVisualAncestorOf(f));

    private static void Enter(Border b)
    {
        if (!Holds(b)) b.SetValue(ReturnToProperty, Focused(b) as Control);
        // Depois do layout; quem ja pos o foco num campo da janela (paleta) fica com ele
        Dispatcher.UIThread.Post(() => { if (b.IsEffectivelyVisible && !Holds(b)) b.Focus(); }, DispatcherPriority.Input);
    }

    private static void Leave(Border b)
    {
        var back = b.GetValue(ReturnToProperty);
        b.SetValue(ReturnToProperty, null);
        // No toque, devolver o foco a um campo de texto abriria o teclado
        if (back is null || back is TextBox && !App.ShowShortcuts) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (back.IsEffectivelyVisible && back.IsAttachedToVisualTree() && (Focused(back) is not Visual now || !now.IsEffectivelyVisible || now is TopLevel)) back.Focus();
        }, DispatcherPriority.Input);
    }
}
