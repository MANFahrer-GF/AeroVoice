using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GsxVoice.Gsx;

namespace GsxVoice.Dialog;

/// <summary>
/// Sprachbefehle, die ueber das reine "Dienst anfordern" hinausgehen (1.3.0):
/// Funkspruch an den Boden, Statusabfrage, SimBrief neu laden, die
/// Standard-Dienste in einem Rutsch und die direkte Gate-Wahl.
/// </summary>
public sealed partial class DialogEngine
{
    /// <summary>
    /// Die Dienste fuer "start services": Catering, Wasser, Toilette -- in
    /// dieser Reihenfolge. Betankung bewusst NICHT: die gehoert zum
    /// Flugzeug-Addon (EFB), da greift AeroVoice nicht ein.
    /// </summary>
    internal static readonly string[] TurnaroundServices =
        [GsxServiceIds.Catering, GsxServiceIds.Water, GsxServiceIds.Lavatory];

    // Wie lange auf GSX gewartet wird. Fuer Tests verkuerzbar.
    internal TimeSpan ServiceStartTimeout { get; set; } = TimeSpan.FromSeconds(20);
    internal TimeSpan QuestionTimeout { get; set; } = TimeSpan.FromSeconds(90);
    internal TimeSpan SimBriefTimeout { get; set; } = TimeSpan.FromSeconds(30);
    internal TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// So lange muss nach dem Anlaufen eines Dienstes Ruhe sein (keine offene
    /// Rueckfrage), bevor der naechste angefordert wird. GSX schickt Antwort,
    /// Menue und Dienstzustand fast gleichzeitig; eine Rueckfrage kann kurz
    /// danach erst erscheinen.
    /// </summary>
    internal TimeSpan SettleWindow { get; set; } = TimeSpan.FromSeconds(1.5);

    private int _turnaroundRunning;

