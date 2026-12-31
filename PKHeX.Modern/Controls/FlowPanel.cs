using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;

namespace PKHeX.Modern.Controls;

/// <summary>
/// Linha que quebra quando não cabe: cada filho mantém a largura do próprio texto e, se faltar espaço, desce para a linha
/// seguinte em vez de cortar. A sobra de cada linha vai para os filhos com <see cref="GrowProperty"/>.
/// Para filtros e botões que ficam numa linha só na janela larga e em duas ou mais na estreita.
/// </summary>
public sealed class FlowPanel : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<FlowPanel, double>(nameof(Spacing), 8);
    public static readonly StyledProperty<double> LineSpacingProperty = AvaloniaProperty.Register<FlowPanel, double>(nameof(LineSpacing), 8);
    /// <summary>Peso do filho na divisão da sobra da linha (0 = largura do conteúdo).</summary>
    public static readonly AttachedProperty<double> GrowProperty = AvaloniaProperty.RegisterAttached<FlowPanel, Control, double>("Grow");
    /// <summary>Largura mínima usada na quebra, no lugar da do conteúdo (campo de texto: o que se digita não muda as linhas).</summary>
    public static readonly AttachedProperty<double> BasisProperty = AvaloniaProperty.RegisterAttached<FlowPanel, Control, double>("Basis", double.NaN);

    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }
    public double LineSpacing { get => GetValue(LineSpacingProperty); set => SetValue(LineSpacingProperty, value); }
    public static double GetGrow(Control c) => c.GetValue(GrowProperty);
    public static void SetGrow(Control c, double value) => c.SetValue(GrowProperty, value);
    public static double GetBasis(Control c) => c.GetValue(BasisProperty);
    public static void SetBasis(Control c, double value) => c.SetValue(BasisProperty, value);

    static FlowPanel()
    {
        AffectsMeasure<FlowPanel>(SpacingProperty, LineSpacingProperty);
        AffectsParentMeasure<FlowPanel>(GrowProperty, BasisProperty);
    }

    private readonly Dictionary<Control, double> _natural = [];

    protected override Size MeasureOverride(Size available)
    {
        _natural.Clear();
        foreach (var child in Children.Where(c => c.IsVisible))
        {
            child.Measure(new Size(double.PositiveInfinity, available.Height));
            _natural[child] = GetBasis(child) is var basis && double.IsNaN(basis) ? Math.Ceiling(child.DesiredSize.Width) : basis; // para cima: uma fração a menos já corta a última letra
        }
        double width = 0, height = 0;
        foreach (var line in Lines(available.Width))
        {
            // Quem cabe inteiro fica com a medida livre: preso à largura atual, um texto que crescesse depois não avisaria o painel.
            foreach (var (child, w) in line) if (w < _natural[child] || !double.IsNaN(GetBasis(child))) child.Measure(new Size(w, double.PositiveInfinity));
            width = Math.Max(width, line.Sum(i => double.IsInfinity(available.Width) ? _natural[i.Child] : i.Width) + Spacing * (line.Count - 1));
            height += line.Max(i => i.Child.DesiredSize.Height) + (height > 0 ? LineSpacing : 0);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        foreach (var line in Lines(final.Width))
        {
            double x = 0, height = line.Max(i => i.Child.DesiredSize.Height);
            foreach (var (child, w) in line) { child.Arrange(new Rect(x, y, w, height)); x += w + Spacing; }
            y += height + LineSpacing;
        }
        return final;
    }

    private List<List<(Control Child, double Width)>> Lines(double available)
    {
        var lines = new List<List<(Control Child, double Width)>>();
        double used = 0;
        foreach (var child in Children)
        {
            if (!_natural.TryGetValue(child, out var natural)) continue;
            var width = Math.Min(natural, available);
            if (lines.Count == 0 || used + Spacing + width > available + 0.01) { lines.Add([]); used = width; }
            else used += Spacing + width;
            lines[^1].Add((child, width));
        }
        if (double.IsInfinity(available)) return lines;
        foreach (var line in lines)
        {
            double weights = line.Sum(i => GetGrow(i.Child)), spare = available - line.Sum(i => i.Width) - Spacing * (line.Count - 1);
            if (weights <= 0 || spare <= 0) continue;
            for (int i = 0; i < line.Count; i++) line[i] = (line[i].Child, Math.Floor(line[i].Width + spare * GetGrow(line[i].Child) / weights)); // pixel inteiro: o arredondamento do Avalonia passaria da borda
        }
        return lines;
    }
}
