using System;
using System.Collections.Generic;
using System.Linq;
using PKHeX.Core;
using PKHeX.Modern.Services;

namespace PKHeX.Modern.ViewModels;

// O que a prévia mostrou precisa ser o que será gravado: entre a pergunta e a resposta, uma pasta do Bank ou o save
// podem ter mudado. Aqui ficam a foto da origem e do destino e os nomes dos dois lados.
public sealed partial class MainViewModel
{
    /// <summary>Tira a foto dos slots e devolve o teste "continua tudo como estava?".</summary>
    private Func<bool> WatchSlots(IEnumerable<MarkKey> slots)
    {
        var (sav, other) = (_sav, OtherSave.Sav);
        var before = slots.Distinct().Select(k => (Key: k, Data: Fingerprint(k))).ToArray();
        return () => _sav == sav && OtherSave.Sav == other && before.All(b => b.Data is not null && Fingerprint(b.Key) == b.Data);
    }

    private static MarkKey SlotKey(SlotViewModel s) => new(s.Box, s.BankBox, s.Slot, s.IsOther);

    private string? Fingerprint(MarkKey k)
    {
        // Bank: o arquivo como esta no disco. Uma leitura que falhou (null) nao vale como "igual" a nada.
        if (k.Bank is { } bank) return BankStorage.Probe(bank, k.Slot).Stamp;
        var pk = SaveOf(k) is not { } sav ? null
            : k.Box == SlotViewModel.Party ? CoreAdapter.GetPartySlot(sav, k.Slot) : CoreAdapter.GetBoxSlot(sav, k.Box, k.Slot);
        return pk is null || CoreAdapter.IsFree(pk) ? "" : pk.GetType().Name + Convert.ToBase64String(StoredPokemon.Bytes(pk));
    }

    /// <summary>O Bank mudou por fora desde que a tela foi carregada: o que aparece no slot nao e mais o que ha no arquivo.</summary>
    private static bool IsStale(SlotViewModel s) => s.BankBox is { } bank && (s.Stamp is null || BankStorage.Probe(bank, s.Slot).Stamp != s.Stamp);
    private bool HasStaleMarks() => _marks.Any(k => k.Bank is { } bank && (!_markStamps.TryGetValue(k, out var stamp) || stamp is null || BankStorage.Probe(bank, k.Slot).Stamp != stamp));

    /// <summary>Depois de desfazer, refazer, fechar ou reabrir: diz o que voltou para o Bank e onde ficou.</summary>
    private void ReportReturned(IReadOnlyList<BankReturn> returned, string title)
    {
        Bank.Reload();
        if (returned.Count == 0) return;
        var places = returned.Take(5).Select(r => $"{r.Name} ({r.Place})").ToList();
        if (returned.Count > places.Count) places.Add(string.Format(Loc.T("e mais {0}"), returned.Count - places.Count));
        ShowNotice("🏦", Loc.T(title) + " " + string.Join(", ", places) + ".");
    }

    /// <summary>Um Pokemon nao coube no lugar de antes (ou o arquivo dele ja nao estava la): conta o que aconteceu.</summary>
    private void ReportMoves()
    {
        var notes = BankVault.TakeNotes();
        var moved = notes.Where(n => n.Place.Length > 0).ToArray();
        if (moved.Length > 0)
            ShowNotice("🏦", Loc.T("O lugar antigo no Bank estava ocupado. Voltaram em outro lugar:") + " " + string.Join(", ", moved.Take(5).Select(r => $"{r.Name} ({r.Place})")) + ".");
        else if (notes.Count > 0)
            ShowNotice("⚠", string.Format(Loc.T("{0} já não estava no mesmo lugar do Bank e ficou como está."), string.Join(", ", notes.Take(5).Select(n => n.Name))));
    }

    /// <summary>Origem ou destino mudou enquanto a prévia estava aberta: relê tudo, sem mover nada.</summary>
    private void ReportTransferChanged()
    {
        ClearMarks();
        Bank.LoadBox();
        OtherSave.LoadBox();
        if (_sav is not null) RefreshSlots();
        ShowNotice("⚠", "A origem ou o destino mudou durante a conferência. Nada foi transferido: confira os slots e tente de novo.");
    }

    private string PlaceOf(SlotViewModel s) => s.IsBank ? $"Bank › {s.BankName} › {s.BankBox!.Name}"
        : (s.IsOther ? OtherSave.Sav : _sav) is { } sav ? $"{SaveName(s.IsOther)} › {(s.IsParty ? Loc.T("Equipe") : CoreAdapter.GetBoxName(sav, s.Box))}" : "";

    /// <summary>
    /// Qual save e: arquivo (ou "zip › arquivo") e jogo. Com dois arquivos de mesmo nome entre os saves abertos, entra o
    /// minimo de pastas que os separa; nunca o caminho completo.
    /// </summary>
    private string SaveName(bool other)
    {
        var path = other ? OtherSave.FilePath : _activeTab?.Path;
        var sav = other ? OtherSave.Sav : _sav;
        if (sav is null) return "";
        var game = CoreAdapter.GetGameName(sav) + (RomHack.Detect(sav) is null ? "" : " · " + Loc.T("ROM modificada"));
        if (path is null) return $"{Loc.T(other ? "Outro save" : "Save aberto")} · {game}";
        var paths = OpenSaves.Select(t => t.Path).Append(OtherSave.FilePath).OfType<string>().Append(path);
        // Jogo e treinador iguais para todos: qualquer nome repetido ganha a pasta
        return $"{SaveIdentity.Distinguish(paths.Select(p => (p, "", "")))[path]} · {game}";
    }
    private TransferRoute RouteOf(SlotViewModel src, SlotViewModel dst, bool copy) => new(PlaceOf(src), PlaceOf(dst), copy);
}
