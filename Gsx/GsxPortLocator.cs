using System.IO;
namespace GsxVoice.Gsx;

/// <summary>
/// Ermittelt den Port des Couatl Remote-API-Servers.
///
/// Laut Remote-API-Guide (§4, "Port discovery") darf der Port NICHT fest
/// verdrahtet werden, weil der Nutzer ihn in den GSX-Settings aendern kann.
/// Er steht in:
///
///     %APPDATA%\Virtuali\CouatlAddons.ini
///     [gsx]
///     remote_server_port = 8744
///
/// Faellt auf 8744 zurueck, wenn die Datei oder der Schluessel fehlt.
/// Die Datei wird bei JEDEM Verbindungsversuch neu gelesen, damit eine
/// Portaenderung ohne Neustart des Tools greift.
/// </summary>
public static class GsxPortLocator
{
    public const int DefaultPort = 8744;

    /// <summary>Voller Pfad der CouatlAddons.ini (existiert evtl. nicht).</summary>
    public static string IniPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Virtuali",
        "CouatlAddons.ini");

    /// <summary>
    /// Liest den Port. <paramref name="source"/> beschreibt fuer die Anzeige,
    /// woher der Wert stammt.
    /// </summary>
    public static int GetPort(out string source)
    {
        var path = IniPath;

        try
        {
            if (!File.Exists(path))
            {
                source = "8744 (default -- CouatlAddons.ini not found)";
                return DefaultPort;
            }

            // Minimaler INI-Parser: wir suchen den Schluessel remote_server_port
            // in der Sektion [gsx]. Bewusst tolerant gegenueber Gross-/Klein-
            // schreibung und Leerzeichen.
            var inGsxSection = false;

            foreach (var rawLine in File.ReadLines(path))
            {
                var line = rawLine.Trim();

                if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
                    continue;

                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    var section = line[1..^1].Trim();
                    inGsxSection = section.Equals("gsx", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inGsxSection)
                    continue;

                var eq = line.IndexOf('=');
                if (eq <= 0)
                    continue;

                var key = line[..eq].Trim();
                if (!key.Equals("remote_server_port", StringComparison.OrdinalIgnoreCase))
                    continue;

                var value = line[(eq + 1)..].Trim();

                // Etwaigen Inline-Kommentar abschneiden
                var comment = value.IndexOfAny([';', '#']);
                if (comment >= 0)
                    value = value[..comment].Trim();

                if (int.TryParse(value, out var port) && port is > 0 and <= 65535)
                {
                    source = $"{port} (from CouatlAddons.ini)";
                    return port;
                }

                source = $"8744 (default -- invalid value '{value}' in the INI)";
                return DefaultPort;
            }

            source = "8744 (default -- no custom port set in GSX)";
            return DefaultPort;
        }
        catch (Exception ex)
        {
            source = $"8744 (default -- INI unreadable: {ex.GetType().Name})";
            return DefaultPort;
        }
    }
}
