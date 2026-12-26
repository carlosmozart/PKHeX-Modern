// Casos sinteticos usados por SaveCompare e BackupCompare: Pokemon parecidos da Gen 1 e 2, especies fora do catalogo.
using System; using System.Collections.Generic; using System.Linq; using PKHeX.Core; using PKHeX.Modern.Services;

public static class Cases
{
    public sealed record Mon(Species Species, byte Level = 20, string Ot = "DEMO", byte Atk = 9);

    public static SAV1 Gen1(params Mon[] mons) => Fill(new SAV1(LanguageID.English, GameVersion.RD), mons, m => new PK1 { Species = (ushort)m.Species });
    public static SAV2 Gen2(params Mon[] mons) => Fill(new SAV2(LanguageID.English, GameVersion.C), mons, m => new PK2 { Species = (ushort)m.Species });

    private static T Fill<T>(T sav, Mon[] mons, Func<Mon, GBPKM> make) where T : SaveFile
    {
        for (int i = 0; i < mons.Length; i++)
        {
            var pk = make(mons[i]);
            pk.OriginalTrainerName = mons[i].Ot; pk.TID16 = 1234; pk.IV_ATK = mons[i].Atk; pk.IV_DEF = 4; pk.IV_SPE = 12; pk.IV_SPA = 7; pk.CurrentLevel = mons[i].Level;
            pk.Nickname = SpeciesName.GetSpeciesNameGeneration(pk.Species, 2, sav is SAV1 ? (byte)1 : (byte)2);
            pk.RefreshChecksum(); sav.SetBoxSlotAtIndex(pk, i / sav.BoxSlotCount, i % sav.BoxSlotCount, SlotWrite.Exact);
        }
        return sav;
    }

    public sealed record Case(string Name, SaveFile A, SaveFile B, int Both, int OnlyA, int OnlyB);

    public static IEnumerable<Case> Pairs()
    {
        const Species P = Species.Pikachu, R = Species.Raichu, E = Species.Eevee, V = Species.Vaporeon, J = Species.Jolteon;
        yield return new("Pikachu x Bulbasaur, mesmos DVs", Gen2(new Mon(P)), Gen2(new Mon(Species.Bulbasaur)), 0, 1, 1);
        yield return new("Pikachu evoluiu para Raichu", Gen2(new Mon(P)), Gen2(new Mon(R, 40)), 1, 0, 0);
        yield return new("Pichu ate Raichu, com etapa no meio", Gen2(new Mon(Species.Pichu, 5)), Gen2(new Mon(R)), 1, 0, 0);
        yield return new("Eevee evoluiu para Vaporeon", Gen2(new Mon(E)), Gen2(new Mon(V)), 1, 0, 0);
        yield return new("Jolteon x Vaporeon, irmaos", Gen2(new Mon(J)), Gen2(new Mon(V)), 0, 1, 1);
        yield return new("treinador diferente", Gen2(new Mon(P)), Gen2(new Mon(P, Ot: "RIVAL")), 0, 1, 1);
        yield return new("DV diferente", Gen2(new Mon(P)), Gen2(new Mon(P, Atk: 3)), 0, 1, 1);
        yield return new("clones 2 contra 1", Gen2(new Mon(P), new Mon(P)), Gen2(new Mon(P)), 1, 1, 0);
        yield return new("nivel e ordem diferentes", Gen2(new Mon(P, 10), new Mon(E, 11)), Gen2(new Mon(E, 30), new Mon(P, 30)), 2, 0, 0);
        // A escolha gulosa (Eevee com Vaporeon) deixaria o outro sem par: o maior numero de pares e 2.
        yield return new("exatos antes, depois o maior numero de pares", Gen2(new Mon(Species.Pichu), new Mon(P)), Gen2(new Mon(P), new Mon(R)), 2, 0, 0);
        yield return new("linhas cruzadas: Pichu e Pikachu x dois Raichu", Gen2(new Mon(Species.Pichu), new Mon(P)), Gen2(new Mon(R), new Mon(R)), 2, 0, 0);
        yield return new("Eevee disputado por Jolteon e Vaporeon", Gen2(new Mon(E)), Gen2(new Mon(J), new Mon(V)), 1, 0, 1);
        yield return new("Gen 1: mesma linha", Gen1(new Mon(Species.Charmander)), Gen1(new Mon(Species.Charizard, 40)), 1, 0, 0);
        yield return new("Gen 1: especies sem ligacao", Gen1(new Mon(Species.Charmander)), Gen1(new Mon(Species.Squirtle)), 0, 1, 1);
        yield return new("Gen 1 com Gen 2", Gen1(new Mon(P), new Mon(E)), Gen2(new Mon(R), new Mon(Species.Espeon)), 2, 0, 0);
        var mixed = new[] { P, R, E, V, J, Species.Bulbasaur, Species.Ivysaur, Species.Pichu };
        yield return new("caixa cheia com os mesmos DVs", Gen2([.. Enumerable.Range(0, 200).Select(i => new Mon(mixed[i % 8]))]), Gen2([.. Enumerable.Range(0, 200).Select(i => new Mon(mixed[(i * 3) % 5]))]), -1, -1, -1);
    }

    /// <summary>HeartGold com uma especie que nao existe no catalogo (2000), uma conhecida que o jogo nao tem (Snivy) e uma normal.</summary>
    public static SAV4HGSS Odd()
    {
        var sav = new SAV4HGSS();
        ushort[] species = [2000, (ushort)Species.Snivy, (ushort)Species.Pikachu];
        for (int i = 0; i < species.Length; i++)
        {
            var pk = new PK4 { Species = species[i], PID = 0x1234u + (uint)i, OriginalTrainerName = "DEMO", TID16 = 1234 }; pk.RefreshChecksum();
            sav.SetBoxSlotAtIndex(pk, 0, i, SlotWrite.Exact);
        }
        return sav;
    }

    /// <summary>FireRed com um Pokemon que o Core le como especie 0 (numero interno invalido): ha dados, e nao uma vaga.</summary>
    public static SAV3FRLG Unknown()
    {
        var sav = new SAV3FRLG(); var pk = new PK3 { Species = 25, PID = 7, OriginalTrainerName = "DEMO", TID16 = 1 }; pk.RefreshChecksum();
        sav.SetBoxSlotAtIndex(pk, 0, 0, SlotWrite.Exact);
        var raw = (PK3)sav.GetBoxSlotAtIndex(0, 0); raw.SpeciesInternal = 900; raw.RefreshChecksum(); sav.SetBoxSlotAtIndex(raw, 0, 0, SlotWrite.Exact);
        return sav;
    }

    /// <summary>Black com N Pokemon diferentes (ate a capacidade do jogo).</summary>
    public static SAV5BW Many(int count, uint seed)
    {
        var sav = new SAV5BW();
        for (int i = 0; i < Math.Min(count, sav.SlotCount); i++)
        {
            var pk = new PK5 { Species = (ushort)((i % 600) + 1), PID = seed + (uint)i, OriginalTrainerName = "DEMO", TID16 = 9, CurrentLevel = 5 }; pk.RefreshChecksum();
            sav.SetBoxSlotAtIndex(pk, i / 30, i % 30, SlotWrite.Exact);
        }
        return sav;
    }
}
