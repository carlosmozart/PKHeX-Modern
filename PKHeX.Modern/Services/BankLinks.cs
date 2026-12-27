using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>Um Pokemon do bank anexado a um save: a copia que esta no jogo atualiza a do bank ao sincronizar.</summary>
public sealed class BankLink
{
    /// <summary>Identidade do Pokemon (EC, PID e ID do treinador), a mesma depois de evoluir ou subir de nivel.</summary>
    public string Id { get; set; } = "";
    public string SavePath { get; set; } = "";
    public string SaveName { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime Linked { get; set; }
    public DateTime? LastSync { get; set; }
    /// <summary>Formatos guardados como variante (ex.: "pk5"), quando o jogo e de outra geracao que o arquivo do bank.</summary>
    public List<string> Variants { get; set; } = [];

    internal BankLink Copy() => new() { Id = Id, SavePath = SavePath, SaveName = SaveName, Name = Name, Linked = Linked, LastSync = LastSync, Variants = [.. Variants] };
}

/// <summary>Uma variante guardada: a versao do Pokemon que veio de um jogo de outra geracao.</summary>
public sealed record BankVariant(string File, PKM Pk, DateTime Saved);

/// <summary>Resultado de "Atualizar anexados" para um Pokemon.</summary>
public sealed record BankLinkResult(BankLink Link, string Message, bool Lost);

/// <summary>
/// Pokemon anexados (ideia do PKVault): o bank guarda o original e o save recebe uma copia ligada a ele. Ao atualizar,
/// a versao do jogo volta para o bank: no mesmo formato, substitui o arquivo; em outro formato (convertido para outra
/// geracao), fica guardada como variante daquela geracao, sem perder o original. Lista em bank\anexados.json,
/// variantes em bank\.variantes\&lt;id&gt;\.
/// </summary>
public static class BankLinks
{
    private static string IndexFile => Path.Combine(BankStorage.Root, "anexados.json");
    /// <summary>Versoes que "Atualizar anexados" substituiu (as ultimas de cada Pokemon).</summary>
    private static string PreviousRoot => Path.Combine(BankStorage.Root, ".anteriores");
    private const int PreviousKept = 5;
    private static string VariantRoot => Path.Combine(BankStorage.Root, ".variantes");
    private static List<BankLink>? _cache;
    private static HashSet<string>? _ids;

    /// <summary>Identidade do Pokemon. Gen 1/2 nao tem PID/EC: usa os DVs e o nome do treinador.</summary>
    public static string IdOf(PKM pk) => pk.Format <= 2
        ? $"G12-{pk.TID16:00000}-{pk.OriginalTrainerName}-{pk.IV_ATK}{pk.IV_DEF}{pk.IV_SPE}{pk.IV_SPA}"
        : $"{pk.EncryptionConstant:X8}-{pk.PID:X8}-{pk.TID16:00000}-{pk.SID16:00000}";

    public static IReadOnlyList<BankLink> All => Load();

