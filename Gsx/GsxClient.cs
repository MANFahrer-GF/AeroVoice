using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GsxVoice.Gsx;

/// <summary>
/// Client fuer die Couatl Remote API v2 (WebSocket / JSON, Wire-Protokoll 1).
///
/// Ablauf laut Remote-API-Guide:
///
///     connect -> subscribe -> [snapshot] -> [patch] [patch] [event] ...
///
/// Wichtige Regeln aus dem Guide, die hier umgesetzt sind:
///  - Der Zustand ist FLACH. Ein patch ersetzt einen kompletten Top-Level-Key.
///    Niemals tief mergen  (§8).
///  - Nach jedem (Wieder-)Verbinden MUSS subscribe erneut gesendet werden --
///    Sessions ueberleben keinen Reconnect  (§4).
///  - Der Port kommt aus der INI und wird bei jedem Versuch neu gelesen  (§4).
///  - "Server erreichbar" ist nicht dasselbe wie "GSX laeuft": dafuer gibt es
///    das Flag gsxRunning aus hello bzw. dem engine-Event  (§4).
/// </summary>
public sealed class GsxClient : IAsyncDisposable
{
    // Nach einem Engine-Neustart ist der Server nur kurz weg, deshalb erst
    // schnell nachfassen. Bleibt er weg, seltener versuchen -- jeder Verbindungs-
    // aufbau kostet GSX Arbeit (es baut seinen Zustand fuer den neuen Client neu
    // auf), und das will man nicht im Sekundentakt ausloesen.
    private static readonly TimeSpan ReconnectMin = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ReconnectMax = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();

    private ClientWebSocket? _socket;
    private int _commandCounter;

    // ---------------------------------------------------------------- Zustand

    /// <summary>Flacher Spiegel des GSX-Zustands (Snapshot + Patches).</summary>
    public JsonObject State { get; private set; } = new();

    /// <summary>Socket offen UND ein Snapshot empfangen.</summary>
    public bool IsConnected { get; private set; }

    /// <summary>Laeuft GSX selbst (nicht nur der Server)? Aus hello / engine-Event.</summary>
    public bool GsxRunning { get; private set; }

    /// <summary>Couatl-Engine startet gerade neu.</summary>
    public bool Restarting { get; private set; }

    /// <summary>Der zuletzt benutzte Port.</summary>
    public int Port { get; private set; } = GsxPortLocator.DefaultPort;

    /// <summary>Woher der Port stammt (fuer die Anzeige).</summary>
    public string PortSource { get; private set; } = "";

    /// <summary>
    /// Wie oft eine Verbindung aufgebaut wurde, seit das Tool laeuft.
    ///
    /// Das ist eine Diagnosezahl und gehoert sichtbar auf den Bildschirm: laut
    /// FSDT-Aenderungsnotizen baut GSX bei JEDEM neu verbundenen Client seinen
    /// kompletten Zustand neu auf. Ein Client, der staendig neu verbindet,
    /// zwingt GSX also im Sekundentakt zu dieser Arbeit. Steigt die Zahl hier,
    /// waehrend nichts passiert, ist genau das der Fall.
    /// </summary>
    public int ConnectCount { get; private set; }

    /// <summary>Verbindungsversuche insgesamt -- auch die gescheiterten.</summary>
    public int AttemptCount { get; private set; }

    /// <summary>Die Feature-Tokens aus hello -- damit man Features erkennen statt raten kann.</summary>
    public IReadOnlyList<string> Capabilities { get; private set; } = [];

    // ----------------------------------------------------------------- Events

    /// <summary>Irgendetwas am Zustand hat sich geaendert. Argument = Grund, z.B. "patch:/services".</summary>
    public event Action<string>? StateChanged;

    /// <summary>Diagnoseausgaben fuer die Konsole.</summary>
    public event Action<string>? Log;

    /// <summary>Antwort auf ein gesendetes Kommando (ok / Fehlercode).</summary>
    public event Action<string?, bool, string?>? CommandResult;

    /// <summary>
    /// Jeder rohe Frame, so wie er ueber die Leitung geht.
    /// '&lt;' = von GSX empfangen, '&gt;' = an GSX gesendet.
    /// Wird fuer die Protokolldatei benutzt, mit der sich Verhalten von GSX
    /// nachvollziehen laesst.
    /// </summary>
    public event Action<char, string>? Frame;

    // ------------------------------------------------------------- Hauptloop

