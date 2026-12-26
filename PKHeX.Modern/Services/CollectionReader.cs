using System;
using System.Collections.Generic;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>Quanto da equipe e das caixas deu para ler. Vazio e <see cref="Complete"/>: um save sem Pokemon nao e uma falha.</summary>
public enum ReadState { Complete, Partial, Failed }

public sealed record CollectionRead(IReadOnlyList<StoredEntity> Entities, ReadState State)
{
    public bool IsComplete => State == ReadState.Complete;
}

/// <summary>
/// Le a equipe e as caixas para comparar saves e backups. Ao contrario do <see cref="EntitySearch.ReadAll"/>, inclui os
/// Pokemon que o Core nao reconhece (<see cref="CoreAdapter.IsUnknown"/>), para um slot protegido nao parecer vaga, e
/// diz se a leitura parou no meio: uma falha nunca vira "colecao vazia".
/// </summary>
public static class CollectionReader
{
    public static CollectionRead Read(SaveFile sav)
    {
        var list = new List<StoredEntity>();
        int read = 0;
        try
        {
            for (int i = 0; i < CoreAdapter.GetPartyCount(sav); i++, read++)
                Add(-1, i, CoreAdapter.GetPartySlot(sav, i));
            for (int box = 0; box < sav.BoxCount; box++)
            {
                for (int slot = 0; slot < sav.BoxSlotCount; slot++, read++)
                    Add(box, slot, CoreAdapter.GetBoxSlot(sav, box, slot));
            }
            return new CollectionRead(list, ReadState.Complete);
        }
        catch (Exception ex)
        {
            CrashLog.Stage("ler equipe e caixas", ex);
            return new CollectionRead(list, read > 0 ? ReadState.Partial : ReadState.Failed);
        }

        void Add(int box, int slot, PKM pk)
        {
            if (!CoreAdapter.IsFree(pk))
                list.Add(new StoredEntity(box, slot, pk));
        }
    }
}
