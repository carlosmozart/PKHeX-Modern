using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>
/// Velocidade da equipe (pagina Equipe): a Velocidade de cada Pokemon no nivel 50 e no 100, com a natureza, os IVs e os EVs
/// que ele tem (o calculo e o do Core, entao vale tambem para os AVs do Let's Go e os niveis de esforco do Legends: Arceus),
/// e quem age primeiro. Habilidades, clima, insignias e outros itens nao entram na conta.
/// </summary>
public static class TeamSpeed
{
    public const int ChoiceScarf = 287;

    /// <summary>Um valor no nivel 50 e no 100.</summary>
    public readonly record struct Pair(int At50, int At100)
    {
        public override string ToString() => $"{At50} / {At100}";
    }

    /// <param name="NatureEffect">1 = a natureza aumenta a Velocidade, -1 = diminui, 0 = nao muda.</param>
    /// <param name="Current">Velocidade que vale na ordem: com o Choice Scarf, se o Pokemon ja o segura.</param>
    public sealed record Member(PKM Pk, string Name, int Base, int NatureEffect, Pair Speed, bool HoldsScarf, Pair Current, Pair Scarf, Pair Tailwind, Pair Paralyzed)
    {
        /// <summary>Posicao no nivel 50; empates ficam com o mesmo numero.</summary>
        public int Position { get; init; }
    }

    /// <summary>O Legends: Z-A tem batalha em tempo real: nao ha ordem de turno.</summary>
    public static bool IsSupported(EntityContext context) => context != EntityContext.Gen9a;

    /// <summary>Choice Scarf, Tailwind e Trick Room: da Gen 4 em diante, menos no Let's Go e no Legends: Arceus.</summary>
    public static bool HasModifiers(EntityContext context, int generation) => generation >= 4 && context is not (EntityContext.Gen7b or EntityContext.Gen8a);

    /// <summary>No Legends: Arceus a paralisia nao segue a regra dos outros jogos.</summary>
    public static bool HasParalysis(EntityContext context) => context != EntityContext.Gen8a;

    /// <summary>Paralisia: um quarto da Velocidade ate a Gen 6, metade da Gen 7 em diante.</summary>
    public static int ParalysisDivisor(int generation) => generation >= 7 ? 2 : 4;

    public static int SpeedAt(PKM pk, byte level)
    {
        var clone = pk.Clone();
        clone.CurrentLevel = level;
        return clone.GetStats(clone.PersonalInfo)[3];
    }

    private static int NatureEffect(PKM pk)
    {
        if (pk.Format < 3)
            return 0;
        const int speed = 2; // ordem das naturezas: Ataque, Defesa, Velocidade, At. Esp., Def. Esp.
        int nature = (int)pk.StatAlignment, up = nature / 5, down = nature % 5;
        return up == down || nature >= 25 ? 0 : up == speed ? 1 : down == speed ? -1 : 0;
    }

    /// <summary>Membros da equipe do mais rapido para o mais lento no nivel 50 (desempate pelo nivel 100); ovos ficam de fora.</summary>
    public static IReadOnlyList<Member> Analyze(IEnumerable<PKM> party, EntityContext context, int generation)
    {
        if (!IsSupported(context))
            return [];
        bool modifiers = HasModifiers(context, generation);
        int divisor = ParalysisDivisor(generation);
        var members = new List<Member>();
        foreach (var pk in party)
        {
            if (CoreAdapter.IsEmpty(pk) || pk.IsEgg)
                continue;
            var speed = new Pair(SpeedAt(pk, 50), SpeedAt(pk, 100));
            var scarf = new Pair(speed.At50 * 3 / 2, speed.At100 * 3 / 2);
            bool holds = modifiers && pk.HeldItem == ChoiceScarf;
            var current = holds ? scarf : speed;
            var name = pk.IsNicknamed ? pk.Nickname : CoreAdapter.GetSpeciesName(pk.Species);
            members.Add(new Member(pk, name, pk.PersonalInfo.SPE, NatureEffect(pk), speed, holds, current, scarf,
                new Pair(current.At50 * 2, current.At100 * 2), new Pair(current.At50 / divisor, current.At100 / divisor)));
        }
        return [.. members.OrderByDescending(m => m.Current.At50).ThenByDescending(m => m.Current.At100)
            .Select(m => m with { Position = 1 + members.Count(o => o.Current.At50 > m.Current.At50) })];
    }
}
