using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PKHeX.Modern.Controls;

/// <summary>
/// Mostra que uma lista continua para cima ou para baixo: um esmaecido e uma setinha junto à borda, só do lado em que há
/// conteúdo fora da área visível. Fica por cima da lista, sem ocupar espaço, sem receber toque e sem animação.
/// O esmaecido usa apenas a faixa livre até o ícone ou o nome inteiro mais próximo da borda: não cobre nenhum deles.
/// </summary>
public sealed class ScrollHint : Control
{
    /// <summary>A lista (ou outro controle com um ScrollViewer dentro).</summary>
    public static readonly StyledProperty<Control?> TargetProperty = AvaloniaProperty.Register<ScrollHint, Control?>(nameof(Target));
    public static readonly StyledProperty<IBrush?> FadeProperty = AvaloniaProperty.Register<ScrollHint, IBrush?>(nameof(Fade));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<ScrollHint, IBrush?>(nameof(Stroke));

    public Control? Target { get => GetValue(TargetProperty); set => SetValue(TargetProperty, value); }
    /// <summary>Cor do fundo da lista.</summary>
    public IBrush? Fade { get => GetValue(FadeProperty); set => SetValue(FadeProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    /// <summary>Altura do indicador de cima e de baixo; 0 = não há mais nada daquele lado.</summary>
    public double Above { get; private set; }
    public double Below { get; private set; }

    private const double Tallest = 22, Shortest = 3, ArrowRoom = 9;
    private Control? _watched;

    static ScrollHint()
    {
        IsHitTestVisibleProperty.OverrideDefaultValue<ScrollHint>(false);
        FocusableProperty.OverrideDefaultValue<ScrollHint>(false);
        AutomationProperties.AccessibilityViewProperty.OverrideDefaultValue<ScrollHint>(AccessibilityView.Raw);
        AffectsRender<ScrollHint>(FadeProperty, StrokeProperty);
        TargetProperty.Changed.AddClassHandler<ScrollHint>((h, _) => h.Watch(h.IsAttachedToVisualTree() ? h.Target : null));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Watch(Target); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { Watch(null); base.OnDetachedFromVisualTree(e); }

    private void Watch(Control? target)
    {
        if (ReferenceEquals(_watched, target)) return;
        _watched?.RemoveHandler(ScrollViewer.ScrollChangedEvent, OnScroll);
        _watched = target;
        // O evento sobe do ScrollViewer do modelo da lista e também avisa quando o conteúdo ou a área mudam de tamanho.
        _watched?.AddHandler(ScrollViewer.ScrollChangedEvent, OnScroll);
        Update();
    }

    private void OnScroll(object? sender, ScrollChangedEventArgs e) => Update();

    private void Update()
    {
        double above = 0, below = 0;
        if (_watched?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroll && scroll.Viewport.Height > 0)
        {
            var hidden = scroll.Extent.Height - scroll.Viewport.Height;
            bool up = scroll.Offset.Y > 1, down = scroll.Offset.Y < hidden - 1;
            if (up || down)
            {
                var marks = Marks(scroll);
                double height = scroll.Bounds.Height;
                if (up) above = Math.Clamp(marks.Where(m => m.Top >= -0.5).Select(m => m.Top).DefaultIfEmpty(Tallest).Min() - 1, Shortest, Tallest);
                if (down) below = Math.Clamp(height - marks.Where(m => m.Bottom <= height + 0.5).Select(m => m.Bottom).DefaultIfEmpty(0).Max() - 1, Shortest, Tallest);
            }
        }
        if (Math.Abs(above - Above) < 0.5 && Math.Abs(below - Below) < 0.5) return;
        (Above, Below) = (above, below);
        InvalidateVisual(); // só redesenha: nunca pede medida nem arranjo
    }

    /// <summary>Topo e pé de cada ícone e nome, na área visível da lista.</summary>
    private static List<(double Top, double Bottom)> Marks(ScrollViewer scroll)
    {
        var list = new List<(double, double)>();
        foreach (var item in scroll.GetVisualDescendants().OfType<ListBoxItem>())
        {
            if (item.TranslatePoint(default, scroll) is not { } at || at.Y > scroll.Bounds.Height || at.Y + item.Bounds.Height < 0) continue;
            foreach (var v in item.GetVisualDescendants().Where(v => v is LineIcon or TextBlock && v.IsEffectivelyVisible && v.Bounds.Height > 0))
                if (v.TranslatePoint(default, scroll) is { } p) list.Add((p.Y, p.Y + v.Bounds.Height));
        }
        return list;
    }

    public override void Render(DrawingContext context)
    {
        if (Fade is not ISolidColorBrush s) return;
        if (Above > 0) Draw(context, new Rect(0, 0, Bounds.Width, Above), s.Color, up: true);
        if (Below > 0) Draw(context, new Rect(0, Bounds.Height - Below, Bounds.Width, Below), s.Color, up: false);
    }

    private void Draw(DrawingContext context, Rect zone, Color back, bool up)
    {
        RelativePoint edge = new(0, up ? 0 : 1, RelativeUnit.Relative), inner = new(0, up ? 1 : 0, RelativeUnit.Relative);
        context.FillRectangle(new LinearGradientBrush { StartPoint = edge, EndPoint = inner, GradientStops = { new GradientStop(back, 0), new GradientStop(back, 0.35), new GradientStop(Color.FromArgb(0, back.R, back.G, back.B), 1) } }, zone);
        double c = Bounds.Width > 120 ? zone.Right - 44 : zone.Center.X; // no menu largo, longe dos nomes
        if (zone.Height < ArrowRoom)
        {
            // Sem espaço para a seta (um nome termina junto à borda): um traço curto diz o mesmo.
            context.DrawLine(new Pen(Stroke, 2, lineCap: PenLineCap.Round), new Point(c - 7, up ? 1 : zone.Bottom - 1), new Point(c + 7, up ? 1 : zone.Bottom - 1));
            return;
        }
        double tip = up ? 2.5 : zone.Bottom - 2.5, foot = up ? tip + 4.5 : tip - 4.5;
        var pen = new Pen(Stroke, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        context.DrawLine(pen, new Point(c - 5.5, foot), new Point(c, tip)); context.DrawLine(pen, new Point(c, tip), new Point(c + 5.5, foot));
    }
}