    private static List<BankLink> Load()
    {
        if (_cache is not null)
            return _cache;
        List<BankLink> list = [];
        string? text = null;
        try
        {
            if (File.Exists(IndexFile))
                list = JsonSerializer.Deserialize<List<BankLink>>(text = File.ReadAllText(IndexFile)) ?? [];
        }
        catch (JsonException)
        {
            // Lista estragada: fica guardada ao lado antes que a proxima gravacao escreva por cima.
            try { SafeFile.WriteText(Path.Combine(BankStorage.Root, $"anexados.ilegivel {DateTime.Now:yyyy-MM-dd HH-mm-ss}.json"), text!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _ids = [];
                return [];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ids = [];
            return []; // em uso: nao guarda em memoria (gravar agora apagaria os vinculos; Change confere)
        }
        _cache = list;
        _ids = [.. _cache.Select(l => l.Id)];
        return _cache;
    }

    /// <summary>Muda a lista e grava. Se a gravacao falhar, a lista em memoria continua como estava.</summary>
    private static void Change(Action<List<BankLink>> change)
    {
        Load();
        if (_cache is null)
            throw new IOException("a lista de anexados está em uso por outro programa");
        List<BankLink> list = [.. _cache.Select(l => l.Copy())];
        change(list);
        SafeFile.WriteText(IndexFile, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        _cache = list;
        _ids = [.. list.Select(l => l.Id)];
        BankStorage.NotifyCollectionChanged();
    }

    /// <summary>O lado dos vinculos de uma operacao do Bank (antes ou depois dela).</summary>
    internal static void Set(IReadOnlyList<VaultLink> links, bool after)
    {
        if (links.Count == 0) return;
        Change(list =>
        {
            foreach (var l in links)
            {
                list.RemoveAll(x => x.Id == l.Id);
                if ((after ? l.After : l.Before) is { } link) list.Add(link.Copy());
            }
        });
    }

    /// <summary>Esquece a lista em memoria (testes trocam a pasta do bank).</summary>
    public static void Reset()
    {
        _cache = null;
        _ids = null;
    }

    public static bool IsAttached(PKM? pk)
    {
        if (pk is null || CoreAdapter.IsEmpty(pk))
            return false;
        Load();
        return _ids!.Contains(IdOf(pk));
    }

    public static BankLink? Find(PKM pk) => Load().FirstOrDefault(l => l.Id == IdOf(pk));

    /// <summary>O vinculo novo de um Pokemon do bank com um save (reanexar nao perde as variantes).</summary>
    public static BankLink Create(PKM bankPk, string savePath, string saveName) => new()
    {
        Id = IdOf(bankPk), SavePath = savePath, SaveName = saveName,
        Name = bankPk.IsEgg ? "Ovo" : CoreAdapter.GetSpeciesName(bankPk.Species),
        Linked = DateTime.Now,
        Variants = [.. (Find(bankPk)?.Variants ?? []).Union(GetVariantFiles(bankPk).Select(f => Path.GetExtension(f).TrimStart('.')), StringComparer.OrdinalIgnoreCase)],
    };

    /// <summary>Anexa o Pokemon do bank ao save (substitui um vinculo antigo do mesmo Pokemon).</summary>
    public static void Attach(PKM bankPk, string savePath, string saveName)
    {
        var link = Create(bankPk, savePath, saveName);
        Change(list =>
        {
            list.RemoveAll(l => l.Id == link.Id);
            list.Add(link);
        });
    }

    /// <summary>Desfaz o vinculo. As variantes continuam guardadas e reaparecem se o Pokemon voltar ao bank.</summary>
    public static void Detach(PKM pk) => Detach(IdOf(pk));

    public static void Detach(string id)
    {
        if (Load().Any(l => l.Id == id))
            Change(list => list.RemoveAll(l => l.Id == id));
    }

    /// <summary>O Pokemon foi excluido do bank pelo usuario: o vinculo e as variantes vao junto.</summary>
    public static void Forget(PKM pk)
    {
        Detach(pk);
        try
        {
            var dir = Path.Combine(VariantRoot, Clean(IdOf(pk)));
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLog.Write(ex); // variante em uso: sobra um arquivo, nada se perde
        }
    }

    /// <summary>Guarda uma copia do arquivo que vai ser substituido pela versao do jogo.</summary>
    private static void KeepPrevious(string id, string file)
    {
        var dir = Path.Combine(PreviousRoot, Clean(id));
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss-fff} {Path.GetFileName(file)}");
        SafeFile.Write(target, File.ReadAllBytes(file));
        foreach (var old in Directory.GetFiles(dir).Order(StringComparer.Ordinal).SkipLast(PreviousKept))
            SafeFile.TryDelete(old);
    }

    /// <summary>Variantes guardadas deste Pokemon (outros formatos que vieram dos jogos).</summary>
    public static IReadOnlyList<string> GetVariantFiles(PKM pk)
    {
        var dir = Path.Combine(VariantRoot, Clean(IdOf(pk)));
        return Directory.Exists(dir) ? Directory.GetFiles(dir) : [];
    }

    /// <summary>Variantes guardadas deste Pokemon, lidas do disco (as ilegiveis ficam de fora).</summary>
    public static IReadOnlyList<BankVariant> GetVariants(PKM pk)
    {
        var list = new List<BankVariant>();
        foreach (var file in GetVariantFiles(pk))
            if (BankStorage.ReadEntity(file) is { } v && !CoreAdapter.IsEmpty(v))
                list.Add(new BankVariant(file, v, File.GetLastWriteTime(file)));
        return [.. list.OrderBy(v => v.Pk.Format)];
    }

    /// <summary>Apaga uma variante (o original do bank nao muda).</summary>
    public static void DeleteVariant(PKM original, BankVariant variant)
    {
        File.Delete(variant.File);
        if (Find(original) is not { } link)
            return;
        var ext = variant.Pk.Extension;
        if (!GetVariantFiles(original).Any(f => Path.GetExtension(f).Equals("." + ext, StringComparison.OrdinalIgnoreCase)))
        {
            Change(list => list.Find(l => l.Id == link.Id)?.Variants.Remove(ext));
        }
    }

    /// <summary>Liga o anexado a outro save (a variante foi levada para la), mantendo as variantes.</summary>
    public static void Relink(PKM original, string savePath, string saveName)
    {
        if (Find(original) is not { } link)
            return;
        Change(list =>
        {
            link = list.First(l => l.Id == link.Id);
            (link.SavePath, link.SaveName, link.Linked, link.LastSync) = (savePath, saveName, DateTime.Now, null);
        });
    }

    private static string Clean(string id) => PathUtil.CleanFileName(id);

    /// <summary>
    /// Atualiza os anexados: procura cada um no save vinculado (o aberto em memoria, ou o arquivo) e traz a versao do
    /// jogo para o bank. <paramref name="openPath"/>/<paramref name="openSav"/> = save aberto (usa a versao em memoria).
    /// </summary>
    public static IReadOnlyList<BankLinkResult> Sync(string? openPath, SaveFile? openSav)
    {
        var results = new List<BankLinkResult>();
        var list = Load().Select(l => l.Copy()).ToList(); // trabalha numa copia: a lista so muda quando for gravada
        if (list.Count == 0)
            return results;

        // Onde esta cada Pokemon no bank (so nos bancos do app; pastas externas nao tem vinculo).
        var inBank = new Dictionary<string, (BankBox Box, int Slot, PKM Pk, BankSlotState State)>();
        foreach (var bank in BankStorage.GetBanks())
            foreach (var box in BankStorage.GetBoxes(bank))
            {
                var data = BankStorage.ReadStates(box);
                for (int i = 0; i < data.Length; i++)
                    if (data[i] is { IsReadable: true, Pkm: { } pk } state)
                        inBank.TryAdd(IdOf(pk), (box, i, pk, state));
            }

        var saves = new Dictionary<string, SaveFile?>(StringComparer.OrdinalIgnoreCase);
        SaveFile? GetSave(string path)
        {
            if (openPath is not null && openSav is not null && string.Equals(path, openPath, StringComparison.OrdinalIgnoreCase))
                return openSav;
            if (!saves.TryGetValue(path, out var sav))
                saves[path] = sav = PokedexService.TryRead(path);
            return sav;
        }

        foreach (var link in list)
        {
            if (!inBank.TryGetValue(link.Id, out var bankSlot))
            {
                results.Add(new BankLinkResult(link, "não está mais no bank", true));
                continue;
            }
            var sav = GetSave(link.SavePath);
            if (sav is null)
            {
                results.Add(new BankLinkResult(link, $"save não encontrado ({ZipSaves.DisplayName(link.SavePath)})", true));
                continue;
            }
            var found = FindInSave(sav, link.Id);
            if (found is null)
            {
                results.Add(new BankLinkResult(link, $"não está mais em {link.SaveName} (trocado ou solto?)", true));
                continue;
            }
            var bankPk = bankSlot.Pk;
            link.Name = found.IsEgg ? "Ovo" : CoreAdapter.GetSpeciesName(found.Species);
            if (found.GetType() == bankPk.GetType())
            {
                if (StoredPokemon.Equal(found, bankPk))
                {
                    results.Add(new BankLinkResult(link, "já estava igual", false));
                }
                else
                {
                    if (BankStorage.Probe(bankSlot.Box, bankSlot.Slot).Stamp != bankSlot.State.Stamp)
                    {
                        results.Add(new BankLinkResult(link, "o arquivo do Bank mudou durante a atualização; tente de novo", false));
                        continue;
                    }
                    KeepPrevious(link.Id, bankSlot.State.File!);
                    BankStorage.WriteSlot(bankSlot.Box, bankSlot.Slot, found.Clone());
                    results.Add(new BankLinkResult(link, $"atualizado com a versão de {link.SaveName} (Nv. {found.CurrentLevel})", false));
                }
            }
            else
            {
                // Outra geracao: guarda como variante, sem mexer no original do bank.
                var dir = Path.Combine(VariantRoot, Clean(link.Id));
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, $"{PathUtil.CleanFileName(link.Name)}.{found.Extension}");
                if (File.Exists(file) && !File.ReadAllBytes(file).AsSpan().SequenceEqual(CoreAdapter.GetEntityBytes(found.Clone())))
                    KeepPrevious(link.Id, file);
                CoreAdapter.ExportEntity(found.Clone(), file);
                if (!link.Variants.Contains(found.Extension))
                    link.Variants.Add(found.Extension);
                results.Add(new BankLinkResult(link, $"variante {found.Extension.ToUpperInvariant()} guardada (Nv. {found.CurrentLevel}); o original {bankPk.Extension.ToUpperInvariant()} continua no bank", false));
            }
            link.LastSync = DateTime.Now;
        }
        Change(all =>
        {
            foreach (var link in list)
                if (all.FindIndex(l => l.Id == link.Id) is >= 0 and var i) all[i] = link;
        });
        return results;
    }

    private static PKM? FindInSave(SaveFile sav, string id)
    {
        try
        {
            if (sav.HasParty)
                for (int i = 0; i < sav.PartyCount; i++)
                    if (sav.GetPartySlotAtIndex(i) is { } p && !CoreAdapter.IsEmpty(p) && IdOf(p) == id)
                        return p;
            for (int b = 0; b < sav.BoxCount; b++)
                for (int i = 0; i < sav.BoxSlotCount; i++)
                    if (sav.GetBoxSlotAtIndex(b, i) is { } p && !CoreAdapter.IsEmpty(p) && IdOf(p) == id)
                        return p;
        }
        catch
        {
            // save com caixas ilegiveis
        }
        return null;
    }
}
