using System.Text.Json.Nodes;
using GsxVoice.Dialog;
using GsxVoice.Gsx;
using GsxVoice.Voice;
using Xunit;

namespace AeroVoice.Tests;

/// <summary>
/// Paket A (1.3.0): Cockpit to ground, Statusabfrage, SimBrief neu laden,
/// "start services" (ohne Betankung) und die direkte Gate-Wahl.
/// GSX wird ueber GsxClient.SendOverride + Apply nachgestellt: jedes
/// gesendete Kommando landet in <see cref="Rig.Sent"/>, der Responder
/// antwortet wie GSX laut Remote-API-Handbuch (§8.4, §8.14, §10, §11).
/// </summary>
public class CommandTests
{
    private sealed class FakeVoice : IVoice
    {
        public readonly List<string> Said = [];
        public bool CanSpeak => true;
        public bool CanListen => true;
        public event Action<string>? Heard;
        public event Action? Transcribing;
        public event Action<string>? Log;
        public void Hear(string text) { Transcribing?.Invoke(); Heard?.Invoke(text); }
        public void Start(IEnumerable<string> baseVocabulary) { _ = Log; }
        public void Say(string text) => Said.Add(text);
        public bool SayTest() => true;
        public void StopSpeaking() { }
        public bool IsTalkKeyHeld => false;
        public string TalkKeyName => "";
        public bool RequireTalkKey { get; set; }
        public double MicrophoneLevel => 0;
        public string MicrophoneName => "";
        public void OpenSoundSettings() { }
        public void SetQuestionPrompt(string questionHint) { }
        public void Dispose() { }
    }

    private sealed class Rig
    {
        public readonly GsxClient Client = new();
        public readonly FakeVoice Voice = new();
        public readonly DialogEngine Dialog;
        public readonly List<JsonObject> Sent = [];
        public Action<JsonObject>? Responder;

        public Rig(params string[] capabilities)
        {
            Dialog = new DialogEngine(Client, Voice)
            {
                ServiceStartTimeout = TimeSpan.FromMilliseconds(200),
                QuestionTimeout = TimeSpan.FromMilliseconds(200),
                SimBriefTimeout = TimeSpan.FromMilliseconds(300),
                PollInterval = TimeSpan.FromMilliseconds(10),
                SettleWindow = TimeSpan.FromMilliseconds(60)
            };
            Client.SendOverride = p => { Sent.Add(p); Responder?.Invoke(p); return true; };
            Client.Apply(new JsonObject
            {
                ["type"] = "hello", ["gsxRunning"] = true, ["protocol"] = 1,
                ["capabilities"] = new JsonArray(capabilities.Select(c => (JsonNode)c).ToArray())
            });
        }

        public void Snapshot(JsonArray services, JsonArray? parkings = null, JsonObject? simbrief = null) =>
            Client.Apply(new JsonObject
            {
                ["type"] = "snapshot",
                ["services"] = services,
                ["simbrief"] = simbrief,
                ["handlerData"] = new JsonObject
                {
                    ["gate"] = new JsonObject { ["uiName"] = "Gate B3" },
                    ["airport"] = parkings is null ? null : new JsonObject { ["icao"] = "EDDF", ["parkings"] = parkings }
                }
            });

        public void Result(JsonObject cmd, bool ok, string? code = null, JsonObject? payload = null) =>
            Client.Apply(new JsonObject
            {
                ["type"] = "result",
                ["id"] = cmd["id"]!.ToString(),
                ["ok"] = ok,
                ["payload"] = payload,
                ["error"] = ok ? null : new JsonObject { ["code"] = code, ["message"] = code }
            });

        public IEnumerable<string> Verbs => Sent.Select(s => s["verb"]!.ToString());
        public List<string> Triggered => Sent.Select(s => s["args"]!["service"]!.ToString()).ToList();

        public void Question(bool open) => Client.Apply(new JsonObject
        {
            ["type"] = "patch", ["path"] = "/menuShown", ["value"] = open
        }.Also(_ => Client.Apply(new JsonObject
        {
            ["type"] = "patch", ["path"] = "/menu",
            ["value"] = open ? new JsonObject
            {
                ["title"] = "Select catering operator",
                ["entries"] = new JsonArray("Gate Gourmet", "LSG Sky Chefs")
            } : null
        })));
    }

    private static async Task Until(Func<bool> condition, int ms = 3000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(10);
        Assert.True(condition(), "condition not reached in time");
    }

    private static JsonObject Svc(string id, int stateRaw, bool canTrigger, JsonObject? progress = null) => new()
    {
        ["id"] = id,
        ["state"] = stateRaw switch { 1 => "available", 5 => "performing", 6 => "completed", 4 => "requested", _ => "unavailable" },
        ["stateRaw"] = stateRaw,
        ["canTrigger"] = canTrigger,
        ["progress"] = progress
    };

    private static JsonArray Board(params JsonObject[] s) => new(s.Select(x => (JsonNode)x).ToArray());

