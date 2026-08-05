using System.Linq;
using System.Collections.Generic;
using System.Runtime.Versioning;
using GsxVoice.Settings;
using NAudio.CoreAudioApi;

namespace GsxVoice.Voice;

/// <summary>
/// Sprachein- und -ausgabe, zusammengefuehrt.
///
/// Ausgabe: Piper, ein neuronales Sprachmodell auf diesem Rechner. Ersatzweise
/// die Windows-Stimmen.
///
/// Eingabe: Sprechtaste halten, Aufnahme, Whisper. Der Weg ueber die
/// Windows-Spracherkennung ist bewusst aufgegeben -- sie arbeitet gegen eine
/// feste Wortliste, traf auf diesem System nur Zahlwoerter und liess sich nicht
/// auf ein bestimmtes Mikrofon festlegen. Beides ist fuer ein Cockpit mit
/// mehreren Mikrofonen und echten Kommandos untauglich.
///
/// Alles laeuft ohne Internet, ohne Konto, ohne Schluessel.
/// </summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class Speech : IVoice
{
    // --- Ausgabe ---
    private PiperVoice? _piper;
    private Windows.Media.SpeechSynthesis.SpeechSynthesizer? _modernVoice;
    private Windows.Media.Playback.MediaPlayer? _player;

    // Siehe PiperVoice: ein Abbruch muss auch das treffen, was noch erzeugt wird.
    private int _generation;

    // --- Eingabe ---
    private PushToTalk? _talkKey;
    private Recorder? _recorder;
    private WhisperEngine? _whisper;

    private readonly AppSettings _settings;

    public Speech(AppSettings settings) => _settings = settings;


    public event Action<string>? Heard;
    public event Action? Transcribing;
    public event Action<string>? Log;

    public bool CanSpeak => _piper is not null || _modernVoice is not null;
    public bool CanListen => _whisper is { IsReady: true } && _recorder is { IsRunning: true };

    public bool IsTalkKeyHeld => _talkKey?.IsHeld ?? false;
    public string TalkKeyName => _settings.TalkDisplay;

    /// <summary>Die Sprechtaste selbst -- fuer das Neubelegen in den Einstellungen.</summary>
    public PushToTalk? TalkKey => _talkKey;
    public bool RequireTalkKey
    {
        get => _settings.RequireTalkKey;
        set => _settings.RequireTalkKey = value;
    }

    public double MicrophoneLevel => _recorder is { IsRunning: true } ? _recorder.Level : -1;
    public string MicrophoneName => _recorder?.DeviceName ?? "";

    /// <summary>
    /// Der Dateiname (ohne Endung) des Modells, das Whisper GERADE geladen hat --
    /// kann von der in den Einstellungen gewaehlten Groesse abweichen, solange
    /// die neu gewaehlte noch nicht heruntergeladen wurde. Leer, wenn Whisper
    /// nicht laeuft.
    /// </summary>
    public string ActiveWhisperModelName => _whisper?.ModelName ?? "";

    /// <summary>Laeuft gerade eine Umschrift?</summary>
    public bool IsThinking { get; private set; }

    public void Start(IEnumerable<string> baseVocabulary)
    {
        _ = baseVocabulary;   // Whisper braucht keine Wortliste

        SpeechDiagnosis.Report(text => Log?.Invoke(text));

        StartOutput();
        StartInput();
    }

    // ---------------------------------------------------------- Ausgabe

    private void StartOutput()
    {
        PiperVoice.LengthScale = _settings.SpeechRate;

        _piper = PiperVoice.Find(text => Log?.Invoke(text));
        if (_piper is not null) return;

        try
        {
            var all = Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices;

            Log?.Invoke($"Windows voices: {(all.Count > 0 ? string.Join(", ", all.Select(v => v.DisplayName)) : "none")}");
            if (all.Count == 0) return;

            var synthesizer = new Windows.Media.SpeechSynthesis.SpeechSynthesizer();

            var english = all.FirstOrDefault(
                v => v.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase));

            if (english is not null) synthesizer.Voice = english;

            _player = new Windows.Media.Playback.MediaPlayer();
            _modernVoice = synthesizer;

            Log?.Invoke($"Speech output (Windows): {synthesizer.Voice.DisplayName}");
        }
        catch (Exception ex)
        {
            Log?.Invoke($"Speech output unavailable: {ex.Message}");
        }
    }

    public void Say(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        if (_piper is not null) { _piper.Say(text, t => Log?.Invoke(t)); return; }
        if (_modernVoice is null) return;

        var mine = Volatile.Read(ref _generation);

        _ = Task.Run(async () =>
        {
            try
            {
                var stream = await _modernVoice.SynthesizeTextToStreamAsync(text);

                if (Volatile.Read(ref _generation) != mine) return;

                _player!.Source = Windows.Media.Core.MediaSource
                    .CreateFromStream(stream, stream.ContentType);

                _player.Play();
            }
            catch (Exception ex)
            {
                Log?.Invoke($"Speech output failed: {ex.Message}");
            }
        });
    }

    /// <summary>
    /// Bricht eine laufende Ansage ab.
    ///
    /// Wer die Sprechtaste drueckt, hat genug gehoert. Weiterzureden waere
    /// nicht nur laestig, es kostet auch die Sekunden, die bei den kurzen
    /// GSX-Abfragen ueber Erfolg und Misserfolg entscheiden.
    /// </summary>
    public void StopSpeaking()
    {
        Interlocked.Increment(ref _generation);
        _piper?.StopSpeaking();

        try { _player?.Pause(); } catch (Exception) { /* egal */ }
    }

    public bool SayTest()
    {
        const string sentence = "Speech output is working. Refueling complete.";

        if (!CanSpeak)
        {
            Log?.Invoke("Voice test not possible -- no speech output available.");
            return false;
        }

        Say(sentence);
        Log?.Invoke("Voice test sent.");
        return true;
    }

    // ---------------------------------------------------------- Eingabe

    private void StartInput()
    {
        // Die Sprechtaste entsteht als Erstes und unabhaengig vom Modell.
        // Sonst laesst sie sich beim allerersten Start -- wenn noch nichts
        // heruntergeladen ist -- in den Einstellungen nicht belegen, und
        // genau dann will man das tun.
        if (_talkKey is null)
        {
            _talkKey = new PushToTalk(_settings);
            _talkKey.Changed += OnTalkKey;
        }

        _whisper = new WhisperEngine(text => Log?.Invoke(text), _settings.WhisperModelSize);

        if (!_whisper.Load())
        {
            _whisper = null;
            Log?.Invoke("Without the Whisper model, control stays on the keyboard.");
            return;
        }

        _recorder = new Recorder(text => Log?.Invoke(text));

        if (!_recorder.Start(FindRememberedMicrophone()))
        {
            _recorder = null;
            return;
        }

        Log?.Invoke($"Push-to-talk: hold {_settings.TalkDisplay}, speak, release.");
    }

    /// <summary>
    /// Nimmt Stimme und Erkennung neu in Betrieb -- gedacht fuer den Moment
    /// direkt nach dem Herunterladen der Modelle. Ohne das muesste man das
    /// Programm neu starten, nur damit es merkt, dass jetzt alles da ist.
    /// Die Sprechtaste bleibt bestehen, damit ihre Belegung nicht verlorengeht.
    /// </summary>
    public void Reload()
    {
        _recorder?.Dispose();
        _recorder = null;

        _whisper?.Dispose();
        _whisper = null;

        _piper?.Dispose();
        _piper = null;

        StartOutput();
        StartInput();
    }

    /// <summary>
    /// Halten startet den Mitschnitt, Loslassen wertet ihn aus. Kein Raten ueber
    /// Sprechpausen, kein dauerhaft offenes Mikrofon.
    /// </summary>
    private void OnTalkKey(bool held)
    {
        if (_recorder is null || _whisper is null) return;

        if (held)
        {
            StopSpeaking();          // Ansage abbrechen, es wird geantwortet
            _recorder.BeginPhrase();
            return;
        }

        var samples = _recorder.EndPhrase();

        if (samples.Length == 0)
        {
            Log?.Invoke("Too short -- hold the key longer and speak while holding.");
            return;
        }

        Transcribing?.Invoke();

        _ = Task.Run(async () =>
        {
            IsThinking = true;

            try
            {
                var seconds = samples.Length / (double)Recorder.TargetRate;
                var text = await _whisper.TranscribeAsync(samples);

                if (text.Length == 0)
                {
                    Log?.Invoke($"Nothing understood ({seconds:0.0} s recorded).");
                    return;
                }

                Log?.Invoke($"Heard ({seconds:0.0} s): \"{text}\"");
                Heard?.Invoke(text);
            }
            finally
            {
                IsThinking = false;
            }
        });
    }

    /// <summary>Reicht die aktuelle Frage an Whisper weiter, siehe <see cref="WhisperEngine.SetQuestionPrompt"/>.</summary>
    public void SetQuestionPrompt(string questionHint) => _whisper?.SetQuestionPrompt(questionHint);

    /// <summary>
    /// Das zuletzt benutzte Mikrofon, sofern es noch angeschlossen ist.
    ///
    /// Gesucht wird ueber die Geraete-Kennung, nicht ueber die Position in der
    /// Liste: steckt man ein Headset um, verschiebt sich die Reihenfolge, und
    /// eine gemerkte Position zeigte danach auf das falsche Geraet.
    /// </summary>
    private MMDevice? FindRememberedMicrophone()
    {
        if (string.IsNullOrEmpty(_settings.MicrophoneId)) return null;

        try
        {
            var device = Recorder.List().FirstOrDefault(d => d.ID == _settings.MicrophoneId);

            if (device is null)
                Log?.Invoke($"Remembered microphone \"{_settings.MicrophoneName}\" is not " +
                            "connected -- using the Windows default instead.");

            return device;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Waehlt ein bestimmtes Mikrofon und merkt es sich.</summary>
    public void UseMicrophone(MMDevice device)
    {
        try
        {
            _recorder ??= new Recorder(text => Log?.Invoke(text));

            if (!_recorder.Start(device)) return;

            _settings.MicrophoneId = device.ID;
            _settings.MicrophoneName = device.FriendlyName;
            _settings.Save();
        }
        catch (Exception ex)
        {
            Log?.Invoke($"Could not switch microphone: {ex.Message}");
        }
    }

    public void OpenSoundSettings()
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log?.Invoke($"Could not open the Windows sound settings: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _talkKey?.Dispose();
        _recorder?.Dispose();
        _whisper?.Dispose();
        _piper?.Dispose();
        _player?.Dispose();
    }
}
