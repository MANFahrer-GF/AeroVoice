using System.Linq;
using System.Collections.Generic;
using GsxVoice.Gsx;
using GsxVoice.Voice;

namespace GsxVoice.Dialog;

/// <summary>
/// Bringt GSX und Sprache zusammen.
///
/// Zwei Richtungen:
///   GSX -> Mensch: Rueckfragen und wichtige Statuswechsel werden vorgelesen.
///   Mensch -> GSX: gesprochene Kommandos werden zu Verben der Remote API.
///
/// Bewusst NICHT vollautomatisch: bei einer echten Entscheidung -- allen voran
/// der Pushback-Richtung -- fragt das Programm und wartet. Eine Automatik, die
/// einen Schlepper in die falsche Richtung schickt, ist schlimmer als gar keine.
/// </summary>
public sealed partial class DialogEngine
{
    private readonly GsxClient _client;
    private readonly IVoice _voice;

    public event Action<string>? Log;

    /// <summary>Die offene Rueckfrage, auf die eine Antwort erwartet wird.</summary>
    public Question? Pending { get; private set; }

    /// <summary>Zuletzt verstandenes Wort -- fuer die Anzeige.</summary>
    public string LastHeard { get; private set; } = "";

    /// <summary>Zuletzt gesprochene Antwort -- fuer die GSX-Zeile in der Anzeige.</summary>
    public string LastReply { get; private set; } = "";

    /// <summary>Ob auf gesprochene Kommandos ueberhaupt reagiert wird.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Statuswechsel ansagen ("Boarding complete").</summary>
    public bool AnnounceServices { get; set; } = true;

    /// <summary>Rueckfragen vorlesen. Aus heisst: nur anzeigen.</summary>
    public bool ReadMenus { get; set; } = true;

    // Zuletzt vorgelesene Frage, damit dieselbe nicht mehrfach angesagt wird.
    private string _announced = "";
    private string _skipped = "";

    // Der zuletzt gemeldete Zustand je Service, um nur Wechsel anzusagen.
    private readonly Dictionary<string, string> _serviceStates = new();

    /// <summary>
    /// Gesprochene Kommandos, die immer gelten -- unabhaengig von einer Frage.
    /// Die Service-IDs kommen aus Anhang B des Entwicklerhandbuchs.
    /// </summary>
    private static readonly (string Word, string ServiceId)[] Commands =
    [
        // Lange Wendungen zuerst. Ein Erkenner, der auf eine feste Liste
        // hoert, trifft "request refueling" um Laengen sicherer als "refuel":
        // je mehr Silben, desto weniger laesst sich verwechseln. Die kurzen
        // Formen bleiben zusaetzlich drin, fuer den, der es eilig hat.
        ("request refueling", GsxServiceIds.Refueling),
        ("request boarding", GsxServiceIds.Boarding),
        ("request deboarding", GsxServiceIds.Deboarding),
        ("request catering", GsxServiceIds.Catering),
        ("request pushback", GsxServiceIds.Departure),
        ("request jetway", GsxServiceIds.OperateJetways),
        ("request stairs", GsxServiceIds.OperateStairs),
        ("request ground power", GsxServiceIds.Gpu),
        ("request de-icing", GsxServiceIds.DeIce),
        ("request water service", GsxServiceIds.Water),
        ("request lavatory service", GsxServiceIds.Lavatory),
        ("request cabin cleaning", GsxServiceIds.Cleaning),

        ("refueling", GsxServiceIds.Refueling),
        ("boarding", GsxServiceIds.Boarding),
        ("deboarding", GsxServiceIds.Deboarding),
        ("catering", GsxServiceIds.Catering),
        ("pushback", GsxServiceIds.Departure),
        ("jetway", GsxServiceIds.OperateJetways),
        ("stairs", GsxServiceIds.OperateStairs),
        ("ground power", GsxServiceIds.Gpu),
        ("de-icing", GsxServiceIds.DeIce),
        ("water service", GsxServiceIds.Water),
        ("lavatory service", GsxServiceIds.Lavatory),
        ("cabin cleaning", GsxServiceIds.Cleaning)
    ];

