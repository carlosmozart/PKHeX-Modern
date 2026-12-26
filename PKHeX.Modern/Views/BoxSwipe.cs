using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Modern.Controls;
using PKHeX.Modern.Theme;
using PKHeX.Modern.ViewModels;

namespace PKHeX.Modern.Views;

/// <summary>
/// Deslizar o dedo para o lado numa caixa troca de caixa (esquerda = próxima, direita = anterior). Vale nas áreas
/// com a classe <c>boxSwipe</c> (página Caixas e os três painéis do Bank) e usa as setas ‹ › da própria área, então
/// cada painel troca a sua caixa. Não ouve eventos: quem decide se o toque é deslize, arraste, marcação ou rolagem é o
/// <see cref="SlotDragController"/>. A grade acompanha o dedo com a caixa vizinha ao lado (<see cref="BoxPeek"/>); o índice
/// só muda uma vez, ao confirmar. Com as animações desligadas, nada se move até soltar.
/// </summary>
public sealed class BoxSwipe(Control root, Func<BoxPeek?> peek)
{
    /// <summary>Distância mínima na horizontal (em DIPs) de um deslize rápido.</summary>
    public const double MinDistance = 70;
    /// <summary>Deslize rápido: mais curto que o "segurar" do arraste (550 ms).</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromMilliseconds(500);
    /// <summary>Devagar, troca quando passa desta parte da largura.</summary>
    public const double CommitFraction = 0.35;
    private const double SettleMs = 170;

    private Control? _area, _content;
    private TranslateTransform? _move;
    private Point _start;
    private DateTime _startTime;
    private double _width, _dx;
    private int _peeking; // vizinha carregada: -1, 1 ou 0 (nenhuma)
    private double _scale = 1;
    private DispatcherTimer? _settle;
    private Action? _finish;

    public bool IsActive => _area is not null && _finish is null;
    /// <summary>A grade ainda está voltando ou terminando a troca.</summary>
    public bool IsSettling => _finish is not null;

    /// <summary>-1 = caixa anterior, 1 = próxima, 0 = não é deslize (curto, lento ou mais vertical que horizontal).</summary>
    public static int Classify(Vector delta, TimeSpan elapsed)
    {
        if (elapsed > MaxDuration || Math.Abs(delta.X) < MinDistance || !IsHorizontal(delta))
            return 0;
        return delta.X < 0 ? 1 : -1;
    }

    public static bool IsHorizontal(Vector delta) => Math.Abs(delta.X) >= Math.Abs(delta.Y) * 1.8;

    /// <summary>A área de caixas onde o toque começou, se não for dentro de uma lista que rola para o lado.</summary>
    public static Control? AreaAt(Visual? source)
    {
        foreach (var v in source?.GetSelfAndVisualAncestors() ?? [])
        {
            if (v is ScrollViewer sv && sv.Extent.Width > sv.Viewport.Width + 1)
                return null;
            if (v is Control c && c.Classes.Contains("boxSwipe"))
                return c;
        }
        return null;
    }

    private static Button? Arrow(Control area, int direction) => area.GetVisualDescendants().OfType<Button>()
        .FirstOrDefault(b => b.Classes.Contains("boxArrow") && b.IsEffectivelyVisible && (string?)b.Content == (direction > 0 ? "›" : "‹"));

    private static bool CanSwipe(Control area, int direction) => Arrow(area, direction) is { Command: { } cmd } b && cmd.CanExecute(b.CommandParameter);

    /// <summary>Troca a caixa da área pela seta dela (‹ ou ›). Devolve se trocou.</summary>
    public static bool Swipe(Control area, int direction)
    {
        if (!CanSwipe(area, direction)) return false;
        var arrow = Arrow(area, direction)!;
        arrow.Command!.Execute(arrow.CommandParameter);
        return true;
    }

