using System.Text.Json.Nodes;
using GsxVoice.Dialog;
using GsxVoice.Gsx;
using GsxVoice.Voice;
using Xunit;

namespace AeroVoice.Tests;

/// <summary>
/// Fehlerbericht flightsim.to (13.11.2026): "keeps saying disconnected, on
/// calling a service answers: not at a stand". Ohne Verbindung darf AeroVoice
/// nicht behaupten, das Flugzeug stehe nicht am Stand.
/// </summary>
public class DialogConnectionTests
{
    private sealed class FakeVoice : IVoice
    {
        public readonly List<string> Said = [];

        public bool CanSpeak => true;
        public bool CanListen => true;
        public event Action<string>? Heard;
        public event Action? Transcribing;
        public event Action<string>? Log;

        /// <summary>Wie im echten Ablauf: erst endet die Aufnahme (Transcribing), dann kommt die Umschrift.</summary>
        public void Hear(string text)
        {
            Transcribing?.Invoke();
            Heard?.Invoke(text);
        }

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

    private static (GsxClient Client, FakeVoice Voice, DialogEngine Dialog) Setup()
    {
        var client = new GsxClient();
        var voice = new FakeVoice();
        var dialog = new DialogEngine(client, voice);
        return (client, voice, dialog);
    }

    private static void Hello(GsxClient client, bool gsxRunning) =>
        client.Apply(new JsonObject { ["type"] = "hello", ["gsxRunning"] = gsxRunning, ["protocol"] = 1 });

    /// <summary>Snapshot laut Handbuch §8.13: handlerData.gate ist null, wenn nicht am Gate.</summary>
    private static void Snapshot(GsxClient client, bool atGate) =>
        client.Apply(new JsonObject
        {
            ["type"] = "snapshot",
            ["services"] = new JsonArray(),
            ["handlerData"] = new JsonObject
            {
                ["gate"] = atGate ? new JsonObject { ["uiName"] = "Gate A12" } : null
            }
        });

    [Fact]
    public void Service_request_without_connection_says_not_connected_not_not_at_a_stand()
    {
        var (_, voice, dialog) = Setup();

        voice.Hear("request refueling");

        Assert.StartsWith("Not connected to GSX", dialog.LastReply);
        Assert.DoesNotContain(voice.Said, s => s.Contains("Not at a stand"));
    }

    [Fact]
    public void Service_number_without_connection_says_not_connected()
    {
        var (_, voice, dialog) = Setup();

        voice.Hear("service one");

        Assert.StartsWith("Not connected to GSX", dialog.LastReply);
    }

    [Fact]
    public void Read_services_without_connection_says_not_connected()
    {
        var (_, voice, dialog) = Setup();

        voice.Hear("read services");

        Assert.StartsWith("Not connected to GSX", dialog.LastReply);
    }

    [Fact]
    public void Connected_but_gsx_not_running_says_not_ready()
    {
        var (client, voice, dialog) = Setup();
        Hello(client, gsxRunning: false);
        Snapshot(client, atGate: false);

        voice.Hear("request refueling");

        Assert.Equal("GSX is not ready yet.", dialog.LastReply);
    }

    [Fact]
    public void Engine_going_down_after_connect_says_not_ready()
    {
        var (client, voice, dialog) = Setup();
        Hello(client, gsxRunning: true);
        Snapshot(client, atGate: true);
        client.Apply(new JsonObject { ["type"] = "event", ["topic"] = "engine", ["gsxRunning"] = false });

        voice.Hear("request refueling");

        Assert.Equal("GSX is not ready yet.", dialog.LastReply);
    }

    [Fact]
    public void Connected_and_running_but_not_at_gate_still_says_not_at_a_stand()
    {
        var (client, voice, dialog) = Setup();
        Hello(client, gsxRunning: true);
        Snapshot(client, atGate: false);

        voice.Hear("request refueling");

        Assert.StartsWith("Not at a stand", dialog.LastReply);
    }

