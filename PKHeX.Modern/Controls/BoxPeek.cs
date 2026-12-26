using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PKHeX.Modern.Controls;

/// <summary>
/// A caixa vizinha entrando na tela enquanto o dedo desliza (Views/BoxSwipe.cs). Só desenha os sprites nas posições dos
/// slots da caixa aberta: não cria controles nem carrega mais do que essa caixa.
/// </summary>
public sealed class BoxPeek : Control
{
    private IReadOnlyList<Bitmap?> _sprites = [];
    private IReadOnlyList<Rect> _cells = [];
    private double _offset;

    public BoxPeek() { IsHitTestVisible = false; ClipToBounds = true; IsVisible = false; }

    public void Show(Rect area, IReadOnlyList<Bitmap?> sprites, IReadOnlyList<Rect> cells)
    {
        Canvas.SetLeft(this, area.X); Canvas.SetTop(this, area.Y);
        Width = area.Width; Height = area.Height;
        (_sprites, _cells) = (sprites, cells);
        IsVisible = true;
    }

    public void Hide() { IsVisible = false; _sprites = []; _cells = []; }

    /// <summary>Deslocamento horizontal da caixa vizinha dentro da área.</summary>
    public double Offset { get => _offset; set { _offset = value; InvalidateVisual(); } }

    public override void Render(DrawingContext context)
    {
        var fill = this.TryFindResource("CardBackground", ActualThemeVariant, out var b) ? b as IBrush : null;
        for (int i = 0; i < Math.Min(_cells.Count, _sprites.Count); i++)
        {
            var cell = _cells[i].Translate(new Vector(_offset, 0)).Deflate(2);
            if (cell.Right < 0 || cell.X > Bounds.Width || cell.Width <= 0 || cell.Height <= 0) continue;
            context.DrawRectangle(fill, null, new RoundedRect(cell, 8));
            if (_sprites[i] is not { } sprite) continue;
            var k = Math.Min(Math.Min(cell.Width / sprite.Size.Width, cell.Height / sprite.Size.Height), 68 / sprite.Size.Height);
            var size = sprite.Size * k;
            context.DrawImage(sprite, new Rect(cell.Center.X - size.Width / 2, cell.Center.Y - size.Height / 2, size.Width, size.Height));
        }
    }
}