    /// <summary>Wie ein Service angesagt wird.</summary>
    private static readonly Dictionary<string, string> ServiceNames = new()
    {
        [GsxServiceIds.Refueling] = "Refueling",
        [GsxServiceIds.Boarding] = "Boarding",
        [GsxServiceIds.Deboarding] = "Deboarding",
        [GsxServiceIds.Catering] = "Catering",
        [GsxServiceIds.Departure] = "Pushback",
        [GsxServiceIds.OperateJetways] = "Jetway",
        [GsxServiceIds.OperateStairs] = "Stairs",
        [GsxServiceIds.Gpu] = "Ground power",
        [GsxServiceIds.DeIce] = "De-icing",
        [GsxServiceIds.Water] = "Water",
        [GsxServiceIds.Lavatory] = "Lavatory",
        [GsxServiceIds.Cleaning] = "Cleaning"
    };

    // Der Fingerabdruck der Frage, die offen war, als die Aufnahme endete --
    // nicht zwangsweise mehr dieselbe wie die, die bei Eintreffen der
    // fertigen Umschrift offen ist. Siehe OnHeard.
    private string _pendingSignatureAtListen = "";

    public DialogEngine(GsxClient client, IVoice voice)
    {
        _client = client;
        _voice = voice;
        _voice.Heard += OnHeard;
        _voice.Transcribing += () => _pendingSignatureAtListen = Pending?.Signature ?? "";
    }

    /// <summary>
    /// Was immer gesagt werden darf.
    ///
    /// Die Zahlen sind bewusst dabei, auch wenn gerade keine Frage offen ist:
    /// auf diesem System trifft der Erkenner Zahlwoerter zuverlaessig, kurze
    /// Fachwoerter dagegen kaum. Also laesst sich AUCH das Dienstemenue per
    /// Nummer bedienen -- genau die Nummer, die im Board links steht.
    /// </summary>
    public IEnumerable<string> BaseVocabulary =>
        Commands.Select(c => c.Word)
            .Concat(MenuRules.Numbers)
            .Concat(MenuRules.Numbers.Select(n => "number " + n))
            .Concat(MenuRules.Numbers.Select(n => "service " + n))
            .Concat(["read services", "what is available", "say again"])
            .Distinct();

    // ------------------------------------------------------ GSX -> Mensch

    /// <summary>
    /// Wird nach jeder Zustandsaenderung aufgerufen. <paramref name="menu"/> ist
    /// der beruhigte Menuestand aus der Anzeige -- absichtlich nicht der rohe:
    /// GSX schickt beim Durchfahren eines Menues Zwischenstaende, und die will
    /// niemand vorgelesen bekommen.
    /// </summary>
    public void Update(System.Text.Json.Nodes.JsonNode? menu, bool menuShown)
    {
        AnnounceServiceChanges();

        var question = Question.From(menu, menuShown);

        if (question is null || !question.NeedsAnswer)
        {
            // Warum ein Menue nicht vorgelesen wurde, muss nachvollziehbar
            // sein -- sonst sucht man den Fehler an der falschen Stelle.
            if (question is not null && question.Signature != _skipped)
            {
                _skipped = question.Signature;
                Log?.Invoke($"Menu \"{question.Title}\" is not treated as a question " +
                            $"({question.Entries.Count} entries) -- nothing announced.");
            }

            if (Pending is not null)
            {
                Pending = null;
                _voice.SetQuestionPrompt("");
            }

            // Der Merker "schon vorgelesen" gilt nur, solange das Menue offen
            // ist. Ohne diese Zeile blieb er auf der zuletzt gesehenen Frage
            // stehen -- kam GENAU dieselbe Frage spaeter zurueck (Menue zu
            // und wieder auf, z. B. nach einem kurzen Druck auf die
            // Sprechtaste, der nur die Ansage abbricht), erkannte Update()
            // sie faelschlich als "schon behandelt" und blieb fortan stumm
            // UND taub -- bis zum Neustart, denn nichts anderes setzt diesen
            // Merker je zurueck.
            _announced = "";
            return;
        }

        if (question.Signature == _announced) return;

        _announced = question.Signature;
        Pending = question;

        // Whisper auf genau diese Frage einstimmen -- allen voran die
        // tatsaechlichen Standnummern, die zur Bauzeit niemand kennen konnte.
        _voice.SetQuestionPrompt(question.RecognitionHint());

        var prompt = question.SpokenPrompt();
        Log?.Invoke($"GSX asks: {prompt}");

        if (ReadMenus) Speak(prompt);
    }

