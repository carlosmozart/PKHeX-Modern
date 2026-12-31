using System;
using System.Collections.Generic;
using System.Linq;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

// Arranjo da tela: o cálculo fica em Services/AdaptiveLayout.cs; aqui, o estado que as telas usam (menu aberto, editor
// expandido ou recolhido). Trocar de arranjo não mexe em save, seleção, caixa, filtro nem edição: só a View se refaz.
public sealed partial class MainViewModel
{
    private AdaptiveLayout _layout = AdaptiveLayout.For(AdaptiveLayout.WideWidth, 800, !App.ShowShortcuts);
    private (double Width, double Height) _area = (AdaptiveLayout.WideWidth, 800);

    public AdaptiveLayout Layout
    {
        get => _layout;
        private set
        {
            if (_layout == value) return;
            _layout = value;
            if (value.Navigation == NavigationMode.Full) _isMenuOpen = false;
            if (value.Editor == EditorPlacement.Side) _editorExpanded = false;
            foreach (var p in (string[])[nameof(Layout), nameof(IsPhone), nameof(IsNotPhone), nameof(IsTouchLayout), nameof(IsTouchBoxes), nameof(IsRail), nameof(IsMenuOpen), nameof(ShowSidebar),
                nameof(ShowTabsBar), nameof(ShowTouchToolbar), nameof(ShowPhoneSelection), nameof(ShowPhoneBar), nameof(ShowActionBar), nameof(ShowWideActions), nameof(ShowMoreActions)]) Raise(p);
            RaiseEditorPanel();
            RefreshBankSummary();
            LayoutChanged?.Invoke();
        }
    }
    /// <summary>O arranjo mudou (a MainView troca as páginas de celular e as posições dos painéis).</summary>
    public event Action? LayoutChanged;

    public bool IsPhone => _layout.Phone;
    public bool IsNotPhone => !_layout.Phone;
    public bool IsTouchLayout => _layout.Touch;
    /// <summary>Caixas com a grade inteira e uma linha de comandos (celular e tablet).</summary>
    public bool IsTouchBoxes => _layout.Phone || _layout.Touch;
    public bool IsRail => _layout.Navigation == NavigationMode.Rail;

    /// <summary>Chamado pela MainView com o tamanho dela.</summary>
    public void SetArea(double width, double height)
    {
        _area = (width, height);
        Layout = AdaptiveLayout.For(width, height, !App.ShowShortcuts, InterfaceMode, Settings.EditorWidth);
        Bank.FitDetails(height);
    }

    // Preferência ⚙ › Interface
    // No aparelho de toque os botões já são grandes: a segunda opção só recolhe o menu.
    private static readonly string CompactName = App.ShowShortcuts ? "Mouse e teclado" : "Menu em ícones";
    public IReadOnlyList<string> InterfaceModeOptions { get; } = ["Automático", CompactName, "Tela sensível ao toque"];
    /// <summary>As mesmas opções, explicadas, para os primeiros passos.</summary>
    public IReadOnlyList<InterfaceChoice> InterfaceChoices => _choices ??=
    [
        new(this, 0, "ui-auto", InterfaceModeOptions[0], "A interface se adapta ao tamanho da tela.", true),
        new(this, 1, "ui-mouse", CompactName, App.ShowShortcuts ? "Controles compactos e menu só com ícones: sobra mais espaço para a página." : "Menu só com ícones: sobra mais espaço para a página."),
        new(this, 2, "ui-touch", InterfaceModeOptions[2], "Botões maiores e controles preparados para os dedos."),
    ];
    private IReadOnlyList<InterfaceChoice>? _choices;
    public InterfaceMode InterfaceMode => Enum.IsDefined((InterfaceMode)Settings.InterfaceMode) ? (InterfaceMode)Settings.InterfaceMode : InterfaceMode.Auto;
    public int InterfaceModeIndex
    {
        get => (int)InterfaceMode;
        set
        {
            if (value is < 0 or > 2 || value == Settings.InterfaceMode) return;
            Settings.InterfaceMode = value;
            Settings.Save();
            if (value == (int)InterfaceMode.Touch) IsTouchUI = true;
            else if (App.ShowShortcuts) { IsTouchUI = false; TouchSelectionMode = false; }
            Raise();
            foreach (var c in InterfaceChoices) c.Refresh();
            SetArea(_area.Width, _area.Height);
        }
    }

