using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PKHeX.Modern.Services;
using PKHeX.Modern.Theme;

namespace PKHeX.Modern.Controls;

/// <summary>
/// Cena de inverno do tema Natal (alto do Inicio): os sprites do proprio projeto com gorros, presentes e pinheiros
/// desenhados aqui, na mesma grade de pixels. So o cenario; a neve que cai fica no <see cref="HolidaySnow"/>.
/// </summary>
public sealed class HolidayScene : Control
{
    private const int PixelSize = 3;
    private const double Ground = 26, Gap = 14;

    private static readonly string[] SmallHat =
    [
        "....kkkk....",
        "...krrrrkk..",
        "..krrrrrrrk.",
        "..krrrdrkwwk",
        ".krrrrddkwwk",
        ".kwwwwwwwkk.",
        "kwwwwwwwwgk.",
        ".kkkkkkkkk..",
    ];

    private static readonly string[] BigHat =
    [
        "......kkkkk.......",
        "....kkrrrrrkk.....",
        "...krrrrrrrrrkk...",
        "..krrrrrrrrrrrrk..",
        "..krrrrrrrddrrrrk.",
        ".krrrrrrrdddkkwwwk",
        ".krrrrrrrrddkwwwwk",
        ".kwwwwwwwwwwwkwwgk",
        "kwwwwwwwwwwwwwkkk.",
        "kwwwwwwwwwwwwggk..",
        ".kkkkkkkkkkkkkk...",
    ];

    /// <summary>Nariz vermelho do Stantler.</summary>
    private static readonly string[] Nose = ["rr", "rr"];

    private static readonly string[] Gift =
    [
        "...yy.yy...",
        "....yyy....",
        "kkkkkykkkkk",
        "kbbbbybbbbk",
        "kyyyyyyyyyk",
        "kbbbbybbbbk",
        "kbbbbybbbbk",
        "kkkkkkkkkkk",
    ];

    /// <summary>
    /// Iniciais de cada geracao com a posicao do gorro (em pixels do sprite, ajustada um a um). Os da Gen 9 ficam de
    /// fora: nao tem sprite classico, e o do outro estilo destoa.
    /// </summary>
    private static readonly (ushort Species, int X, int Y)[][] Starters =
    [
        [(1, 0, 1), (4, 1, -2), (7, 0, -4)],
        [(152, 0, -1), (155, 1, -3), (158, 2, -5)],
        [(252, 4, -4), (255, 1, -1), (258, 2, 0)],
        [(387, 1, 1), (390, 3, -2), (393, 0, -4)],
        [(495, 2, -4), (498, 1, -1), (501, 1, -4)],
        [(650, 2, -2), (653, 1, -1), (656, 3, -6)],
        [(722, 3, -4), (725, 5, -3), (728, 4, -5)],
        [(810, 3, 0), (813, 3, 5), (816, 1, 4)],
    ];
    public static int TrioCount => Starters.Length;

    /// <summary>Espaco de cada inicial (em pixels do sprite), igual para todos: a troca nao empurra os outros.</summary>
    private const int StarterSlot = 22;

    /// <summary>Os que ficam sempre, da esquerda para a direita, com o enfeite e a posicao dele (em pixels do sprite).</summary>
    private static readonly (ushort Species, string[]? Extra, int X, int Y)[] Cast =
    [
        (133, SmallHat, 0, -2),  // Eevee
        (25, SmallHat, 1, -1),   // Pikachu
        (234, Nose, 2, 11),      // Stantler
        (225, null, 0, 0),       // Delibird (ja vem de vermelho e branco)
        (143, BigHat, 14, -6),   // Snorlax
        (872, null, 0, 0),       // Snom
    ];

    private static readonly Dictionary<string[], Bitmap> Drawn = [];