    [Fact]
    public void Connected_running_at_gate_passes_both_checks()
    {
        var (client, voice, dialog) = Setup();
        Hello(client, gsxRunning: true);
        Snapshot(client, atGate: true);

        voice.Hear("request refueling");

        // Leeres Service-Board: der naechste Pruefschritt antwortet -- beide
        // Sperren davor wurden also passiert.
        Assert.Equal("Refueling is not available on this aircraft.", dialog.LastReply);
    }
    [Fact]
    public void Number_and_what_is_available_variants_without_connection_say_not_connected()
    {
        var (_, voice, dialog) = Setup();

        voice.Hear("number one");
        Assert.Equal(DialogEngine.NotConnectedText, dialog.LastReply);

        voice.Hear("what is available");
        Assert.Equal(DialogEngine.NotConnectedText, dialog.LastReply);
    }

    [Fact]
    public void Say_again_still_repeats_the_last_announcement_without_connection()
    {
        // "say again" wiederholt die letzte GSX-Ansage (nicht die letzte
        // Antwort) -- das muss auch nach einem Verbindungsabbruch gehen.
        var (client, voice, dialog) = Setup();
        Hello(client, gsxRunning: true);
        Snapshot(client, atGate: true);
        dialog.Update(new JsonObject
        {
            ["title"] = "Select pushback direction",
            ["entries"] = new JsonArray("Nose left", "Nose right")
        }, menuShown: true);
        var announcement = Assert.Single(voice.Said);

        client.SetDisconnected();
        // Wie MainWindow.SettleMenu nach dem beruhigten Zustand (~400 ms):
        // der geleerte Zustand meldet kein offenes Menue mehr.
        dialog.Update(client.State["menu"], client.State["menuShown"]?.GetValue<bool>() ?? false);
        Assert.Null(dialog.Pending);
        voice.Said.Clear();
        voice.Hear("say again");

        Assert.Equal([announcement], voice.Said);
    }

    [Fact]
    public void Disconnect_discards_stale_state()
    {
        var (client, _, _) = Setup();
        Hello(client, gsxRunning: true);
        client.Apply(new JsonObject
        {
            ["type"] = "snapshot",
            ["services"] = new JsonArray(new JsonObject { ["id"] = "Refueling", ["state"] = "available" }),
            ["menuShown"] = true,
            ["message"] = new JsonObject { ["text"] = "Refuelling complete", ["visible"] = true },
            ["handlerData"] = new JsonObject { ["gate"] = new JsonObject { ["uiName"] = "Gate A12" } }
        });
        Assert.True(client.AtGate);
        Assert.NotEmpty(client.GetServices());

        client.SetDisconnected();

        Assert.False(client.IsConnected);
        Assert.False(client.AtGate);
        Assert.Empty(client.GetServices());
        Assert.Null(client.State["menuShown"]);
        Assert.Null(client.State["message"]);
    }

    [Fact]
    public void Open_question_is_not_confirmed_after_disconnect()
    {
        var (client, voice, dialog) = Setup();
        Hello(client, gsxRunning: true);
        Snapshot(client, atGate: true);
        dialog.Update(new JsonObject
        {
            ["title"] = "Select pushback direction",
            ["entries"] = new JsonArray("Nose left", "Nose right")
        }, menuShown: true);
        Assert.NotNull(dialog.Pending);
        voice.Said.Clear();

        client.SetDisconnected();
        voice.Hear("nose left");

        Assert.Equal([DialogEngine.NotConnectedText], voice.Said);
    }

    [Fact]
    public void Say_again_with_open_question_while_connected_keeps_the_old_answer_path()
    {
        var (client, voice, dialog) = Setup();
        Hello(client, gsxRunning: true);
        Snapshot(client, atGate: true);
        dialog.Update(new JsonObject
        {
            ["title"] = "Select pushback direction",
            ["entries"] = new JsonArray("Nose left", "Nose right")
        }, menuShown: true);
        Assert.NotNull(dialog.Pending);

        voice.Hear("say again");

        Assert.Equal("Didn't catch that -- try the number instead.", dialog.LastReply);
    }
}
