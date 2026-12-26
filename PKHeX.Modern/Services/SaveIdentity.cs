using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PKHeX.Modern.Services;

/// <summary>
/// Como o app chama um save para o usuario: o nome do arquivo (ou "arquivo.zip › entrada") e, so quando dois saves do
/// mesmo jogo e treinador tem o mesmo nome, o minimo de pastas que os diferencia. Nunca o caminho completo.
/// </summary>
public static class SaveIdentity
{
    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '/', '\\'];

    /// <summary>Caminho → nome curto, sem ambiguidade dentro da lista.</summary>
    public static IReadOnlyDictionary<string, string> Distinguish(IEnumerable<(string Path, string Game, string Trainer)> saves)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var unique = saves.DistinctBy(s => s.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var same in unique.GroupBy(s => (s.Game, s.Trainer, File: ZipSaves.DisplayName(s.Path).ToUpperInvariant())))
        {
            var group = same.ToList();
            if (group.Count == 1)
            {
                result[group[0].Path] = ZipSaves.DisplayName(group[0].Path);
                continue;
            }
            // Sobe uma pasta por vez, so ate os nomes ficarem diferentes
            var folders = group.Select(s => FoldersOf(s.Path)).ToList();
            int depth = 1, deepest = folders.Max(f => f.Length);
            while (depth < deepest && folders.Select(f => Tail(f, depth)).Distinct(StringComparer.OrdinalIgnoreCase).Count() < group.Count)
                depth++;
            for (int i = 0; i < group.Count; i++)
            {
                var name = ZipSaves.DisplayName(group[i].Path);
                var where = Tail(folders[i], depth);
                result[group[i].Path] = where.Length == 0 ? name : $"{name} ({where})";
            }
        }
        return result;
    }

    /// <summary>"…/pasta/arquivo": o bastante para achar o arquivo, sem mostrar o caminho (e o nome do usuario).</summary>
    public static string ShortPath(string path)
    {
        var name = ZipSaves.DisplayName(path);
        var folder = Tail(FoldersOf(path), 1);
        return folder.Length == 0 ? name : $"…/{folder}/{name}";
    }

    /// <summary>Pasta escolhida pelo usuario, com a pasta pessoal trocada por "~".</summary>
    public static string FriendlyFolder(string folder)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length < 4 || !folder.StartsWith(home, StringComparison.OrdinalIgnoreCase))
            return folder;
        var rest = folder[home.Length..];
        return rest.Length == 0 ? "~" : Separators.Contains(rest[0]) ? "~" + rest : folder;
    }

    private static string[] FoldersOf(string path)
        => (Path.GetDirectoryName(ZipSaves.FileOf(path)) ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries);

    private static string Tail(string[] folders, int count) => string.Join("/", folders.Skip(Math.Max(0, folders.Length - count)));
}