    private static readonly IBrush Sky = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromRgb(0x10, 0x22, 0x3E), 0), new GradientStop(Color.FromRgb(0x2B, 0x4F, 0x73), 1) },
    };
    private static readonly IBrush Moon = new SolidColorBrush(Color.FromRgb(0xFD, 0xF3, 0xCF));
    private static readonly IBrush FarHill = new SolidColorBrush(Color.FromRgb(0x7F, 0xA3, 0xC4));
    private static readonly IBrush NearHill = new SolidColorBrush(Color.FromRgb(0xEE, 0xF5, 0xFB));
    private static readonly IBrush Trunk = new SolidColorBrush(Color.FromRgb(0x5B, 0x3D, 0x2B));
    private static readonly IBrush Pine = new SolidColorBrush(Color.FromRgb(0x1F, 0x5C, 0x43));
    private static readonly IBrush PineSnow = new SolidColorBrush(Color.FromRgb(0xDD, 0xEB, 0xF5));
    private static readonly IBrush[] Lights =
    [
        new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x5F)), new SolidColorBrush(Color.FromRgb(0xFF, 0xD2, 0x3F)), new SolidColorBrush(Color.FromRgb(0x6C, 0xC8, 0xFF)),
    ];

    /// <summary>So desenha com o tema ligado: sem ele, os sprites nem sao carregados.</summary>
    public static readonly StyledProperty<bool> ActiveProperty = AvaloniaProperty.Register<HolidayScene, bool>(nameof(Active));
    public bool Active { get => GetValue(ActiveProperty); set => SetValue(ActiveProperty, value); }

    static HolidayScene() => AffectsRender<HolidayScene>(ActiveProperty);

    /// <summary>Tempo de cada trio na tela.</summary>
    private static readonly TimeSpan TrioTime = TimeSpan.FromSeconds(10), FadeStep = TimeSpan.FromMilliseconds(50);
    private readonly DispatcherTimer _timer = new() { Interval = TrioTime };
    private bool _attached;
    private double _fade = 1;
    private int _fading; // -1 = sumindo, 1 = aparecendo, 0 = parado

    /// <summary>Trio na tela (0 = Kanto); o primeiro e sorteado.</summary>
    public int Trio { get; private set; } = Random.Shared.Next(Starters.Length);
    public bool IsRunning => _timer.IsEnabled;

    public HolidayScene() => _timer.Tick += (_, _) => Step();

    public void ShowTrio(int index)
    {
        Trio = index % Starters.Length;
        _fade = 1;
        _fading = 0;
        _timer.Interval = TrioTime;
        InvalidateVisual();
    }

    public void Step()
    {
        if (!Motion.Enabled)
        {
            if (_fading != 0) ShowTrio(Trio);
            return;
        }
        if (_fading == 0)
        {
            _fading = -1;
            _timer.Interval = FadeStep;
        }
        _fade = Math.Clamp(_fade + (_fading * 0.125), 0, 1);
        if (_fade <= 0)
        {
            Trio = (Trio + 1) % Starters.Length;
            _fading = 1;
        }
        else if (_fade >= 1)
        {
            _fading = 0;
            _timer.Interval = TrioTime;
        }
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActiveProperty)
            Refresh();
    }

    private void Refresh()
    {
        if (_attached && Active) _timer.Start();
        else _timer.Stop();
    }

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (!Active || w < 40 || h < 40)
            return;
        context.DrawRectangle(Sky, null, new Rect(0, 0, w, h));
        context.DrawEllipse(Moon, null, new Point(w * 0.88, 32), 13, 13);
        Hill(context, FarHill, w, h, h - 52, 16);
        for (int i = 0; i * 118 < w; i++)
            Tree(context, 40 + (i * 118) + (i % 3 * 17), h - 26 - (i % 2 * 5), 50 + (i % 3 * 12), i);
        Hill(context, NearHill, w, h, h - Ground - 5, 6);

        var sprites = new List<(Bitmap Image, string[]? Extra, int X, int Y)>();
        double slot = StarterSlot * PixelSize, total = Starters[Trio].Length * (slot + Gap);
        foreach (var (species, extra, x, y) in Cast)
        {
            if (SpriteService.GetClassicSprite(species, PixelSize) is not { } image)
                continue;
            sprites.Add((image, extra, x, y));
            total += image.PixelSize.Width + Gap;
        }
        var gift = Draw(Gift);
        total += gift.PixelSize.Width;
        // Tela estreita: encolhe a turma inteira para caber
        double scale = Math.Min(1, (w - 32) / total), left = (w - (total * scale)) / 2, floor = h - Ground + 10;
        using (context.PushOpacity(_fade))
        {
            foreach (var (species, x, y) in Starters[Trio])
            {
                if (SpriteService.GetClassicSprite(species, PixelSize) is { } image)
                    Place(context, image, SmallHat, x, y, left + ((slot - image.PixelSize.Width) / 2 * scale), floor, scale);
                left += (slot + Gap) * scale;
            }
        }
        foreach (var (image, extra, x, y) in sprites)
        {
            Place(context, image, extra, x, y, left, floor, scale);
            left += (image.PixelSize.Width + Gap) * scale;
        }
        context.DrawImage(gift, new Rect(left, floor - (gift.PixelSize.Height * scale), gift.PixelSize.Width * scale, gift.PixelSize.Height * scale));
    }

    /// <summary>Desenha um Pokemon com os pes em <paramref name="floor"/> e o enfeite por cima.</summary>
    private static void Place(DrawingContext context, Bitmap image, string[]? extra, int x, int y, double left, double floor, double scale)
    {
        double top = floor - (image.PixelSize.Height * scale), unit = PixelSize * scale;
        context.DrawImage(image, new Rect(left, top, image.PixelSize.Width * scale, image.PixelSize.Height * scale));
        if (extra is null)
            return;
        var hat = Draw(extra);
        context.DrawImage(hat, new Rect(left + (x * unit), top + (y * unit), hat.PixelSize.Width * scale, hat.PixelSize.Height * scale));
    }

    private static void Hill(DrawingContext context, IBrush fill, double w, double h, double y, double wave)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(0, h), true);
            g.LineTo(new Point(0, y));
            g.CubicBezierTo(new Point(w * 0.2, y - wave), new Point(w * 0.3, y + wave), new Point(w * 0.5, y));
            g.CubicBezierTo(new Point(w * 0.7, y - wave), new Point(w * 0.8, y + wave), new Point(w, y - (wave / 2)));
            g.LineTo(new Point(w, h));
            g.EndFigure(true);
        }
        context.DrawGeometry(fill, null, geo);
    }

    private static void Tree(DrawingContext context, double x, double bottom, double height, int seed)
    {
        context.DrawRectangle(Trunk, null, new Rect(x - 3, bottom - 8, 6, 10));
        for (int i = 0; i < 3; i++)
        {
            double half = height * (0.36 - (i * 0.08)), y = bottom - 6 - (i * height * 0.26), peak = y - (height * 0.42);
            Triangle(context, Pine, x, peak, half, y);
            Triangle(context, PineSnow, x, peak, half * 0.34, peak + ((y - peak) * 0.34));
            context.DrawEllipse(Lights[(seed + i) % 3], null, new Point(x - (half * 0.45), y - 4), 2, 2);
            context.DrawEllipse(Lights[(seed + i + 1) % 3], null, new Point(x + (half * 0.4), y - 5), 2, 2);
        }
    }

    private static void Triangle(DrawingContext context, IBrush fill, double x, double top, double half, double bottom)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(x, top), true);
            g.LineTo(new Point(x + half, bottom));
            g.LineTo(new Point(x - half, bottom));
            g.EndFigure(true);
        }
        context.DrawGeometry(fill, null, geo);
    }

    /// <summary>Transforma o desenho em texto num bitmap com pixels de <see cref="PixelSize"/>.</summary>
    private static Bitmap Draw(string[] rows)
    {
        if (Drawn.TryGetValue(rows, out var cached))
            return cached;
        int w = rows[0].Length * PixelSize, h = rows.Length * PixelSize;
        var pixels = new uint[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            pixels[(y * w) + x] = rows[y / PixelSize][x / PixelSize] switch
            {
                'k' => 0xFF1B1418, 'r' => 0xFFE23B41, 'd' => 0xFFB0262F, 'w' => 0xFFFFFFFF, 'g' => 0xFFCBD8E3,
                'y' => 0xFFFFD23F, 'b' => 0xFF2F9E62, _ => 0u,
            };
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            return Drawn[rows] = new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Unpremul,
                handle.AddrOfPinnedObject(), new PixelSize(w, h), new Vector(96, 96), w * 4);
        }
        finally
        {
            handle.Free();
        }
    }
}