    /// <summary>Sagt an, wenn ein Service fertig wird oder anfaengt zu warten.</summary>
    private void AnnounceServiceChanges()
    {
        foreach (var service in _client.GetServices())
        {
            var current = service.Waiting ? "waiting" : service.State;

            if (!_serviceStates.TryGetValue(service.Id, out var previous))
            {
                // Beim ersten Mal nur merken, nicht ansagen -- sonst redet das
                // Programm beim Verbinden den ganzen Zustand herunter.
                _serviceStates[service.Id] = current;
                continue;
            }

            if (previous == current) continue;
            _serviceStates[service.Id] = current;

            var name = ServiceNames.GetValueOrDefault(service.Id, service.DisplayName);

            var sentence = current switch
            {
                "completed" => $"{name} complete.",
                "performing" when previous is "requested" => $"{name} in progress.",
                "waiting" => $"{name} is waiting.",
                _ => null
            };

            if (sentence is null) continue;

            Log?.Invoke("Announced: " + sentence);
            if (AnnounceServices) _voice.Say(sentence);
        }
    }

    // ------------------------------------------------------ Mensch -> GSX

    private async void OnHeard(string text)
    {
        if (!Enabled) return;

        LastHeard = text;
        Log?.Invoke($"Heard: \"{text}\"");

        try
        {
            // "say again" geht auch ohne Verbindung -- aber nur ohne offene
            // Rueckfrage. Mit offener Frage bleibt es beim alten Weg ueber
            // AnswerAsync, damit keine alte nummerierte Ansage zur offenen
            // Frage vorgelesen wird.
            if (Pending is null && text.Equals("say again", StringComparison.OrdinalIgnoreCase))
            {
                _voice.Say(_lastSpoken);
                return;
            }

            // Erst die Verbindung, dann alles andere -- auch vor einer offenen
            // Rueckfrage: ohne Verbindung erreicht keine Antwort GSX, sie zu
            // bestaetigen waere gelogen. Und ohne Verbindung ist der Zustand
            // leer: AtGate waere immer false (frueher kam deshalb "Not at a
            // stand"), Nummern liessen sich nicht aufloesen.
            if (GsxUnavailableReason() is { } reason)
            {
                Reply(reason);
                Log?.Invoke($"\"{text}\" refused -- {reason}");
                return;
            }

            // Steht eine Rueckfrage an, gilt die Antwort ihr -- und nur ihr.
            if (Pending is { } question)
            {
                // Zwischen Loslassen der Sprechtaste und fertiger Umschrift
                // kann GSX laengst eine neue Frage zeigen -- vor allem bei
                // einem groesseren Whisper-Modell dauert die Umschrift
                // spuerbar. Passt die jetzt offene Frage nicht mehr zu der,
                // die beim Sprechen offen war, gilt die Antwort nicht mehr:
                // sie auf die falsche, neue Frage anzuwenden waere schlimmer
                // als sie zu verwerfen und erneut zu fragen.
                if (question.Signature != _pendingSignatureAtListen)
                {
                    Log?.Invoke($"\"{text}\" was meant for an earlier question -- " +
                                "GSX has moved on since, ignoring it.");
                    return;
                }

                await AnswerAsync(question, text);
                return;
            }

            // "read services" -- das Board vorlesen, damit man die Nummern hat.
            if (text.Contains("read services", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("what is available", StringComparison.OrdinalIgnoreCase))
            {
                ReadServiceBoard();
                return;
            }

            if (await TryExtraCommandAsync(text)) return;

            var serviceId = FindService(text) ?? ServiceAtNumber(text);

            if (serviceId is null)
            {
                Log?.Invoke($"\"{text}\" is not a known command.");
                Reply("Say again?");
                return;
            }

            var command = (Word: text, ServiceId: serviceId);

            var service = _client.GetServices().FirstOrDefault(s => s.Id == command.ServiceId);
            var name = ServiceNames.GetValueOrDefault(command.ServiceId, command.ServiceId);

            // Ohne Standplatz laeuft bei GSX nichts. Das hier abzufangen ist
            // ehrlicher, als den Befehl abzuschicken und ihn wortlos
            // versanden zu lassen.
            if (!_client.AtGate)
            {
                Reply("Not at a stand. Ground services are unavailable here.");
                Log?.Invoke($"{command.ServiceId} refused -- the airplane is not at a stand.");
                return;
            }

            if (service is null)
            {
                Reply($"{name} is not available on this aircraft.");
                return;
            }

            if (!service.CanTrigger)
            {
                Reply($"{name} cannot be requested right now.");
                Log?.Invoke($"{command.ServiceId} refused -- state {service.State}.");
                return;
            }

            // Nur ANZEIGEN, nicht laut bestaetigen. Der Nutzer hat das Kommando
            // gerade selbst gesprochen, GSX quittiert es mit eigener Stimme, und
            // gleich folgt ohnehin die Statusansage ("in progress"). Ein
            // gesprochenes "requested" obendrauf war die doppelte Stimme, ueber
            // die sich beim Fliegen niemand freut.
            LastReply = $"{name} requested.";
            await _client.TriggerServiceAsync(command.ServiceId);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"Error while handling \"{text}\": {ex.Message}");
        }
    }

