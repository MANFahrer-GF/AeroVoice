using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Whisper.net;

namespace GsxVoice.Voice;

/// <summary>
/// Spracherkennung mit Whisper -- einem KI-Modell, das frei gesprochene
/// Sprache in Text verwandelt.
///
/// Warum der Wechsel: die Windows-Erkennung arbeitet gegen eine feste Liste
/// erlaubter Woerter. Auf diesem System traf sie zuverlaessig nur Zahlwoerter
/// und lehnte alles andere ab. Alles ueber Nummern zu bedienen waere aber
/// keine Sprachsteuerung -- zum Ramp Agent sagt man "request refueling",
/// nicht "eins".
///
/// Whisper kennt keine Liste. Es schreibt auf, was gesagt wurde, und wir
/// vergleichen den Text anschliessend mit den Menueeintraegen. Damit versteht
/// es auch Eintraege, die es zur Bauzeit noch gar nicht gab: selbstvergebene
/// Routennamen, Abfertiger, flughafenspezifische Beschriftungen.
///
/// Laeuft vollstaendig auf diesem Rechner. Kein Konto, kein Schluessel, keine
/// Internetverbindung im Betrieb.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WhisperEngine : IDisposable
{
    private WhisperFactory? _factory;
    private WhisperProcessor? _processor;

    private readonly Action<string> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string ModelName { get; private set; } = "";
    public bool IsReady => _processor is not null;

    /// <summary>
    /// Der Fach-Wortschatz, mit dem Whisper eingestimmt wird. Enthaelt genau
    /// die Kommandos und Richtungen, die beim GSX-Betrieb gesprochen werden --
    /// vor allem die, die das kleine Modell sonst verhoert.
    /// </summary>
    private const string Vocabulary =
        "GSX ground services. " +
        "Request refueling. Request boarding. Request deboarding. Request catering. " +
        "Request pushback. Request jetway. Request stairs. Request ground power. " +
        "Request de-icing. Request water service. Request lavatory service. " +
        "Request cabin cleaning. " +
        "Pushback directions: nose left, nose right, tail left, tail right, " +
        "southeast on apron, southwest on apron, straight pushback. " +
        "Yes. No. Gate, stand, ramp numbers.";

    public WhisperEngine(Action<string> log) => _log = log;

    /// <summary>Sucht das Modell neben der .exe und laedt es.</summary>
    public bool Load()
    {
        try
        {
            var baseDirectory = Path.GetDirectoryName(Environment.ProcessPath)
                                ?? Directory.GetCurrentDirectory();

            var folder = Path.Combine(baseDirectory, "whisper");

            if (!Directory.Exists(folder))
            {
                _log("Whisper model not installed -- download it once under Settings.");
                return false;
            }

            var model = Directory.EnumerateFiles(folder, "*.bin", SearchOption.AllDirectories)
                .OrderByDescending(f => new FileInfo(f).Length)
                .FirstOrDefault();

            if (model is null)
            {
                _log("Whisper folder found but no model inside.");
                return false;
            }

            ModelName = Path.GetFileNameWithoutExtension(model);

            if (!CheckNative(baseDirectory)) return false;

            _factory = WhisperFactory.FromPath(model);

            _processor = _factory.CreateBuilder()
                .WithLanguage("en")
                .WithThreads(Math.Max(2, Environment.ProcessorCount / 2))
                // Der Fach-Wortschatz als Vorgabe. Whisper darf zwar frei
                // schreiben, wird durch diesen "Prompt" aber auf die Begriffe
                // eingestimmt, die im Cockpit wirklich fallen. Das kleine
                // base.en-Modell traf "refueling", "de-icing" oder "pushback"
                // sonst oft daneben ("we're feeling", "the icing"); mit der
                // Vorgabe sitzt es. Der Text ist bewusst ein natuerlicher Satz
                // -- so wirkt er am staerksten.
                .WithPrompt(Vocabulary)
                // Ohne diese Bremse erfindet Whisper bei Stille gern ganze
                // Saetze ("Thank you for watching") -- ein bekannter Effekt.
                .WithNoSpeechThreshold(0.6f)
                .Build();

            _log($"Whisper ready. Model: {ModelName}");
            return true;
        }
        catch (Exception ex)
        {
            _log($"Whisper could not be loaded: {ex.Message}");
            _processor = null;
            return false;
        }
    }

    /// <summary>
    /// Prueft, ob die native Whisper-Bibliothek dort liegt, wo Whisper.net sie
    /// sucht -- und sagt sonst genau, was fehlt.
    ///
    /// Der Suchweg steht im Quelltext von Whisper.net (NativeLibraryLoader):
    /// zu jedem Suchordner wird IMMER "runtimes\<plattform>-<architektur>"
    /// angehaengt. Dateien direkt neben der .exe werden also nie gefunden --
    /// was mich einige Fehlversuche gekostet hat. Auch die Eigenschaft
    /// RuntimeOptions.LibraryPath hilft nicht weiter, denn davon wird nur der
    /// ELTERNORDNER benutzt, und darunter wird wieder "runtimes\..." erwartet.
    ///
    /// Richtig ist also genau eine Ablage:
    ///     GsxConnectionTest.exe
    ///     runtimes\win-x64\whisper.dll  (+ die ggml-Dateien)
    /// </summary>
    private bool CheckNative(string baseDirectory)
    {
        var expected = Path.Combine(baseDirectory, "runtimes", "win-x64");
        var library = Path.Combine(expected, "whisper.dll");

        if (File.Exists(library)) return true;

        _log($"whisper.dll is missing. It has to sit here: {library}");

        // Haeufiger Fall: die Dateien liegen daneben statt im Unterordner.
        if (File.Exists(Path.Combine(baseDirectory, "whisper.dll")))
            _log("whisper.dll is next to the program -- Whisper does not look there. " +
                 "It belongs in the subfolder runtimes\\win-x64.");

        return false;
    }

    /// <summary>Schreibt eine Aufnahme in Text um. Leer, wenn nichts verstanden wurde.</summary>
    public async Task<string> TranscribeAsync(float[] samples)
    {
        if (_processor is null || samples.Length == 0) return "";

        // Immer nur eine Umschrift auf einmal -- der Prozessor vertraegt
        // keine zwei gleichzeitig.
        await _gate.WaitAsync();

        try
        {
            var text = new System.Text.StringBuilder();

            await foreach (var segment in _processor.ProcessAsync(samples))
                text.Append(segment.Text);

            return Clean(text.ToString());
        }
        catch (Exception ex)
        {
            _log($"Transcription failed: {ex.Message}");
            return "";
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Raeumt die Umschrift auf: Satzzeichen weg, Kleinschreibung, und die
    /// typischen Fuellsel, die Whisper bei kurzen Aufnahmen gern erfindet.
    /// </summary>
    private static string Clean(string text)
    {
        var cleaned = text.Trim();

        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\[[^\]]*\]|\([^)]*\)", " ");
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"[^\w\s-]", " ");
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s{2,}", " ").Trim();

        var noise = new[] { "thank you", "thanks for watching", "you", "bye", "so" };

        return noise.Any(n => string.Equals(n, cleaned, StringComparison.OrdinalIgnoreCase))
            ? ""
            : cleaned;
    }

    public void Dispose()
    {
        _processor?.Dispose();
        _factory?.Dispose();
        _gate.Dispose();
    }
}