/// <summary>Neve caindo por cima da cena. Parada com as animacoes desligadas (⚙ › Animacoes) e sem relogio fora do tema Natal.</summary>
public sealed class HolidaySnow : Control
{
    private const int Flakes = 46;
    private static readonly IBrush Flake = new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF));

    public static readonly StyledProperty<bool> ActiveProperty = AvaloniaProperty.Register<HolidaySnow, bool>(nameof(Active));
    public bool Active { get => GetValue(ActiveProperty); set => SetValue(ActiveProperty, value); }

    static HolidaySnow() => AffectsRender<HolidaySnow>(ActiveProperty);

    private readonly DispatcherTimer _timer;
    private bool _attached;
    private double _time;

    public bool IsRunning => _timer.IsEnabled;

    public HolidaySnow()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(66) };
        _timer.Tick += (_, _) =>
        {
            if (!Motion.Enabled)
                return;
            _time += 0.066;
            InvalidateVisual();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActiveProperty)
            Refresh();
    }

    private void Refresh()
    {
        if (_attached && Active) _timer.Start();
        else _timer.Stop();
    }

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (!Active || w <= 0 || h <= 0)
            return;
        for (int i = 0; i < Flakes; i++)
        {
            // Posicoes espalhadas pela razao aurea: sem sorteio, a captura sai sempre igual
            double u = (i * 0.61803) % 1, v = (i * 0.38197 * 1.7) % 1, r = 1.1 + (i % 4 * 0.5);
            double y = ((v * h) + (_time * (9 + (r * 6)))) % (h + 6);
            double x = (u * w) + (Math.Sin(_time + i) * 5);
            context.DrawEllipse(Flake, null, new Point(x, y - 3), r, r);
        }
    }
}
