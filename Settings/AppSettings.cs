using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GsxVoice.Settings;

/// <summary>Woran die Sprechtaste haengt.</summary>
public enum TalkKeyKind
{
    /// <summary>Eine Taste der Tastatur.</summary>
    Keyboard,

    /// <summary>Ein Knopf an Joystick, Yoke oder Schubhebel.</summary>
    GameController
}

/// <summary>
/// Zusatztasten zu einer Tastaturbelegung -- kombinierbar, deshalb Flags.
/// Nur fuer Tastatur relevant: ein Joystick-Knopf kennt keine Umschalttasten.
/// </summary>
[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 4
}

/// <summary>
/// Alles, was sich das Programm zwischen zwei Starts merkt.
///
/// Liegt als lesbare JSON-Datei neben der .exe. Wer will, kann sie mit einem
/// Texteditor aendern -- das ist bei einem Werkzeug fuers Hobby mehr wert als
/// eine unsichtbare Ablage in der Registry.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Sprache der Oberflaeche: "de" oder "en".</summary>
    public string Language { get; set; } = "de";

    /// <summary>Tastatur oder Joystick fuer die Sprechtaste.</summary>
    public TalkKeyKind TalkKind { get; set; } = TalkKeyKind.Keyboard;

    /// <summary>Virtueller Tastencode (bei Tastatur) -- Vorgabe: rechte Strg.</summary>
    public int TalkKey { get; set; } = 0xA3;

    /// <summary>
    /// Zusatztasten zur Sprechtaste (Strg/Umschalt/Alt), kombinierbar. Wer
    /// alle einzelnen Tasten schon fuer anderes belegt hat, kann so z. B.
    /// Strg+Umschalt+X nehmen statt nur X.
    /// </summary>
    public KeyModifiers TalkModifiers { get; set; } = KeyModifiers.None;

    /// <summary>Knopfnummer ab 0 (bei Joystick).</summary>
    public int TalkButton { get; set; }

    /// <summary>Erkennungsname des Joysticks, damit der richtige genommen wird.</summary>
    public string TalkDevice { get; set; } = "";

    /// <summary>Klartextname der Belegung, nur fuer die Anzeige.</summary>
    public string TalkLabel { get; set; } = "";

    /// <summary>
    /// Die Belegung, wie sie auf dem Bildschirm steht.
    ///
    /// Solange nichts eigenes belegt wurde, ist TalkLabel leer -- und ein
    /// leeres Feld liest sich wie ein Fehler ("  -- hold to talk"). Deshalb
    /// wird dann der Name der Werkstaste eingesetzt.
    /// </summary>
    [JsonIgnore]
    public string TalkDisplay => TalkLabel.Length > 0
        ? TalkLabel
        : Voice.PushToTalk.KeyName(TalkKey);

    // ---------------------------------------------------- Taste fuers Menue

    /// <summary>Woran die Menuetaste haengt.</summary>
    public TalkKeyKind MenuKind { get; set; } = TalkKeyKind.Keyboard;

    /// <summary>Virtueller Tastencode. 0 heisst: nicht belegt.</summary>
    public int MenuKey { get; set; }

    /// <summary>Zusatztasten zur Menuetaste, siehe <see cref="TalkModifiers"/>.</summary>
    public KeyModifiers MenuModifiers { get; set; } = KeyModifiers.None;

    public int MenuButton { get; set; }
    public string MenuDevice { get; set; } = "";
    public string MenuLabel { get; set; } = "";

    /// <summary>
    /// Die Belegung fuer die Anzeige -- leer, solange nichts belegt ist.
    ///
    /// Anders als bei der Sprechtaste gibt es hier bewusst keine Werksbelegung:
    /// eine Taste, die ungefragt ins GSX-Menue greift, waehrend man im
    /// Simulator etwas ganz anderes drueckt, waere eine unangenehme
    /// Ueberraschung.
    /// </summary>
    [JsonIgnore]
    public string MenuDisplay => MenuLabel.Length > 0
        ? MenuLabel
        : MenuKey > 0 ? Voice.PushToTalk.KeyName(MenuKey) : "";

    /// <summary>
    /// Das zuletzt benutzte Mikrofon.
    ///
    /// Gemerkt wird die Geraete-Kennung, nicht die Position in der Liste:
    /// steckt man ein Headset um, verschiebt sich die Reihenfolge, und eine
    /// gemerkte Position zeigte danach auf das falsche Geraet.
    /// </summary>
    public string MicrophoneId { get; set; } = "";

    /// <summary>Klartextname des Mikrofons, nur fuer die Anzeige.</summary>
    public string MicrophoneName { get; set; } = "";

    /// <summary>Sprechtaste verlangen, statt dauerhaft zuzuhoeren.</summary>
    public bool RequireTalkKey { get; set; } = true;

    /// <summary>GSX den Abfertiger selbst waehlen lassen.</summary>
    public bool AutoSelectOperator { get; set; } = true;

    /// <summary>Menuezeit in GSX beim Start hochsetzen.</summary>
    public bool ExtendMenuTimeout { get; set; } = true;

    /// <summary>
    /// GSX' eigene Sprachhinweise beim Verbinden abschalten.
    ///
    /// Standardmaessig AUS: die doppelte Stimme kam von zwei laufenden
    /// AeroVoice-Instanzen, nicht von GSX. GSX darf also weiter sprechen --
    /// sonst ist es zu still und die Meldungen fehlen. Nur wer die GSX-Stimme
    /// bewusst nicht will, schaltet sie hier ab.
    /// </summary>
    public bool MuteGsxVoice { get; set; }

    /// <summary>
    /// Statuswechsel ansagen ("Boarding complete").
    ///
    /// Standardmaessig AUS: GENAU diese Dinge sagt GSX selbst. Waeren sie an,
    /// redeten der Sim und AeroVoice gleichzeitig. Das Vorlesen der Menuepunkte
    /// (siehe <see cref="ReadMenus"/>) ist davon unberuehrt und bleibt an.
    /// </summary>
    public bool AnnounceServices { get; set; }

    /// <summary>
    /// Menuepunkte und Rueckfragen vorlesen. Standardmaessig AN -- das ist der
    /// Kern von AeroVoice: die Punkte hoeren, ohne auf den Bildschirm zu sehen.
    /// GSX liest Menues nicht selbst vor, hier redet also nichts doppelt.
    /// </summary>
    public bool ReadMenus { get; set; } = true;

    /// <summary>
    /// Version der einmaligen Sprach-Umstellung. Aeltere Dateien hatten die
    /// Status-Ansagen an (Doppelstimme mit dem Sim). Bei Bedarf werden die
    /// Vorgaben einmalig geradegerueckt: Ansagen aus, Vorlesen an.
    /// </summary>
    public int SpeechMigration { get; set; }

    /// <summary>Sprechtempo der Ansagen. 1 = Werkseinstellung, groesser = langsamer.</summary>
    public double SpeechRate { get; set; } = 1.25;

    /// <summary>Fenster immer im Vordergrund halten.</summary>
    public bool AlwaysOnTop { get; set; }

    /// <summary>
    /// Beim Start auf GitHub nach einer neueren Version schauen. Standardmaessig
    /// AN -- wer nicht will, schaltet es hier ab. Ein Fund wird nur automatisch
    /// heruntergeladen, installiert wird erst nach Bestaetigung (das Programm
    /// laeuft ja womoeglich waehrend eines Flugs).
    /// </summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// Welche Groesse des Whisper-Spracherkennungsmodells verwendet wird --
    /// "tiny", "base" oder "small", siehe <see cref="Setup.ModelInstaller.WhisperModels"/>.
    /// Vorgabe "base": guter Mittelweg zwischen Erkennungsguete und
    /// Downloadgroesse.
    /// </summary>
    public string WhisperModelSize { get; set; } = "base";

    // ------------------------------------------------------------- Ablage

    private static string FilePath => Path.Combine(
        Path.GetDirectoryName(Environment.ProcessPath) ?? Directory.GetCurrentDirectory(),
        "einstellungen.json");

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();

            var loaded = JsonSerializer.Deserialize(File.ReadAllText(FilePath),
                             AppSettingsContext.Default.AppSettings)
                         ?? new AppSettings();

            // Einmalige Korrektur der Sprach-Vorgaben: Status-Ansagen aus
            // (die sagt GSX selbst), Menuepunkte-Vorlesen an. Laeuft genau
            // einmal, danach gilt die Wahl des Nutzers.
            if (loaded.SpeechMigration < 2)
            {
                loaded.AnnounceServices = false;
                loaded.ReadMenus = true;
                loaded.SpeechMigration = 2;
                loaded.Save();
            }

            // Zweite Korrektur: das GSX-Stummschalten war der falsche Weg gegen
            // die Doppelstimme (Ursache waren zwei Instanzen). Einmalig wieder
            // ausschalten, damit GSX seine Ansagen wieder macht.
            if (loaded.SpeechMigration < 3)
            {
                loaded.MuteGsxVoice = false;
                loaded.SpeechMigration = 3;
                loaded.Save();
            }

            return loaded;
        }
        catch (Exception)
        {
            // Kaputte Datei darf den Start nicht verhindern -- lieber mit
            // Vorgabewerten weiterlaufen.
            return new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath,
                JsonSerializer.Serialize(this, AppSettingsContext.Default.AppSettings));
        }
        catch (Exception)
        {
            // Kein Schreibrecht? Dann eben nicht -- das Programm laeuft weiter.
        }
    }
}

/// <summary>Quellcode-erzeugter Serialisierer, damit kein Reflexionscode noetig ist.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal partial class AppSettingsContext : JsonSerializerContext;
