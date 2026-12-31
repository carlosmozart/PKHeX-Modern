using Avalonia;
using Avalonia.Controls;

namespace PKHeX.Modern.Controls;

/// <summary>
/// Modo da tela (toque, celular, animações), definido na MainView e herdado por tudo o que está dentro dela. Os estilos
/// usam <c>Button[(c|Adaptive.Touch)=True]</c> no lugar de <c>MainView.touch Button</c>: um seletor que depende da classe
/// de um ancestral inscreve cada controle nesse ancestral, e o Avalonia não desfaz a inscrição quando o controle sai da
/// tela. Com a MainView, que vive tanto quanto o app, cada página aberta (e o save dela) ficava na memória para sempre.
/// Com a propriedade herdada, o controle observa a si mesmo. A suíte Memory confere.
/// </summary>
public sealed class Adaptive : AvaloniaObject
{
    public static readonly AttachedProperty<bool> TouchProperty = AvaloniaProperty.RegisterAttached<Adaptive, Control, bool>("Touch", inherits: true);
    public static readonly AttachedProperty<bool> PhoneProperty = AvaloniaProperty.RegisterAttached<Adaptive, Control, bool>("Phone", inherits: true);
    public static readonly AttachedProperty<bool> MotionProperty = AvaloniaProperty.RegisterAttached<Adaptive, Control, bool>("Motion", inherits: true);

    public static bool GetTouch(Control c) => c.GetValue(TouchProperty);
    public static void SetTouch(Control c, bool value) => c.SetValue(TouchProperty, value);
    public static bool GetPhone(Control c) => c.GetValue(PhoneProperty);
    public static void SetPhone(Control c, bool value) => c.SetValue(PhoneProperty, value);
    public static bool GetMotion(Control c) => c.GetValue(MotionProperty);
    public static void SetMotion(Control c, bool value) => c.SetValue(MotionProperty, value);
}