    private static readonly Regex CockpitToGround = new(
        @"\b(cockpit\s+to\s+ground|ground\s*,?\s+(from\s+)?cockpit)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StatusWord = new(@"\b(status|progress)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ReloadSimBrief = new(@"\b(reload|refresh|load)\b.*\bsim\s*brief\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StartServices = new(
        @"\b(start|request|begin)\s+(all\s+)?(the\s+)?(ground\s+)?services\b|\bturnaround\s+services\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Dieselben Standwoerter wie in MenuRules, dazu "cargo" und "position" --
    // jeder Name, den AeroVoice zur Auswahl vorliest, muss sprechbar sein.
    private const string PrepareWords = MenuRules.GateWords + "|cargo|position";

    private static readonly Regex PrepareGate = new(
        @"\b(prepare|select|assign)\s+(the\s+)?(" + PrepareWords + @")\s+(?<code>.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Versucht die erweiterten Befehle. true = erledigt, der Text war einer
    /// davon. Laeuft nach der Verbindungspruefung und nach einer offenen
    /// Rueckfrage, aber VOR der Dienst-Suche: "boarding status" darf kein
    /// Boarding ausloesen.
    /// </summary>
    private async Task<bool> TryExtraCommandAsync(string text)
    {
        // Antworten auf ausdrueckliche Fragen immer sprechen (wie "read
        // services"), auch wenn "Rueckfragen vorlesen" aus ist.
        if (CockpitToGround.IsMatch(text))
        {
            Speak("Go ahead.");
            return true;
        }

        if (StatusWord.IsMatch(text))
        {
            Speak(StatusReport(FindService(text)));
            return true;
        }

        if (ReloadSimBrief.IsMatch(text))
        {
            await ReloadSimBriefAsync();
            return true;
        }

        if (StartServices.IsMatch(text))
        {
            await StartTurnaroundAsync();
            return true;
        }

        var cleaned = MenuRules.MergeLetterDigitCodes(
            MenuRules.NormalizeLetters(MenuRules.NormalizeNumbers(Regex.Replace(text, @"[.,!?]", " ").Trim())));

        if (PrepareGate.Match(cleaned) is { Success: true } gate)
        {
            await PrepareGateAsync(gate.Groups[3].Value, StripFiller(gate.Groups["code"].Value));
            return true;
        }

        return false;
    }

    // ------------------------------------------------------- Status

    /// <summary>
    /// "boarding status" -> Fortschritt dieses Dienstes; "status" allein ->
    /// alle laufenden. Die Einheit kommt immer aus progress.unit (seit GSX
    /// 4.0.19 auch ULDs oder Gepaeck bei Frachtern).
    /// </summary>
    internal string StatusReport(string? serviceId)
    {
        var board = _client.GetServices();

        if (serviceId is not null)
        {
            var name = ServiceNames.GetValueOrDefault(serviceId, serviceId);
            var service = board.FirstOrDefault(s => s.Id == serviceId);

            return service is null
                ? $"{name} is not available on this aircraft."
                : $"{name}: {DescribeState(service)}.";
        }

        var active = board.Where(s => s.StateRaw is GsxServiceState.Requested
                                          or GsxServiceState.Performing
                                          or GsxServiceState.Completing).ToList();

        return active.Count == 0
            ? "No services in progress."
            : string.Join(" ", active.Select(s =>
                $"{ServiceNames.GetValueOrDefault(s.Id, s.DisplayName)}: {DescribeState(s)}."));
    }

    private static string DescribeState(GsxService s)
    {
        if (s.StateRaw is GsxServiceState.Performing or GsxServiceState.Completing &&
            s.Progress is { Total: > 0 } p)
            return p.Unit is "%"
                ? $"{p.Current:0} percent"
                : $"{p.Current:0} of {p.Total:0}{SpokenUnit(p.Unit)}";

        if (s.Waiting) return "waiting";

        return s.StateRaw switch
        {
            GsxServiceState.Available => "not requested yet",
            GsxServiceState.Unavailable => "not possible right now",
            GsxServiceState.Bypassed => "skipped",
            GsxServiceState.Requested => "requested",
            GsxServiceState.Performing => "in progress",
            GsxServiceState.Completing => "finishing",
            GsxServiceState.Completed => "completed",
            _ => s.StateText ?? s.State
        };
    }

    private static string SpokenUnit(string? unit) => unit?.Trim().ToLowerInvariant() switch
    {
        "pax" => " passengers",
        "uld" or "ulds" => " containers",
        null or "" => "",
        var u => " " + u
    };

    // ------------------------------------------------------- SimBrief

    private async Task ReloadSimBriefAsync()
    {
        var before = _client.State["simbrief"]?["gen"]?.ToString();

        var result = await _client.CallAsync(GsxVerbs.CommandRun, new JsonObject { ["command"] = "RELOAD_SIMBRIEF" });

        if (result is null)
        {
            Speak("GSX did not answer.");
            return;
        }

        if (result["ok"]?.GetValue<bool>() != true)
        {
            Speak("SimBrief reload refused.");
            Log?.Invoke($"RELOAD_SIMBRIEF refused: {result["error"]?.ToJsonString()}");
            return;
        }

        LastReply = "Reloading SimBrief ...";

        // Fertig ist der Reload, wenn simbrief.gen hochzaehlt (§8.4).
        var until = DateTime.UtcNow + SimBriefTimeout;
        while (DateTime.UtcNow < until)
        {
            var simbrief = _client.State["simbrief"];
            if (simbrief?["gen"]?.ToString() is { } gen && gen != before)
            {
                var error = simbrief["error"]?.ToString();
                Speak(simbrief["status"]?.ToString() != "error"
                    ? "SimBrief flight plan loaded."
                    : string.IsNullOrWhiteSpace(error) ? "SimBrief error." : "SimBrief error. " + error);
                return;
            }

            await Task.Delay(PollInterval);
        }

        Speak("SimBrief did not finish loading.");
    }

    // ------------------------------------------------------- start services

    /// <summary>
    /// Fordert Catering, Wasser und Toilette nacheinander an. Nacheinander,
    /// weil GSX jeden Dienst ueber sein eigenes Menue abwickelt
    /// (service.trigger skriptet das Live-Menue): erst wenn der eine
    /// angelaufen ist und keine Rueckfrage mehr offen ist, kommt der naechste.
    /// </summary>
    private async Task StartTurnaroundAsync()
    {
        if (!_client.AtGate)
        {
            Speak("Not at a stand. Ground services are unavailable here.");
            return;
        }

        var board = _client.GetServices();
        var todo = TurnaroundServices
            .Select(id => board.FirstOrDefault(s => s.Id == id))
            .Where(s => s is { CanTrigger: true })
            .Select(s => s!.Id)
            .ToList();

        if (todo.Count == 0)
        {
            Speak("No services to start right now.");
            return;
        }

        if (Interlocked.Exchange(ref _turnaroundRunning, 1) == 1)
        {
            Speak("Services are already being started.");
            return;
        }

        try
        {
            Speak("Starting " + JoinNames(todo) + ".");

            var failed = new List<string>();

            for (var i = 0; i < todo.Count; i++)
            {
                var id = todo[i];

                if (GsxUnavailableReason() is { } reason)
                {
                    Speak(reason + Leftover(failed, todo.Skip(i).ToList()));
                    return;
                }

                // Laeuft er inzwischen schon (Pilot hat ihn selbst angefordert),
                // ist das kein Fehler -- einfach weiter.
                if (_client.GetServices().FirstOrDefault(s => s.Id == id) is not { CanTrigger: true }) continue;

                var result = await _client.CallAsync(GsxVerbs.ServiceTrigger, new JsonObject { ["service"] = id });

                if (result?["ok"]?.GetValue<bool>() != true)
                {
                    Log?.Invoke($"{id} refused: {result?["error"]?.ToJsonString() ?? "no answer"}");
                    failed.Add(id);
                    continue;
                }

                // GSX quittiert sofort; ob der Dienst angelaufen ist, zeigt
                // erst der Dienstzustand (§10: "watch services patches").
                // Dazwischen kann GSX eine oder mehrere Rueckfragen stellen:
                // jede abwarten (sonst skriptet der naechste service.trigger
                // das Menue ueber sie hinweg), danach wieder die volle
                // Anlauf-Frist. Gescheitert ist der Dienst erst, wenn die Frist
                // ohne offene Frage verstreicht.
                for (var round = 0; ; round++)
                {
                    var outcome = await WaitUntilServiceStartedAsync(id);

                    if (!await WaitUntilNoQuestionAsync())
                    {
                        // Der aktuelle Dienst ist nicht gescheitert, er wartet
                        // auf die Antwort des Piloten.
                        var name = ServiceNames.GetValueOrDefault(id, id).ToLowerInvariant();
                        Speak($"GSX is waiting for your answer on {name}." + Leftover(failed, todo.Skip(i + 1).ToList()));
                        return;
                    }

                    var running = _client.GetServices().FirstOrDefault(x => x.Id == id) is not { StateRaw: GsxServiceState.Available };
                    if (running || outcome == StartOutcome.Started) break;

                    if (outcome == StartOutcome.TimedOut || round >= 5)
                    {
                        failed.Add(id);
                        break;
                    }
                }
            }

            if (failed.Count > 0)
                Speak($"Could not start {JoinNames(failed)}.");
        }
        finally
        {
            Interlocked.Exchange(ref _turnaroundRunning, 0);
        }
    }

    /// <summary>Wie das Warten auf den Anlauf eines Dienstes endete.</summary>
    private enum StartOutcome { Started, Question, TimedOut }

    /// <summary>
    /// Wartet, bis der Dienst nicht mehr "available" ist. Solange GSX eine
    /// Rueckfrage zeigt, laeuft die Frist nicht -- die Antwort des Piloten
    /// darf dauern.
    /// </summary>
    private async Task<StartOutcome> WaitUntilServiceStartedAsync(string id)
    {
        var until = DateTime.UtcNow + ServiceStartTimeout;
        while (true)
        {
            var s = _client.GetServices().FirstOrDefault(x => x.Id == id);
            if (s is not null && s.StateRaw != GsxServiceState.Available) return StartOutcome.Started;
            if (QuestionOpen()) return StartOutcome.Question;   // weiter in WaitUntilNoQuestionAsync
            if (DateTime.UtcNow >= until) return StartOutcome.TimedOut;
            await Task.Delay(PollInterval);
        }
    }

    /// <summary>Was nach einem Abbruch noch zu sagen ist: Abgelehntes und Offenes.</summary>
    private static string Leftover(IReadOnlyList<string> failed, IReadOnlyList<string> rest)
    {
        var text = "";
        if (failed.Count > 0) text += $" Could not start {JoinNames(failed)}.";
        if (rest.Count > 0) text += $" Request {JoinNames(rest)} yourself afterwards.";
        return text;
    }

    /// <summary>
    /// Wartet, bis fuer ein volles <see cref="SettleWindow"/> keine Rueckfrage
    /// offen ist -- gelesen am rohen GSX-Zustand, nicht an Pending (das setzt
    /// das Hauptfenster erst nach seiner eigenen Beruhigungszeit). false, wenn
    /// die Frage nach <see cref="QuestionTimeout"/> noch offen ist.
    /// </summary>
    private async Task<bool> WaitUntilNoQuestionAsync()
    {
        var until = DateTime.UtcNow + SettleWindow + QuestionTimeout;
        var quietSince = DateTime.UtcNow;

        while (true)
        {
            if (QuestionOpen()) quietSince = DateTime.UtcNow;
            else if (DateTime.UtcNow - quietSince >= SettleWindow) return true;

            if (DateTime.UtcNow >= until) return false;
            await Task.Delay(PollInterval);
        }
    }

    private bool QuestionOpen()
    {
        var shown = _client.State["menuShown"]?.GetValue<bool>() ?? false;
        return Question.From(_client.State["menu"], shown) is { NeedsAnswer: true };
    }

    private static string JoinNames(IReadOnlyList<string> ids)
    {
        var names = ids.Select(id => ServiceNames.GetValueOrDefault(id, id).ToLowerInvariant()).ToList();
        return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    }

    // ------------------------------------------------------- Gate direkt

    private async Task PrepareGateAsync(string keyword, string spokenCode)
    {
        // Ohne die Faehigkeit "gate" (aeltere GSX-Version) gar nicht erst versuchen.
        if (_client.Capabilities.Count > 0 && !_client.Capabilities.Contains("gate"))
        {
            Speak("This GSX version cannot prepare a gate directly. Please use the GSX menu.");
            return;
        }

        var parkings = _client.State["handlerData"]?["airport"]?["parkings"] as JsonArray;

        if (parkings is null || parkings.Count == 0)
        {
            Speak("No airport loaded yet.");
            return;
        }

        var (match, candidates) = GateMatcher.Find(parkings, keyword, spokenCode);

        if (match is null)
        {
            Speak(candidates.Count switch
            {
                0 => $"{Capitalize(keyword)} {spokenCode.Trim().ToUpperInvariant()} not found at this airport.",
                1 => $"Several stands are named {candidates[0]}. Please choose in the GSX menu.",
                // Nur anbieten, was sich mit "prepare <wort> ..." auch sagen laesst.
                > 3 when candidates.Take(3).All(Speakable) =>
                    "Several stands match, for example: " + string.Join(", ", candidates.Take(3)) +
                    ". Please be more specific or choose in the GSX menu.",
                _ when candidates.All(Speakable) =>
                    "Several stands match. Say one of: " + string.Join(", ", candidates) + ".",
                _ => "Several stands match. Please choose in the GSX menu."
            });
            return;
        }

        var name = GateMatcher.DisplayName(match);

        // Erst ein Bezeichner, der unter den parkings eindeutig ist; meldet
        // GSX trotzdem "ambiguous" (seine Suche filtert wie die Live-Suche),
        // mit dem naechstgenaueren neu senden -- die Nummer als Zahl zuerst
        // (§8.14: "re-send with a more specific id").
        var ids = GateMatcher.Identifiers(match, parkings);
        JsonObject? result = null;
        for (var n = 0; n < ids.Count; n++)
        {
            result = await _client.CallAsync(GsxVerbs.GateSelect, new JsonObject { ["gate"] = ids[n].DeepClone() });
            if (result?["error"]?["code"]?.ToString() != "ambiguous") break;
        }

        if (result is null)
        {
            Speak("GSX did not answer.");
            return;
        }

        if (result["ok"]?.GetValue<bool>() == true)
        {
            var tooSmall = result["payload"]?["warnings"] is JsonArray w &&
                           w.Any(x => x?.ToString() == "too_small");
            Speak(tooSmall
                ? $"{name} prepared, but it may be too small for this aircraft."
                : $"{name} prepared.");
            return;
        }

        // Kein automatisches revokeServices/force: einen laufenden Aufbau
        // abzureissen oder einer KI das Gate wegzunehmen entscheidet der Pilot
        // im GSX-Menue selbst.
        var error = result["error"];
        Speak(error?["code"]?.ToString() switch
        {
            "already_parked" => $"You are already parked at {name}.",
            "already_selected" => $"{name} is already prepared.",
            "services_active" => "Ground services are active at your current stand. Gate not changed.",
            "assigned_to_other" => $"{name} is occupied by other traffic.",
            "no_airport" => "No airport loaded yet.",
            // Alle eindeutigen Bezeichner probiert: denselben Stand nicht
            // erneut zur Auswahl anbieten, das waere eine Schleife.
            "ambiguous" => $"{name} cannot be selected by voice here. Please choose it in the GSX menu.",
            "not_found" => $"{name} not found at this airport.",
            "gsx_not_running" => "GSX is not ready yet.",
            _ => $"GSX could not prepare {name}. Please use the GSX menu."
        });
    }

    private static readonly Regex Filler = new(@"(\s+(please|thanks|thank\s+you|now))+\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>"twelve please" -> "twelve": Hoeflichkeit gehoert nicht zum Code.</summary>
    internal static string StripFiller(string code) => Filler.Replace(" " + code, "").Trim();

    private static readonly Regex SpeakableName = new(@"^(" + PrepareWords + @")\s+\S",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static bool Speakable(string name) => SpeakableName.IsMatch(name.Trim());

    private static string Capitalize(string s) =>
        s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
}

/// <summary>
/// Ordnet einen gesprochenen Standcode einem Eintrag aus
/// handlerData.airport.parkings zu (§8.13/§8.14). Verglichen wird stufenweise:
/// erst, was der Pilot sieht und hoert (uiName, uiGateName), dann "gate",
/// zuletzt die Szenerie-Namen (bglName, number). Szenerien nennen ein Gate
/// intern oft "PARKING 12" -- gleichrangig verglichen, waere "parking twelve"
/// dann nie eindeutig. Kein Feld wird vorausgesetzt (§13).
/// </summary>
public static class GateMatcher
{
    private static readonly bool[] Passes = [false, true];

    private static readonly string[][] Tiers =
    [
        ["uiName", "uiGateName"],
        ["gate"],
        ["bglName", "number"]
    ];

    public static (JsonObject? Match, IReadOnlyList<string> Candidates) Find(
        JsonArray parkings, string keyword, string spokenCode)
    {
        if (Norm(spokenCode, false).Length == 0) return (null, []);

        var all = parkings.OfType<JsonObject>().ToList();

        foreach (var fields in Tiers)
        {
            // "gate 12" soll "Gate 12" treffen, nicht zugleich "Parking 12".
            // Je Abgleich erst exakt mit Nullen, dann ohne fuehrende Nullen:
            // "Gate 05" neben "Gate 5" bleibt erreichbar, "Gate 01A" trifft "one alpha".
            List<JsonObject>? hit = null;
            foreach (var strip in Passes)
            {
                var qualified = Norm(keyword, strip) + Norm(spokenCode, strip);
                var exact = all.Where(p => Keys(p, fields, strip).Contains(qualified)).ToList();
                if (exact.Count > 0) { hit = exact; break; }
            }

            if (hit is null)
                foreach (var strip in Passes)
                {
                    var code = Norm(spokenCode, strip);
                    var loose = all.Where(p => Keys(p, fields, strip).Contains(code)).ToList();
                    if (loose.Count > 0) { hit = loose; break; }
                }

            if (hit is { Count: 1 }) return (hit[0], []);

            // Mehrdeutig zaehlt nach Eintraegen, nicht nach Namen.
            if (hit is { Count: > 1 })
                return (null, hit.Select(DisplayName).Distinct().ToList());
        }

        return (null, []);
    }

    /// <summary>Was angesagt wird: der Name, den GSX dem Piloten zeigt, sonst das naechstbeste Feld.</summary>
    public static string DisplayName(JsonObject p) =>
        First(p, "uiName", "uiGateName", "gate", "bglName", "number") ?? "this stand";

    /// <summary>
    /// Was an gate.select gehen kann, beste Wahl zuerst: nur Identitaetsfelder
    /// des gefundenen Eintrags (nie das Gesprochene), und nur solche, deren
    /// Wert unter allen parkings genau einmal vorkommt. number geht als Zahl.
    /// </summary>
    public static IReadOnlyList<JsonNode> Identifiers(JsonObject p, JsonArray parkings)
    {
        var all = parkings.OfType<JsonObject>().ToList();
        var result = new List<JsonNode>();

        // Reihenfolge: der angezeigte Name (normaler Fall), dann nach
        // Genauigkeit -- die Nummer ist exakt, Teilnamen wie "A12" sind fuer
        // GSX' Suche unschaerfer als "Gate A12".
        foreach (var field in new[] { "uiName", "number", "bglName", "uiGateName", "gate" })
        {
            var value = p[field];
            var text = value?.ToString();
            if (string.IsNullOrWhiteSpace(text)) continue;

            var unique = all.Count(x => string.Equals(x[field]?.ToString(), text, StringComparison.OrdinalIgnoreCase)) == 1;
            if (unique) result.Add(value!.DeepClone());
        }

        // Notfalls das beste vorhandene Feld, auch wenn es nicht eindeutig ist.
        if (result.Count == 0 && First(p, "uiName", "uiGateName", "bglName", "gate") is { } any)
            result.Add(JsonValue.Create(any)!);
        else if (result.Count == 0 && p["number"] is { } num)
            result.Add(num.DeepClone());

        return result;
    }

    private static string? First(JsonObject p, params string[] fields) =>
        fields.Select(f => p[f]?.ToString()).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static HashSet<string> Keys(JsonObject p, string[] fields, bool strip)
    {
        var keys = new HashSet<string>();

        foreach (var field in fields)
        {
            var raw = p[field]?.ToString();
            if (string.IsNullOrWhiteSpace(raw)) continue;

            keys.Add(Norm(raw, strip));

            var words = Regex.Split(raw, @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).ToList();

            // Das letzte Wort allein: "Gate A12" -> "a12", "Parking 12" -> "12".
            // Ohne Ziffer nur, wenn der Name gar keine Nummer hat -- sonst traefe
            // "prepare stand cargo" den Stand "B 12 Cargo".
            var last = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Last();
            if (HasDigit(last) || !words.Any(HasDigit)) keys.Add(Norm(last, strip));

            // Echte GSX-Profile haengen Woerter an ("B 12 Cargo") oder trennen
            // Buchstabe und Nummer ("A 12"). Darum auch die letzte Nummer allein und
            // mit dem Wort davor ("A 12" -> "a12", "B 12 Cargo" -> "b12"). Nur die
            // letzte: bei "Apron 2 Stand 15" ist "apron2" ein Bruchstueck ohne Standnummer.
            var lastNumber = words.FindLastIndex(HasDigit);
            if (lastNumber >= 0)
            {
                keys.Add(Norm(words[lastNumber], strip));
                if (lastNumber > 0 && !HasDigit(words[lastNumber - 1]))
                    keys.Add(Norm(words[lastNumber - 1] + words[lastNumber], strip));
            }
        }

        return keys;
    }

    private static bool HasDigit(string s) => s.Any(char.IsDigit);

    // strip: fuehrende Nullen weglassen (GSX zeigt "Gate 01A", gesprochen wird "gate one alpha").
    private static string Norm(string s, bool strip)
    {
        var n = new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return strip ? Regex.Replace(n, @"(?<!\d)0+(?=\d)", "") : n;
    }
}