    /// <summary>
    /// Verbindet und haelt die Verbindung offen, bis <see cref="DisposeAsync"/>
    /// gerufen wird. Bricht bei Verbindungsabbruch nicht ab, sondern versucht
    /// es mit wachsender Wartezeit erneut.
    /// </summary>
    public async Task RunAsync()
    {
        var backoff = ReconnectMin;

        while (!_cts.IsCancellationRequested)
        {
            // Port bei JEDEM Versuch neu ermitteln: der Nutzer kann ihn in den
            // GSX-Settings geaendert haben, waehrend wir liefen.
            Port = GsxPortLocator.GetPort(out var source);
            PortSource = source;

            var url = new Uri($"ws://127.0.0.1:{Port}");

            try
            {
                using var socket = new ClientWebSocket();
                _socket = socket;

                AttemptCount++;
                LogOnce($"Connecting to {url} ...");

                await socket.ConnectAsync(url, _cts.Token);

                ConnectCount++;
                _lastLog = null;

                // Bewusst NICHT ueber LogOnce: wenn die Verbindung staendig neu
                // aufgebaut wird, muss man genau das sehen koennen.
                Log?.Invoke($"Connection #{ConnectCount} established, sending subscribe.");
                backoff = ReconnectMin;

                // Nach jedem Verbinden neu abonnieren.
                await SendRawAsync(new JsonObject
                {
                    ["type"] = "subscribe",
                    ["channels"] = new JsonArray("state", "prompts", "toasts")
                });

                await ReceiveLoopAsync(socket);
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Solange GSX nicht laeuft, schlaegt das dauernd mit derselben
                // Meldung fehl -- die muss nicht alle paar Sekunden erneut
                // im Protokoll stehen.
                LogOnce($"Connection failed: {ex.Message}");
            }
            finally
            {
                _socket = null;
                SetDisconnected();
            }

            if (_cts.IsCancellationRequested)
                break;

            try { await Task.Delay(backoff, _cts.Token); }
            catch (OperationCanceledException) { break; }

            // Sanft hochlaufen lassen: nach einem Engine-Neustart ist der Server
            // nur kurz weg, deshalb erst schnell nachfassen, dann seltener.
            backoff = TimeSpan.FromMilliseconds(Math.Min(ReconnectMax.TotalMilliseconds,
                                                         backoff.TotalMilliseconds * 1.6));
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket)
    {
        var buffer = new byte[64 * 1024];
        var chunk = new ArraySegment<byte>(buffer);
        using var message = new MemoryStream();

        while (socket.State == WebSocketState.Open && !_cts.IsCancellationRequested)
        {
            message.SetLength(0);
            WebSocketReceiveResult result;

            do
            {
                result = await socket.ReceiveAsync(chunk, _cts.Token);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    Log?.Invoke("Server closed the connection.");
                    return;
                }

                message.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            // Der Server sendet ausschliesslich UTF-8-Text, ein JSON-Objekt pro Frame.
            var json = Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);

            Frame?.Invoke('<', json);

            try
            {
                if (JsonNode.Parse(json) is JsonObject obj)
                    Apply(obj);
            }
            catch (JsonException ex)
            {
                Log?.Invoke($"Ignoring invalid JSON: {ex.Message}");
            }
        }
    }

    // ------------------------------------------------------- Nachrichten