    /// <summary>
    /// Sucht den gemeinten Dienst in einem frei gesprochenen Satz.
    ///
    /// Verglichen wird auf Wortstaemme, nicht auf ganze Saetze: "start the
    /// refueling please" enthaelt "refuel", und mehr braucht es nicht. So
    /// bleibt man beim natuerlichen Sprechen, statt Formeln auswendig zu lernen.
    /// Passen mehrere Dienste, passiert nichts -- lieber nachfragen.
    /// </summary>
    private static string? FindService(string text)
    {
        var words = MenuRules.Tokenize(text);
        if (words.Length == 0) return null;

        var hits = new HashSet<string>();

        foreach (var (stems, serviceId) in ServiceStems)
            if (stems.Any(stem => words.Any(w => w.StartsWith(stem, StringComparison.Ordinal))))
                hits.Add(serviceId);

        return hits.Count == 1 ? hits.First() : null;
    }

    /// <summary>
    /// Wortstaemme je Dienst. Bewusst kurz gehalten: "refuel" deckt refuel,
    /// refueling und refuelling ab.
    /// </summary>
    private static readonly (string[] Stems, string ServiceId)[] ServiceStems =
    [
        (["refuel", "fuel"], GsxServiceIds.Refueling),
        (["deboard", "disembark", "unload"], GsxServiceIds.Deboarding),
        (["board", "embark"], GsxServiceIds.Boarding),
        (["cater"], GsxServiceIds.Catering),
        (["pushback", "push", "tug"], GsxServiceIds.Departure),
        (["jetway", "jetbridge", "bridge"], GsxServiceIds.OperateJetways),
        (["stair"], GsxServiceIds.OperateStairs),
        (["gpu", "ground power", "power"], GsxServiceIds.Gpu),
        (["deice", "de-ice", "icing", "ice"], GsxServiceIds.DeIce),
        (["water"], GsxServiceIds.Water),
        (["lavatory", "lav", "toilet"], GsxServiceIds.Lavatory),
        (["clean"], GsxServiceIds.Cleaning)
    ];

