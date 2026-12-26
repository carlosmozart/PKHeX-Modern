using System;
using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>
/// Filtros rápidos da caixa aberta. Só mudam a ênfase dos slots (os que não combinam ficam apagados): nada sai do lugar,
/// então arrastar e os slots vazios continuam valendo. Usa o que o slot já carregou; não analisa outras caixas.
/// </summary>
public sealed class BoxFilterViewModel(Action changed) : ViewModelBase
{
    private bool _shiny;
    public bool Shiny { get => _shiny; set { if (Set(ref _shiny, value)) Refresh(); } }

    public IReadOnlyList<string> LegalOptions { get; } = ["Qualquer", "Só legais", "Só ilegais"];
    private int _legal;
    public int LegalIndex { get => _legal; set { if (value >= 0 && Set(ref _legal, value)) Refresh(); } }

    /// <summary>Tipos do jogo aberto; o primeiro item é "qualquer".</summary>
    public IReadOnlyList<ComboItem> Types { get; private set; } = [new("Qualquer", -1)];
    private ComboItem? _type;
    public ComboItem? Type { get => _type ?? Types[0]; set { if (value is not null && Set(ref _type, value)) Refresh(); } }

    /// <summary>Gerações de origem possíveis no save aberto.</summary>
    public IReadOnlyList<ComboItem> Generations { get; private set; } = [new("Qualquer", -1)];
    private ComboItem? _generation;
    public ComboItem? Generation { get => _generation ?? Generations[0]; set { if (value is not null && Set(ref _generation, value)) Refresh(); } }
    /// <summary>Até a Gen 2 o Pokémon não guarda de onde veio.</summary>
    public bool HasGenerations => Generations.Count > 2;

    public int ActiveCount => (Shiny ? 1 : 0) + (LegalIndex > 0 ? 1 : 0) + (Type?.Value >= 0 ? 1 : 0) + (Generation?.Value >= 0 ? 1 : 0);
    public bool IsActive => ActiveCount > 0;
    public string ButtonText => IsActive ? string.Format(Loc.T("Filtros ({0})"), ActiveCount) : Loc.T("Filtros");

    private string _summary = "";
    /// <summary>Quantos da caixa aberta combinam.</summary>
    public string Summary { get => _summary; set => Set(ref _summary, value); }

    public RelayCommand ClearCommand => _clear ??= new RelayCommand(Clear, () => IsActive);
    private RelayCommand? _clear;

    public void Clear()
    {
        _shiny = false; _legal = 0; _type = null; _generation = null;
        foreach (var p in (string[])[nameof(Shiny), nameof(LegalIndex), nameof(Type), nameof(Generation)]) Raise(p);
        Refresh();
    }

    /// <summary>Outro save: as listas são do jogo dele, e um filtro que ele não tem volta a "qualquer".</summary>
    public void Load(SaveFile sav)
    {
        var any = Loc.T("Qualquer");
        int last = (int)(sav.Generation switch { 1 => MoveType.Dragon, <= 5 => MoveType.Dark, _ => MoveType.Fairy });
        Types = [new(any, -1), .. Enumerable.Range(0, last + 1).Where(t => sav.Generation > 1 || t != (int)MoveType.Steel)
            .Where(t => (uint)t < (uint)GameInfo.Strings.types.Length).Select(t => new ComboItem(GameInfo.Strings.types[t], t))];
        Generations = sav.Generation < 3 ? [new(any, -1)] : [new(any, -1), .. Enumerable.Range(1, sav.Generation)
            .Where(g => g >= 3 || sav.Generation >= 7).Select(g => new ComboItem(string.Format(Loc.T("Geração {0}"), g), g))];
        _type = Types.FirstOrDefault(t => t.Value == _type?.Value);
        _generation = Generations.FirstOrDefault(t => t.Value == _generation?.Value);
        foreach (var p in (string[])[nameof(Types), nameof(Generations), nameof(HasGenerations), nameof(Type), nameof(Generation)]) Raise(p);
        Refresh();
    }

    private void Refresh()
    {
        foreach (var p in (string[])[nameof(ActiveCount), nameof(IsActive), nameof(ButtonText)]) Raise(p);
        ClearCommand.NotifyCanExecuteChanged();
        changed();
    }

    public bool Matches(SlotViewModel slot)
    {
        if (!IsActive) return true;
        if (slot.IsEmpty || slot.Pkm is not { } pk) return false;
        if (Shiny && !pk.IsShiny) return false;
        if (LegalIndex == 1 && !slot.IsLegalOk || LegalIndex == 2 && !slot.IsLegalBad) return false;
        if (Type is { Value: >= 0 } type)
        {
            if (pk.IsEgg) return false;
            var (t1, t2) = CoreAdapter.GetSpeciesTypes(pk.PersonalInfo);
            if (t1 != type.Value && t2 != type.Value) return false;
        }
        return Generation is not { Value: >= 0 } gen || pk.Generation == gen.Value;
    }
}

/// <summary>Uma caixa na visão geral: nome, ocupação e se é a aberta.</summary>
public sealed record BoxOverviewItem(string Name, int Filled, int Total, bool IsCurrent, bool IsLocked, RelayCommand GoCommand)
{
    public string Count => $"{Filled}/{Total}";
    public double Percent => Total == 0 ? 0 : 100.0 * Filled / Total;
    public string Accessible => $"{Name} · {Count}";
}