    /// <summary>
    /// Verarbeitet eine Server-Nachricht. Entspricht der apply()-Funktion des
    /// mitgelieferten Referenz-Clients (GSX/remoteClient/js/store.js).
    /// </summary>
    internal void Apply(JsonObject msg)
    {
        var type = msg["type"]?.GetValue<string>();

        switch (type)
        {
            case "hello":
                GsxRunning = msg["gsxRunning"]?.GetValue<bool>() ?? false;
                if (GsxRunning) Restarting = false;

                Capabilities = msg["capabilities"] is JsonArray caps
                    ? caps.Select(c => c?.GetValue<string>() ?? "").Where(s => s.Length > 0).ToArray()
                    : [];

                Log?.Invoke($"hello: engine={msg["engine"]}, sim={msg["sim"]}, " +
                            $"protokoll={msg["protocol"]}, gsxRunning={GsxRunning}");
                StateChanged?.Invoke("hello");
                break;

            case "snapshot":
            {
                // Der Snapshot IST das Modell -- alle Top-Level-Keys ausser den
                // Envelope-Feldern uebernehmen.
                var next = new JsonObject();
                foreach (var kv in msg)
                {
                    if (kv.Key is "v" or "type" or "ts" or "id") continue;
                    next[kv.Key] = kv.Value?.DeepClone();
                }

                State = next;
                IsConnected = true;
                StateChanged?.Invoke("snapshot");
                break;
            }

            case "patch":
            {
                // Flach ersetzen, niemals tief mergen. null bedeutet: Key entfernen.
                var path = msg["path"]?.GetValue<string>();
                if (string.IsNullOrEmpty(path) || path.Length < 2) break;

                var key = path[1..];
                var value = msg["value"];

                if (value is null) State.Remove(key);
                else State[key] = value.DeepClone();

                StateChanged?.Invoke($"patch:{path}");
                break;
            }

            case "event":
            {
                var topic = msg["topic"]?.GetValue<string>();

                if (topic == "engine")
                {
                    GsxRunning = msg["gsxRunning"]?.GetValue<bool>() ?? false;

                    if (msg["restarting"]?.GetValue<bool>() == true) Restarting = true;
                    else if (GsxRunning) Restarting = false;

                    Log?.Invoke($"engine event: GSX is {(GsxRunning ? "up" : "down")}" +
                                (Restarting ? " (restart in progress)" : ""));
                    StateChanged?.Invoke("engine");
                }
                else if (topic == "startup")
                {
                    // Live-Fortschritt beim Hochfahren der Engine.
                    State["startup"] = msg["model"]?.DeepClone() ?? new JsonObject { ["active"] = false };
                    StateChanged?.Invoke("startup");
                }
                break;
            }

            case "result":
            {
                var id = msg["id"]?.GetValue<string>();
                var ok = msg["ok"]?.GetValue<bool>() ?? false;
                var code = msg["error"]?["code"]?.GetValue<string>();
                var text = msg["error"]?["message"]?.GetValue<string>();

                // Wartet CallAsync auf diese Antwort, wertet der Aufrufer sie
                // aus und sagt sie verstaendlich an -- dann nicht zusaetzlich
                // als "GSX rejected the command" im Streifen melden.
                if (id is not null && _calls.TryRemove(id, out var call))
                {
                    Log?.Invoke(ok ? $"Command {id}: ok" : $"Command {id} rejected -- {code}: {text}");
                    call.TrySetResult(msg);
                    break;
                }

                CommandResult?.Invoke(id, ok, ok ? null : $"{code}: {text}");
                break;
            }
        }
    }

    private string? _lastLog;

    /// <summary>Schreibt eine Meldung nur, wenn sie sich von der letzten unterscheidet.</summary>
    private void LogOnce(string text)
    {
        if (_lastLog == text) return;
        _lastLog = text;
        Log?.Invoke(text);
    }

    internal void SetDisconnected()
    {
        if (!IsConnected && !GsxRunning) return;

        IsConnected = false;
        GsxRunning = false;

        // Den alten Zustand verwerfen: sonst zeigt das Board weiter
        // "anforderbar", eine offene Rueckfrage bliebe stehen und eine
        // zuletzt sichtbare GSX-Meldung haenge fest. Nach dem Wiederverbinden
        // kommt ohnehin ein vollstaendiger Snapshot.
        State = new JsonObject();
        StateChanged?.Invoke("disconnected");
    }

    // -------------------------------------------------------- Senden

    /// <summary>Nur fuer Tests: ersetzt das Senden ueber den Socket.</summary>
    internal Func<JsonObject, bool>? SendOverride { get; set; }

