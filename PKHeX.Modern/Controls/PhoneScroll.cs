using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PKHeX.Modern.ViewModels;
using PKHeX.Modern.Views;

namespace PKHeX.Modern.Controls;

/// <summary>
/// No celular não há altura para um cabeçalho fixo com busca e filtros: o que está preso no topo do DockPanel passa para
/// dentro da rolagem (o <see cref="HostProperty"/>, um painel vazio antes da lista) e volta ao lugar na tela grande.
/// </summary>
public static class PhoneScroll
{
    public static readonly AttachedProperty<Panel?> HostProperty = AvaloniaProperty.RegisterAttached<DockPanel, Panel?>("Host", typeof(PhoneScroll));
    public static Panel? GetHost(DockPanel p) => p.GetValue(HostProperty);
    public static void SetHost(DockPanel p, Panel? value) => p.SetValue(HostProperty, value);

    /// <summary>Fora do celular: abaixo desta altura do painel, o cabeçalho também rola junto (senão os filtros abertos tomavam a lista inteira).</summary>
    public static readonly AttachedProperty<double> ShortHeightProperty = AvaloniaProperty.RegisterAttached<DockPanel, double>("ShortHeight", typeof(PhoneScroll));
    public static double GetShortHeight(DockPanel p) => p.GetValue(ShortHeightProperty);
    public static void SetShortHeight(DockPanel p, double value) => p.SetValue(ShortHeightProperty, value);

    private static readonly AttachedProperty<Mover?> MoverProperty = AvaloniaProperty.RegisterAttached<DockPanel, Mover?>("Mover", typeof(PhoneScroll));

    static PhoneScroll() => HostProperty.Changed.AddClassHandler<DockPanel>((p, _) =>
    {
        if (p.GetValue(MoverProperty) is { } mover) mover.Place();
        else p.SetValue(MoverProperty, new Mover(p));
    });

    private sealed class Mover
    {
        private readonly DockPanel _panel;
        private List<Control> _moved = [];
        private MainViewModel? _app;

        public Mover(DockPanel panel)
        {
            _panel = panel;
            panel.AttachedToVisualTree += (_, _) => Attach();
            panel.DetachedFromVisualTree += (_, _) => { if (_app is not null) _app.PropertyChanged -= OnApp; _app = null; };
            if (panel.IsAttachedToVisualTree()) Attach();
            // A altura do painel vem da janela, não do conteúdo: mover o cabeçalho não a muda.
            panel.SizeChanged += (_, _) => { if (IsInside() != _moved.Count > 0) Dispatcher.UIThread.Post(Place); };
        }

        private void Attach()
        {
            if (_app is not null) return;
            _app = _panel.GetVisualAncestors().OfType<MainView>().FirstOrDefault()?.DataContext as MainViewModel;
            if (_app is not null) _app.PropertyChanged += OnApp;
            Place();
        }

        private void OnApp(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(MainViewModel.IsPhone)) Place(); }

        private bool IsInside() => _app?.IsPhone == true || _panel.Bounds.Height is > 0 and var h && h < GetShortHeight(_panel);

        public void Place()
        {
            if (GetHost(_panel) is not { } host) return;
            bool inside = IsInside();
            if (inside == _moved.Count > 0) return;
            if (inside)
            {
                _moved = [.. _panel.Children.Take(_panel.Children.Count - 1).Where(c => DockPanel.GetDock(c) == Dock.Top)];
                foreach (var c in _moved) { _panel.Children.Remove(c); host.Children.Add(c); }
            }
            else
            {
                foreach (var c in _moved) host.Children.Remove(c);
                for (int i = 0; i < _moved.Count; i++) _panel.Children.Insert(i, _moved[i]);
                _moved = [];
            }
        }
    }
}