    // Navegação
    private bool _isMenuOpen;
    /// <summary>Barra lateral aberta por cima da página (só no trilho).</summary>
    public bool IsMenuOpen
    {
        get => _isMenuOpen;
        set { if (Set(ref _isMenuOpen, value && IsRail)) Raise(nameof(ShowSidebar)); }
    }
    public bool ShowSidebar => !IsRail || IsMenuOpen;
    public RelayCommand ToggleMenuCommand => _toggleMenu ??= new RelayCommand(() => IsMenuOpen = !IsMenuOpen);
    private RelayCommand? _toggleMenu;
    /// <summary>Início e as páginas, para o trilho.</summary>
    public IReadOnlyList<PageViewModel> RailPages => HasSave ? [Home, .. Pages] : [];
    /// <summary>Página destacada no trilho (nenhuma com a Ajuda aberta).</summary>
    public PageViewModel? RailPage
    {
        get => HasSave && !IsHelpOpen ? CurrentPage : null;
        set { if (value is not null) CurrentPage = value; }
    }
    public bool ShowTabsBar => HasTabs && !IsPhone;
    /// <summary>Cabeçalho do celular: normal, ou a barra da seleção no lugar dele.</summary>
    public bool ShowPhoneBar => IsPhone && !ShowPhoneSelection;
    public bool ShowPhoneSelection => IsPhone && HasSave && !IsHelpOpen && (TouchSelectionMode || HasMarks) && (CurrentPage == Boxes || CurrentPage == Bank);

    public bool ShowActionBar => !IsPhone;
    /// <summary>Barra de ações com todos os botões; sem espaço, os secundários vão para o "⋯".</summary>
    public bool ShowWideActions => ShowSlotActions && !IsRail;
    public bool ShowMoreActions => ShowSlotActions && IsRail;

    private void RaisePhoneBars()
    {
        foreach (var p in (string[])[nameof(ShowPhoneSelection), nameof(ShowPhoneBar)]) Raise(p);
    }

    /// <summary>A página (ou a Ajuda) mudou.</summary>
    private void RaisePageLayout()
    {
        foreach (var p in (string[])[nameof(ShowTouchToolbar), nameof(RailPage), nameof(ShowWideActions), nameof(ShowMoreActions), nameof(HasDesktopMarks), nameof(ShowUndo), nameof(ShowSlotEditActions), nameof(ShowTouchDrop)]) Raise(p);
        RefreshBankSummary();
        RaisePhoneBars();
        RaiseEditorPanel();
        RefreshHint(); // fechar o último save muda a página sem passar por CurrentPage
    }

    // Caixas: visão geral e filtros
    public BoxFilterViewModel BoxFilter => _boxFilter ??= new BoxFilterViewModel(ApplySearchHighlight);
    private BoxFilterViewModel? _boxFilter;

    // Editor
    private bool _editorExpanded;
    /// <summary>Editor completo por cima da página (arranjos sem espaço para ele ao lado).</summary>
    public bool IsEditorExpanded
    {
        get => _editorExpanded && Layout.Editor == EditorPlacement.Expandable && HasEditor && EditorPage;
        set { if (!Set(ref _editorExpanded, value)) return; if (!value) RefreshSummary(); RaiseEditorPanel(); }
    }
    public bool IsEditorCollapsed
    {
        get => Settings.EditorCollapsed && Layout.Editor == EditorPlacement.Side;
        set
        {
            if (Settings.EditorCollapsed == value) return;
            Settings.EditorCollapsed = value;
            Settings.Save();
            RaiseEditorPanel();
        }
    }
    public RelayCommand ExpandEditorCommand => _expandEditor ??= new RelayCommand(() => IsEditorExpanded = true);
    private RelayCommand? _expandEditor;
    /// <summary>Volta do editor para o resumo, sem descartar a edição.</summary>
    public RelayCommand ShrinkEditorCommand => _shrinkEditor ??= new RelayCommand(() => IsEditorExpanded = false);
    private RelayCommand? _shrinkEditor;
    public RelayCommand ToggleEditorCommand => _toggleEditor ??= new RelayCommand(() => IsEditorCollapsed = !IsEditorCollapsed);
    private RelayCommand? _toggleEditor;
    /// <summary>Volta a largura do editor ao automático.</summary>
    public RelayCommand ResetEditorWidthCommand => _resetEditor ??= new RelayCommand(() => SetEditorWidth(0));
    private RelayCommand? _resetEditor;

    /// <summary>Largura pedida ao arrastar a borda do editor (o cálculo aplica os limites). 0 = automática.</summary>
    public void SetEditorWidth(double width)
    {
        Settings.EditorWidth = width <= 0 ? 0 : Math.Clamp(width, AdaptiveLayout.MinEditor, AdaptiveLayout.MaxEditor);
        SetArea(_area.Width, _area.Height);
    }