    private async Task<bool> SendRawAsync(JsonObject payload)
    {
        if (SendOverride is { } send) return send(payload);

        var socket = _socket;
        if (socket is null || socket.State != WebSocketState.Open)
            return false;

        var json = payload.ToJsonString();
        Frame?.Invoke('>', json);

        var bytes = Encoding.UTF8.GetBytes(json);

        await _sendLock.WaitAsync(_cts.Token);
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, _cts.Token);
            return true;
        }
        catch (Exception ex)
        {
            Log?.Invoke($"Send failed: {ex.Message}");
            return false;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// Schickt ein Kommando an GSX. Die zurueckgegebene ID taucht in der
    /// passenden result-Nachricht wieder auf, so lassen sich Anfrage und
    /// Antwort einander zuordnen.
    /// </summary>
    public async Task<string?> SendCommandAsync(string verb, JsonObject? args = null)
    {
        var id = $"c-{Interlocked.Increment(ref _commandCounter)}";

        var payload = new JsonObject
        {
            ["type"] = "command",
            ["id"] = id,
            ["verb"] = verb
        };

        if (args is not null)
            payload["args"] = args;

        return await SendRawAsync(payload) ? id : null;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<JsonObject>> _calls = new();

    /// <summary>
    /// Schickt ein Kommando und wartet auf die passende result-Nachricht
    /// (§11). null, wenn nichts gesendet werden konnte oder die Antwort
    /// ausbleibt -- dann weiss man nichts ueber den Ausgang.
    /// </summary>
    public async Task<JsonObject?> CallAsync(string verb, JsonObject? args = null, TimeSpan? timeout = null)
    {
        var id = $"c-{Interlocked.Increment(ref _commandCounter)}";
        var call = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _calls[id] = call;

        var payload = new JsonObject { ["type"] = "command", ["id"] = id, ["verb"] = verb };
        if (args is not null) payload["args"] = args;

        try
        {
            if (!await SendRawAsync(payload)) return null;

            var done = await Task.WhenAny(call.Task, Task.Delay(timeout ?? TimeSpan.FromSeconds(10)));
            return done == call.Task ? call.Task.Result : null;
        }
        finally
        {
            _calls.TryRemove(id, out _);
        }
    }

    /// <summary>Fordert einen Service an, z.B. "Refueling" (Guide Anhang B).</summary>
    public Task<string?> TriggerServiceAsync(string serviceId) =>
        SendCommandAsync(GsxVerbs.ServiceTrigger, new JsonObject { ["service"] = serviceId });

    /// <summary>Oeffnet bzw. schliesst das GSX-Menue -- GSX entscheidet, was gerade dran ist.</summary>
    public Task<string?> ToggleMenuAsync() => SendCommandAsync(GsxVerbs.MenuToggle);

    /// <summary>Waehlt den Menueeintrag an der Position <paramref name="index"/>.</summary>
    public Task<string?> PickMenuAsync(int index) =>
        SendCommandAsync(GsxVerbs.MenuPick, new JsonObject { ["index"] = index });

    /// <summary>Fordert einen vollstaendigen Snapshot an. Geht auch, wenn GSX nicht laeuft.</summary>
    public Task<string?> RequestSnapshotAsync() => SendCommandAsync(GsxVerbs.StateGet);

    // ------------------------------------------------------ Auswertung

    /// <summary>Liest das services-Array typisiert aus dem Zustand.</summary>
    public IReadOnlyList<GsxService> GetServices()
    {
        if (State["services"] is not JsonArray array)
            return [];

        var list = new List<GsxService>(array.Count);

        foreach (var node in array)
        {
            if (node is null) continue;

            try
            {
                var svc = node.Deserialize(GsxJsonContext.Default.GsxService);
                if (svc is not null && svc.Id.Length > 0)
                    list.Add(svc);
            }
            catch (JsonException)
            {
                // Einen kaputten Eintrag ueberspringen statt das ganze Board zu verlieren.
            }
        }

        return list;
    }

    /// <summary>
    /// Steht das Flugzeug an einer Position, an der GSX arbeiten kann?
    ///
    /// Massgeblich ist handlerData.gate. Das Handbuch ist an dieser Stelle
    /// eindeutig (§8.13): die Teilobjekte sind null, solange der jeweilige
    /// Zusammenhang fehlt -- ausdruecklich auch "not at a gate". Das ist
    /// verlaesslicher als der Text der Statuszeile, den GSX frei formuliert
    /// und jederzeit umschreiben kann.
    ///
    /// Ersatzweise zaehlt die Positionsangabe: aeltere Zustaende ohne
    /// handlerData sollen das Board nicht dauerhaft sperren.
    /// </summary>
    public bool AtGate
    {
        get
        {
            var handler = State["handlerData"];

            if (handler is not null)
                return handler["gate"] is not null;

            return !string.IsNullOrWhiteSpace(GetString("parking"));
        }
    }

    /// <summary>Bequemer Zugriff auf einen String-Wert im flachen Zustand.</summary>
    public string? GetString(string key) =>
        State[key] switch
        {
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            null => null,
            var n => n.ToString()
        };

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();

        var socket = _socket;
        if (socket is { State: WebSocketState.Open })
        {
            try
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
            }
            catch
            {
                // Beim Beenden ist ein sauberer Close nur noch nice-to-have.
            }
        }

        _cts.Dispose();
        _sendLock.Dispose();
    }
}
