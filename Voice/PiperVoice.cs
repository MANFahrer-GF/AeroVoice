using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Runtime.Versioning;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace GsxVoice.Voice;

/// <summary>
/// Sprachausgabe ueber Piper -- ein kleines neuronales Sprachmodell, das
/// vollstaendig auf dem eigenen Rechner laeuft.
///
/// Warum ueberhaupt: die mitgelieferten Windows-Stimmen sind rund zwanzig Jahre
/// alte Signalverarbeitung und klingen entsprechend. Piper erzeugt die Stimme
/// mit einem neuronalen Netz und liegt klanglich in einer voellig anderen Liga.
/// Es kostet nichts, braucht kein Konto, keinen Schluessel und keine
/// Internetverbindung im Betrieb -- nur einmal etwa 80 MB zum Herunterladen.
/// Auf der CPU erzeugt es einen Satz schneller, als man ihn aussprechen kann.
///
/// Aufgerufen wird es als eigenes Programm: Text hinein, WAV-Datei heraus.
/// Das ist unspektakulaer, aber robust -- ein Absturz des Sprachmodells kann
/// das Hauptprogramm nicht mitreissen.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PiperVoice : IDisposable
{
    private readonly string _piperExe;
    private readonly string _model;
    private readonly string _workDirectory;

    private MediaPlayer? _player;
    private int _fileCounter;

    // Zaehlt die Abbrueche mit. Piper erzeugt den Satz erst als Datei und
    // spielt ihn danach ab; ohne diesen Zaehler wuerde ein Satz, der beim
    // Druck auf die Sprechtaste noch in der Erzeugung steckt, hinterher
    // trotzdem losreden -- genau dann, wenn man selbst spricht.
    private int _generation;

    public string VoiceName { get; }

    /// <summary>Sprechtempo. 1 = Werkseinstellung, groesser = langsamer.</summary>
    public static double LengthScale { get; set; } = 1.25;

    private PiperVoice(string piperExe, string model, string workDirectory)
    {
        _piperExe = piperExe;
        _model = model;
        _workDirectory = workDirectory;
        VoiceName = Path.GetFileNameWithoutExtension(model);
    }

    /// <summary>
    /// Sucht eine Piper-Installation neben der .exe. Gibt null zurueck, wenn
    /// keine da ist -- dann bleibt es bei den Windows-Stimmen.
    /// </summary>
    public static PiperVoice? Find(Action<string> log)
    {
        try
        {
            var baseDirectory = Path.GetDirectoryName(Environment.ProcessPath)
                                ?? Directory.GetCurrentDirectory();

            var folder = Path.Combine(baseDirectory, "piper");

            if (!Directory.Exists(folder))
            {
                log("Piper is not installed -- open Settings and press Download " +
                    "to fetch the neural voice.");
                return null;
            }

            var exe = Directory.EnumerateFiles(folder, "piper.exe", SearchOption.AllDirectories)
                .FirstOrDefault();

            // Englische Stimme bevorzugen -- die Menuetexte sind englisch.
            var models = Directory.EnumerateFiles(folder, "*.onnx", SearchOption.AllDirectories)
                .OrderBy(f => f)
                .ToList();

            var model = models.FirstOrDefault(
                            f => Path.GetFileName(f).StartsWith("en", StringComparison.OrdinalIgnoreCase))
                        ?? models.FirstOrDefault();

            if (exe is null || model is null)
            {
                log($"Piper folder found but incomplete " +
                    $"(piper.exe: {exe is not null}, voice model: {model is not null}).");
                return null;
            }

            var work = Path.Combine(folder, "ausgabe");
            Directory.CreateDirectory(work);

            var voice = new PiperVoice(exe, model, work) { _player = new MediaPlayer() };

            log($"Piper ready. Voice: {voice.VoiceName}");
            return voice;
        }
        catch (Exception ex)
        {
            log($"Piper could not be loaded: {ex.Message}");
            return null;
        }
    }

    /// <summary>Spricht einen Satz. Laeuft nebenher.</summary>
    public void Say(string text, Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        var mine = Volatile.Read(ref _generation);

        _ = Task.Run(async () =>
        {
            try
            {
                var file = await SynthesizeAsync(text);
                if (file is null) return;

                // Zwischenzeitlich abgebrochen? Dann bleibt es still.
                if (Volatile.Read(ref _generation) != mine) return;

                var storage = await Windows.Storage.StorageFile.GetFileFromPathAsync(file);

                if (Volatile.Read(ref _generation) != mine) return;

                _player!.Source = MediaSource.CreateFromStorageFile(storage);
                _player.Play();
            }
            catch (Exception ex)
            {
                log($"Piper playback failed: {ex.Message}");
            }
        });
    }

    /// <summary>
    /// Bricht eine laufende Ansage sofort ab -- und auch jede, die gerade
    /// noch erzeugt wird.
    /// </summary>
    public void StopSpeaking()
    {
        Interlocked.Increment(ref _generation);

        try
        {
            _player?.Pause();
            if (_player is not null) _player.Source = null;
        }
        catch (Exception) { /* egal */ }
    }

    /// <summary>Laesst Piper den Text in eine WAV-Datei sprechen.</summary>
    private async Task<string?> SynthesizeAsync(string text)
    {
        // Der Dateiname wechselt durch, damit eine noch spielende Ausgabe die
        // naechste nicht blockiert.
        var index = Interlocked.Increment(ref _fileCounter) % 8;
        var output = Path.Combine(_workDirectory, $"satz{index}.wav");

        var start = new ProcessStartInfo
        {
            FileName = _piperExe,
            WorkingDirectory = Path.GetDirectoryName(_piperExe)!,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        start.ArgumentList.Add("--model");
        start.ArgumentList.Add(_model);
        start.ArgumentList.Add("--output_file");
        start.ArgumentList.Add(output);

        // Piper spricht ab Werk sehr zuegig -- fuer eine Ansage, die man
        // nebenbei im Cockpit verstehen soll, zu zuegig. Werte ueber 1 dehnen
        // die Laenge, 1,25 entspricht etwa einem ruhigen Sprechtempo.
        start.ArgumentList.Add("--length_scale");
        start.ArgumentList.Add(LengthScale.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // Eine kurze Pause am Satzende, damit die Aufzaehlung der Menuepunkte
        // nicht in einem Schwall herauskommt.
        start.ArgumentList.Add("--sentence_silence");
        start.ArgumentList.Add("0.35");

        using var process = Process.Start(start);
        if (process is null) return null;

        await process.StandardInput.WriteLineAsync(text.Replace('\n', ' '));
        process.StandardInput.Close();

        // Piper braucht fuer einen Satz Bruchteile einer Sekunde. Wartet es
        // laenger als fuenf, stimmt etwas nicht -- dann lieber abbrechen als
        // das Programm haengen lassen.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(); } catch (Exception) { /* egal */ }
            return null;
        }

        return File.Exists(output) ? output : null;
    }

    public void Dispose() => _player?.Dispose();
}
