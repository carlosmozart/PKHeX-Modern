using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using PKHeX.Core;

namespace PKHeX.Modern.Services;

/// <summary>O que mudou num backup em relacao ao anterior do mesmo save. <see cref="Changes"/> vazio = mesmo progresso.</summary>
public sealed record BackupChange(string Path, bool IsFirst, IReadOnlyList<string> Changes);

/// <summary>
/// Resumo de cada cartao da lista de backups: horas de jogo, shinies, especies, insignias, Pokedex e dinheiro desde o
/// backup anterior (<see cref="SaveTimeline"/>). So compara backups da mesma origem e do mesmo treinador e jogo.
/// </summary>
public static class BackupChanges
{
    private sealed record Snapshot(string Owner, SaveSnapshot Data);
    // Ler um backup decifra as caixas inteiras: cada arquivo e lido uma vez por sessao (os backups nao mudam).
    private static readonly ConcurrentDictionary<(string Path, long Size, DateTime Write), Snapshot?> Cache = new();

    /// <summary>Calcula um a um, na ordem da lista (mais novos primeiro), e entrega cada resultado assim que fica pronto.</summary>
    public static void Build(IReadOnlyList<BackupInfo> backups, Action<BackupChange> ready, CancellationToken token = default)
    {
        foreach (var group in backups.GroupBy(b => b.Source ?? "?" + b.SaveName, StringComparer.OrdinalIgnoreCase))
        {
            // Dois no mesmo segundo: o "(2)" do nome desempata.
            var list = group.OrderByDescending(b => b.Created).ThenByDescending(b => b.Path.Length).ThenByDescending(b => b.Path, StringComparer.OrdinalIgnoreCase).ToList();
            for (int i = 0; i < list.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (Read(list[i]) is not { } now)
                    continue; // nao e um save: o cartao ja avisa
                Snapshot? before = null;
                for (int j = i + 1; j < list.Count && before is null; j++)
                    before = Read(list[j]);
                ready(before is null || before.Owner != now.Owner
                    ? new BackupChange(list[i].Path, true, [])
                    : new BackupChange(list[i].Path, false, Merge(SaveTimeline.Diff(before.Data, now.Data).Changes.Select(Loc.T))));
            }
        }
    }

    /// <summary>Junta as frases iguais: seis shinies da mesma especie viram "... ×6".</summary>
    private static IReadOnlyList<string> Merge(IEnumerable<string> changes)
        => [.. changes.GroupBy(c => c).Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key)];

    private static Snapshot? Read(BackupInfo backup)
    {
        try
        {
            var file = new FileInfo(backup.Path);
            return Cache.GetOrAdd((file.FullName, file.Length, file.LastWriteTimeUtc), static key =>
            {
                try { return CoreAdapter.LoadSave(key.Path) is { } sav ? new Snapshot($"{sav.Version}:{sav.OT}:{sav.DisplayTID}", SaveTimeline.Capture(sav, "backup")) : null; }
                catch { return null; }
            });
        }
        catch
        {
            return null; // apagado no meio da leitura
        }
    }
}