    /// <summary>A página usa o editor.</summary>
    private bool EditorPage => HasSave && !IsHelpOpen && (CurrentPage == Boxes || CurrentPage == Party);
    /// <summary>Editor completo ao lado, ou expandido por cima.</summary>
    public bool ShowFullEditor => EditorPage && HasEditor && (Layout.Editor == EditorPlacement.Side ? !IsEditorCollapsed : IsEditorExpanded);
    /// <summary>Resumo ao lado da grade, com o botão Editar.</summary>
    public bool ShowSummary => EditorPage && HasEditor && Layout.Editor == EditorPlacement.Expandable && !IsEditorExpanded;
    public bool ShowEditorHint => EditorPage && !HasEditor && Layout.Editor == EditorPlacement.Side && !IsEditorCollapsed;
    /// <summary>Tira estreita que traz o editor recolhido de volta.</summary>
    public bool ShowEditorStrip => EditorPage && IsEditorCollapsed;
    public bool CanResizeEditor => EditorPage && Layout.Editor == EditorPlacement.Side && !IsEditorCollapsed;
    public double EditorPanelWidth => IsEditorExpanded ? double.NaN : Layout.EditorWidth;

    private void RaiseEditorPanel()
    {
        foreach (var p in (string[])[nameof(ShowEditorPanel), nameof(IsEditorExpanded), nameof(IsEditorCollapsed), nameof(ShowFullEditor), nameof(ShowSummary),
            nameof(ShowEditorHint), nameof(ShowEditorStrip), nameof(CanResizeEditor), nameof(EditorPanelWidth)]) Raise(p);
        EditorPanelChanged?.Invoke();
    }
    public event Action? EditorPanelChanged;

    private PokemonSummaryViewModel? _summary;
    /// <summary>Resumo do Pokémon aberto no editor (refeito quando ele muda).</summary>
    public PokemonSummaryViewModel? Summary { get => _summary; private set => Set(ref _summary, value); }

    private void OnEditorChanged()
    {
        if (Editor is null) _editorExpanded = false;
        if (_watchedEditor is not null) _watchedEditor.PropertyChanged -= OnEditorEdited;
        _watchedEditor = Editor;
        if (_watchedEditor is not null) _watchedEditor.PropertyChanged += OnEditorEdited;
        RefreshSummary();
        RaiseEditorPanel();
        RaiseSaveState();
    }

    private PokemonEditorViewModel? _watchedEditor;
    /// <summary>O editor avisa pela legalidade a cada mudança: o estado "edição não aplicada" acompanha.</summary>
    private void OnEditorEdited(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not nameof(PokemonEditorViewModel.IsModified)) return;
        RaiseSaveState();
        // Aplicada ao salvar (ou desfeita) com o resumo na tela: o aviso dele acompanha.
        if (Summary is { } shown && Editor is { } editor && shown.IsPending != editor.IsModified) RefreshSummary();
    }

    private void RefreshSummary()
    {
        if (Editor is not { } editor) { Summary = null; return; }
        var pk = editor.Snapshot();
        bool blank = CoreAdapter.IsEmpty(pk);
        var actions = new List<SummaryAction>
        {
            new(Loc.T(Hardcore ? "Ver tudo" : blank ? "Criar Pokémon" : "✎  Editar"), ExpandEditorCommand, IsPrimary: true),
        };
        if (editor.CanCompare && !blank)
            actions.Add(new(Loc.T("⚖  Comparar"), editor.CompareCommand!, editor.CompareTip));
        if (!blank)
            actions.Add(new(Loc.T("🗑  Excluir"), DeleteCommand, IsDanger: true));
        Summary = new PokemonSummaryViewModel(pk, editor.Location, actions, CloseEditorCommand, editor.IsModified);
    }

    public RelayCommand CloseEditorCommand => _closeEditor ??= new RelayCommand(() => _ = CloseEditorAsync());
    private RelayCommand? _closeEditor;
}

/// <summary>Uma opção da pergunta “Como você prefere usar o PKHeX Modern?” (os índices são os de <see cref="InterfaceMode"/>).</summary>
public sealed class InterfaceChoice(MainViewModel app, int index, string icon, string title, string text, bool recommended = false) : ViewModelBase
{
    public string Icon => icon;
    public string Title => title;
    public string Text => text;
    public bool IsRecommended => recommended;
    public bool IsSelected => app.InterfaceModeIndex == index;
    public RelayCommand SelectCommand { get; } = new(() => app.InterfaceModeIndex = index);
    public void Refresh() => Raise(nameof(IsSelected));
}
