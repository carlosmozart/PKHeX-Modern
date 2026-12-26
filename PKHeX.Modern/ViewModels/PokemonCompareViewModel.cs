using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media.Imaging;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>Um dos dois lados da comparacao: o Pokemon e onde ele esta.</summary>
public sealed class CompareSideViewModel(PKM pk, string where)
{
    public PKM Pkm { get; } = pk;
    public string Where { get; } = where;
    public string Title => Pkm.IsEgg ? Loc.T("Ovo") : CoreAdapter.GetSpeciesName(Pkm.Species) + (Pkm.IsNicknamed ? $" ({Pkm.Nickname})" : "");
    public string Subtitle => string.Format(Loc.T("Nível {0}"), Pkm.CurrentLevel) + " · " + CoreAdapter.GetVersionName(Pkm.Version);
    public bool IsShiny => Pkm.IsShiny;
    private Bitmap? _sprite;
    public Bitmap? Sprite => _sprite ??= SpriteService.GetSprite(Pkm);
}

public sealed class CompareRowViewModel(CompareRow row)
{
    public CompareRow Row { get; } = row;
    public string Field => Loc.T(Row.Field);
    public string Left => Row.Left;
    public string Right => Row.Right;
    public bool Differs => Row.Differs;
}

/// <summary>Comparacao lado a lado de dois Pokemon quaisquer (por cima do app; Fechar ou Esc volta).</summary>
public sealed class PokemonCompareViewModel : ViewModelBase
{
    private IReadOnlyList<CompareRowViewModel> _all = [];

    public PokemonCompareViewModel(PKM left, string leftWhere, PKM right, string rightWhere, Action close)
    {
        Left = new CompareSideViewModel(left.Clone(), leftWhere);
        Right = new CompareSideViewModel(right.Clone(), rightWhere);
        CloseCommand = new RelayCommand(close);
        SwapCommand = new RelayCommand(() => { (Left, Right) = (Right, Left); Build(); Raise(nameof(Left)); Raise(nameof(Right)); });
        Build();
    }

    public CompareSideViewModel Left { get; private set; }
    public CompareSideViewModel Right { get; private set; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand SwapCommand { get; }

    private bool _onlyDifferences;
    /// <summary>Esconde os campos iguais.</summary>
    public bool OnlyDifferences { get => _onlyDifferences; set { if (Set(ref _onlyDifferences, value)) Raise(nameof(Rows)); } }

    public IReadOnlyList<CompareRowViewModel> Rows => _onlyDifferences ? _all.Where(r => r.Differs).ToArray() : _all;
    public int DifferenceCount => _all.Count(r => r.Differs);
    public string Summary => DifferenceCount == 0 ? Loc.T("Nenhuma diferença nos campos comparados.")
        : string.Format(Loc.T("{0} de {1} campos diferentes"), DifferenceCount, _all.Count);

    private void Build()
    {
        _all = PokemonCompare.Rows(Left.Pkm, Right.Pkm).Select(r => new CompareRowViewModel(r)).ToArray();
        Raise(nameof(Rows)); Raise(nameof(DifferenceCount)); Raise(nameof(Summary));
    }
}
