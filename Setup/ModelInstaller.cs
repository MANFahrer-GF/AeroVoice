using System.IO;
using System.IO.Compression;
using System.Net.Http;

namespace GsxVoice.Setup;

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

    private const string SpeechModel =
        "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.en.bin";

    private static string BaseDirectory =>
        Path.GetDirectoryName(Environment.ProcessPath) ?? Directory.GetCurrentDirectory();

    private static string PiperFolder => Path.Combine(BaseDirectory, "piper");
    private static string WhisperFolder => Path.Combine(BaseDirectory, "whisper");

    // Dieselben Schwellen wie unten bei den Downloads (siehe DownloadAsync-Aufrufe).
    // Muessen uebereinstimmen: sonst haelt eine Datei, die "vorhanden genug zum
    // Ueberspringen" ist, aber unter der "installiert"-Schwelle liegt, den
    // Download-Knopf fuer immer in einem Zustand fest, der sich nicht behebt.
    private const long MinVoiceModelBytes = 10_000_000;
    private const long MinSpeechModelBytes = 50_000_000;

    /// <summary>Ist die Stimme vollstaendig vorhanden?</summary>
    public static bool HasVoice =>
        Directory.Exists(PiperFolder) &&
        Directory.EnumerateFiles(PiperFolder, "piper.exe", SearchOption.AllDirectories).Any() &&
        Directory.EnumerateFiles(PiperFolder, "*.onnx", SearchOption.AllDirectories)
            .Any(f => new FileInfo(f).Length > MinVoiceModelBytes);

    /// <summary>Ist das Spracherkennungsmodell da?</summary>
    public static bool HasSpeech =>
        Directory.Exists(WhisperFolder) &&
        Directory.EnumerateFiles(WhisperFolder, "*.bin", SearchOption.AllDirectories)
            .Any(f => new FileInfo(f).Length > MinSpeechModelBytes);

    /// <summary>Laedt, was fehlt. Meldet Fortschritt in Prozent je Schritt.</summary>
    public static async Task<bool> InstallAsync(IProgress<(string What, double Percent)> progress)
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

            if (!HasSpeech)
            {
                Directory.CreateDirectory(WhisperFolder);

                await DownloadAsync(http, SpeechModel,
                    Path.Combine(WhisperFolder, "ggml-base.en.bin"), "Whisper", progress,
                    minSize: MinSpeechModelBytes);
            }

            return HasVoice && HasSpeech;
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
