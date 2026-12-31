using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media.Imaging;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>Barra de um IV (ou DV, na Gen 1 e 2), com o rótulo e o número à vista.</summary>
public sealed record StatBarViewModel(string Label, int Value, int Max)
{
    public string Text => $"{Value}/{Max}";
    public bool IsPerfect => Value >= Max;
}

/// <summary>Botão do resumo: a principal em cima, na largura toda; as outras embaixo; as extras e as de perigo no ⋯.</summary>
public sealed record SummaryAction(string Text, RelayCommand Command, string Tip = "", bool IsPrimary = false, bool IsDanger = false, bool IsExtra = false);

/// <summary>
/// Resumo de um Pokémon, o mesmo em Caixas, Equipe, Bank e Pesquisa: uma foto somente leitura (não segura o slot nem
/// grava nada). O que dá para fazer com ele vem de fora, em <see cref="Actions"/>, conforme a origem.
/// </summary>
public sealed class PokemonSummaryViewModel : ViewModelBase
{
    public PokemonSummaryViewModel(PKM pkm, string location, IReadOnlyList<SummaryAction> actions, RelayCommand close, bool pending = false, string note = "")
    {
        var pk = pkm.Clone();
        var entry = new DbEntry(new DbSource("", "", pk.Version, false, ""), pk, location, 0, 0);
        bool egg = pk.IsEgg;
        var form = egg ? "" : FormConverter.GetStringFromForm(pk.Species, pk.Form, GameInfo.Strings, pk.Context);
        IsBlank = CoreAdapter.IsEmpty(pk);
        Title = IsBlank ? Loc.T("Slot vazio") : egg ? Loc.T("Ovo") : entry.Species;
        Form = form;
        Nickname = entry.Nickname;
        Location = location;
        IsPending = pending;
        Actions = [.. actions.Where(a => !a.IsDanger)];
        DangerActions = [.. actions.Where(a => a.IsDanger)];
        Primary = actions.FirstOrDefault(a => a.IsPrimary);
        Secondary = [.. actions.Where(a => a is { IsPrimary: false, IsDanger: false, IsExtra: false })];
        Extra = actions.FirstOrDefault(a => a.IsExtra);
        Danger = actions.FirstOrDefault(a => a.IsDanger);
        Note = note;
        CloseCommand = close;
        if (IsBlank) return;

        Sprite = SpriteService.GetSprite(pk);
        IsShiny = pk.IsShiny;
        var gender = egg ? "" : CoreAdapter.GetGenderSymbol(pk);
        (IsMale, IsFemale) = (gender == "♂", gender == "♀");
        Level = egg ? "" : string.Format(Loc.T("Nv. {0}"), pk.CurrentLevel);
        Types = [.. CoreAdapter.GetTypes(pk).Select(t => new TypeChip(t.Name, t.Argb))];
        Origin = pk.Format >= 3 ? CoreAdapter.GetVersionName(pk.Version) : string.Format(Loc.T("Geração {0}"), pk.Format);
        IsLegal = CoreAdapter.AnalyzeSlot(pk).Legal;

        var fields = new List<BankDetailField>();
        void Add(string label, string value) { if (value.Length > 0) fields.Add(new(label, value)); }
        Add("Natureza", entry.Nature);
        Add("Habilidade", entry.Ability);
        Add("Item", entry.Item);
        Add("Pokébola", entry.Ball);
        Add("Treinador", entry.OT);
        // O Hidden Power só existe da Gen 2 à 7 (e não no Let's Go).
        if (pk.Format is >= 2 and <= 7 && pk is not PB7 && !egg && (uint)(pk.HPType + 1) < (uint)GameInfo.Strings.types.Length)
            Add("Hidden Power", $"{GameInfo.Strings.types[pk.HPType + 1]} · {pk.HPPower}");
        Fields = fields;
        Moves = entry.Moves;

        int max = pk.MaxIV;
        Stats = pk.Format <= 2
            ? [new("HP", pk.IV_HP, max), new("Atk", pk.IV_ATK, max), new("Def", pk.IV_DEF, max), new("Spc", pk.IV_SPA, max), new("Spe", pk.IV_SPE, max)]
            : [new("HP", pk.IV_HP, max), new("Atk", pk.IV_ATK, max), new("Def", pk.IV_DEF, max), new("SpA", pk.IV_SPA, max), new("SpD", pk.IV_SPD, max), new("Spe", pk.IV_SPE, max)];
        StatsTitle = string.Format(Loc.T(pk.Format <= 2 ? "DVs · total {0} de {1}" : "IVs · total {0} de {1}"), Stats.Sum(s => s.Value), Stats.Sum(s => s.Max));
    }

    public string Title { get; }
    public string Form { get; }
    public bool HasForm => Form.Length > 0;
    public string Nickname { get; }
    public bool HasNickname => Nickname.Length > 0;
    public Bitmap? Sprite { get; }
    public string Level { get; } = "";
    public bool IsMale { get; }
    public bool IsFemale { get; }
    public bool IsShiny { get; }
    public IReadOnlyList<TypeChip> Types { get; } = [];
    public string Origin { get; } = "";
    public string Location { get; }
    /// <summary>null = vazio ou a análise não se aplica.</summary>
    public bool? IsLegal { get; }
    public bool ShowLegal => IsLegal == true;
    public bool ShowIllegal => IsLegal == false;
    /// <summary>Há edição no editor que ainda não foi aplicada (o resumo já mostra os valores editados).</summary>
    public bool IsPending { get; }
    /// <summary>Slot vazio: só localização e ações.</summary>
    public bool IsBlank { get; }
    public bool HasPokemon => !IsBlank;
    public IReadOnlyList<BankDetailField> Fields { get; } = [];
    public IReadOnlyList<string> Moves { get; } = [];
    public bool HasMoves => Moves.Count > 0;
    public IReadOnlyList<StatBarViewModel> Stats { get; } = [];
    public string StatsTitle { get; } = "";
    public IReadOnlyList<SummaryAction> Actions { get; }
    public IReadOnlyList<SummaryAction> DangerActions { get; }
    public SummaryAction? Primary { get; }
    public bool HasPrimary => Primary is not null;
    public IReadOnlyList<SummaryAction> Secondary { get; }
    public bool HasSecondary => Secondary.Count > 0;
    public SummaryAction? Extra { get; }
    public bool HasExtra => Extra is not null;
    public SummaryAction? Danger { get; }
    public bool HasDanger => Danger is not null;
    public bool HasMenu => HasExtra || HasDanger;
    /// <summary>Por que a ação principal não está disponível (ex.: Mover sem outro save aberto).</summary>
    public string Note { get; }
    public bool HasNote => Note.Length > 0;
    public RelayCommand CloseCommand { get; }

    private static bool _expanded;
    /// <summary>Natureza, golpes e IVs abertos. Vale para os próximos Pokémon da sessão.</summary>
    public bool IsExpanded { get => _expanded; set { if (_expanded != value) { _expanded = value; Raise(); } } }
}
