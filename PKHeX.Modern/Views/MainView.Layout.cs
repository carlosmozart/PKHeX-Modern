using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using PKHeX.Modern.Services;
using PKHeX.Modern.ViewModels;

namespace PKHeX.Modern.Views;

// Aplica o arranjo calculado em Services/AdaptiveLayout.cs: posições dos painéis, menu por cima da página, escala das
// páginas ainda não adaptadas e as versões de celular de Caixas e Bank. Não guarda estado: tudo vem do MainViewModel.
public sealed partial class MainView
{
    private readonly ScaleTransform _pageScale = new(1, 1);
    private MainViewModel? _layoutVm;
    private double _gripStart, _gripWidth;

    /// <summary>Trocar de página ou abrir uma pergunta no meio de um gesto larga o gesto.</summary>
    private void OnGestureContext(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.CurrentPage) or nameof(MainViewModel.Dialog) or nameof(MainViewModel.HasGuide) or nameof(MainViewModel.HasFeedback)) _drag.Cancel();
    }

    /// <summary>Fixar ou soltar a ferramenta no acesso rápido (botão direito ou toque longo no menu).</summary>
    private void OnTogglePin(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is PageViewModel page) VM.TogglePin(page);
    }

    private void InitializeLayout()
    {
        PageScaler.LayoutTransform = _pageScale;
        SizeChanged += (_, e) => (DataContext as MainViewModel)?.SetArea(e.NewSize.Width, e.NewSize.Height);
        DataContextChanged += (_, _) =>
        {
            if (_layoutVm is not null)
            {
                _layoutVm.PropertyChanged -= OnGestureContext;
                _layoutVm.LayoutChanged -= ApplyLayout;
                _layoutVm.EditorPanelChanged -= ApplyEditor;
            }
            _layoutVm = DataContext as MainViewModel;
            PageHost.ContentTemplate = null;
            if (_layoutVm is null) return;
            _layoutVm.PropertyChanged += OnGestureContext;
            _layoutVm.LayoutChanged += ApplyLayout;
            _layoutVm.EditorPanelChanged += ApplyEditor;
            if (Bounds.Width > 0) _layoutVm.SetArea(Bounds.Width, Bounds.Height);
            ApplyLayout();
        };
        // O mesmo MainViewModel sobrevive à recriação da Activity: a View velha não pode continuar ouvindo.
        DetachedFromVisualTree += (_, _) =>
        {
            if (_layoutVm is null) return;
            _layoutVm.PropertyChanged -= OnGestureContext;
            _layoutVm.LayoutChanged -= ApplyLayout;
            _layoutVm.EditorPanelChanged -= ApplyEditor;
        };
        AttachedToVisualTree += (_, _) =>
        {
            if (_layoutVm is null) return;
            _layoutVm.PropertyChanged -= OnGestureContext;
            _layoutVm.LayoutChanged -= ApplyLayout;
            _layoutVm.EditorPanelChanged -= ApplyEditor;
            _layoutVm.PropertyChanged += OnGestureContext;
            _layoutVm.LayoutChanged += ApplyLayout;
            _layoutVm.EditorPanelChanged += ApplyEditor;
            ApplyLayout();
        };
        EditorPanel.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty || e.Property == WidthProperty) ApplyColumns(); };
        EditorStrip.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty || e.Property == WidthProperty) ApplyColumns(); };
        MenuScrim.PointerPressed += (_, e) => { VM.IsMenuOpen = false; e.Handled = true; };
        // Um botão do menu que leva a outro lugar fecha o menu; preferências e listas (flyout) o mantêm aberto.
        Sidebar.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (VM.IsMenuOpen && e.Source is Button { Flyout: null, Classes: var c } && !c.Contains("keepMenu") && !c.Contains("accentDot"))
                VM.IsMenuOpen = false;
        }, RoutingStrategies.Bubble);
        EditorGrip.DragStarted += (_, _) => { _gripStart = 0; _gripWidth = VM.Layout.EditorWidth; };
        EditorGrip.DragDelta += (_, e) =>
        {
            // A alça anda junto com a borda: o deslocamento é relativo a ela, então soma ao que já andou.
            _gripStart -= e.Vector.X;
            VM.SetEditorWidth(_gripWidth + _gripStart);
            _gripStart = VM.Layout.EditorWidth - _gripWidth;
        };
        EditorGrip.DoubleTapped += (_, _) => VM.SetEditorWidth(0);
        EditorGrip.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right or Key.Home)) return;
            VM.SetEditorWidth(e.Key == Key.Home ? 0 : VM.Layout.EditorWidth + (e.Key == Key.Left ? 16 : -16));
            e.Handled = true;
        };
    }

    private void ApplyLayout()
    {
        if (_layoutVm is not { } vm) return;
        var layout = vm.Layout;
        bool rail = layout.Navigation == NavigationMode.Rail;
        Rail.Width = rail ? layout.NavigationWidth : 0;
        // Barra lateral: na coluna dela, ou por cima da página, ao lado do trilho
        Grid.SetColumnSpan(Sidebar, rail ? 3 : 1);
        Sidebar.ZIndex = rail ? 21 : 0;
        Sidebar.HorizontalAlignment = rail ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Stretch;
        Sidebar.Margin = new Thickness(rail ? layout.NavigationWidth : 0, 0, 0, 0);
        Sidebar.Width = layout.Phone ? 560 : AdaptiveLayout.FullNavigation;
        Sidebar.Padding = new Thickness(layout.Phone ? 10 : 16);
        MenuScrim.Margin = new Thickness(rail ? layout.NavigationWidth : 0, 0, 0, 0);
        // No celular o menu fica em duas colunas: ferramentas à esquerda, páginas à direita
        SideGrid.ColumnDefinitions = new ColumnDefinitions(layout.Phone ? "*,220" : "*");
        SideGrid.ColumnSpacing = layout.Phone ? 12 : 0;
        SideGrid.RowDefinitions = new RowDefinitions(layout.Phone ? "Auto,*,Auto,0" : "Auto,Auto,*,Auto");
        Grid.SetRow(SideNav, layout.Phone ? 1 : 2);
        Grid.SetColumn(SideNav, layout.Phone ? 1 : 0);
        Grid.SetRowSpan(SideNav, layout.Phone ? 2 : 1);
        Grid.SetRow(SideBottom, layout.Phone ? 2 : 3);
        Brand.IsVisible = !layout.Phone;

        ApplyMargin(layout);
        _pageScale.ScaleX = _pageScale.ScaleY = PageScale(vm);
        // Os alvos de toque valem depois da redução: dentro das páginas reduzidas, o mínimo cresce na mesma proporção.
        PageScaler.Resources["TouchTarget"] = Math.Ceiling(AdaptiveLayout.TouchTarget / PageScale(vm));
        ApplyPageTemplate();
        ApplyEditor();
    }

    /// <summary>
    /// Larguras do menu (ou trilho) e do editor na grade raiz, em pixels. Com colunas Auto, a grade mede cada painel duas
    /// vezes com alturas diferentes, e o Avalonia não rearranja quem foi medido de novo só por isso: o trilho do celular não
    /// rolava, e o topo da barra lateral escondia o cartão do save e a busca.
    /// </summary>
    private void ApplyColumns()
    {
        if (_layoutVm is not { } vm) return;
        // NaN: expandido (cobre a página, sem coluna) ou estilo ainda não aplicado
        var editor = EditorPanel.IsVisible ? EditorPanel.Width : EditorStrip.IsVisible ? EditorStrip.Width : 0;
        Set(0, vm.Layout.NavigationWidth);
        Set(2, double.IsNaN(editor) ? 0 : editor);
        void Set(int column, double width)
        {
            if (Root.ColumnDefinitions[column] is { } c && c.Width != new GridLength(width)) c.Width = new GridLength(width);
        }
    }

    private void ApplyMargin(AdaptiveLayout layout) =>
        PageArea.Margin = layout.Phone ? new Thickness(8, 4, 8, 4) : layout.Navigation == NavigationMode.Rail ? new Thickness(14) : new Thickness(24);

    /// <summary>Caixas e Bank têm arranjo de celular (1:1); as outras páginas usam a escala do cálculo.</summary>
    private static double PageScale(MainViewModel vm)
        => vm.IsPhone && !vm.IsHelpOpen && vm.HasSave && (vm.CurrentPage == vm.Boxes || vm.CurrentPage == vm.Bank) ? 1 : vm.Layout.PageScale;

    /// <summary>Só responde por Caixas (celular e tablet) e Bank (celular); as outras páginas caem nos DataTemplates de App.axaml.</summary>
    private sealed class TouchPages(MainViewModel vm, bool phone) : IDataTemplate
    {
        public bool Phone => phone;
        public bool Match(object? data) => data is BoxesPageViewModel || phone && data is BankPageViewModel;
        public Control? Build(object? data) => data is BankPageViewModel ? new PhoneBankView { DataContext = vm } : new PhoneBoxesView();
    }

    private void ApplyPageTemplate()
    {
        if (_layoutVm is not { } vm) return;
        if (!vm.IsTouchBoxes) PageHost.ContentTemplate = null;
        else if (PageHost.ContentTemplate is not TouchPages pages || pages.Phone != vm.IsPhone) PageHost.ContentTemplate = new TouchPages(vm, vm.IsPhone);
    }

    private void ApplyEditor()
    {
        if (_layoutVm is not { } vm) return;
        bool expanded = vm.IsEditorExpanded;
        EditorPanel.Width = vm.EditorPanelWidth;
        Grid.SetColumn(EditorPanel, expanded ? 1 : 2);
        Grid.SetColumnSpan(EditorPanel, expanded ? 2 : 1);
        EditorPanel.ZIndex = expanded ? 10 : 0;
        ApplyColumns();
        // A página mudou de lugar no espaço: a escala dela pode ser outra
        var scale = PageScale(vm);
        if (_pageScale.ScaleX != scale)
        {
            _pageScale.ScaleX = _pageScale.ScaleY = scale;
            PageScaler.Resources["TouchTarget"] = Math.Ceiling(AdaptiveLayout.TouchTarget / scale);
        }
    }
}
