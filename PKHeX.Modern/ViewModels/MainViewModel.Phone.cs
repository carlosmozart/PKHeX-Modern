using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

// Cabeçalho, seleção e Bank do celular. Só estado de tela: mover, copiar, converter e gravar continuam em MoveSlotAsync.
public sealed partial class MainViewModel
{
    // Cabeçalho
    private bool _savedOnce;
    /// <summary>Há algo que ainda não está no arquivo: mudanças no save ou uma edição sem aplicar.</summary>
    public bool NeedsSaving => HasSave && (IsDirty || Editor is { IsModified: true });
    /// <summary>Os três estados da edição, em palavras: sem aplicar, sem salvar e em dia com o arquivo.</summary>
    public string SaveStateText => !HasSave ? ""
        : Editor is { IsModified: true } ? Loc.T("● Edição não aplicada")
        : IsDirty ? Loc.T("● Falta salvar no arquivo")
        : Loc.T(_savedOnce ? "✓ Salvo no arquivo" : "✓ Sem alterações");
    /// <summary>No rodapé do computador, só quando há algo a salvar (em dia, o silêncio basta).</summary>
    public bool ShowSaveStateHint => ShowSaveActions && NeedsSaving;
    private void RaiseSaveState()
    {
        foreach (var p in (string[])[nameof(NeedsSaving), nameof(SaveStateText), nameof(ShowSaveStateHint), nameof(EditorStateText), nameof(ShowEditorSave)]) Raise(p);
    }
    public bool ShowUndo => HasSave && !IsHelpOpen && (CurrentPage == Boxes || CurrentPage == Party || CurrentPage == Bank || UsesGameHistory);
    public bool ShowSlotEditActions => ShowSlotActions && !Hardcore;

    // O que acontece ao soltar um Pokémon (no toque não há Ctrl/Alt)
    public bool ShowTouchDrop => IsTouchUI && HasSave && !IsHelpOpen && (CurrentPage == Boxes || CurrentPage == Bank);
    public bool DropMove { get => TouchDropIndex == 0; set { if (value) TouchDropIndex = 0; } }
    public bool DropCopy { get => TouchDropIndex == 1; set { if (value) TouchDropIndex = 1; } }
    public bool DropOverwrite { get => TouchDropIndex == 2; set { if (value) TouchDropIndex = 2; } }

    // Seleção
    public string SelectionHint => HasMarks ? MarkedText : Loc.T("Toque nos Pokémon para marcar, ou passe o dedo por cima deles.");
    public RelayCommand EndSelectionCommand => _endSelection ??= new RelayCommand(() => { TouchSelectionMode = false; ClearMarks(); });
    private RelayCommand? _endSelection;

    // Editor
    /// <summary>Estado da edição no topo do editor.</summary>
    public string EditorStateText => Editor is not { } editor ? ""
        : editor.IsModified ? Loc.T("● Edição não aplicada")
        : IsDirty ? string.Format(Loc.T("● {0} · falta salvar no arquivo"), Loc.T(editor.Location)) : editor.Location;
    /// <summary>Ja aplicado (ou nada a aplicar), mas o arquivo ainda nao tem a mudanca: o rodape do editor oferece Salvar.</summary>
    public bool ShowEditorSave => HasSave && IsDirty && Editor is { IsModified: false };
    /// <summary>Editor completo. Quem ja usava o app comeca nele; quem instala agora comeca no basico.</summary>
    public bool AdvancedEditor
    {
        get => Settings.AdvancedEditor ?? true;
        set { if (Settings.AdvancedEditor == value) return; Settings.AdvancedEditor = value; Settings.Save(); Raise(); }
    }
    /// <summary>Volta aos dados do slot. Pergunta antes: a edição some.</summary>
    public RelayCommand DiscardEditCommand => _discardEdit ??= new RelayCommand(() => _ = DiscardEditAsync());
    private RelayCommand? _discardEdit;
    private async Task DiscardEditAsync()
    {
        if (Editor is not { IsModified: true } || !await ConfirmDiscardEditAsync()) return;
        bool expanded = IsEditorExpanded;
        if (_selectedSlot is { } slot && !slot.IsUnknown)
        {
            SelectSlot(slot);
            IsEditorExpanded = expanded;
        }
        else Editor = null;
        Status = "Edição descartada: o editor voltou aos dados do slot.";
    }

