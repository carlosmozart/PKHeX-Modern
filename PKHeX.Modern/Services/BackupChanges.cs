using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace PKHeX.Modern.Services;

public enum BackupChangeState
{
    /// <summary>Nao ha backup anterior deste save para comparar.</summary>
    First,
    /// <summary>Nenhum dos indicadores acompanhados mudou (nao e uma promessa de arquivos iguais byte a byte).</summary>
    Same,
    Changed,
    /// <summary>Este backup nao foi lido por inteiro: <see cref="BackupChange.Changes"/> traz so o que e seguro.</summary>
    Incomplete,
}

/// <summary>O que mudou num backup em relacao ao anterior do mesmo save.</summary>
/// <param name="SkippedUnreadable">O backup logo antes nao pode ser lido: a comparacao foi com um mais antigo.</param>
public sealed record BackupChange(string Path, BackupChangeState State, IReadOnlyList<SaveChange> Changes, bool SkippedUnreadable = false)
{
    public bool IsFirst => State == BackupChangeState.First;
}

/// <summary>
/// Resumo de cada cartao da lista de backups: todas as diferencas dos indicadores desde o backup anterior, para mais e
/// para menos (<see cref="SaveDelta"/>). So compara backups da mesma origem, do mesmo jogo e do mesmo treinador; num .zip
/// com varios saves, cada um e comparado com ele mesmo.
/// </summary>
public static class BackupChanges
{
    private sealed record Snapshot(string Entry, string Owner, SaveSnapshot Data);
    // Ler um backup decifra as caixas inteiras: cada arquivo e lido uma vez por sessao (os backups nao mudam). Uma
    // leitura que falhou nao fica guardada: o arquivo pode so estar em uso.
    private static readonly ConcurrentDictionary<(string Path, long Size, DateTime Write), IReadOnlyList<Snapshot>> Cache = new();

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
                if (Read(list[i]) is not { Count: > 0 } now)
                    continue; // nao e um save: o cartao ja avisa
                var changes = new List<SaveChange>();
                bool found = false, skipped = false;
                foreach (var part in now)
                {
                    if (Previous(list, i, part, token, ref skipped) is not { } before)
                        continue;
                    found = true;
                    changes.AddRange(SaveDelta.Between(before.Data, part.Data).Select(c => now.Count > 1 ? c with { Scope = part.Entry } : c));
                }
                token.ThrowIfCancellationRequested();
                var state = now.Any(p => !p.Data.IsComplete) ? BackupChangeState.Incomplete
                    : !found ? BackupChangeState.First
                    : changes.Count == 0 ? BackupChangeState.Same : BackupChangeState.Changed;
                ready(new BackupChange(list[i].Path, state, changes, skipped && found));
            }
        }
    }

    /// <summary>O backup anterior mais proximo com o mesmo save, jogo e treinador, lido por inteiro.</summary>
    private static Snapshot? Previous(List<BackupInfo> list, int index, Snapshot now, CancellationToken token, ref bool skipped)
    {
        for (int j = index + 1; j < list.Count; j++)
        {
            token.ThrowIfCancellationRequested();
            var parts = Read(list[j]);
            if (parts.FirstOrDefault(p => p.Entry == now.Entry && p.Owner == now.Owner) is { } same)
            {
                if (same.Data.IsComplete)
                    return same;
                skipped = true;
            }
            else if (parts.Count == 0)
            {
                skipped = true;
            }
        }
        return null;
    }

    private static IReadOnlyList<Snapshot> Read(BackupInfo backup)
    {
        try
        {
            var file = new FileInfo(backup.Path);
            var key = (file.FullName, file.Length, file.LastWriteTimeUtc);
            if (Cache.TryGetValue(key, out var known))
                return known;
            IReadOnlyList<Snapshot> list = [.. ZipSaves.ReadFile(backup.Path).Select(e
                => new Snapshot(e.Entry, $"{e.Sav.Version}:{e.Sav.OT}:{e.Sav.TID16}:{e.Sav.SID16}", SaveTimeline.Capture(e.Sav, "backup")))];
            if (list.Count > 0 && list.All(s => s.Data.IsComplete))
                Cache[key] = list;
            return list;
        }
        catch (Exception ex)
        {
            CrashLog.Stage("ler backup", ex); // apagado no meio da leitura, ou em uso
            return [];
        }
    }
}
