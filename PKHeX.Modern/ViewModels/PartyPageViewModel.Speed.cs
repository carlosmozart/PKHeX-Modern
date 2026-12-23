using System.Collections.Generic;
using System.Linq;
using System.Text;
using Avalonia.Media.Imaging;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

/// <summary>Velocidade da equipe: quem age primeiro no nivel 50 e no 100, com Choice Scarf, Tailwind e paralisia.</summary>
public sealed partial class PartyPageViewModel
{
    public IReadOnlyList<SpeedRowViewModel> SpeedRows { get; private set; } = [];
    public bool HasSpeed => SpeedRows.Count > 0;
    public bool HasSpeedModifiers { get; private set; }
    public bool HasParalysis { get; private set; }
    public string SpeedSummary { get; private set; } = "";
    // Nomes do jogo, no idioma dos nomes do app
    public string ScarfName => GameInfo.Strings.itemlist[TeamSpeed.ChoiceScarf];
    public string TailwindName => GameInfo.Strings.movelist[(int)Move.Tailwind];
    public string ScarfTip => $"Com {ScarfName}: 1,5×";
    public string TailwindTip => $"Com {TailwindName}: 2×";
    public string TrickRoomNote => $"Com {GameInfo.Strings.movelist[(int)Move.TrickRoom]} em campo, a ordem se inverte.";
    public string ParalysisTip { get; private set; } = "";

    private void RefreshSpeed()
    {
        var members = _sav is null ? []
            : TeamSpeed.Analyze(Slots.Where(s => s.Pkm is not null).Select(s => s.Pkm!), _sav.Context, _sav.Generation);
        HasSpeedModifiers = _sav is not null && TeamSpeed.HasModifiers(_sav.Context, _sav.Generation);
        HasParalysis = _sav is not null && TeamSpeed.HasParalysis(_sav.Context);
        ParalysisTip = _sav is not null && TeamSpeed.ParalysisDivisor(_sav.Generation) == 4 ? "Com paralisia: um quarto da Velocidade" : "Com paralisia: metade da Velocidade";
        SpeedRows = [.. members.Select(m => new SpeedRowViewModel(m, ScarfName))];
        SpeedSummary = members.Count == 0 ? "" : $"Ordem no nível 50: {Order(members)}.";
        foreach (var name in new[] { nameof(SpeedRows), nameof(HasSpeed), nameof(HasSpeedModifiers), nameof(HasParalysis), nameof(SpeedSummary),
                     nameof(ScarfName), nameof(TailwindName), nameof(ScarfTip), nameof(TailwindTip), nameof(TrickRoomNote), nameof(ParalysisTip) })
            Raise(name);
    }

    /// <summary>"A › B = C › D": o sinal de igual marca empate no nivel 50.</summary>
    private static string Order(IReadOnlyList<TeamSpeed.Member> members)
    {
        var text = new StringBuilder(members[0].Name);
        for (int i = 1; i < members.Count; i++)
            text.Append(members[i].Position == members[i - 1].Position ? " = " : " › ").Append(members[i].Name);
        return text.ToString();
    }
}

public sealed class SpeedRowViewModel(TeamSpeed.Member member, string scarfName)
{
    public string Position => member.Position.ToString();
    public Bitmap? Sprite { get; } = SpriteService.GetSprite(member.Pk);
    public string Name => member.Name;
    public string BaseText => $"Velocidade base {member.Base}";
    public bool IsRaised => member.NatureEffect > 0;
    public bool IsLowered => member.NatureEffect < 0;
    public string At50 => member.Speed.At50.ToString();
    public string At100 => member.Speed.At100.ToString();
    public string Scarf => member.Scarf.ToString();
    public string Tailwind => member.Tailwind.ToString();
    public string Paralyzed => member.Paralyzed.ToString();
    public bool HoldsScarf => member.HoldsScarf;
    public string HoldsScarfText => $"Já usa {scarfName}";
}