    // Bank no celular: um painel por vez, com os dois lados sempre nomeados
    private int _bankPane;
    /// <summary>Painel à vista no Bank do celular: 0 = Bank, 1 = outro save, 2 = save aberto.</summary>
    public int BankPane
    {
        get => _bankPane;
        set
        {
            if (value is < 0 or > 2 || !Set(ref _bankPane, value)) return;
            if (value < 2) Bank.ShowOther = value == 1;
            RaiseBankPane();
        }
    }
    public bool ShowBankPane => BankPane == 0;
    public bool ShowOtherPane => BankPane == 1;
    public bool ShowSavePane => BankPane == 2;
    public RelayCommand ShowBankPaneCommand => _paneBank ??= new RelayCommand(() => BankPane = 0);
    public RelayCommand ShowOtherPaneCommand => _paneOther ??= new RelayCommand(() => BankPane = 1);
    public RelayCommand ShowSavePaneCommand => _paneSave ??= new RelayCommand(() => BankPane = 2);
    private RelayCommand? _paneBank, _paneOther, _paneSave;
    private void RaiseBankPane()
    {
        foreach (var p in (string[])[nameof(ShowBankPane), nameof(ShowOtherPane), nameof(ShowSavePane), nameof(ShowBankHint)]) Raise(p);
        RefreshBankSummary();
    }

    private PokemonSummaryViewModel? _bankSummary;
    /// <summary>Resumo do Pokémon escolhido no Bank do celular, com o destino escrito no botão.</summary>
    public PokemonSummaryViewModel? BankSummary { get => _bankSummary; private set { if (Set(ref _bankSummary, value)) { Raise(nameof(HasBankSummary)); Raise(nameof(ShowBankHint)); } } }
    /// <summary>Explica como guardar, só quando não há um Pokémon escolhido (aí o botão já diz o destino).</summary>
    public bool ShowBankHint => ShowBankPane && !HasBankSummary;
    public bool HasBankSummary => BankSummary is not null;

    private void RefreshBankSummary()
    {
        if (!IsPhone || CurrentPage != Bank || _selectedSlot is not { IsEmpty: false, Pkm: { } pk } slot)
        {
            BankSummary = null;
            return;
        }
        var actions = new List<SummaryAction>();
        if (TransferTarget(slot) is { } target)
        {
            actions.Add(new(string.Format(Loc.T("Mover para {0}"), target.Name), new RelayCommand(() => _ = TransferAsync(slot, false)), target.Tip, IsPrimary: true));
            if (!Hardcore)
                actions.Add(new(Loc.T("Copiar"), new RelayCommand(() => _ = TransferAsync(slot, true)), target.Tip));
        }
        if (slot.IsBank && !Hardcore)
            actions.Add(new(Loc.T("Abrir cópia no editor"), new RelayCommand(() => _ = OpenBankEditorAsync(slot)), "O original continua no Bank.", IsExtra: true));
        actions.Add(new(Loc.T("⚖  Comparar"), new RelayCommand(() => CompareOrPin(pk.Clone(), slot.Location)), BankCompareTip));
        actions.Add(new(Loc.T("🗑  Excluir"), DeleteCommand, IsDanger: true));
        BankSummary = new PokemonSummaryViewModel(pk, slot.Location, actions, new RelayCommand(ClearBankSelection),
            note: TransferTarget(slot) is null ? Loc.T(Bank.ShowOther ? "Para mover, escolha antes um save em “Outro save”." : "Para mover, escolha antes uma caixa do Bank.") : "");
    }

    private void ClearBankSelection()
    {
        if (_selectedSlot is not null) _selectedSlot.IsSelected = false;
        _selectedSlot = null;
        Bank.Details = null;
        Editor = null;
        RaiseSelectionChanged();
    }

    /// <summary>Para onde o Pokémon vai a partir do Bank: do Bank e do outro save, para a caixa aberta do save; do save,
    /// para o Bank ou para o outro save (o último dos dois que ficou à vista).</summary>
    private (IReadOnlyList<SlotViewModel> Slots, string Name, string Tip)? TransferTarget(SlotViewModel slot)
    {
        if (slot.IsBank || slot.IsOther)
            return (Boxes.Slots, Loc.T("Save") + " › " + Boxes.BoxName, string.Format(Loc.T("Vai para o primeiro slot vazio de {0}, no save aberto ({1})."), Boxes.BoxName, GameName));
        if (Bank.ShowOther)
            return OtherSave.HasSave ? (OtherSave.Slots, Loc.T("Outro save") + " › " + OtherSave.BoxName, string.Format(Loc.T("Vai para o primeiro slot vazio de {0}, no outro save ({1})."), OtherSave.BoxName, OtherSave.GameName)) : null;
        return Bank.CurrentBox is { } box ? (Bank.Slots, "Bank › " + Loc.T(box.Name), string.Format(Loc.T("Vai para o primeiro slot vazio de {0}, no Bank ({1})."), box.Name, Bank.SelectedBank)) : null;
    }

    private async Task TransferAsync(SlotViewModel slot, bool copy)
    {
        if (TransferTarget(slot) is not { } target) return;
        if (target.Slots.FirstOrDefault(s => s.IsFree) is not { } free)
        {
            Status = string.Format(Loc.T("{0} está cheia. Troque a caixa de destino e tente de novo."), target.Name);
            return;
        }
        await MoveSlotAsync(slot, free, copy);
        ClearBankSelection();
    }
}