    /// <summary>
    /// Deutet "number three" oder "service three" als Position im Board --
    /// dieselbe Nummer, die auf dem Bildschirm vor dem Dienst steht.
    /// </summary>
    private string? ServiceAtNumber(string text)
    {
        var spoken = text.Trim();

        foreach (var prefix in new[] { "number ", "service " })
            if (spoken.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                spoken = spoken[prefix.Length..].Trim();

        var index = Array.FindIndex(MenuRules.Numbers,
            n => string.Equals(n, spoken, StringComparison.OrdinalIgnoreCase));

        if (index < 0) return null;

        var board = _client.GetServices();
        return index < board.Count ? board[index].Id : null;
    }

    /// <summary>Gleicher Wortlaut wie der Hinweis im Meldungsstreifen (Texts "disconnectedHint", EN).</summary>
    internal const string NotConnectedText =
        "Not connected to GSX. Is MSFS with GSX running? Enable the remote control server in GSX's in-sim panel.";

    /// <summary>
    /// Warum GSX gerade gar nicht erreichbar ist -- oder null, wenn die
    /// Verbindung steht und GSX laeuft. Kommt in OnHeard vor allem ausser
    /// "say again" ohne offene Rueckfrage.
    /// </summary>
    private string? GsxUnavailableReason() =>
        !_client.IsConnected
            ? NotConnectedText
            : !_client.GsxRunning
                ? "GSX is not ready yet."
                : null;

    /// <summary>Liest die anforderbaren Dienste mit ihren Nummern vor.</summary>
    private void ReadServiceBoard()
    {
        var board = _client.GetServices();
        var options = new List<string>();

        for (var i = 0; i < board.Count && i < MenuRules.Numbers.Length; i++)
        {
            if (!board[i].CanTrigger) continue;

            var name = ServiceNames.GetValueOrDefault(board[i].Id, board[i].DisplayName);
            options.Add($"{MenuRules.Numbers[i]}: {name}");
        }

        Speak(options.Count > 0
            ? "Available: " + string.Join(". ", options) + "."
            : "No services can be requested right now.");
    }

    private string _lastSpoken = "";

    /// <summary>Sagt etwas und merkt es sich fuer "say again".</summary>
    private void Speak(string text)
    {
        _lastSpoken = text;
        LastReply = text;
        Log?.Invoke("Announced: " + text);
        _voice.Say(text);
    }

    /// <summary>
    /// Eine kurze Antwort im Sprachdialog -- immer angezeigt, gesprochen nur,
    /// wenn das Vorlesen an ist. Gehoert also zum selben Schalter wie das
    /// Vorlesen der Menuepunkte.
    /// </summary>
    private void Reply(string text)
    {
        LastReply = text;
        if (ReadMenus) _voice.Say(text);
    }

    private async Task AnswerAsync(Question question, string text)
    {
        // Immer gegen den AKTUELLEN Menuestand aufloesen, nie gegen einen
        // gemerkten Index -- die Positionen aendern sich staendig.
        var index = MenuRules.Resolve(question.Entries, question.Disabled, text);

        if (index < 0)
        {
            // Ein Zahlwort vor dem Eintrag ("number three") trifft IMMER --
            // anders als ein Stichwort, das je nach Menuetext einmal reicht
            // und einmal nicht. Dieser Hinweis ist deshalb absichtlich immer
            // derselbe kurze Satz, keine Fehleranalyse.
            Reply("Didn't catch that -- try the number instead.");
            Log?.Invoke($"\"{text}\" did not match one single menu entry.");
            return;
        }

        Log?.Invoke($"Answering with menu.pick {index} ({question.Entries[index]}).");
        Reply(MenuRules.Describe(question.Entries[index]));

        Pending = null;
        _voice.SetQuestionPrompt("");

        await _client.PickMenuAsync(index);
    }
}
