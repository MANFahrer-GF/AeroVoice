using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;

namespace GsxVoice.Setup;

/// <summary>
/// Eine waehlbare Groesse des Whisper-Spracherkennungsmodells.
///
/// Der Dateiname entspricht bewusst genau dem offiziellen ggml-Namen: eine
/// bereits vorhandene "ggml-base.en.bin" aus einer aelteren AeroVoice-Version
/// wird so ohne erneuten Download automatisch als "base" erkannt.
///
/// Keine Anzeigebeschriftung hier -- die braucht beide Sprachen und steht
/// deshalb in <see cref="GsxVoice.Ui.Texts"/> ("modelSizeTiny" usw.), wie
/// jeder andere UI-Text auch.
/// </summary>
public sealed record WhisperModel(string Key, string Url, string FileName, long MinBytes);

/// <summary>
/// Laedt Stimme und Spracherkennung einmalig herunter.
///
/// Frueher waren das zwei Batchdateien, die man von Hand starten musste -- und
/// prompt uebersehen wurden, worauf das Programm scheinbar grundlos schwieg.
/// Jetzt macht es das Programm selbst, mit Fortschrittsanzeige und Pruefung
/// der Dateigroesse. Danach laeuft alles ohne Internet.
///
/// Beides ist kostenlos und laeuft auf diesem Rechner: Piper fuer die Stimme,
/// Whisper fuer das Zuhoeren. Kein Konto, kein Schluessel.
/// </summary>
public static class ModelInstaller
{
    private const string PiperRelease =
        "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip";

    private const string VoiceModel =
        "https://huggingface.co/rhasspy/piper-voices/resolve/main/en/en_US/lessac/medium/en_US-lessac-medium.onnx";

    /// <summary>
    /// Die waehlbaren Groessen des Spracherkennungsmodells -- ein Kompromiss
    /// zwischen Erkennungsguete und Downloadgroesse (und damit Speicherplatz),
    /// den die Person selbst entscheiden soll, nicht das Programm.
    /// "base" ist seit jeher die Vorgabe.
    /// </summary>
    public static readonly WhisperModel[] WhisperModels =
    [
        new("tiny",
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-tiny.en.bin",
            "ggml-tiny.en.bin", 30_000_000),

        new("base",
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.en.bin",
            "ggml-base.en.bin", 50_000_000),

        new("small",
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.en.bin",
            "ggml-small.en.bin", 300_000_000),
    ];

    /// <summary>Die Modellbeschreibung zu einem Schluessel. Unbekannt/leer faellt auf "base" zurueck.</summary>
    public static WhisperModel ModelFor(string key) =>
        WhisperModels.FirstOrDefault(m => m.Key == key) ?? WhisperModels[1];

    private static string BaseDirectory =>
        Path.GetDirectoryName(Environment.ProcessPath) ?? Directory.GetCurrentDirectory();

    private static string PiperFolder => Path.Combine(BaseDirectory, "piper");
    private static string WhisperFolder => Path.Combine(BaseDirectory, "whisper");

    // Dieselbe Schwelle wie unten beim Download (siehe DownloadAsync-Aufruf).
    // Muss uebereinstimmen: sonst haelt eine Datei, die "vorhanden genug zum
    // Ueberspringen" ist, aber unter der "installiert"-Schwelle liegt, den
    // Download-Knopf fuer immer in einem Zustand fest, der sich nicht behebt.
    private const long MinVoiceModelBytes = 10_000_000;

    /// <summary>Ist die Stimme vollstaendig vorhanden?</summary>
    public static bool HasVoice =>
        Directory.Exists(PiperFolder) &&
        Directory.EnumerateFiles(PiperFolder, "piper.exe", SearchOption.AllDirectories).Any() &&
        Directory.EnumerateFiles(PiperFolder, "*.onnx", SearchOption.AllDirectories)
            .Any(f => new FileInfo(f).Length > MinVoiceModelBytes);

    /// <summary>Ist genau die gewaehlte Groesse des Spracherkennungsmodells vorhanden?</summary>
    public static bool HasSpeech(string whisperModelKey)
    {
        var model = ModelFor(whisperModelKey);
        var path = Path.Combine(WhisperFolder, model.FileName);

        return File.Exists(path) && new FileInfo(path).Length > model.MinBytes;
    }

