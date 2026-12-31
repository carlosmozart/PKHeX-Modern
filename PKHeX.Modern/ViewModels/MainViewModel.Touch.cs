using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

public sealed partial class MainViewModel
{
    private bool _touchUi = !App.ShowShortcuts;
    /// <summary>
    /// Controles de toque à vista: aparelho de toque, preferência "Tela sensível ao toque" ou um dedo já usado na tela. Continua
    /// ligado se a pessoa volta ao mouse, para a barra não aparecer e sumir a cada clique; quem segue o mouse são as dicas.
    /// </summary>
    public bool IsTouchUI
    {
        get => _touchUi;
        set
        {
            _mouseAgain = false;
            if (Set(ref _touchUi, value))
                foreach (var p in (string[])[nameof(ShowTouchToolbar), nameof(HasDesktopMarks), nameof(ShowTouchDrop)]) Raise(p);
            RefreshHint();
        }
    }

    /// <summary>Aparelho híbrido: a pessoa tocou na tela e voltou ao mouse.</summary>
    private bool _mouseAgain;
    private bool TeachesTouch => IsTouchUI && !_mouseAgain;
    /// <summary>
    /// A pessoa acabou de usar o dedo ou o mouse na tela. A MainView chama no fim da interação: a barra e as dicas mudam de
    /// altura, e o que estava sob o dedo sairia do lugar antes de ele soltar.
    /// </summary>
    public void PointerUsed(bool touch)
    {
        if (touch) IsTouchUI = true;
        else if (IsTouchUI && App.ShowShortcuts && InterfaceMode != InterfaceMode.Touch) { _mouseAgain = true; RefreshHint(); }
    }
    /// <summary>Barra flutuante da seleção: no desktop e nas Caixas do tablet (no celular, ela fica no cabeçalho).</summary>
    public bool HasDesktopMarks => HasMarks && !IsPhone && (!IsTouchUI || IsTouchBoxes && CurrentPage == Boxes);
    public bool ShowTouchToolbar => IsTouchUI && !IsPhone && (CurrentPage == Bank || CurrentPage == Boxes && !IsTouchBoxes);
    private bool _touchSelection;
    public bool TouchSelectionMode
    {
        get => _touchSelection;
        set { if (!Set(ref _touchSelection, value)) return; if (!value) ClearMarks(); RaisePhoneBars(); }
    }
    public int MarkedCount => _marks.Count;
    public RelayCommand ToggleTouchSelectionCommand { get; private set; } = null!;
    public RelayCommand MoveTouchSelectionCommand { get; private set; } = null!;
    public RelayCommand BankTouchSelectionCommand { get; private set; } = null!;
    public RelayCommand BatchTouchSelectionCommand { get; private set; } = null!;
    public IReadOnlyList<string> TouchDropOptions { get; } = ["Mover", "Copiar", "Sobrescrever"];
    private int _touchDropIndex;
    public int TouchDropIndex { get => _touchDropIndex; set { if (value is >= 0 and <= 2 && Set(ref _touchDropIndex, value)) foreach (var p in (string[])[nameof(TouchDropTip), nameof(DropMove), nameof(DropCopy), nameof(DropOverwrite)]) Raise(p); } }
    public DropMode TouchDropMode => TouchDropIndex switch { 1 => DropMode.Copy, 2 => DropMode.Overwrite, _ => DropMode.Move };
    public string TouchDropTip => TouchDropIndex switch
    {
        1 => "Copia o Pokémon para o destino e preserva a origem.",
        2 => "Substitui o Pokémon do destino e esvazia a origem. No save, pode ser desfeito.",
        _ => "Move para o destino; se ocupado, troca os dois Pokémon. No save, pode ser desfeito.",
    };
    public IReadOnlyList<string> SelectionBoxOptions => Boxes.BoxTabs.Select(b => b.Name).ToArray();
    public int SelectionBoxIndex { get; set; }

    private void InitializeTouchCommands()
    {
        ToggleTouchSelectionCommand = new RelayCommand(() => TouchSelectionMode = !TouchSelectionMode);
        MoveTouchSelectionCommand = new RelayCommand(() => _ = MoveTouchSelectionAsync(false));
        BankTouchSelectionCommand = new RelayCommand(() => _ = MoveTouchSelectionAsync(true));
        BatchTouchSelectionCommand = new RelayCommand(() => { if (BlockedByHardcore("a edição em lote")) return; Batch.ScopeIndex = (int)BatchScope.Marked; CurrentPage = Batch; });
    }

    private async Task MoveTouchSelectionAsync(bool toBank)
    {
        if (!HasMarks || _sav is null) return;
        SlotViewModel? destination;
        if (toBank)
        {
            if (Bank.CurrentBox is null) Bank.Reload();
            destination = Bank.Slots.FirstOrDefault(s => s.IsEmpty) ?? Bank.Slots.FirstOrDefault();
        }
        else
        {
            Boxes.CurrentBox = System.Math.Clamp(SelectionBoxIndex, 0, _sav.BoxCount - 1);
            destination = Boxes.Slots.FirstOrDefault(s => s.IsFree) ?? Boxes.Slots.FirstOrDefault();
        }
        if (destination is not null) await MoveMarkedAsync(destination, TouchDropMode);
    }
}
