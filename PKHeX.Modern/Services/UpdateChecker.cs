using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PKHeX.Modern.Services;

/// <summary>Uma release publicada no GitHub.</summary>
/// <param name="AssetUrl">Link do zip do exe (para a atualizacao automatica); null se a release nao tiver.</param>
/// <param name="AssetDigest">Hash do zip informado pelo GitHub ("sha256:..."), quando houver.</param>
public sealed record ReleaseInfo(Version Version, string Tag, string Name, string Url, DateTimeOffset? Published,
    string? AssetUrl = null, string? AssetDigest = null, string? Notes = null);

/// <summary>
/// Versao do app e verificacao de releases novas no GitHub (tags <c>modern-v*</c> do fork).
/// So le a lista publica de releases; nada e baixado nem enviado.
/// </summary>
public static class UpdateChecker
{
    public const string Repo = "carlosmozart/PKHeX-Modern";
    /// <summary>Nome antigo (ate 05/10/2026). O GitHub redireciona; links de download com esse nome continuam aceitos.</summary>
    public const string OldRepo = "carlosmozart/PKHeX";
    public const string RepoUrl = "https://github.com/" + Repo + "/tree/modern-ui/PKHeX.Modern";
    public const string ReleasesUrl = "https://github.com/" + Repo + "/releases";
    /// <summary>Escolha do modelo de issue (erro ou correcao de traducao), em .github/ISSUE_TEMPLATE.</summary>
    public const string IssuesUrl = "https://github.com/" + Repo + "/issues/new/choose";
    public const string DiscussionsUrl = "https://github.com/" + Repo + "/discussions";
    /// <summary>Categoria de ideias das Discussions.</summary>
    public const string IdeasUrl = DiscussionsUrl + "/categories/ideas";
    /// <summary>Perfil do autor no Buy Me a Coffee (apoio opcional; o app continua gratuito).</summary>
    public const string CoffeeUrl = "https://buymeacoffee.com/carlosmozart";
    private const string TagPrefix = "modern-v";

    /// <summary>Versao deste executavel (do &lt;Version&gt; do csproj).</summary>
    public static Version Current { get; } = Normalize(typeof(UpdateChecker).Assembly.GetName().Version ?? new Version(0, 0, 0));

    public static string CurrentText => Format(Current);

    public static string Format(Version v) => $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>Marcador de cada idioma nas notas da release; o portugues vem antes do primeiro marcador.</summary>
    private static readonly Regex NotesAnchor = new("""<a id="(\w+)"></a>""", RegexOptions.Compiled);
    private static readonly string[] InstallHeadings = ["## Como instalar", "## How to install", "## Cómo instalar", "## 如何安装"];

    /// <summary>
    /// Linhas das novidades de uma release no idioma pedido, sem a parte de instalacao. Uma release sem esse idioma
    /// (as anteriores a 0.5.4 so tem portugues e ingles) cai no ingles e, sem marcadores, mostra o texto inteiro.
    /// </summary>
    public static IReadOnlyList<string> NotesFor(string? notes, string language)
    {
        if (string.IsNullOrWhiteSpace(notes))
            return [];
        var sections = new Dictionary<string, string>();
        var parts = NotesAnchor.Split(notes.Replace("\r", ""));
        sections[Loc.Portuguese] = parts[0];
        for (int i = 1; i + 1 < parts.Length; i += 2)
            sections[parts[i]] = parts[i + 1];
        var anchor = language switch { Loc.Portuguese => Loc.Portuguese, Loc.Spanish => "espanol", Loc.ChineseSimplified => "chinese", _ => "english" };
        var section = sections.GetValueOrDefault(anchor) ?? sections.GetValueOrDefault("english") ?? parts[0];
        var lines = section.Split('\n').Select(line => line.Trim()).TakeWhile(line => !InstallHeadings.Contains(line));
        return [.. lines.Where(line => line.Length > 0 && line != "---" && !IsLanguageLine(line) && !line.StartsWith("**Full Changelog**", StringComparison.Ordinal))
            .Select(line => line.TrimStart('#').Trim().Replace("**", ""))];
    }

    /// <summary>Linha que so aponta o idioma, comecando pela bandeira ("🇺🇸 **English**").</summary>
    private static bool IsLanguageLine(string line) => Rune.TryGetRuneAt(line, 0, out var rune) && rune.Value is >= 0x1F1E6 and <= 0x1F1FF;

    /// <summary>Release mais recente do PKHeX Modern (ignora rascunhos e pre-releases). Null se nao houver.</summary>
    public static async Task<ReleaseInfo?> GetLatestAsync(CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"PKHeX.Modern/{CurrentText}");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        var json = await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases?per_page=30", ct).ConfigureAwait(false);
        return ParseLatest(json);
    }

    /// <summary>Escolhe a maior versao <c>modern-vX.Y.Z</c> da resposta da API de releases.</summary>
    public static ReleaseInfo? ParseLatest(string json) => ParseLatest(json, AutoUpdater.AssetName);

    /// <summary>Escolhe o asset indicado; separado para testar todas as plataformas sem rede.</summary>
    public static ReleaseInfo? ParseLatest(string json, string? assetName)
    {
        using var doc = JsonDocument.Parse(json);
        // A release mais nova pode ainda nao ter o pacote desta plataforma (o APK assinado sobe minutos depois da tag):
        // entao vale a mais nova que tem o pacote, e so sem nenhuma usa a mais nova (aviso com link).
        ReleaseInfo? best = null, bestWithAsset = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var d) && d.GetBoolean())
                continue;
            if (r.TryGetProperty("prerelease", out var p) && p.GetBoolean())
                continue;
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            if (!tag.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase) || !Version.TryParse(tag[TagPrefix.Length..], out var v))
                continue;
            v = Normalize(v);
            DateTimeOffset? published = r.TryGetProperty("published_at", out var pa) && pa.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(pa.GetString(), out var dt) ? dt : null;
            string? assetUrl = null, assetDigest = null;
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    if (assetName is null || a.GetProperty("name").GetString() != assetName)
                        continue;
                    assetUrl = a.GetProperty("browser_download_url").GetString();
                    assetDigest = a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String ? dg.GetString() : null;
                }
            }
            var info = new ReleaseInfo(v, tag, r.GetProperty("name").GetString() ?? tag, r.GetProperty("html_url").GetString() ?? ReleasesUrl, published,
                assetUrl, assetDigest, r.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString() : null);
            if (best is null || v > best.Version)
                best = info;
            if (assetUrl is not null && (bestWithAsset is null || v > bestWithAsset.Version))
                bestWithAsset = info;
        }
        return bestWithAsset ?? best;
    }
}

/// <summary>Abre links no navegador padrao.</summary>
public static class Links
{
    public const string AllGenWiki = "https://allgenwiki.com/";

    /// <summary>
    /// Abre o link pelo sistema quando nao ha Process.Start (Android: Launcher do Avalonia). O resultado chega depois:
    /// false = nenhum app aceitou o link.
    /// </summary>
    public static Func<string, Task<bool>>? Opener { get; set; }

    /// <summary>Pede ao sistema para abrir o link. Nao diz se a pagina carregou, so se algum app aceitou.</summary>
    public static async Task<bool> OpenAsync(string url)
    {
        try
        {
            if (Opener is { } open)
                return await open(url);
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Stage("abrir link", ex);
            return false;
        }
    }
}
