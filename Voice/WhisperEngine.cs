using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GsxVoice.Setup;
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
    private readonly string _modelKey;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string ModelName { get; private set; } = "";
    public bool IsReady => _processor is not null;

    /// <summary>
    /// Drei Viertel der Kerne statt der Haelfte -- Transkription lief spuerbar
    /// traege, gerade bei den groesseren Modellgroessen. MSFS laeuft
    /// nebenher weiter, ein Kern bleibt ihm also in jedem Fall; ein ganz
    /// kurzer Ruckler genau waehrend der (kurzen) Transkriptionsphase ist der
    /// bewusst in Kauf genommene Preis fuer die schnellere Antwort.
    /// </summary>
    private static int ThreadCount => Math.Max(2, Environment.ProcessorCount * 3 / 4);

    /// <summary>
    /// Wie sicher muss Whisper sein, dass ueberhaupt Sprache da ist, bevor es
    /// etwas ausgibt? Stand frueher auf 0.6 -- zu vorsichtig fuer kurze,
    /// echte Kommandos: ein reales Protokoll zeigte "Nothing understood" bei
    /// fuenf verschiedenen "Yes"/"No"-Antworten unter 1,3 Sekunden, obwohl
    /// jedes Mal, wenn ueberhaupt Text zurueckkam, die Zuordnung stimmte --
    /// das Problem lag also nicht am Verstehen, sondern daran, dass Whisper
    /// kurze Aufnahmen vorschnell als Stille abtat. Die Mindestlaenge von
    /// einer Viertelsekunde (siehe Recorder.EndPhrase) faengt versehentliche
    /// Ausloeser bereits ab; diese zweite Bremse muss nicht mehr so stark sein.
    /// </summary>
    private const float NoSpeechThreshold = 0.3f;

    /// <summary>
    /// Der Fach-Wortschatz, mit dem Whisper eingestimmt wird. Enthaelt genau
    /// die Kommandos und Richtungen, die beim GSX-Betrieb gesprochen werden --
    /// vor allem die, die das kleine Modell sonst verhoert.
    ///
    /// Der Pushback-Teil stammt nicht aus Vermutungen: er ist gegen die
    /// tatsaechlichen "pushbacklabels" aus 187 installierten Flughafenprofilen
    /// (%APPDATA%\Virtuali\GSX\MSFS\*.ini, 13.761 Gate-Eintraege) abgeglichen.
    /// Jeder Flughafen formuliert seine Pushback-Route anders -- welche genau
    /// gilt, liefert ohnehin die live-Frage aus GSX selbst (siehe
    /// DialogEngine.Update -> SetQuestionPrompt). Was hier zaehlt, sind die
    /// Woerter, die ueber sehr viele Flughaefen hinweg immer wieder auftauchen
    /// und Whisper deshalb von Anfang an gelaeufig sein sollten: "facing" allein
    /// stand in ueber 10.000 der 13.761 Eintraege, gefolgt von den vollen
    /// Himmelsrichtungen, "taxiway"/"taxi", "onto", "pull" und "position" --
    /// keiner davon war vorher im Wortschatz.
    /// </summary>
    internal const string Vocabulary =
        "GSX ground services. " +
        "Request refueling. Request boarding. Request deboarding. Request catering. " +
        "Request pushback. Request jetway. Request stairs. Request ground power. " +
        "Request de-icing. Request water service. Request lavatory service. " +
        "Request cabin cleaning. " +
        "Pushback directions: nose left, nose right, tail left, tail right, " +
        "southeast on apron, southwest on apron, straight pushback. " +
        "Facing north, facing south, facing east, facing west, facing northeast, " +
        "facing northwest, facing southeast, facing southwest. " +
        "Onto taxiway, pull forward, standard position. " +
        "Yes. No. Gate, stand, ramp numbers. " +
        "Cockpit to ground. Start services. Reload SimBrief. Status. Boarding status. " +
        "Prepare gate. Prepare stand. Prepare parking. Prepare remote. Prepare apron.";

    public WhisperEngine(Action<string> log, string modelKey)
    {
        _log = log;
        _modelKey = modelKey;
    }

    /// <summary>Sucht das gewaehlte Modell neben der .exe und laedt es.</summary>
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

            var files = Directory.EnumerateFiles(folder, "*.bin", SearchOption.AllDirectories).ToList();

            if (files.Count == 0)
            {
                _log("Whisper folder found but no model inside.");
                return false;
            }

            // Zuerst die Datei, die zur in den Einstellungen gewaehlten Groesse
            // passt (siehe ModelInstaller.WhisperModels). Fehlt sie -- z. B.
            // nach einem Wechsel der Groesse ohne erneuten Download --, faellt
            // es auf die groesste gefundene Datei zurueck, statt tatenlos zu
            // bleiben.
            var wantedName = ModelInstaller.ModelFor(_modelKey).FileName;

            var model = files.FirstOrDefault(f => string.Equals(
                            Path.GetFileName(f), wantedName, StringComparison.OrdinalIgnoreCase))
                        ?? files.OrderByDescending(f => new FileInfo(f).Length).First();

            ModelName = Path.GetFileNameWithoutExtension(model);

            if (!CheckNative(baseDirectory)) return false;

            _factory = WhisperFactory.FromPath(model);

            _processor = _factory.CreateBuilder()
                .WithLanguage("en")
                .WithThreads(ThreadCount)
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
                .WithNoSpeechThreshold(NoSpeechThreshold)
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

    /// <summary>
    /// Stimmt Whisper auf die Eintraege der gerade offenen GSX-Rueckfrage ein --
    /// im Klartext, zusaetzlich zum festen Fachwortschatz. Leerer Text setzt auf
    /// den Fachwortschatz allein zurueck.
    ///
    /// Baut dafuer einen neuen, aber leichten Prozessor: das grosse Modell
    /// bleibt in der Factory geladen (siehe <see cref="Load"/>), nur die
    /// Decoder-Einstellungen -- allen voran der Prompt -- sind neu. Das
    /// passiert im Hintergrund und wartet notfalls hinter einer laufenden
    /// Transkription, statt die Oberflaeche zu blockieren: schlimmstenfalls
    /// bekommt EIN Antwortversuch noch den alten Prompt, nie ein eingefrorenes
    /// Fenster.
    /// </summary>
    public void SetQuestionPrompt(string questionHint)
    {
        if (_factory is null) return;

        var prompt = string.IsNullOrWhiteSpace(questionHint)
            ? Vocabulary
            : Vocabulary + " Current options: " + questionHint + ".";

        _ = Task.Run(() =>
        {
            _gate.Wait();

            try
            {
                var fresh = _factory.CreateBuilder()
                    .WithLanguage("en")
                    .WithThreads(ThreadCount)
                    .WithPrompt(prompt)
                    .WithNoSpeechThreshold(NoSpeechThreshold)
                    .Build();

                var old = _processor;
                _processor = fresh;
                old?.Dispose();
            }
            catch (Exception ex)
            {
                _log($"Could not update the recognition prompt: {ex.Message}");
            }
            finally
            {
                _gate.Release();
            }
        });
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
