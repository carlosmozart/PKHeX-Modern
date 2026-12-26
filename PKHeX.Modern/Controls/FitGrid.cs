using System;
using Avalonia;
using Avalonia.Controls;

namespace PKHeX.Modern.Controls;

/// <summary>
/// Grade de slots que enche a área visível (<see cref="ViewportHeight"/>, a altura da rolagem em volta) com N colunas:
/// a caixa inteira aparece de uma vez. Quando as linhas ficariam menores que <see cref="MinCell"/>, mantém esse mínimo e
/// a área rola. A ordem dos slots é sempre a do jogo.
/// </summary>
public sealed class FitGrid : Panel
{
    public static readonly StyledProperty<double> ViewportHeightProperty = AvaloniaProperty.Register<FitGrid, double>(nameof(ViewportHeight));
    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<FitGrid, int>(nameof(Columns), 6);
    public static readonly StyledProperty<double> MinCellProperty = AvaloniaProperty.Register<FitGrid, double>(nameof(MinCell), 48);
    public static readonly StyledProperty<double> MaxCellProperty = AvaloniaProperty.Register<FitGrid, double>(nameof(MaxCell), 124);

    static FitGrid() => AffectsMeasure<FitGrid>(ViewportHeightProperty, ColumnsProperty, MinCellProperty, MaxCellProperty);

    public double ViewportHeight { get => GetValue(ViewportHeightProperty); set => SetValue(ViewportHeightProperty, value); }
    public int Columns { get => GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    public double MinCell { get => GetValue(MinCellProperty); set => SetValue(MinCellProperty, value); }
    public double MaxCell { get => GetValue(MaxCellProperty); set => SetValue(MaxCellProperty, value); }

    /// <summary>Altura de cada linha para <paramref name="count"/> itens na área visível.</summary>
    public static double CellHeight(int count, int columns, double viewport, double min, double max)
    {
        int rows = Math.Max(1, (count + columns - 1) / columns);
        return Math.Clamp(Math.Floor(viewport / rows), min, Math.Max(min, max));
    }

    public static readonly DirectProperty<FitGrid, bool> IsRoomyProperty = AvaloniaProperty.RegisterDirect<FitGrid, bool>(nameof(IsRoomy), g => g.IsRoomy);
    private bool _roomy;
    /// <summary>Células altas o bastante para o nome aparecer debaixo do sprite.</summary>
    public bool IsRoomy { get => _roomy; private set => SetAndRaise(IsRoomyProperty, ref _roomy, value); }

    private int Cols => Math.Max(1, Columns);

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? Cols * MinCell : available.Width;
        var cell = new Size(width / Cols, CellHeight(Children.Count, Cols, ViewportHeight, MinCell, MaxCell));
        IsRoomy = cell.Height >= 92;
        foreach (var child in Children)
            child.Measure(cell);
        return new Size(width, cell.Height * ((Children.Count + Cols - 1) / Cols));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double w = final.Width / Cols, h = CellHeight(Children.Count, Cols, ViewportHeight, MinCell, MaxCell);
        for (int i = 0; i < Children.Count; i++)
            Children[i].Arrange(new Rect(i % Cols * w, i / Cols * h, w, h));
        return final;
    }
}
