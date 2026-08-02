using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace GsxVoice.Update;

/// <summary>Eine gefundene neuere Version samt Fundstelle.</summary>
public sealed class UpdateInfo
{
    public required string Version { get; init; }
    public required string DownloadUrl { get; init; }
    public required string ReleaseUrl { get; init; }
}

/// <summary>
/// Schaut auf GitHub nach, ob es eine neuere Version von AeroVoice gibt.
///
/// Bewusst nur die GitHub-Releases-API (kein eigener Server, kein Konto,
/// kein Schluessel) -- ein "GET" auf eine oeffentliche Adresse, die auch im
/// Browser aufrufbar ist. Schlaegt der Aufruf fehl (kein Internet, GitHub
/// nicht erreichbar), gilt das als "keine neue Version" -- ein Update ist
/// nie Voraussetzung fuers Arbeiten.
///
/// Heruntergeladen wird bei Fund automatisch im Hintergrund. Installiert wird
/// aber erst, wenn die Person das ausdruecklich bestaetigt: AeroVoice laeuft
/// womoeglich mitten in einem Flug, und sich selbst ungefragt zu beenden waere
/// keine Ueberraschung, die man an dieser Stelle will.
/// </summary>
public static class UpdateChecker
{
    private const string Owner = "MANFahrer-GF";
    private const string Repo = "AeroVoice";

    private static readonly string ApiUrl = $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";
    public static readonly string ReleasesPageUrl = $"https://github.com/{Owner}/{Repo}/releases";

    /// <summary>Prueft einmal nach. Liefert null, wenn nichts Neueres da ist oder die Pruefung scheitert.</summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("AeroVoice-UpdateCheck");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            var json = await http.GetStringAsync(ApiUrl);
            var node = JsonNode.Parse(json);

            var tag = node?["tag_name"]?.ToString() ?? "";
            var latest = ParseVersion(tag);
            if (latest is null) return null;

            var current = ParseVersion(AppInfo.Version);
            if (current is not null && latest <= current) return null;

            // Das Setup ist immer die einzige .exe im Release -- keine feste
            // Namensannahme, damit ein Versionswechsel im Dateinamen (z. B.
            // "AeroVoiceSetup_1.1.exe") nichts kaputt macht.
            var asset = node?["assets"]?.AsArray()
                .FirstOrDefault(a => (a?["name"]?.ToString() ?? "")
                    .EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

            var url = asset?["browser_download_url"]?.ToString();
            if (string.IsNullOrEmpty(url)) return null;

            return new UpdateInfo
            {
                Version = $"{latest.Major}.{latest.Minor}" + (latest.Build > 0 ? $".{latest.Build}" : ""),
                DownloadUrl = url,
                ReleaseUrl = node?["html_url"]?.ToString() ?? ReleasesPageUrl
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Version? ParseVersion(string text)
    {
        var cleaned = text.Trim().TrimStart('v', 'V');
        return System.Version.TryParse(cleaned, out var v) ? v : null;
    }

    /// <summary>
    /// Laedt das gefundene Setup in einen Temp-Ordner. Wie beim Modell-Download:
    /// erst in eine Zwischendatei, dann umbenennen -- damit bei Abbruch kein
    /// halbes Setup als "fertig" durchgeht.
    /// </summary>
    public static async Task<string?> DownloadAsync(UpdateInfo info)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("AeroVoice-UpdateCheck");

            var target = Path.Combine(Path.GetTempPath(), $"AeroVoiceSetup_{info.Version}.exe");
            var temporary = target + ".teil";

            using (var response = await http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();

                await using var source = await response.Content.ReadAsStreamAsync();
                await using var file = File.Create(temporary);
                await source.CopyToAsync(file);
            }

            File.Move(temporary, target, overwrite: true);
            return target;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
