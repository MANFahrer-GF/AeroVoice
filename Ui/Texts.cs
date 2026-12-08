namespace GsxVoice.Ui;

/// <summary>
/// Die Beschriftungen der Oberfläche in Deutsch und Englisch.
///
/// Bewusst eine einzige Tabelle statt Ressourcendateien: es sind ueberschaubar
/// viele Texte, und so stehen beide Sprachen nebeneinander. Wer eine aendert,
/// sieht die andere sofort daneben und vergisst sie nicht.
///
/// Nicht enthalten sind die Ansagen und das Protokoll -- die sind immer
/// englisch. Bei den Ansagen, weil GSX englisch spricht und die Menütexte
/// woertlich vorgelesen werden; beim Protokoll, damit es sich unveraendert in
/// einen Fehlerbericht an FSDreamTeam kopieren laesst.
/// </summary>
public static class Texts
{
    private static readonly Dictionary<string, (string De, string En)> Table = new()
    {
        ["title"] = ("GSX Sprachsteuerung", "GSX Voice Control"),

        // Verbindung
        ["connection"] = ("Verbindung", "Connection"),
        ["connected"] = ("verbunden", "connected"),
        ["disconnected"] = ("getrennt", "disconnected"),
        ["connecting"] = ("verbinde ...", "connecting ..."),
        ["gsxRunning"] = ("GSX läuft", "GSX running"),
        ["gsxNotReady"] = ("GSX nicht bereit", "GSX not ready"),
        ["reconnects"] = ("Verbindungsaufbauten", "reconnects"),

        // Lage
        ["airport"] = ("Flughafen", "Airport"),
        ["position"] = ("Position", "Stand"),
        ["aircraft"] = ("Flugzeug", "Aircraft"),
        ["airline"] = ("Airline", "Airline"),
        ["phase"] = ("Phase", "Phase"),

        // Bereiche
        ["controls"] = ("GSX-Steuerung", "GSX controls"),
        ["services"] = ("Bodendienste", "Ground services"),
        ["servicesUpper"] = ("BODENDIENSTE", "GROUND SERVICES"),
        ["countAvailable"] = ("{0} verfügbar", "{0} available"),

        // Sprachkarte
        ["talkPTT"] = ("PUSH-TO-TALK", "PUSH-TO-TALK"),
        ["talkListening"] = ("HÖRT ZU …", "LISTENING …"),
        ["holdWord"] = ("halten", "hold"),

        // Turnaround
        ["flowDeparture"] = ("Abflug", "Departure"),
        ["flowArrival"] = ("Ankunft", "Arrival"),

        // Verbindungschip
        ["connConnected"] = ("Verbunden", "Connected"),
        ["connDisconnected"] = ("Getrennt", "Disconnected"),
        ["connAsks"] = ("GSX fragt", "GSX asks"),

        // Dienst-Zustaende (Versalien in der Kachel)
        ["st_completed"] = ("fertig", "done"),
        ["st_performing"] = ("läuft", "running"),
        ["st_requested"] = ("angefordert", "requested"),
        ["st_available"] = ("anforderbar", "available"),
        ["st_unavailable"] = ("nicht möglich", "unavailable"),
        ["st_bypassed"] = ("übersprungen", "skipped"),
        ["menu"] = ("GSX-Menü", "GSX menu"),
        ["noMenu"] = ("Gerade kein Menü offen", "No menu open"),
        ["log"] = ("Protokoll", "Log"),
        ["noServices"] = ("Noch keine Dienste – GSX ist vermutlich nicht am Gate",
                          "No services yet -- GSX is probably not at a stand"),

        // Sprache
        ["voice"] = ("Sprache", "Voice"),
        ["listening"] = ("HÖRT ZU", "LISTENING"),
        ["thinking"] = ("verarbeite ...", "processing ..."),
        ["holdToTalk"] = ("halten und sprechen", "hold and speak"),
        ["microphone"] = ("Mikrofon", "Microphone"),
        ["muted"] = ("stumm", "muted"),
        ["heard"] = ("Verstanden", "Heard"),

        // Knoepfe
        ["settings"] = ("Einstellungen", "Settings"),
        ["testVoice"] = ("Sprachtest", "Test voice"),
        ["toggleMenu"] = ("GSX-Menü", "GSX menu"),
        ["close"] = ("Schließen", "Close"),
        ["save"] = ("Speichern", "Save"),
        ["cancel"] = ("Abbrechen", "Cancel"),
        ["clear"] = ("Löschen", "Clear"),
        ["notSet"] = ("nicht belegt", "not set"),
        ["rebind"] = ("Neu belegen", "Rebind"),
        ["pressNow"] = ("Jetzt Taste oder Joystick-Knopf betätigen ...",
                        "Press a key or controller button now ..."),

        // Einstellungen
        ["language"] = ("Sprache der Oberfläche", "Interface language"),
        ["talkKey"] = ("Sprechtaste", "Push-to-talk"),
        ["requireTalkKey"] = ("Nur bei gedrückter Sprechtaste zuhören",
                              "Only listen while push-to-talk is held"),
        ["autoOperator"] = ("Abfertiger von GSX wählen lassen",
                            "Let GSX pick the handling operator"),
        ["autoOperatorHint"] = ("Die Abfrage läuft sonst ab, bevor eine Antwort da ist",
                                "Otherwise the prompt closes before an answer arrives"),
        ["extendTimeout"] = ("GSX-Menüzeit beim Start hochsetzen",
                             "Raise the GSX menu timeout at startup"),
        ["speechRate"] = ("Sprechtempo", "Speech rate"),
        ["alwaysOnTop"] = ("Fenster immer im Vordergrund", "Keep window on top"),
        ["checkUpdates"] = ("Beim Start nach Updates schauen", "Check for updates on startup"),
        ["slower"] = ("langsamer", "slower"),
        ["faster"] = ("schneller", "faster"),

        // Update-Karte in den Einstellungen
        ["updateSectionHeading"] = ("Update", "Update"),
        ["currentVersion"] = ("Aktuelle Version", "Current version"),
        ["checkForUpdatesNow"] = ("Jetzt prüfen", "Check now"),
        ["checkingForUpdates"] = ("Suche nach Updates ...", "Checking for updates ..."),
        ["noUpdateAvailable"] = ("Du hast schon die neueste Version.", "You already have the latest version."),
        ["updateFoundAndDownloaded"] = ("Version {0} heruntergeladen — bereit zur Installation über den Hinweis oben.",
                                        "Version {0} downloaded — ready to install via the badge above."),

        // Einrichtung
        ["setup"] = ("Einrichtung", "Setup"),
        ["setupIntro"] = ("Für Stimme und Spracherkennung werden einmalig ein paar Modelle geladen -- " +
                          "wie viel genau, hängt von der unten gewählten Erkennungsgröße ab. " +
                          "Danach läuft alles ohne Internet.",
                          "Voice output and recognition need a few models, downloaded once -- " +
                          "how much depends on the recognition size chosen below. " +
                          "Everything runs offline afterwards."),
        ["download"] = ("Jetzt laden", "Download now"),
        ["installed"] = ("vorhanden", "installed"),
        ["missing"] = ("fehlt", "missing"),
        ["downloading"] = ("wird geladen ...", "downloading ..."),
        ["setupDone"] = ("Fertig -- einsatzbereit.", "Done -- ready to use."),
        ["voiceModel"] = ("Stimme (Piper)", "Voice (Piper)"),
        ["speechModel"] = ("Spracherkennung (Whisper)", "Speech recognition (Whisper)"),
        ["speechModelSize"] = ("Größe des Spracherkennungsmodells", "Speech recognition model size"),
        ["deleteUnusedModels"] = ("Nicht genutzte Modelle löschen", "Delete unused models"),
        ["deleteUnusedModelsConfirm"] = ("{0} MB durch nicht mehr genutzte Spracherkennungsmodelle belegt. Jetzt löschen?",
                                         "{0} MB used by speech recognition models no longer needed. Delete now?"),

        // Groessen des Spracherkennungsmodells (siehe ModelInstaller.WhisperModels)
        ["modelSizeTiny"] = ("Tiny — am schnellsten, am ungenauesten (~75 MB)",
                             "Tiny — fastest, least accurate (~75 MB)"),
        ["modelSizeBase"] = ("Base — ausgewogen, Standard (~140 MB)",
                             "Base — balanced, default (~140 MB)"),
        ["modelSizeSmall"] = ("Small — am genauesten, am größten (~460 MB)",
                              "Small — most accurate, largest (~460 MB)"),

        // Hinweise
        ["toolbarHint"] = ("GSX zeigt Menüs nur, wenn sein Symbol in der MSFS-Werkzeugleiste " +
                           "in diesem Flug einmal angeklickt wurde.",
                           "GSX only shows menus if its icon in the MSFS toolbar has been " +
                           "clicked once during this flight."),
        ["noMicHint"] = ("Kein Mikrofon aktiv. In den Einstellungen eines wählen.",
                         "No microphone active. Pick one in the settings."),
        ["noModelHint"] = ("Spracherkennung fehlt. Unter Einstellungen einmalig laden.",
                           "Speech recognition missing. Download it once under Settings."),

        // Startmeldung — kurz halten, damit sie in die Meldungszeile passt.
        ["startupHint"] = ("GSX-Menü im MSFS einmal per Werkzeugleisten-Symbol öffnen.",
                           "Open the GSX menu once via the MSFS toolbar icon."),
        ["startupHintKey"] = ("Danach mit „{0}“ auf/zu.", "Then use “{0}” to toggle."),
        ["startupHintNoKey"] = ("Danach mit dem Knopf „GSX-Menü“.",
                                "Then use the “GSX menu” button."),

        ["disconnectedHint"] = ("Keine Verbindung zu GSX. Läuft MSFS mit GSX? Im GSX-Panel im Sim den Remote-Control-Server einschalten.",
                                "Not connected to GSX. Is MSFS with GSX running? Enable the remote control server in GSX's in-sim panel."),

        // Standbindung
        ["notAtGate"] = ("Nicht an einer Position – GSX kann hier keine Dienste ausführen.",
                         "Not at a stand -- GSX cannot run any service here."),
        ["atGate"] = ("an Position", "at stand"),
        ["notAtGateShort"] = ("nicht an Position", "not at a stand"),
        ["serviceHint"] = ("Anklicken oder ansagen, z. B. \"request refueling\"",
                           "Click a tile or say it, e.g. \"request refueling\""),
        ["notRequestable"] = ("nicht anforderbar", "not requestable"),

        // Knoepfe im Kopf
        ["closeMenu"] = ("Menü zu", "Close menu"),
        ["reload"] = ("Neu lesen", "Reload"),
        ["mute"] = ("Stumm", "Mute"),
        ["unmute"] = ("Ton an", "Unmute"),
        ["voiceOff"] = ("Sprachsteuerung aus", "Voice control off"),

        // Weitere Einstellungen
        ["announceServices"] = ("Statuswechsel ansagen (\"Boarding complete\")",
                                "Announce status changes (\"Boarding complete\")"),
        ["muteGsx"] = ("GSX-eigene Stimme abschalten (AeroVoice übernimmt)",
                       "Turn off GSX's own voice (AeroVoice takes over)"),
        ["muteGsxHint"] = ("Schaltet GSX' \"Play audio warnings\" ab, damit nicht beide reden.",
                           "Turns off GSX's \"Play audio warnings\" so both don't talk at once."),
        ["readMenus"] = ("Rückfragen vorlesen", "Read questions aloud"),
        ["soundSettings"] = ("Windows-Sound öffnen", "Open Windows sound settings"),
        ["controllers"] = ("Erkannte Joysticks", "Detected controllers"),
        ["noControllers"] = ("keine gefunden", "none found"),
        ["about"] = ("Über", "About"),
        ["message"] = ("Meldung von GSX", "GSX message"),
        ["action"] = ("Letzte Aktion", "Last action"),
        ["port"] = ("Port", "Port"),
        ["gateRule"] = ("Standnummern nur mit dem Wort davor sagen: \"gate 130\", \"ramp 7\".",
                        "Say stand numbers with the word in front: \"gate 130\", \"ramp 7\"."),

        // Herz-Zeile
        ["heart"] = ("Erstellt mit Herz in Gifhorn von Thomas Kant",
                     "Crafted with love in Gifhorn by Thomas Kant"),

        // Über-Fenster
        ["aboutTitle"] = ("Über", "About"),
        ["version"] = ("Version", "Version"),
        ["openLogs"] = ("Logordner öffnen", "Open log folder"),
        ["noLogFolder"] = ("Es gibt noch keinen Logordner.", "There is no log folder yet."),
        ["close2"] = ("Schließen", "Close"),

        // Urheberschaft — steht im Über-Fenster und darf nicht fehlen.
        ["rightsNotice"] = ("Alle Rechte vorbehalten. Änderungen und Weitergabe nur mit " +
                            "ausdrücklicher Zustimmung von Thomas Kant.",
                            "All rights reserved. Modification and redistribution only with " +
                            "the explicit consent of Thomas Kant."),

        // Fehlermeldung
        ["errorTitle"] = ("Fehler", "Error"),
        ["errorInLog"] = ("Details stehen im Log:", "Details are in the log:"),

        // Tipp im Meldungsstreifen, wenn dieser frei ist — wechselt sich mit
        // dem Starthinweis ab. Der zuverlaessigste Weg, einen Menuepunkt zu
        // treffen: die Nummer davor sagen, die klappt in jedem Menue.
        //
        // Das Beispielwort bleibt bewusst "three", nicht "drei" — gesprochen
        // wird ausschliesslich Englisch, auch bei deutscher Oberflaeche. Ein
        // deutsches Beispiel waere hier schlicht falsch. Bewusst kurz gehalten,
        // sonst verdraengt der Tipp die Bodendienste-Kacheln.
        ["numberTip"] = ("Tipp: Nummer sagen statt Name – klappt immer, z. B. „three“.",
                         "Tip: Say the number instead of the name – always works, e.g. “three”."),

        // Ein-Instanz-Sperre — verhindert doppelte Stimme durch zwei Programme.
        ["alreadyRunning"] = ("AeroVoice läuft bereits. Es kann nur eine Instanz " +
                              "geöffnet sein, sonst wird alles doppelt vorgelesen.",
                              "AeroVoice is already running. Only one instance can be " +
                              "open, otherwise everything is read out twice."),

        // Update-Hinweis in der Kopfzeile — erscheint nur, wenn eine neuere
        // Version bereits heruntergeladen und startbereit ist.
        ["updateBadge"] = ("Update {0}", "Update {0}"),
        ["updateReadyHint"] = ("Neue Version heruntergeladen — klicken zum Installieren.",
                               "New version downloaded — click to install."),
        ["updateConfirmTitle"] = ("AeroVoice aktualisieren", "Update AeroVoice"),
        ["updateConfirm"] = ("Eine neue Version ist bereit. AeroVoice wird jetzt beendet " +
                             "und das Setup gestartet — währenddessen ist keine " +
                             "Sprachsteuerung möglich. Jetzt installieren?",
                             "A new version is ready. AeroVoice will now close and the " +
                             "setup will start — voice control is unavailable during " +
                             "that time. Install now?")
    };

    /// <summary>Aktuelle Sprache: "de" oder "en".</summary>
    public static string Language { get; set; } = "de";

    /// <summary>Wird gerufen, wenn die Sprache wechselt.</summary>
    public static event Action? Changed;

    public static void Use(string language)
    {
        if (Language == language) return;

        Language = language;
        Changed?.Invoke();
    }

    /// <summary>Der Text zum Schluessel. Unbekannte Schluessel fallen auf.</summary>
    public static string Get(string key)
    {
        if (!Table.TryGetValue(key, out var entry)) return $"[{key}]";

        return Language == "en" ? entry.En : entry.De;
    }
}
