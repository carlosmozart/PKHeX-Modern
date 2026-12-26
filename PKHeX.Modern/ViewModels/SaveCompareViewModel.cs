using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media.Imaging;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

public sealed class SaveCompareRowViewModel(SaveCompareRow row, bool swapped, bool showLeft = true, bool showRight = true)
{
    public bool ShowLeft => showLeft;
    public bool ShowRight => showRight;
    public string Field { get; } = Loc.T(row.Field);
    public string Left { get; } = (swapped ? row.Right : row.Left) ?? Loc.T("Indisponível");
    public string Right { get; } = (swapped ? row.Left : row.Right) ?? Loc.T("Indisponível");
    public bool Differs => row.Differs;
}

/// <summary>Um Pokemon que so um dos saves tem. So leitura: a janela nao grava nada, nem nos slots protegidos.</summary>
public sealed class SaveCompareEntryViewModel(SaveCompareEntry entry)
{
    public SaveCompareEntry Entry { get; } = entry;
    /// <summary>O PKHeX nao reconhece a especie (ROM modificada): ha dados no slot, e ele nao e uma vaga.</summary>
    public bool IsUnknown => CoreAdapter.IsUnknown(Entry.Pkm);
    public string Name => IsUnknown ? Loc.T("Desconhecido") : Entry.Pkm.IsEgg ? Loc.T("Ovo") : CoreAdapter.GetSpeciesName(Entry.Pkm.Species);
    public string Level => IsUnknown || Entry.Pkm.IsEgg ? "" : string.Format(Loc.T("Nv. {0}"), Entry.Pkm.CurrentLevel);
    public bool IsShiny => !IsUnknown && Entry.Pkm.IsShiny;
    public string Where => Entry.Where;
    public string Tip => Name + (Level.Length > 0 ? " · " + Level : "") + "\n" + Entry.Where;
    private Bitmap? _sprite;
    private bool _loaded;
    /// <summary>Gerado quando o cartao aparece. Null = sem sprite (o cartao mostra "?"); uma falha nao derruba a lista.</summary>
    public Bitmap? Sprite
    {
        get
        {
            if (_loaded) return _sprite;
            _loaded = true;
            if (IsUnknown) return null;
            try { _sprite = SpriteService.GetSprite(Entry.Pkm); }
            catch (Exception ex) { CrashLog.Stage("gerar sprite", ex); }
            return _sprite;
        }
    }
    public bool HasNoSprite => Entry.Pkm.Species is 0 or >= (ushort)PKHeX.Core.Species.MAX_COUNT || Sprite is null;
}

/// <summary>Um dos dois saves: o cartao e os Pokemon que so ele tem, uma pagina por vez.</summary>
public sealed class SaveCompareSideViewModel : ViewModelBase
{
    /// <summary>Dois saves diferentes podem ter mil exclusivos: so uma pagina vira controle na tela, e as anteriores saem.</summary>
    public const int PageSize = 60;
    private readonly IReadOnlyList<SaveCompareEntry> _all;
    private int _page;

    public SaveCompareSideViewModel(SaveEntryViewModel save, IReadOnlyList<SaveCompareEntry> only)
    {
        Save = save;
        _all = only;
        PreviousCommand = new RelayCommand(() => Page--, () => Page > 0);
        NextCommand = new RelayCommand(() => Page++, () => Page < PageCount - 1);
    }

    public SaveEntryViewModel Save { get; }
    public int Count => _all.Count;
    public int PageCount => Math.Max(1, (Count + PageSize - 1) / PageSize);
    public int Page
    {
        get => _page;
        set
        {
            if (!Set(ref _page, Math.Clamp(value, 0, PageCount - 1))) return;
            _only = null;
            Raise(nameof(Only)); Raise(nameof(PageText));
            PreviousCommand.NotifyCanExecuteChanged(); NextCommand.NotifyCanExecuteChanged();
        }
    }
    private IReadOnlyList<SaveCompareEntryViewModel>? _only;
    public IReadOnlyList<SaveCompareEntryViewModel> Only => _only ??= [.. _all.Skip(Page * PageSize).Take(PageSize).Select(e => new SaveCompareEntryViewModel(e))];
    public bool HasPages => PageCount > 1;
    public string PageText => string.Format(Loc.T("{0} a {1} de {2}"), (Page * PageSize) + 1, Math.Min(Count, (Page + 1) * PageSize), Count);
    public string OnlyTitle => string.Format(Loc.T("SÓ NESTE SAVE: {0}"), Count);
    public bool HasNone => Count == 0;
    public RelayCommand PreviousCommand { get; }
    public RelayCommand NextCommand { get; }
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
    public IReadOnlyList<SaveCompareRowViewModel> Rows => [.. _result.Rows.Select(r => new SaveCompareRowViewModel(r, _swapped, ShowLeft, ShowRight))];

    // Janela estreita: um lado por vez
    private bool _isNarrow;
    private int _side;
    public bool IsNarrow { get => _isNarrow; set { if (Set(ref _isNarrow, value)) RaiseSides(); } }
    public bool ShowLeft => !IsNarrow || _side == 0;
    public bool ShowRight => !IsNarrow || _side == 1;
    public RelayCommand ShowSideCommand => _showSide ??= new RelayCommand(p => { _side = p is "1" ? 1 : 0; RaiseSides(); });
    private RelayCommand? _showSide;
    private void RaiseSides() { Raise(nameof(ShowLeft)); Raise(nameof(ShowRight)); Raise(nameof(Rows)); }

    /// <summary>Os dois lados foram lidos por inteiro: so assim ha total em comum e exclusivos.</summary>
    public bool IsConclusive => _result.IsConclusive;
    public bool IsIncomplete => !IsConclusive;
    /// <summary>Qual lado falhou, e o que isso nao quer dizer.</summary>
    public string IncompleteText
    {
        get
        {
            if (IsConclusive) return "";
            var (first, second) = _swapped ? (Right, Left) : (Left, Right);
            List<string> names = [];
            if (_result.LeftState != ReadState.Complete) names.Add(first.Save.FileName);
            if (_result.RightState != ReadState.Complete) names.Add(second.Save.FileName);
            return string.Format(Loc.T("Não deu para ler por inteiro a equipe e as caixas de: {0}. A tabela traz só o que foi lido, e a lista de Pokémon fica de fora para não parecer que algum sumiu. Nenhum arquivo foi alterado."), string.Join(", ", names));
        }
    }
    public bool IsApproximate => IsConclusive && _result.IsApproximate;

    /// <summary>"42 Pokémon nos dois saves" e, com um deles aberto, o lembrete de que vale o arquivo gravado.</summary>
    public string Summary => (!IsConclusive ? Loc.T("Comparação incompleta.") : _result.Both == 0 ? Loc.T("Nenhum Pokémon em comum.")
            : string.Format(Loc.T("Pokémon que estão nos dois saves: {0}."), _result.Both))
        + (Left.Save.IsCurrent || Right.Save.IsCurrent ? " " + Loc.T("Alterações ainda não salvas no app ficam de fora.") : "");
}