    // ------------------------------------------------------------ Funk

    [Fact]
    public void Cockpit_to_ground_answers_go_ahead_and_sends_nothing()
    {
        var r = new Rig();
        r.Snapshot(Board());

        r.Voice.Hear("Ground, cockpit.");

        Assert.Equal("Go ahead.", r.Dialog.LastReply);
        Assert.Empty(r.Sent);
    }

    // ------------------------------------------------------------ Status

    [Fact]
    public void Boarding_status_reads_progress_and_does_not_trigger_boarding()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Boarding", 5, false,
            new JsonObject { ["current"] = 84, ["total"] = 180, ["unit"] = "pax" })));

        r.Voice.Hear("boarding status");

        Assert.Equal("Boarding: 84 of 180 passengers.", r.Dialog.LastReply);
        Assert.Empty(r.Sent);
    }

    [Fact]
    public void Status_of_an_available_service_does_not_request_it()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Refueling", 1, true)));

        r.Voice.Hear("refueling status");

        Assert.Equal("Refueling: not requested yet.", r.Dialog.LastReply);
        Assert.Empty(r.Sent);
    }

    [Fact]
    public void Status_alone_lists_running_services_with_freighter_units()
    {
        var r = new Rig();
        r.Snapshot(Board(
            Svc("Boarding", 5, false, new JsonObject { ["current"] = 3, ["total"] = 8, ["unit"] = "ULDs" }),
            Svc("Refueling", 4, false),
            Svc("Catering", 6, false)));

        r.Voice.Hear("status");

        Assert.Equal("Boarding: 3 of 8 containers. Refueling: requested.", r.Dialog.LastReply);
    }

    [Fact]
    public void Status_alone_with_nothing_running()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Catering", 6, false)));

        r.Voice.Hear("status");

        Assert.Equal("No services in progress.", r.Dialog.LastReply);
    }

    // ------------------------------------------------------------ SimBrief

    [Fact]
    public void Reload_simbrief_runs_the_command_and_waits_for_the_generation_bump()
    {
        var r = new Rig();
        r.Snapshot(Board(), simbrief: new JsonObject { ["status"] = "loaded", ["error"] = "", ["gen"] = 3 });
        r.Responder = cmd =>
        {
            r.Result(cmd, ok: true);
            r.Client.Apply(new JsonObject
            {
                ["type"] = "patch", ["path"] = "/simbrief",
                ["value"] = new JsonObject { ["status"] = "loaded", ["error"] = "", ["gen"] = 4 }
            });
        };

        r.Voice.Hear("reload sim brief");

        var cmd = Assert.Single(r.Sent);
        Assert.Equal("command.run", cmd["verb"]!.ToString());
        Assert.Equal("RELOAD_SIMBRIEF", cmd["args"]!["command"]!.ToString());
        Assert.Equal("SimBrief flight plan loaded.", r.Dialog.LastReply);
    }

    [Fact]
    public void Reload_simbrief_reports_an_error()
    {
        var r = new Rig();
        r.Snapshot(Board(), simbrief: new JsonObject { ["status"] = "loaded", ["error"] = "", ["gen"] = 3 });
        r.Responder = cmd =>
        {
            r.Result(cmd, ok: true);
            r.Client.Apply(new JsonObject
            {
                ["type"] = "patch", ["path"] = "/simbrief",
                ["value"] = new JsonObject { ["status"] = "error", ["error"] = "No plan found", ["gen"] = 4 }
            });
        };

        r.Voice.Hear("reload simbrief");

        Assert.Equal("SimBrief error. No plan found", r.Dialog.LastReply);
    }

    [Fact]
    public async Task Reload_simbrief_without_generation_bump_times_out_honestly()
    {
        var r = new Rig();
        r.Snapshot(Board(), simbrief: new JsonObject { ["status"] = "loaded", ["error"] = "", ["gen"] = 3 });
        r.Responder = cmd => r.Result(cmd, ok: true);

        r.Voice.Hear("reload simbrief");
        await Task.Delay(800);

        Assert.Equal("SimBrief did not finish loading.", r.Dialog.LastReply);
    }

    // ------------------------------------------------------------ start services

    /// <summary>GSX nimmt an und setzt den Dienst auf "performing" (flacher /services-Patch).</summary>
    private static Action<JsonObject> AcceptAndStart(Rig r) => cmd =>
    {
        r.Result(cmd, ok: true);
        var id = cmd["args"]!["service"]!.ToString();
        var services = (JsonArray)r.Client.State["services"]!.DeepClone();
        foreach (var s in services.OfType<JsonObject>().Where(s => s["id"]!.ToString() == id))
        {
            s["stateRaw"] = 5; s["state"] = "performing"; s["canTrigger"] = false;
        }
        r.Client.Apply(new JsonObject { ["type"] = "patch", ["path"] = "/services", ["value"] = services });
    };

    [Fact]
    public async Task Start_services_requests_catering_water_lavatory_in_order_and_never_refueling()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Refueling", 1, true), Svc("Lavatory", 1, true),
                         Svc("Catering", 1, true), Svc("Water", 1, true), Svc("Boarding", 1, true)));
        r.Responder = AcceptAndStart(r);

        r.Voice.Hear("start services");
        await Until(() => r.Sent.Count == 3);
        await Task.Delay(150);

        Assert.Equal(["service.trigger", "service.trigger", "service.trigger"], r.Verbs);
        Assert.Equal(["Catering", "Water", "Lavatory"], r.Sent.Select(s => s["args"]!["service"]!.ToString()));
        Assert.Equal(["Starting catering, water and lavatory."], r.Voice.Said);
    }

    [Fact]
    public async Task Start_services_skips_services_that_cannot_be_requested()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Catering", 1, true), Svc("Water", 6, false), Svc("Lavatory", 1, true)));
        r.Responder = AcceptAndStart(r);

        r.Voice.Hear("request all services");
        await Until(() => r.Sent.Count == 2);
        await Task.Delay(150);

        Assert.Equal(["Catering", "Lavatory"], r.Triggered);
        Assert.Equal("Starting catering and lavatory.", r.Dialog.LastReply);
    }

    [Fact]
    public async Task Start_services_reports_what_gsx_refused()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Catering", 1, true), Svc("Water", 1, true)));
        r.Responder = cmd =>
        {
            if (cmd["args"]!["service"]!.ToString() == "Water") r.Result(cmd, ok: false, code: "disabled");
            else AcceptAndStart(r)(cmd);
        };

        r.Voice.Hear("start services");

        await Until(() => r.Dialog.LastReply == "Could not start water.");
    }

    [Fact]
    public void Start_services_with_nothing_to_do_sends_nothing()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Refueling", 1, true), Svc("Catering", 6, false)));

        r.Voice.Hear("start services");

        Assert.Empty(r.Sent);
        Assert.Equal("No services to start right now.", r.Dialog.LastReply);
    }

    // ------------------------------------------------------------ Gate direkt

    private static JsonArray Parkings() => new(
        new JsonObject { ["uiName"] = "Gate A12", ["uiGateName"] = "A12", ["number"] = 12, ["bglName"] = "Parking 12" },
        new JsonObject { ["uiName"] = "Gate 12", ["uiGateName"] = "12", ["number"] = 112, ["bglName"] = "Gate 12" },
        new JsonObject { ["uiName"] = "Parking 12", ["uiGateName"] = "12", ["number"] = 212, ["bglName"] = "Parking 12" },
        new JsonObject { ["uiName"] = "Stand V140", ["uiGateName"] = "V140", ["number"] = 140, ["bglName"] = "Parking 140" });

    [Fact]
    public void Prepare_gate_with_nato_letter_selects_the_gate_by_its_exact_name()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject
        {
            ["code"] = "ok", ["status"] = "prepared", ["warnings"] = new JsonArray()
        });

        r.Voice.Hear("Prepare gate alpha twelve.");

        var cmd = Assert.Single(r.Sent);
        Assert.Equal("gate.select", cmd["verb"]!.ToString());
        Assert.Equal("Gate A12", cmd["args"]!["gate"]!.ToString());
        Assert.Null(cmd["args"]!["revokeServices"]);
        Assert.Null(cmd["args"]!["force"]);
        Assert.Equal("Gate A12 prepared.", r.Dialog.LastReply);
    }

    [Fact]
    public void Prepare_gate_twelve_prefers_the_gate_over_parking_12()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray() });

        r.Voice.Hear("prepare gate twelve");

        Assert.Equal("Gate 12", Assert.Single(r.Sent)["args"]!["gate"]!.ToString());
    }

    // Namensformen aus echten GSX-Flughafenprofilen (CustomizedName, Teil nach "|").
    private static JsonArray RealProfileParkings() => new(
        new JsonObject { ["uiName"] = "Gate 1", ["number"] = 1 },
        new JsonObject { ["uiName"] = "Gate 01A", ["number"] = 101 },
        new JsonObject { ["uiName"] = "Gate 02B", ["number"] = 102 },
        new JsonObject { ["uiName"] = "A 12", ["number"] = 212 },
        new JsonObject { ["uiName"] = "B 12 Cargo", ["number"] = 312 },
        new JsonObject { ["uiName"] = "Stand C39", ["number"] = 439 },
        new JsonObject { ["uiName"] = "Remote 351", ["number"] = 351 },
        new JsonObject { ["uiName"] = "Apron 2 Stand 15", ["number"] = 515 },
        new JsonObject { ["uiName"] = "Apron B2 Stand 16", ["number"] = 516 });

    [Theory]
    [InlineData("prepare gate one", "Gate 1")]
    [InlineData("prepare gate one alpha", "Gate 01A")]
    [InlineData("prepare gate zero two bravo", "Gate 02B")]
    [InlineData("prepare stand alpha twelve", "A 12")]
    [InlineData("prepare cargo bravo twelve", "B 12 Cargo")]
    [InlineData("prepare stand bravo one two", "B 12 Cargo")]
    [InlineData("prepare stand charlie three nine", "Stand C39")]
    [InlineData("prepare remote three five one", "Remote 351")]
    [InlineData("prepare stand one five", "Apron 2 Stand 15")]
    [InlineData("prepare stand one six", "Apron B2 Stand 16")]
    public void Real_profile_stand_names_are_found(string spoken, string expected)
    {
        var r = new Rig();
        r.Snapshot(Board(), RealProfileParkings());
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray() });

        r.Voice.Hear(spoken);

        Assert.Equal(expected, Assert.Single(r.Sent)["args"]!["gate"]!.ToString());
    }

    // Bruchstuecke und Nummern mitten im Namen duerfen nie einen Stand eindeutig treffen.
    [Theory]
    [InlineData("prepare stand bravo", "Stand B not found at this airport.")]
    [InlineData("prepare stand cargo", "Stand CARGO not found at this airport.")]
    [InlineData("prepare stand two", "Stand 2 not found at this airport.")]
    [InlineData("prepare apron two", "Apron 2 not found at this airport.")]
    [InlineData("prepare stand bravo two", "Stand B2 not found at this airport.")]
    public void Fragments_of_real_names_select_nothing(string spoken, string reply)
    {
        var r = new Rig();
        r.Snapshot(Board(), RealProfileParkings());

        r.Voice.Hear(spoken);

        Assert.Empty(r.Sent);
        Assert.Equal(reply, r.Dialog.LastReply);
    }

    [Theory]
    [InlineData("prepare gate zero five", "Gate 05")]
    [InlineData("prepare gate five", "Gate 5")]
    public void Leading_zero_and_plain_number_stay_separately_reachable(string spoken, string expected)
    {
        var r = new Rig();
        r.Snapshot(Board(), new JsonArray(
            new JsonObject { ["uiName"] = "Gate 05", ["number"] = 105 },
            new JsonObject { ["uiName"] = "Gate 5", ["number"] = 5 }));
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray() });

        r.Voice.Hear(spoken);

        Assert.Equal(expected, Assert.Single(r.Sent)["args"]!["gate"]!.ToString());
    }

    [Fact]
    public void Prepare_stand_with_letters_and_three_digits()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray("too_small") });

        r.Voice.Hear("prepare stand victor one four zero");

        Assert.Equal("Stand V140", Assert.Single(r.Sent)["args"]!["gate"]!.ToString());
        Assert.Equal("Stand V140 prepared, but it may be too small for this aircraft.", r.Dialog.LastReply);
    }

    [Fact]
    public void Ambiguous_code_asks_instead_of_guessing_and_scenery_names_do_not_compete()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());

        r.Voice.Hear("prepare position twelve");

        Assert.Empty(r.Sent);
        // Gate A12 heisst in der Szenerie "Parking 12" -- das zaehlt erst in
        // der letzten Stufe und macht die Auswahl nicht mehrdeutig.
        Assert.Equal("Several stands match. Say one of: Gate 12, Parking 12.", r.Dialog.LastReply);
    }

    [Fact]
    public void Unknown_gate_is_reported_and_nothing_sent()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());

        r.Voice.Hear("prepare gate zulu ninety");

        Assert.Empty(r.Sent);
        Assert.Equal("Gate Z90 not found at this airport.", r.Dialog.LastReply);
    }

    [Fact]
    public void Active_services_are_not_revoked_automatically()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Result(cmd, ok: false, code: "services_active");

        r.Voice.Hear("prepare gate alpha twelve");

        Assert.Single(r.Sent);
        Assert.Equal("Ground services are active at your current stand. Gate not changed.", r.Dialog.LastReply);
    }

    [Fact]
    public void Gate_occupied_by_ai_is_not_forced()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Result(cmd, ok: false, code: "assigned_to_other");

        r.Voice.Hear("prepare gate alpha twelve");

        Assert.Single(r.Sent);
        Assert.Equal("Gate A12 is occupied by other traffic.", r.Dialog.LastReply);
    }

    [Fact]
    public void Without_airport_data_nothing_is_sent()
    {
        var r = new Rig();
        r.Snapshot(Board());

        r.Voice.Hear("prepare gate alpha twelve");

        Assert.Empty(r.Sent);
        Assert.Equal("No airport loaded yet.", r.Dialog.LastReply);
    }

    // ------------------------------------------------------------ Bestand

    [Fact]
    public void Plain_service_request_still_works()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Refueling", 1, true)));

        r.Voice.Hear("request refueling");

        var cmd = Assert.Single(r.Sent);
        Assert.Equal("service.trigger", cmd["verb"]!.ToString());
        Assert.Equal("Refueling", cmd["args"]!["service"]!.ToString());
    }

    // ------------------------------------------------------------ Nachtraege Pruefung 1

    [Fact]
    public void Offered_choice_parking_twelve_is_selectable()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray() });

        r.Voice.Hear("prepare parking twelve");

        Assert.Equal("Parking 12", Assert.Single(r.Sent)["args"]!["gate"]!.ToString());
    }

    [Fact]
    public void Trailing_please_is_not_part_of_the_code()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray() });

        r.Voice.Hear("Prepare gate twelve, please.");

        Assert.Equal("Gate 12", Assert.Single(r.Sent)["args"]!["gate"]!.ToString());
    }

    [Fact]
    public void Entry_without_uiName_uses_its_own_identifier_not_the_spoken_text()
    {
        var r = new Rig();
        r.Snapshot(Board(), new JsonArray(new JsonObject { ["uiGateName"] = "B7", ["number"] = 7, ["bglName"] = "Parking 7" }));
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray() });

        r.Voice.Hear("prepare gate bravo seven");

        // Ohne uiName geht die eindeutige Nummer raus, angesagt wird der Kurzname.
        Assert.Equal("7", Assert.Single(r.Sent)["args"]!["gate"]!.ToString());
        Assert.Equal("B7 prepared.", r.Dialog.LastReply);
    }

    [Fact]
    public void Two_entries_with_the_same_name_are_ambiguous_not_missing()
    {
        var r = new Rig();
        r.Snapshot(Board(), new JsonArray(
            new JsonObject { ["uiName"] = "Gate 5", ["number"] = 5 },
            new JsonObject { ["uiName"] = "Gate 5", ["number"] = 105 }));

        r.Voice.Hear("prepare gate five");

        Assert.Empty(r.Sent);
        Assert.Equal("Several stands are named Gate 5. Please choose in the GSX menu.", r.Dialog.LastReply);
    }

    [Fact]
    public void Gsx_ambiguous_after_all_unique_ids_does_not_offer_the_same_stand_again()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Client.Apply(new JsonObject
        {
            ["type"] = "result", ["id"] = cmd["id"]!.ToString(), ["ok"] = false,
            ["error"] = new JsonObject
            {
                ["code"] = "ambiguous", ["message"] = "several",
                ["candidates"] = new JsonArray(new JsonObject { ["uiName"] = "Gate A12" }, new JsonObject { ["uiName"] = "Gate A12L" })
            }
        });

        r.Voice.Hear("prepare gate alpha twelve");

        // Alle eindeutigen Bezeichner probiert (Name, Nummer, Szenerie-Name,
        // Kurzname), dann KEIN erneutes Anbieten desselben Stands.
        Assert.Equal(["Gate A12", "12"], r.Sent.Take(2).Select(x => x["args"]!["gate"]!.ToString()));
        Assert.Equal("Gate A12 cannot be selected by voice here. Please choose it in the GSX menu.", r.Dialog.LastReply);
        Assert.DoesNotContain("Say one of", r.Dialog.LastReply);
    }

    [Fact]
    public void Gsx_ambiguous_is_resolved_by_resending_a_more_specific_unique_id()
    {
        var r = new Rig();
        r.Snapshot(Board(), Parkings());
        // GSX-Nachbau wie seine Live-Suche: Teilstring-Treffer sind mehrdeutig,
        // nur die Nummer (als Zahl) ist eindeutig.
        r.Responder = cmd =>
        {
            var gate = cmd["args"]!["gate"]!;
            if (gate.GetValueKind() == System.Text.Json.JsonValueKind.Number && gate.GetValue<int>() == 12)
                r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray() });
            else r.Result(cmd, ok: false, code: "ambiguous");
        };

        r.Voice.Hear("prepare gate alpha twelve");

        Assert.Equal(2, r.Sent.Count);
        Assert.Equal(System.Text.Json.JsonValueKind.Number, r.Sent[1]["args"]!["gate"]!.GetValueKind());
        Assert.Equal("Gate A12 prepared.", r.Dialog.LastReply);
    }

    [Fact]
    public void Shared_gate_name_is_never_sent_as_identifier()
    {
        // uiGateName "12" teilen sich Gate 12 und Parking 12 -- gesendet wird
        // nur, was unter allen parkings eindeutig ist.
        var ids = GateMatcher.Identifiers((JsonObject)Parkings()[2]!, Parkings());

        Assert.DoesNotContain(ids, x => x.ToString() == "12");
        Assert.Equal("Parking 12", ids[0].ToString());
    }

    [Fact]
    public void Without_gate_capability_nothing_is_sent()
    {
        var r = new Rig("state", "services", "menu");
        r.Snapshot(Board(), Parkings());

        r.Voice.Hear("prepare gate alpha twelve");

        Assert.Empty(r.Sent);
        Assert.StartsWith("This GSX version cannot prepare a gate directly", r.Dialog.LastReply);
    }

    [Fact]
    public void With_gate_capability_it_is_sent()
    {
        var r = new Rig("state", "gate", "handlerData");
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray() });

        r.Voice.Hear("prepare gate alpha twelve");

        Assert.Single(r.Sent);
    }

    [Fact]
    public void Rejections_handled_by_the_dialog_do_not_also_raise_the_generic_banner()
    {
        var r = new Rig();
        var banners = 0;
        r.Client.CommandResult += (_, ok, _) => { if (!ok) banners++; };
        r.Snapshot(Board(), Parkings());
        r.Responder = cmd => r.Result(cmd, ok: false, code: "already_selected");

        r.Voice.Hear("prepare gate alpha twelve");

        Assert.Equal("Gate A12 is already prepared.", r.Dialog.LastReply);
        Assert.Equal(0, banners);
    }

    [Fact]
    public void Status_is_spoken_even_when_reading_questions_is_off()
    {
        var r = new Rig();
        r.Dialog.ReadMenus = false;
        r.Snapshot(Board(Svc("Boarding", 5, false, new JsonObject { ["current"] = 84, ["total"] = 180, ["unit"] = "pax" })));

        r.Voice.Hear("boarding status");
        r.Voice.Hear("cockpit to ground");

        Assert.Equal(["Boarding: 84 of 180 passengers.", "Go ahead."], r.Voice.Said);
    }

    [Fact]
    public void Percent_and_missing_units_read_cleanly()
    {
        var r = new Rig();
        r.Snapshot(Board(
            Svc("Refueling", 5, false, new JsonObject { ["current"] = 42, ["total"] = 100, ["unit"] = "%" }),
            Svc("Catering", 5, false, new JsonObject { ["current"] = 2, ["total"] = 4 })));

        r.Voice.Hear("status");

        Assert.Equal("Refueling: 42 percent. Catering: 2 of 4.", r.Dialog.LastReply);
    }

    [Fact]
    public void Simbrief_refused_and_unsent_and_empty_error_are_reported()
    {
        var r = new Rig();
        r.Snapshot(Board(), simbrief: new JsonObject { ["status"] = "loaded", ["error"] = "", ["gen"] = 3 });

        r.Responder = cmd => r.Result(cmd, ok: false, code: "bad_args");
        r.Voice.Hear("reload simbrief");
        Assert.Equal("SimBrief reload refused.", r.Dialog.LastReply);

        r.Client.SendOverride = _ => false;
        r.Voice.Hear("reload simbrief");
        Assert.Equal("GSX did not answer.", r.Dialog.LastReply);

        r.Client.SendOverride = p =>
        {
            r.Result(p, ok: true);
            r.Client.Apply(new JsonObject
            {
                ["type"] = "patch", ["path"] = "/simbrief",
                ["value"] = new JsonObject { ["status"] = "error", ["error"] = "", ["gen"] = 9 }
            });
            return true;
        };
        r.Voice.Hear("reload simbrief");
        Assert.Equal("SimBrief error.", r.Dialog.LastReply);
    }

    [Fact]
    public void Start_services_not_at_a_stand_sends_nothing()
    {
        var r = new Rig();
        r.Client.Apply(new JsonObject
        {
            ["type"] = "snapshot",
            ["services"] = Board(Svc("Catering", 1, true)),
            ["handlerData"] = new JsonObject { ["gate"] = null }
        });

        r.Voice.Hear("start services");

        Assert.Empty(r.Sent);
        Assert.StartsWith("Not at a stand", r.Dialog.LastReply);
    }

    [Fact]
    public async Task Start_services_twice_does_not_run_twice()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Catering", 1, true), Svc("Water", 1, true)));
        r.Responder = cmd => r.Result(cmd, ok: true);   // GSX nimmt an, Dienst laeuft aber (noch) nicht an

        r.Voice.Hear("start services");
        r.Voice.Hear("start services");

        Assert.Equal("Services are already being started.", r.Dialog.LastReply);
        await Task.Delay(700);
        Assert.Equal(["Catering", "Water"], r.Triggered);
    }

    [Fact]
    public async Task Service_that_never_starts_is_reported_even_though_gsx_acked()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Catering", 1, true)));
        r.Responder = cmd => r.Result(cmd, ok: true);

        r.Voice.Hear("start services");

        await Until(() => r.Dialog.LastReply == "Could not start catering.");
    }

    [Fact]
    public async Task Service_started_meanwhile_by_the_pilot_is_not_reported_as_failure()
    {
        var r = new Rig();
        r.Snapshot(Board(Svc("Catering", 1, true), Svc("Water", 1, true)));
        r.Responder = cmd =>
        {
            AcceptAndStart(r)(cmd);
            // Waehrend Catering anlaeuft, fordert der Pilot Wasser selbst an.
            var services = (JsonArray)r.Client.State["services"]!.DeepClone();
            foreach (var x in services.OfType<JsonObject>().Where(x => x["id"]!.ToString() == "Water"))
            { x["stateRaw"] = 4; x["state"] = "requested"; x["canTrigger"] = false; }
            r.Client.Apply(new JsonObject { ["type"] = "patch", ["path"] = "/services", ["value"] = services });
        };

        r.Voice.Hear("start services");
        await Task.Delay(400);

        Assert.Equal(["Catering"], r.Triggered);
        Assert.Equal("Starting catering and water.", r.Dialog.LastReply);
    }

    [Fact]
    public async Task Open_gsx_question_pauses_the_sequence_until_answered()
    {
        var r = new Rig();
        r.Dialog.QuestionTimeout = TimeSpan.FromSeconds(5);
        r.Snapshot(Board(Svc("Catering", 1, true), Svc("Water", 1, true)));
        r.Responder = cmd =>
        {
            AcceptAndStart(r)(cmd);
            if (cmd["args"]!["service"]!.ToString() == "Catering") r.Question(open: true);
        };

        r.Voice.Hear("start services");
        await Task.Delay(400);
        Assert.Equal(["Catering"], r.Triggered);          // Frage offen: Wasser wartet

        r.Question(open: false);                          // Pilot hat geantwortet
        await Until(() => r.Triggered.Count == 2);
        Assert.Equal(["Catering", "Water"], r.Triggered);
    }

    [Fact]
    public async Task Question_left_open_stops_the_sequence_and_says_what_is_left()
    {
        var r = new Rig();
        r.Dialog.QuestionTimeout = TimeSpan.FromMilliseconds(200);
        r.Snapshot(Board(Svc("Catering", 1, true), Svc("Water", 1, true), Svc("Lavatory", 1, true)));
        r.Responder = cmd => { AcceptAndStart(r)(cmd); r.Question(open: true); };

        r.Voice.Hear("start services");

        await Until(() => r.Dialog.LastReply.StartsWith("GSX is waiting"));
        Assert.Equal(["Catering"], r.Triggered);
        Assert.Equal("GSX is waiting for your answer on catering. Request water and lavatory yourself afterwards.", r.Dialog.LastReply);
    }

    [Fact]
    public async Task Slow_answer_to_a_question_before_the_service_starts_is_no_failure()
    {
        var r = new Rig();
        r.Dialog.QuestionTimeout = TimeSpan.FromSeconds(5);
        r.Snapshot(Board(Svc("Catering", 1, true), Svc("Water", 1, true)));
        r.Responder = cmd =>
        {
            if (cmd["args"]!["service"]!.ToString() == "Catering")
            {
                r.Result(cmd, ok: true);
                r.Question(open: true);        // Abfertiger-Frage, Catering noch "available"
            }
            else AcceptAndStart(r)(cmd);
        };

        r.Voice.Hear("start services");
        await Task.Delay(600);                 // laenger als ServiceStartTimeout (200 ms)

        // Pilot antwortet, erst jetzt laeuft Catering an.
        var services = (JsonArray)r.Client.State["services"]!.DeepClone();
        foreach (var x in services.OfType<JsonObject>().Where(x => x["id"]!.ToString() == "Catering"))
        { x["stateRaw"] = 5; x["state"] = "performing"; x["canTrigger"] = false; }
        r.Client.Apply(new JsonObject { ["type"] = "patch", ["path"] = "/services", ["value"] = services });
        r.Question(open: false);

        await Until(() => r.Triggered.Count == 2);
        await Task.Delay(400);
        Assert.Equal("Starting catering and water.", r.Dialog.LastReply);
    }

    [Fact]
    public async Task Abort_on_open_question_also_names_earlier_refusals()
    {
        var r = new Rig();
        r.Dialog.QuestionTimeout = TimeSpan.FromMilliseconds(200);
        r.Snapshot(Board(Svc("Catering", 1, true), Svc("Water", 1, true)));
        r.Responder = cmd =>
        {
            if (cmd["args"]!["service"]!.ToString() == "Catering") r.Result(cmd, ok: false, code: "disabled");
            else { AcceptAndStart(r)(cmd); r.Question(open: true); }
        };

        r.Voice.Hear("start services");

        await Until(() => r.Dialog.LastReply.StartsWith("GSX is waiting"));
        Assert.Equal("GSX is waiting for your answer on water. Could not start catering.", r.Dialog.LastReply);
    }

    [Fact]
    public async Task Abort_while_service_still_waits_on_the_question_does_not_call_it_failed()
    {
        var r = new Rig();
        r.Dialog.QuestionTimeout = TimeSpan.FromMilliseconds(200);
        r.Snapshot(Board(Svc("Catering", 1, true)));
        r.Responder = cmd => { r.Result(cmd, ok: true); r.Question(open: true); };   // Catering bleibt "available"

        r.Voice.Hear("start services");

        await Until(() => r.Dialog.LastReply.StartsWith("GSX is waiting"));
        Assert.Equal("GSX is waiting for your answer on catering.", r.Dialog.LastReply);
    }

    [Fact]
    public async Task Service_starting_slowly_after_the_answer_is_no_failure()
    {
        var r = new Rig();
        r.Dialog.QuestionTimeout = TimeSpan.FromSeconds(5);
        r.Dialog.ServiceStartTimeout = TimeSpan.FromSeconds(2);
        r.Snapshot(Board(Svc("Catering", 1, true)));
        r.Responder = cmd => { r.Result(cmd, ok: true); r.Question(open: true); };

        r.Voice.Hear("start services");
        await Task.Delay(300);
        r.Question(open: false);                 // beantwortet ...
        await Task.Delay(500);                   // ... GSX braucht laenger als das Ruhefenster
        var services = (JsonArray)r.Client.State["services"]!.DeepClone();
        foreach (var x in services.OfType<JsonObject>()) { x["stateRaw"] = 4; x["state"] = "requested"; x["canTrigger"] = false; }
        r.Client.Apply(new JsonObject { ["type"] = "patch", ["path"] = "/services", ["value"] = services });

        await Task.Delay(600);
        Assert.Equal("Starting catering.", r.Dialog.LastReply);
    }

    [Fact]
    public void Remote_stand_offered_in_a_choice_can_be_spoken()
    {
        var r = new Rig();
        r.Snapshot(Board(), new JsonArray(
            new JsonObject { ["uiName"] = "Gate 5", ["number"] = 5 },
            new JsonObject { ["uiName"] = "Remote 5", ["number"] = 305 }));
        r.Responder = cmd => r.Result(cmd, ok: true, payload: new JsonObject { ["warnings"] = new JsonArray() });

        r.Voice.Hear("prepare stand five");
        Assert.Equal("Several stands match. Say one of: Gate 5, Remote 5.", r.Dialog.LastReply);
        Assert.Empty(r.Sent);

        r.Voice.Hear("prepare remote five");
        Assert.Equal("Remote 5", Assert.Single(r.Sent)["args"]!["gate"]!.ToString());
    }

    [Fact]
    public void Unspeakable_candidates_are_not_offered()
    {
        var r = new Rig();
        r.Snapshot(Board(), new JsonArray(
            new JsonObject { ["uiName"] = "Gate 5", ["number"] = 5 },
            new JsonObject { ["uiName"] = "GA Area 5", ["number"] = 405 }));

        r.Voice.Hear("prepare stand five");

        Assert.Equal("Several stands match. Please choose in the GSX menu.", r.Dialog.LastReply);
    }

    [Fact]
    public async Task Two_questions_in_a_row_are_both_awaited_before_the_next_service()
    {
        var r = new Rig();
        r.Dialog.QuestionTimeout = TimeSpan.FromSeconds(5);
        r.Snapshot(Board(Svc("Catering", 1, true), Svc("Water", 1, true)));
        r.Responder = cmd =>
        {
            if (cmd["args"]!["service"]!.ToString() == "Catering") { r.Result(cmd, ok: true); r.Question(open: true); }
            else AcceptAndStart(r)(cmd);
        };

        r.Voice.Hear("start services");
        await Task.Delay(300);
        r.Question(open: false);                 // erste Antwort
        await Task.Delay(200);                   // > Ruhefenster (60 ms), Catering noch "available"
        r.Question(open: true);                  // Folgefrage
        await Task.Delay(400);
        Assert.Equal(["Catering"], r.Triggered); // Wasser wartet weiter

        r.Question(open: false);
        var services = (JsonArray)r.Client.State["services"]!.DeepClone();
        foreach (var x in services.OfType<JsonObject>().Where(x => x["id"]!.ToString() == "Catering"))
        { x["stateRaw"] = 5; x["state"] = "performing"; x["canTrigger"] = false; }
        r.Client.Apply(new JsonObject { ["type"] = "patch", ["path"] = "/services", ["value"] = services });

        await Until(() => r.Triggered.Count == 2);
        await Task.Delay(400);
        Assert.Equal("Starting catering and water.", r.Dialog.LastReply);
    }

    [Fact]
    public void More_than_three_matches_are_not_presented_as_complete()
    {
        var r = new Rig();
        r.Snapshot(Board(), new JsonArray(
            new JsonObject { ["uiName"] = "Gate 5", ["number"] = 5 },
            new JsonObject { ["uiName"] = "Remote 5", ["number"] = 305 },
            new JsonObject { ["uiName"] = "Apron 5", ["number"] = 405 },
            new JsonObject { ["uiName"] = "Cargo 5", ["number"] = 505 }));

        r.Voice.Hear("prepare stand five");

        Assert.Equal("Several stands match, for example: Gate 5, Remote 5, Apron 5. " +
                     "Please be more specific or choose in the GSX menu.", r.Dialog.LastReply);
    }

    [Fact]
    public void Whisper_prompt_contains_the_new_phrases()
    {
        var prompt = GsxVoice.Voice.WhisperEngine.Vocabulary;

        foreach (var phrase in new[] { "Cockpit to ground", "Start services", "Reload SimBrief", "Boarding status", "Prepare gate" })
            Assert.Contains(phrase, prompt);
    }
}

internal static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> action) { action(value); return value; }
}
