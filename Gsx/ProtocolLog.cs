using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

namespace GsxVoice.Gsx;

/// <summary>
/// Schreibt jeden Frame, der zwischen Tool und GSX hin- und hergeht, in eine
/// Textdatei neben der .exe.
///
/// Der Sinn: wenn sich GSX merkwuerdig verhaelt -- ein Menue geht nicht mehr zu,
/// eine Anzeige flattert -- braucht man Belege statt Vermutungen. Die Datei
/// zeigt genau, was GSX wann geschickt hat.
///
/// Grosse Werte werden gekuerzt, sonst waere die Datei nach einer Minute
/// unbrauchbar (GSX schickt Icons als Base64 mit).
/// </summary>
public sealed class ProtocolLog : IDisposable
{
    private const int MaxValueLength = 300;
    private const long MaxFileSize = 8L * 1024 * 1024;

    private readonly StreamWriter? _writer;
    private readonly object _lock = new();
    private long _written;

    public string? Path { get; }

    public ProtocolLog()
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(Environment.ProcessPath)
                            ?? Directory.GetCurrentDirectory();

            Path = System.IO.Path.Combine(directory, "gsx_protokoll.log");

            _writer = new StreamWriter(Path, append: false) { AutoFlush = true };
            _writer.WriteLine($"# GSX Verbindungstest -- Protokoll vom {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            _writer.WriteLine("# '<' = von GSX empfangen, '>' = an GSX gesendet");
            _writer.WriteLine();
        }
        catch (Exception)
        {
            // Kein Schreibrecht (z.B. .exe in Programme)? Dann eben ohne Protokoll.
            _writer = null;
            Path = null;
        }
    }

    /// <summary>Haelt einen Frame fest -- gekuerzt auf das, was man lesen kann.</summary>
    public void Write(char direction, string json)
    {
        if (_writer is null || _written > MaxFileSize) return;

        var line = $"{DateTime.Now:HH:mm:ss.fff} {direction} {Summarize(json)}";

        lock (_lock)
        {
            if (_written > MaxFileSize) return;

            _writer.WriteLine(line);
            _written += line.Length + 2;

            if (_written > MaxFileSize)
                _writer.WriteLine("# ... Datei voll, Aufzeichnung beendet.");
        }
    }

    /// <summary>Notiert ein Ereignis aus dem Tool selbst (Tastendruck o.ae.).</summary>
    public void Note(string text)
    {
        if (_writer is null) return;

        lock (_lock)
            _writer.WriteLine($"{DateTime.Now:HH:mm:ss.fff} # {text}");
    }

    /// <summary>
    /// Macht aus einem Frame eine lesbare Zeile: Typ, Pfad und ein gekuerzter
    /// Wert. Base64-Icons und aehnliches fliegen dabei raus.
    /// </summary>
    private static string Summarize(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            var type = Text(root, "type");
            var parts = new List<string> { type };

            if (root.TryGetProperty("path", out var path))
                parts.Add(path.ToString());

            if (root.TryGetProperty("verb", out var verb))
                parts.Add(verb.ToString());

            if (root.TryGetProperty("topic", out var topic))
                parts.Add($"topic={topic}");

            if (root.TryGetProperty("gsxRunning", out var running))
                parts.Add($"gsxRunning={running}");

            if (root.TryGetProperty("id", out var id))
                parts.Add($"id={id}");

            if (root.TryGetProperty("ok", out var ok))
                parts.Add($"ok={ok}");

            // Den eigentlichen Inhalt dranhaengen, gekuerzt.
            // Bei den Services ist die Rohform viel zu lang und wird
            // abgeschnitten -- gerade dort will man aber sehen, welcher Dienst
            // wann losgelaufen ist. Deshalb eine kurze Zustandsliste statt des
            // vollstaendigen Arrays.
            if (type == "patch" && Text(root, "path") == "/services" &&
                root.TryGetProperty("value", out var services) &&
                services.ValueKind == JsonValueKind.Array)
            {
                var states = services.EnumerateArray()
                    .Select(s => $"{Text(s, "id")}={Text(s, "state")}");

                parts.Add(string.Join(" ", states));
                return string.Join("  ", parts.Where(p => p.Length > 0));
            }

            var payload = type switch
            {
                "patch" => Raw(root, "value"),
                "command" => Raw(root, "args"),
                "snapshot" => "(voller Zustand)",
                _ => Raw(root, "error")
            };

            if (payload.Length > 0)
                parts.Add(Shorten(payload));

            return string.Join("  ", parts.Where(p => p.Length > 0));
        }
        catch (JsonException)
        {
            return Shorten(json);
        }
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.ToString() : "";

    private static string Raw(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.GetRawText() : "";

    private static string Shorten(string text)
    {
        // Base64-Bilder ersetzen -- die machen jede Zeile unlesbar.
        var cleaned = System.Text.RegularExpressions.Regex.Replace(
            text, @"""data:[^""]{40,}""", "\"<bild>\"");

        cleaned = cleaned.ReplaceLineEndings(" ");

        return cleaned.Length > MaxValueLength
            ? cleaned[..MaxValueLength] + " ..."
            : cleaned;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.WriteLine("# Ende.");
            _writer?.Dispose();
        }
    }
}
