using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;

namespace PKHeX.Modern.Views;

/// <summary>Todas as caixas do save, com nome, ocupação e a atual destacada (menu do nome da caixa).</summary>
public sealed partial class BoxOverviewView : UserControl
{
    public BoxOverviewView()
    {
        InitializeComponent();
        // Escolher uma caixa fecha o menu.
        AddHandler(Button.ClickEvent, (_, _) => this.FindLogicalAncestorOfType<Popup>()?.Close());
    }
}
