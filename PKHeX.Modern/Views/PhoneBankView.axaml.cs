using Avalonia.Controls;

namespace PKHeX.Modern.Views;

/// <summary>Página Bank no celular (DataContext = MainViewModel, para alcançar os dois lados da transferência).</summary>
public sealed partial class PhoneBankView : UserControl
{
    public PhoneBankView()
    {
        InitializeComponent();
    }
}