    public void Begin(Control area, Point start, DateTime startTime)
    {
        Finish();
        (_area, _start, _startTime, _dx, _peeking) = (area, start, startTime, 0, 0);
        _content = area.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Classes.Contains("swipeContent") && c.IsEffectivelyVisible);
        _width = _content?.Bounds.Width ?? area.Bounds.Width;
        _scale = _content?.TransformToVisual(root)?.M11 ?? 1;
        if (_content is not null && Motion.Enabled)
            _content.RenderTransform = _move = new TranslateTransform();
    }

    public void Move(Point point)
    {
        if (!IsActive) return;
        _dx = (point.X - _start.X) / _scale;
        int direction = _dx < 0 ? 1 : -1;
        // Sem caixa desse lado, a grade só cede um pouco.
        Place(CanSwipe(_area!, direction) ? _dx : _dx * 0.2);
    }

    public void End(Point point)
    {
        if (!IsActive) return;
        Move(point);
        var delta = point - _start;
        int direction = Classify(delta, DateTime.UtcNow - _startTime);
        if (direction == 0 && IsHorizontal(delta) && Math.Abs(_dx) >= _width * CommitFraction)
            direction = _dx < 0 ? 1 : -1;
        var area = _area!;
        if (direction == 0 || !CanSwipe(area, direction)) { Settle(0, null); return; }
        Settle(-direction * _width, () => Swipe(area, direction));
    }

    /// <summary>Desiste sem trocar: a grade volta ao lugar na hora.</summary>
    public void Cancel()
    {
        _settle?.Stop();
        _finish = null;
        Reset();
    }

    /// <summary>Um toque novo durante a animação: termina a troca já confirmada.</summary>
    public void Finish()
    {
        if (_finish is { } finish) finish();
    }

    private void Settle(double target, Action? commit)
    {
        void Done()
        {
            _settle?.Stop();
            _finish = null;
            Reset();
            commit?.Invoke();
        }
        if (_move is null || Math.Abs(_move.X - target) < 1) { Done(); return; }
        _finish = Done;
        double from = _move.X;
        var began = DateTime.UtcNow;
        _settle = new DispatcherTimer(TimeSpan.FromMilliseconds(12), DispatcherPriority.Render, (_, _) =>
        {
            var t = Math.Min(1, (DateTime.UtcNow - began).TotalMilliseconds / SettleMs);
            Place(from + (target - from) * (1 - Math.Pow(1 - t, 3)));
            if (t >= 1) Done();
        });
        _settle.Start();
    }

    private void Reset()
    {
        if (_content is not null) _content.RenderTransform = null;
        peek()?.Hide();
        (_area, _content, _move, _peeking) = (null, null, null, 0);
    }

    private void Place(double x)
    {
        if (_move is null) return;
        _move.X = x;
        int direction = x < 0 ? 1 : x > 0 ? -1 : 0;
        if (direction != 0 && direction != _peeking) LoadPeek(direction);
        if (peek() is { IsVisible: true } p) p.Offset = (x + _peeking * _width) * _scale;
    }

    private void LoadPeek(int direction)
    {
        _peeking = direction;
        if (peek() is not { } view || _content is not ItemsControl { DataContext: SlotPageViewModel page } items) return;
        var sprites = CanSwipe(_area!, direction) ? page.PeekBox(direction) : null;
        var viewport = (Control?)items.FindAncestorOfType<ScrollViewer>() ?? items;
        if (sprites is null || viewport.TransformToVisual(root) is not { } toRoot || items.TransformToVisual(viewport) is not { } inside) { view.Hide(); return; }
        var top = inside.Transform(default).Y;
        var cells = Enumerable.Range(0, items.ItemCount).Select(items.ContainerFromIndex).Where(c => c is not null)
            .Select(c => new Rect(c!.Bounds.X * _scale, (c.Bounds.Y + top) * _scale, c.Bounds.Width * _scale, c.Bounds.Height * _scale)).ToArray();
        view.Show(new Rect(viewport.Bounds.Size).TransformToAABB(toRoot), sprites, cells);
    }
}
