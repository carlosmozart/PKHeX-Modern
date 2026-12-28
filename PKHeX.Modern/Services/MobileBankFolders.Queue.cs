using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace PKHeX.Modern.Services;

/// <summary>Como terminou a espera pelas pastas externas do Bank.</summary>
public enum BankFlush
{
    /// <summary>Tudo o que o Bank gravou está na pasta.</summary>
    Done,
    /// <summary>A pasta recusou; as mudanças continuam na cópia do app.</summary>
    Failed,
    /// <summary>O provedor não respondeu a tempo; idem.</summary>
    TimedOut,
}

// Fila das mudanças do Bank a caminho da pasta: junta as próximas umas das outras, sabe o que está em andamento e deixa
// quem vai fechar o app esperar por ela.
public sealed partial class MobileBankFolders
{
    /// <summary>Espera depois da última mudança, para um lote virar uma sincronização só.</summary>
    public TimeSpan PushDelay { get; set; } = TimeSpan.FromMilliseconds(500);
    /// <summary>Quanto uma sincronização espera a anterior antes de desistir.</summary>
    public TimeSpan BusyTimeout { get; set; } = TimeSpan.FromSeconds(60);
    /// <summary>Seletor de arquivos da tela atual (lança se a tela ainda não existe).</summary>
    public Func<IStorageProvider>? Provider { get; set; }

    private readonly HashSet<string> _queued = new(StringComparer.Ordinal);
    private Task<bool> _pushing = Task.FromResult(true);
    private DispatcherTimer? _pushTimer;

    /// <summary>O Bank mudou a cópia: ela vai para a pasta daqui a pouco. Vale já para o <see cref="FlushAsync"/>, de qualquer thread.</summary>
    public void QueuePush(string path)
    {
        lock (_queued) _queued.Add(path);
        Dispatcher.UIThread.Post(() =>
        {
            if (_pushTimer is null)
            {
                _pushTimer = new DispatcherTimer();
                _pushTimer.Tick += (_, _) => { _pushTimer.Stop(); _ = PushQueuedAsync(); };
            }
            _pushTimer.Interval = PushDelay;
            _pushTimer.Stop();
            _pushTimer.Start();
        });
    }

    private Task<bool> PushQueuedAsync() => _pushing.IsCompleted ? _pushing = PushLoopAsync() : _pushing;

    /// <summary>Leva tudo o que está na fila, inclusive o que entrar nela enquanto isso. O que falhar volta para a fila.</summary>
    private async Task<bool> PushLoopAsync()
    {
        var failed = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            string[] due;
            lock (_queued)
            {
                due = [.. _queued.Except(failed)];
                _queued.ExceptWith(due);
            }
            if (due.Length == 0)
                break;
            foreach (var path in due)
            {
                bool ok = false;
                try { ok = Provider is { } provider && await PushAsync(path, provider()); }
                catch (Exception ex) { CrashLog.Write(ex); }
                if (!ok) failed.Add(path);
            }
        }
        lock (_queued) _queued.UnionWith(failed);
        return failed.Count == 0;
    }

    /// <summary>
    /// Antes de fechar o app: leva já o que está na fila e espera as sincronizações em andamento, no máximo por
    /// <paramref name="timeout"/>. Sem sucesso, nada se perde: a cópia do app vai para a pasta na próxima abertura.
    /// </summary>
    public async Task<BankFlush> FlushAsync(TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        TimeSpan Left() => timeout > clock.Elapsed ? timeout - clock.Elapsed : TimeSpan.Zero;
        _pushTimer?.Stop();
        while (true)
        {
            // Uma sincronização fora da fila (ao abrir o app ou ao escolher a pasta) também pode estar gravando, e deixar algo
            // para trás ao terminar. Só vale o que se vê com a vez na mão; ela é solta antes de levar qualquer coisa.
            if (!await _lock.WaitAsync(Left()))
                return BankFlush.TimedOut;
            bool idle;
            try
            {
                var behind = _folders.Values.Where(IsBehind).Select(LocalPath).ToArray();
                lock (_queued)
                {
                    _queued.UnionWith(behind);
                    idle = _queued.Count == 0;
                }
            }
            finally { _lock.Release(); }
            if (idle && _pushing.IsCompleted)
                return BankFlush.Done;
            var push = PushQueuedAsync();
            if (await Task.WhenAny(push, Task.Delay(Left())) != push)
                return BankFlush.TimedOut;
            if (!await push)
                return BankFlush.Failed;
            if (Left() == TimeSpan.Zero)
                return BankFlush.TimedOut;
        }
    }

    /// <summary>Há algo do app que a pasta pode não ter: um reparo, ou uma cópia diferente da última sincronização.</summary>
    private bool IsBehind(Folder folder)
    {
        if (folder.NeedsRepair)
            return true;
        try
        {
            var local = LocalPath(folder);
            var files = LocalFiles(local);
            return files.Any(f => folder.Files.GetValueOrDefault(f.Key) != Hash(File.ReadAllBytes(f.Value.FullName)))
                || File.Exists(MirrorMark(local)) && folder.Files.Keys.Any(n => !files.ContainsKey(n));
        }
        catch (Exception ex) { CrashLog.Write(ex); return true; } // sem conseguir comparar, nao da para dizer que chegou
    }
}