    /// <summary>
    /// Wie viele Bytes belegen heruntergeladene Spracherkennungsmodelle, die
    /// NICHT in <paramref name="keepFileNames"/> stehen?
    ///
    /// Absichtlich eine Liste von Dateinamen statt nur des einen ausgewaehlten
    /// Schluessels: wer die Groesse in den Einstellungen wechselt, bevor die
    /// neue heruntergeladen ist, hoert noch mit der alten zu -- genau die darf
    /// dann nicht als "ungenutzt" durchgehen, nur weil sie nicht mehr die
    /// gewaehlte ist.
    /// </summary>
    public static long UnusedSpeechModelsBytes(IEnumerable<string> keepFileNames)
    {
        if (!Directory.Exists(WhisperFolder)) return 0;

        var keep = new HashSet<string>(keepFileNames, StringComparer.OrdinalIgnoreCase);

        return Directory.EnumerateFiles(WhisperFolder, "*.bin", SearchOption.AllDirectories)
            .Where(f => !keep.Contains(Path.GetFileName(f)))
            .Sum(f => new FileInfo(f).Length);
    }

    /// <summary>Loescht alle heruntergeladenen Spracherkennungsmodelle ausser den geschuetzten.</summary>
    public static void DeleteUnusedSpeechModels(IEnumerable<string> keepFileNames)
    {
        if (!Directory.Exists(WhisperFolder)) return;

        var keep = new HashSet<string>(keepFileNames, StringComparer.OrdinalIgnoreCase);

        foreach (var file in Directory.EnumerateFiles(WhisperFolder, "*.bin", SearchOption.AllDirectories))
        {
            if (keep.Contains(Path.GetFileName(file))) continue;

            try { File.Delete(file); } catch (Exception) { /* egal -- naechster Versuch spaeter */ }
        }
    }

    /// <summary>Laedt, was fehlt. Meldet Fortschritt in Prozent je Schritt.</summary>
    public static async Task<bool> InstallAsync(string whisperModelKey,
                                                IProgress<(string What, double Percent)> progress)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };

            if (!HasVoice)
            {
                Directory.CreateDirectory(PiperFolder);

                var archive = Path.Combine(Path.GetTempPath(), "piper_windows_amd64.zip");

                await DownloadAsync(http, PiperRelease, archive, "Piper", progress, minSize: 1_000_000);

                progress.Report(("Piper: unpacking", 100));
                ZipFile.ExtractToDirectory(archive, PiperFolder, overwriteFiles: true);

                try { File.Delete(archive); } catch (Exception) { /* egal */ }

                await DownloadAsync(http, VoiceModel,
                    Path.Combine(PiperFolder, "en_US-lessac-medium.onnx"), "Voice", progress,
                    minSize: MinVoiceModelBytes);

                await DownloadAsync(http, VoiceModel + ".json",
                    Path.Combine(PiperFolder, "en_US-lessac-medium.onnx.json"), "Voice", progress,
                    minSize: 10);
            }

            if (!HasSpeech(whisperModelKey))
            {
                Directory.CreateDirectory(WhisperFolder);

                var model = ModelFor(whisperModelKey);

                await DownloadAsync(http, model.Url,
                    Path.Combine(WhisperFolder, model.FileName), "Whisper", progress,
                    minSize: model.MinBytes);
            }

            return HasVoice && HasSpeech(whisperModelKey);
        }
        catch (Exception ex)
        {
            progress.Report(($"Failed: {ex.Message}", 0));
            return false;
        }
    }

    /// <summary>
    /// Laedt eine Datei und meldet den Fortschritt.
    ///
    /// Geschrieben wird zuerst in eine Zwischendatei und erst am Ende
    /// umbenannt. Bricht die Leitung ab, bleibt so kein halbes Modell liegen,
    /// das beim naechsten Start als "vorhanden" durchgeht und dann beim Laden
    /// scheitert.
    /// </summary>
    private static async Task DownloadAsync(HttpClient http, string url, string target,
                                            string what,
                                            IProgress<(string, double)> progress,
                                            long minSize)
    {
        if (File.Exists(target) && new FileInfo(target).Length > minSize) return;

        var temporary = target + ".teil";

        using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength ?? 0;

            await using var source = await response.Content.ReadAsStreamAsync();
            await using var file = File.Create(temporary);

            var buffer = new byte[81920];
            long written = 0;
            int read;

            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read));
                written += read;

                if (total > 0)
                    progress.Report(($"{what}: {written / 1_000_000} / {total / 1_000_000} MB",
                                     written * 100.0 / total));
            }
        }

        File.Move(temporary, target, overwrite: true);
    }
}
