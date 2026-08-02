namespace GsxVoice.Voice;

/// <summary>
/// Sprachein- und -ausgabe, hinter einer Schnittstelle.
///
/// Damit haengt der Rest des Programms nicht an der Windows-Spracherkennung.
/// Ein spaeterer Wechsel auf Whisper oder eine andere Stimme beruehrt nur die
/// Klasse dahinter -- und auf Systemen ohne Sprachunterstuetzung tritt einfach
/// <see cref="NullVoice"/> an ihre Stelle, ohne dass irgendwo eine Abfrage
/// noetig waere.
/// </summary>
public interface IVoice : IDisposable
{
    bool CanSpeak { get; }
    bool CanListen { get; }

    /// <summary>Ein erkanntes Kommando.</summary>
    event Action<string>? Heard;

    /// <summary>Diagnosemeldungen.</summary>
    event Action<string>? Log;

    void Start(IEnumerable<string> baseVocabulary);

    /// <summary>Sagt einen Satz. Blockiert nicht.</summary>
    void Say(string text);

    /// <summary>Sagt einen Testsatz. Gibt false zurueck, wenn es nicht geht.</summary>
    bool SayTest();

    /// <summary>Bricht eine laufende Ansage ab.</summary>
    void StopSpeaking();

    /// <summary>Wird die Sprechtaste gerade gehalten?</summary>
    bool IsTalkKeyHeld { get; }

    /// <summary>Name der Sprechtaste fuer die Anzeige. Leer = keine.</summary>
    string TalkKeyName { get; }

    /// <summary>Sprechtaste an oder aus.</summary>
    bool RequireTalkKey { get; set; }

    /// <summary>Aktueller Mikrofonpegel, 0 bis 1. Negativ = keine Messung.</summary>
    double MicrophoneLevel { get; }

    /// <summary>Name des gemessenen Mikrofons.</summary>
    string MicrophoneName { get; }

    /// <summary>Oeffnet die Windows-Soundeinstellungen.</summary>
    void OpenSoundSettings();

    /// <summary>
    /// Setzt die Woerter, die zusaetzlich zu den Grundkommandos gerade erlaubt
    /// sind -- naemlich die Antworten auf die offene Rueckfrage.
    /// </summary>
    void SetQuestionVocabulary(IEnumerable<string> words);
}

/// <summary>Tut nichts. Fuer Systeme ohne Sprachunterstuetzung.</summary>
public sealed class NullVoice : IVoice
{
    public bool CanSpeak => false;
    public bool CanListen => false;

    public event Action<string>? Heard;
    public event Action<string>? Log;

    public void Start(IEnumerable<string> baseVocabulary)
    {
        _ = Heard;   // nur damit der Compiler nicht ueber ungenutzte Ereignisse klagt
        Log?.Invoke("Speech is not available on this system.");
    }

    public double MicrophoneLevel => -1;
    public string MicrophoneName => "";
    public void OpenSoundSettings() { }
    public bool IsTalkKeyHeld => false;
    public string TalkKeyName => "";
    public bool RequireTalkKey { get; set; }

    public void Say(string text) { }
    public void StopSpeaking() { }
    public bool SayTest() { Log?.Invoke("No speech output on this system."); return false; }
    public void SetQuestionVocabulary(IEnumerable<string> words) { }
    public void Dispose() { }
}

/// <summary>Waehlt die passende Umsetzung fuer das laufende System.</summary>
public static class VoiceFactory
{
    public static IVoice Create()
    {
#if WINDOWS_SPEECH
        if (OperatingSystem.IsWindows()) return new Speech();
#endif
        return new NullVoice();
    }
}
