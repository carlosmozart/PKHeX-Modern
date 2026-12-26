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
        return () => _sav == sav && OtherSave.Sav == other && before.All(b => Fingerprint(b.Key) == b.Data);
    }

    private static MarkKey SlotKey(SlotViewModel s) => new(s.Box, s.BankBox, s.Slot, s.IsOther);

    private string Fingerprint(MarkKey k)
    {
        try
        {
            var pk = k.Bank is { } bank ? BankStorage.ReadSlot(bank, k.Slot)
                : SaveOf(k) is not { } sav ? null
                : k.Box == SlotViewModel.Party ? CoreAdapter.GetPartySlot(sav, k.Slot) : CoreAdapter.GetBoxSlot(sav, k.Box, k.Slot);
            if (pk is null || CoreAdapter.IsFree(pk)) return "";
            var data = new byte[pk.SIZE_STORED];
            pk.WriteDecryptedDataStored(data);
            return pk.GetType().Name + Convert.ToBase64String(data);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { return "?"; }
    }

    /// <summary>Origem ou destino mudou enquanto a prévia estava aberta: relê tudo, sem mover nada.</summary>
    private void ReportTransferChanged()
    {
        Bank.LoadBox();
        OtherSave.LoadBox();
        if (_sav is not null) RefreshSlots();
        ShowNotice("⚠", "A origem ou o destino mudou durante a conferência. Nada foi transferido: confira os slots e tente de novo.");
    }

    private string PlaceOf(SlotViewModel s) => s.IsBank ? $"Bank › {s.BankName} › {s.BankBox!.Name}"
        : s.IsOther ? $"{Loc.T("Outro save")} ({OtherSave.GameName}) › {OtherSave.BoxName}"
        : $"{Loc.T("Save aberto")} ({GameName}) › {(s.IsParty ? Loc.T("Equipe") : _sav is { } sav ? CoreAdapter.GetBoxName(sav, s.Box) : "")}";
    private TransferRoute RouteOf(SlotViewModel src, SlotViewModel dst, bool copy) => new(PlaceOf(src), PlaceOf(dst), copy);
}
