using System.Windows;
using GsxVoice.Ui;

namespace GsxVoice;

/// <summary>
/// Die ausfuehrliche Hilfe: was zu tun ist, wie AeroVoice auf Sprache
/// reagiert, welche Befehle es kennt, und was bei Problemen zu pruefen ist.
///
/// Bewusst ein eigenes Fenster statt eines langen Starthinweises -- der
/// Meldungsstreifen ist fuer einen kurzen Satz gedacht, nicht fuer eine
/// Anleitung. Alle Absaetze stehen hier lokal auf Deutsch und Englisch
/// nebeneinander (wie die Tabelle in <see cref="Texts"/>), weil sie zu lang
/// fuer die kurze Beschriftungs-Tabelle waeren.
///
/// Aktualisiert sich live, wenn die Sprache waehrenddessen umgestellt wird.
/// </summary>
public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();

        ApplyTexts();
        Texts.Changed += ApplyTexts;
        Closed += (_, _) => Texts.Changed -= ApplyTexts;
    }

    private void ApplyTexts()
    {
        var en = Texts.Language == "en";

        Title = en ? "Help" : "Hilfe";
        HeaderTitle.Text = en ? "Help & Getting Started" : "Hilfe & Erste Schritte";
        HeaderSub.Text = en
            ? "What to do, and how AeroVoice reacts to what you say."
            : "Was zu tun ist, und wie AeroVoice auf das reagiert, was du sagst.";

        SetupHeading.Text = en ? "FIRST-TIME SETUP" : "ERSTEINRICHTUNG";
        SetupText.Text = en ? SetupEn : SetupDe;

        StartHeading.Text = en ? "BEFORE EACH FLIGHT" : "VOR JEDEM FLUG";
        StartText.Text = en ? StartEn : StartDe;

        ReactHeading.Text = en ? "HOW AEROVOICE REACTS TO SPEECH" : "WIE AEROVOICE AUF SPRACHE REAGIERT";
        ReactText.Text = en ? ReactEn : ReactDe;

        CommandsHeading.Text = en ? "RECOGNIZED COMMANDS" : "ERKANNTE BEFEHLE";
        CommandsIntro.Text = en ? CommandsIntroEn : CommandsIntroDe;
        CommandsList.Text = CommandsList_;   // Befehle selbst sind immer Englisch -- GSX versteht nur die.

        TipsHeading.Text = en ? "TIPS & TROUBLESHOOTING" : "TIPPS & FEHLERBEHEBUNG";
        TipsText.Text = en ? TipsEn : TipsDe;

        CloseButton.Content = en ? "Close" : "Schließen";
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    // ------------------------------------------------------------- Inhalte

    private const string SetupDe =
        "Bevor es losgeht, einmalig in den Einstellungen (Zahnrad oben rechts) " +
        "einrichten:\n\n" +
        "•  Mikrofon: unter „Mikrofon“ das richtige Gerät auswählen — der " +
        "Pegelbalken darunter sollte beim Sprechen sichtbar ausschlagen. Schlägt " +
        "nichts aus, ist das falsche Gerät gewählt oder Windows verweigert den " +
        "Zugriff (Datenschutz und Sicherheit → Mikrofon → Zugriff für Apps und " +
        "Desktop-Apps einschalten).\n\n" +
        "•  Sprechtaste: unter „Sprechtaste“ auf „Neu belegen“ klicken und die " +
        "gewünschte Taste oder den Joystick-/Yoke-Knopf drücken. Ohne diese " +
        "Belegung reagiert AeroVoice auf nichts.\n\n" +
        "•  Taste fürs GSX-Menü (optional, aber empfohlen): öffnet und schließt " +
        "das GSX-Menü direkt, ohne in MSFS klicken zu müssen.\n\n" +
        "•  Einrichtung: ganz unten in den Einstellungen prüfen, ob Stimme " +
        "(Piper) und Spracherkennung (Whisper) „vorhanden“ zeigen. Steht dort " +
        "„fehlt“, auf „Jetzt laden“ klicken — einmalig etwa 220 MB, danach läuft " +
        "alles ohne Internet. Ohne dieses Modell hört AeroVoice zwar zu, versteht " +
        "aber nichts.\n\n" +
        "•  Sprache der Oberfläche: oben in den Einstellungen zwischen Deutsch " +
        "und Englisch wählen.\n\n" +
        "Erst wenn Mikrofon, Sprechtaste und die beiden Modelle eingerichtet " +
        "sind, kann AeroVoice zuhören, verstehen und antworten.";

    private const string SetupEn =
        "Before you start, set these up once under Settings (gear icon, top " +
        "right):\n\n" +
        "•  Microphone: pick the right device under “Microphone” — the level " +
        "bar underneath should visibly move while you speak. If it doesn't, " +
        "either the wrong device is selected, or Windows is blocking access " +
        "(Privacy & security → Microphone → turn on access for apps and desktop " +
        "apps).\n\n" +
        "•  Push-to-talk: under “Push-to-talk”, click “Rebind” and press the key " +
        "or controller/yoke button you want to use. Without this, AeroVoice " +
        "won't react to anything.\n\n" +
        "•  GSX menu key (optional but recommended): opens and closes the GSX " +
        "menu directly, without having to click inside MSFS.\n\n" +
        "•  Setup: at the bottom of Settings, check whether voice (Piper) and " +
        "speech recognition (Whisper) show “installed”. If either shows " +
        "“missing”, click “Download now” — about 220 MB, one time only, " +
        "everything runs offline afterwards. Without this model AeroVoice " +
        "listens, but doesn't understand anything.\n\n" +
        "•  Interface language: switch between German and English at the top " +
        "of Settings.\n\n" +
        "Only once the microphone, push-to-talk key, and both models are set " +
        "up can AeroVoice listen, understand, and answer.";

    private const string StartDe =
        "1.  GSX-Menü im MSFS einmal über das Werkzeugleisten-Symbol öffnen — das " +
        "muss pro Flug einmal von Hand geschehen, danach merkt sich GSX das für den " +
        "restlichen Flug.\n\n" +
        "2.  Ist unter Einstellungen eine Taste fürs GSX-Menü belegt, öffnet und " +
        "schließt sie das Menü ab sofort per Tastendruck oder Joystick-Knopf — ohne " +
        "in MSFS klicken zu müssen.\n\n" +
        "3.  Sprechtaste (Push-to-Talk) halten, den Befehl sagen, wieder loslassen. " +
        "AeroVoice hört nur, solange die Taste gehalten wird — kein Dauerlauschen, " +
        "keine Fehltreffer durch Hintergrundgeräusche im Cockpit.\n\n" +
        "4.  AeroVoice liest jeden GSX-Menüpunkt und jede Rückfrage laut vor, sodass " +
        "man während der Abfertigung nicht auf den Bildschirm schauen muss.";

    private const string StartEn =
        "1.  Open the GSX menu once in MSFS via its toolbar icon — this has to be " +
        "done by hand once per flight, then GSX remembers it for the rest of the " +
        "flight.\n\n" +
        "2.  If a key is assigned to the GSX menu under Settings, it opens and " +
        "closes the menu instantly by key press or controller button — no need to " +
        "click inside MSFS.\n\n" +
        "3.  Hold the push-to-talk key, say the command, release it again. " +
        "AeroVoice only listens while the key is held — no always-on listening, no " +
        "false hits from cockpit background noise.\n\n" +
        "4.  AeroVoice reads every GSX menu item and every follow-up question out " +
        "loud, so you don't have to look at the screen during ground handling.";

    private const string ReactDe =
        "Sprechtaste halten → die Karte zeigt „HÖRT ZU“. Loslassen → AeroVoice " +
        "verarbeitet kurz die Aufnahme („verarbeite …“). Wird ein GSX-Menüpunkt " +
        "erkannt, wählt AeroVoice ihn aus und zeigt die letzte Aktion an; bei einer " +
        "echten Rückfrage von GSX liest es die Antwort zusätzlich laut vor.\n\n" +
        "Zahlen wie Gate- oder Standnummern bitte immer mit dem Wort davor sagen, " +
        "zum Beispiel „gate 130“ oder „ramp 7“ — sonst kann AeroVoice die Zahl " +
        "keinem Feld zuordnen und ignoriert sie.\n\n" +
        "„Yes“ und „No“ werden bei Ja/Nein-Rückfragen erkannt, auch als kurzer " +
        "Zuruf.\n\n" +
        "Wird nichts oder nichts Eindeutiges verstanden, passiert einfach nichts — " +
        "AeroVoice klickt im Zweifel lieber gar nichts als das Falsche.";

    private const string ReactEn =
        "Hold the talk key → the card shows “LISTENING”. Release it → AeroVoice " +
        "briefly processes the recording (“processing …”). If a GSX menu item is " +
        "recognized, AeroVoice picks it and shows the last action; for a real " +
        "follow-up question from GSX it also reads the answer out loud.\n\n" +
        "Please always say numbers like gate or stand numbers with the word in " +
        "front, e.g. “gate 130” or “ramp 7” — otherwise AeroVoice can't match the " +
        "number to a field and ignores it.\n\n" +
        "“Yes” and “No” are recognized for yes/no follow-up questions, even as a " +
        "short call.\n\n" +
        "If nothing, or nothing clear, was understood, simply nothing happens — " +
        "AeroVoice would rather click nothing than the wrong thing.";

    private const string CommandsIntroDe =
        "Die Befehle selbst werden immer auf Englisch gesprochen — genau wie GSX " +
        "sie in seinem Menü zeigt. „start services“ fordert Catering, Wasser und " +
        "Toilette nacheinander an; die Betankung bleibt beim EFB des Flugzeugs, " +
        "„request boarding“ sagt man danach selbst:";

    private const string CommandsIntroEn =
        "The commands themselves are always spoken in English — exactly as GSX " +
        "shows them in its own menu. “start services” requests catering, water and " +
        "lavatory one after another; refueling stays with your aircraft's EFB, and " +
        "you say “request boarding” yourself afterwards:";

    private const string CommandsList_ =
        "request refueling · request boarding · request deboarding · request catering · " +
        "request pushback · request jetway · request stairs · request ground power · " +
        "request de-icing · request water service · request lavatory service · " +
        "request cabin cleaning\n\n" +
        "start services (catering, water, lavatory) · " +
        "prepare gate / stand / parking + code (\"prepare gate alpha twelve\") · " +
        "status · boarding status · reload simbrief · cockpit to ground\n\n" +
        "pushback: nose left · nose right · tail left · tail right · " +
        "southeast on apron · southwest on apron · straight pushback\n\n" +
        "yes · no · gate / stand / ramp + Nummer (z. B. \"gate 130\")";

    private const string TipsDe =
        "Kein Ton bei den Ansagen? In den Einstellungen unter „Einrichtung“ " +
        "prüfen, ob Stimme und Spracherkennung „vorhanden“ sind — sonst dort auf " +
        "„Jetzt laden“ klicken (einmalig, ca. 220 MB, danach offline).\n\n" +
        "Sprache wird nicht erkannt, obwohl das Mikrofon richtig steht? Ebenfalls " +
        "unter „Einrichtung“ prüfen, ob die Spracherkennung wirklich „vorhanden“ " +
        "ist, nicht nur die Stimme.\n\n" +
        "GSX redet plötzlich nicht mehr? Unter „GSX-eigene Stimme abschalten“ " +
        "nachsehen, ob der Haken versehentlich gesetzt ist — aus lässt GSX normal " +
        "sprechen.\n\n" +
        "Klingt es doppelt? Im Task-Manager prüfen, ob AeroVoice irrtümlich " +
        "zweimal läuft — ab Version 1.0 verhindert das Programm das von selbst.\n\n" +
        "Oben steht „Getrennt“? Dann erreicht AeroVoice GSX nicht. Läuft MSFS " +
        "mit GSX? Im GSX-Panel im Sim muss der Remote-Control-Server " +
        "eingeschaltet sein.\n\n" +
        "Ein Log für die Fehlersuche liegt immer im Ordner „logs“ neben dem " +
        "Programm, auch erreichbar über Über → Logordner öffnen.";

    private const string TipsEn =
        "No sound with the announcements? Under Settings → “Setup”, check " +
        "whether voice and speech recognition show “installed” — if not, click " +
        "“Download now” there (one-time, about 220 MB, offline afterwards).\n\n" +
        "Speech not recognized even though the microphone is set correctly? Also " +
        "check under “Setup” whether speech recognition itself really shows " +
        "“installed”, not just the voice.\n\n" +
        "GSX suddenly stopped talking? Check “Turn off GSX's own voice” under " +
        "Settings — if it's checked by mistake, uncheck it to let GSX speak " +
        "normally again.\n\n" +
        "Sounds doubled? Check Task Manager for AeroVoice running twice by " +
        "mistake — since version 1.0 the program prevents that on its own.\n\n" +
        "The header says “Disconnected”? Then AeroVoice can't reach GSX. Is " +
        "MSFS with GSX running? The remote control server must be enabled in " +
        "GSX's in-sim panel.\n\n" +
        "A log for troubleshooting always sits in the “logs” folder next to the " +
        "program, also reachable via About → Open log folder.";
}
