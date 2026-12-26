using Avalonia.Controls;

namespace PKHeX.Modern.Views;

public partial class SaveCompareView : UserControl
{
    public SaveCompareView() => InitializeComponent();

    /// <summary>Abaixo disto, duas colunas com nome de jogo e números quebram demais: mostra um lado por vez.</summary>
    private const double TwoColumns = 620;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Adapt();
    }
    protected override void OnDataContextChanged(System.EventArgs e)
    {
        base.OnDataContextChanged(e);
        Adapt();
    }
    private void Adapt()
    {
        if (DataContext is not ViewModels.SaveCompareViewModel vm || Bounds.Width <= 0) return;
        vm.IsNarrow = Bounds.Width < TwoColumns;
        Cards.ColumnDefinitions[0].Width = new GridLength(vm.IsNarrow ? 0 : 150);
    }
}
