using Avalonia.Controls;
using Avalonia.Interactivity;
using PKHeX.Modern.ViewModels;

namespace PKHeX.Modern.Views;

/// <summary>Menu "⋯ Caixa": travar, renomear, papel de parede, Showdown e relatório (no celular, também Ordenar).</summary>
public sealed partial class BoxMenuView : UserControl
{
    public BoxMenuView() => InitializeComponent();

    private void OnSortCurrent(object? sender, RoutedEventArgs e) => (SortBox.SelectedItem as SortOptionViewModel)?.SortCurrentCommand.Execute(null);
    private void OnSortAll(object? sender, RoutedEventArgs e) => (SortBox.SelectedItem as SortOptionViewModel)?.SortAllCommand?.Execute(null);
}
