using System.Linq;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

// Comparar dois Pokemon quaisquer: dois marcados (Ctrl+clique, inclusive entre o save, o outro save e o Bank) ou o
// botao ⚖ do editor e da consulta do Bank (o primeiro clique guarda o Pokemon, o seguinte compara). O guardado
// continua valendo ao trocar de aba ou de save, para comparar com varios.
public sealed partial class MainViewModel
{
    private PokemonCompareViewModel? _compare;
    /// <summary>Comparacao aberta por cima do app (null = fechada).</summary>
    public PokemonCompareViewModel? Compare { get => _compare; private set { if (Set(ref _compare, value)) Raise(nameof(HasCompare)); } }
    public bool HasCompare => Compare is not null;
    public void CloseCompare() => Compare = null;

    private SaveCompareViewModel? _saveCompare;
    /// <summary>Comparacao de dois saves (pagina Saves) aberta por cima do app (null = fechada).</summary>
    public SaveCompareViewModel? SaveCompare { get => _saveCompare; private set { if (Set(ref _saveCompare, value)) Raise(nameof(HasSaveCompare)); } }
    public bool HasSaveCompare => SaveCompare is not null;
    public void CloseSaveCompare() => SaveCompare = null;

    private (PKM Pkm, string Where)? _comparePin;
    /// <summary>"Pikachu · Caixa 1, posição 3" do Pokemon guardado para comparar.</summary>
    public string? ComparePinLabel => _comparePin is { } pin ? NameOf(pin.Pkm) + " · " + pin.Where : null;

    private static string NameOf(PKM pk) => pk.IsEgg ? Loc.T("Ovo") : CoreAdapter.GetSpeciesName(pk.Species);

    /// <summary>Com exatamente dois marcados, a barra de selecao oferece "⚖ Comparar".</summary>
    public bool CanCompareMarks => _marks.Count == 2;
    public RelayCommand CompareMarkedCommand => new(CompareMarked);
    public RelayCommand ClearComparePinCommand => new(ClearComparePin);

    public void CompareMarked()
    {
        var items = ResolveMarks();
        if (items.Count != 2)
        {
            Status = "Marque exatamente dois Pokémon para comparar.";
            return;
        }
        Compare = new PokemonCompareViewModel(items[0].Pkm, MarkLocation(items[0].Key), items[1].Pkm, MarkLocation(items[1].Key), CloseCompare);
    }

    /// <summary>⚖ num Pokemon: guarda (sem nada guardado), compara (com outro guardado) ou solta (o mesmo, sem mudancas).</summary>
    public void CompareOrPin(PKM pk, string where)
    {
        if (CoreAdapter.IsEmpty(pk))
        {
            Status = "Escolha um Pokémon para comparar.";
            return;
        }
        if (_comparePin is { } pin)
        {
            if (pin.Where == where && StoredPokemon.Equal(pin.Pkm, pk))
            {
                ClearComparePin();
                Status = "Pokémon guardado para comparar solto.";
                return;
            }
            Compare = new PokemonCompareViewModel(pin.Pkm, pin.Where, pk, where, CloseCompare);
            return;
        }
        _comparePin = (pk.Clone(), where);
        OnComparePinChanged();
        Status = string.Format(Loc.T("{0} guardado para comparar. Abra outro Pokémon (de qualquer save, da equipe ou do Bank) e clique em ⚖ de novo."), NameOf(pk));
    }

    public void ClearComparePin()
    {
        _comparePin = null;
        OnComparePinChanged();
    }

    private void OnComparePinChanged()
    {
        Raise(nameof(ComparePinLabel));
        if (Editor is { } editor)
            editor.ComparePin = ComparePinLabel;
        if (Bank.Details is not null && _selectedSlot is { IsBank: true } slot)
            InspectBank(slot);
    }

    /// <summary>Liga o ⚖ de um editor recem-criado.</summary>
    private void WireCompare(PokemonEditorViewModel editor)
    {
        editor.CompareAction = CompareOrPin;
        editor.ClearComparePin = ClearComparePin;
        editor.ComparePin = ComparePinLabel;
    }

    private string BankCompareTip => _comparePin is null
        ? Loc.T("Comparar: guarda este Pokémon; depois abra outro (de qualquer save, da equipe ou do Bank) e clique em ⚖ de novo")
        : string.Format(Loc.T("Comparar com o guardado: {0}"), ComparePinLabel);
}
