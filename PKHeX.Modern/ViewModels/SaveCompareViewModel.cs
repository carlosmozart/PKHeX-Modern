using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media.Imaging;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

public sealed class SaveCompareRowViewModel(string field, string left, string right)
{
    public string Field { get; } = Loc.T(field);
    public string Left { get; } = left;
    public string Right { get; } = right;
    public bool Differs => Left != Right;
}

/// <summary>Um Pokemon que so um dos saves tem.</summary>
public sealed class SaveCompareEntryViewModel(SaveCompareEntry entry)
{
    public SaveCompareEntry Entry { get; } = entry;
    public string Name => Entry.Pkm.IsEgg ? Loc.T("Ovo") : CoreAdapter.SpeciesNames[Entry.Pkm.Species];
    public string Level => Entry.Pkm.IsEgg ? "" : string.Format(Loc.T("Nv. {0}"), Entry.Pkm.CurrentLevel);
    public bool IsShiny => Entry.Pkm.IsShiny;
    public string Tip => Name + (Level.Length > 0 ? " · " + Level : "") + "\n" + Entry.Where;
    private Bitmap? _sprite;
    public Bitmap? Sprite => _sprite ??= SpriteService.GetSprite(Entry.Pkm);
}

/// <summary>Um dos dois saves: o cartao e os Pokemon que so ele tem.</summary>
public sealed class SaveCompareSideViewModel : ViewModelBase
{
    /// <summary>Uma caixa cheia tem 30: dois saves diferentes podem ter mil, e desenhar todos trava o celular.</summary>
    public const int FirstCount = 60;
    private readonly IReadOnlyList<SaveCompareEntryViewModel> _all;
    private bool _showAll;

    public SaveCompareSideViewModel(SaveEntryViewModel save, IReadOnlyList<SaveCompareEntry> only)
    {
        Save = save;
        _all = [.. only.Select(e => new SaveCompareEntryViewModel(e))];
        ShowAllCommand = new RelayCommand(() => { _showAll = true; Raise(nameof(Only)); Raise(nameof(HasMore)); });
    }

    public SaveEntryViewModel Save { get; }
    public int Count => _all.Count;
    public IReadOnlyList<SaveCompareEntryViewModel> Only => _showAll ? _all : [.. _all.Take(FirstCount)];
    public bool HasMore => !_showAll && _all.Count > FirstCount;
    public string MoreText => string.Format(Loc.T("Mostrar todos ({0})"), _all.Count);
    public string OnlyTitle => string.Format(Loc.T("SÓ NESTE SAVE: {0}"), _all.Count);
    public bool HasNone => _all.Count == 0;
    public RelayCommand ShowAllCommand { get; }
}

/// <summary>Comparacao lado a lado de dois saves (por cima do app; Fechar, Esc ou Voltar fecha).</summary>
public sealed class SaveCompareViewModel : ViewModelBase
{
    private readonly SaveCompareResult _result;
    private bool _swapped;

    public SaveCompareViewModel(SaveEntryViewModel left, SaveEntryViewModel right, SaveCompareResult result, Action close)
    {
        _result = result;
        Left = new SaveCompareSideViewModel(left, result.OnlyLeft);
        Right = new SaveCompareSideViewModel(right, result.OnlyRight);
        CloseCommand = new RelayCommand(close);
        SwapCommand = new RelayCommand(() =>
        {
            (Left, Right) = (Right, Left); _swapped = !_swapped;
            Raise(nameof(Left)); Raise(nameof(Right)); Raise(nameof(Rows));
        });
    }

    public SaveCompareSideViewModel Left { get; private set; }
    public SaveCompareSideViewModel Right { get; private set; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand SwapCommand { get; }
    public IReadOnlyList<SaveCompareRowViewModel> Rows => [.. _result.Rows.Select(r => _swapped ? new SaveCompareRowViewModel(r.Field, r.Right, r.Left) : new SaveCompareRowViewModel(r.Field, r.Left, r.Right))];

    /// <summary>"42 Pokémon nos dois saves" e, com um deles aberto, o lembrete de que vale o arquivo gravado.</summary>
    public string Summary => (_result.Both == 0 ? Loc.T("Nenhum Pokémon em comum.")
            : string.Format(Loc.T("Pokémon que estão nos dois saves: {0}."), _result.Both))
        + (Left.Save.IsCurrent || Right.Save.IsCurrent ? " " + Loc.T("Alterações ainda não salvas no app ficam de fora.") : "");
}
