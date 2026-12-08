using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using GsxVoice.Dialog;
using GsxVoice.Gsx;
using GsxVoice.Settings;
using GsxVoice.Ui;
using GsxVoice.Voice;

namespace GsxVoice;

/// <summary>
/// Das Hauptfenster im AeroVoice-Design (Vorlage 2a).
///
/// Aufbau: eigene Titelleiste, Kopfzeile mit Flugdaten und Verbindungschip,
/// Turnaround-Leiste, darunter zwei Spalten -- links die Sprachkarte mit dem
/// grossen Mikrofonknopf und den Dialogzeilen, rechts das Kachelraster der
/// Bodendienste. Die Fachlogik (GSX, Sprache, Dialog) ist unveraendert; hier
/// wird nur die neue Oberflaeche daran gebunden.
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly GsxClient _client = new();
    private readonly ProtocolLog _protocol = new();

    private Speech? _speech;
    private DialogEngine? _dialog;
    private PushToTalk? _menuKey;

    private readonly List<string> _log = [];
    private readonly object _logLock = new();

    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(100) };

    private JsonNode? _menu;
    private bool _menuOpen;
    private string _menuPending = "";
    private DateTime _menuPendingSince = DateTime.MinValue;

    private bool _timeoutApplied;
    private bool _settingsRequested;
    private string _operatorGate = "";

    // Anzeige-Zustand
    private string _flow = "departure";
    private bool _flowManual;
    private readonly Border[] _levelBars = new Border[24];
    private ScaleTransform? _ringScale;
    private Storyboard? _ringStory;
    private bool _ringOn;

    private string? _pendingInstaller;

    public MainWindow()
    {
        InitializeComponent();

        VersionTag.Text = $"v{AppInfo.Version}";
        Title = $"AeroVoice v{AppInfo.Version}";

        BuildLevelBars();
        SetupMicRing();

        Texts.Use(_settings.Language);
        Texts.Changed += ApplyTexts;
        ApplyTexts();

        Topmost = _settings.AlwaysOnTop;

        _ = CheckForUpdatesAsync();

        StartVoice();
        StartMenuKey();
        StartClient();

        _refresh.Tick += (_, _) => Refresh();
        _refresh.Start();

        ShowStartupHint();

        Closed += (_, _) => Shutdown();
    }

    /// <summary>
    /// Die eine Sache, die man am Anfang wissen muss: GSX zeigt sein Menue erst,
    /// wenn man das Werkzeugleisten-Symbol im MSFS in diesem Flug einmal von
    /// Hand angeklickt hat. Danach geht es mit der eingestellten Taste.
    /// </summary>
    /// <summary>
    /// Kurze Form der Menuetasten-Belegung -- "Joystick · Button 11" statt der
    /// vollen Geraetebeschreibung ("2: Microsoft-PC-Joystricktreiber -- button
    /// 11"). Die volle Fassung sprengte die kurze Meldungszeile. Spiegelt
    /// <see cref="ShortTalkLabel"/>, nur ohne das Wort "halten" -- die
    /// Menuetaste wird gedrueckt, nicht gehalten.
    /// </summary>
    private string ShortMenuKeyLabel() =>
        _settings.MenuKind == TalkKeyKind.GameController
            ? $"Joystick · Button {_settings.MenuButton + 1}"
            : PushToTalk.KeyName(_settings.MenuKey);

    private string StartupHintText()
    {
        var key = _settings.MenuDisplay;
        var suffix = key.Length > 0
            ? string.Format(Texts.Get("startupHintKey"), ShortMenuKeyLabel())
            : Texts.Get("startupHintNoKey");

        return $"{Texts.Get("startupHint")} {suffix}";
    }

    /// <summary>Die Tipps, die sich im Meldungsstreifen abwechseln, wenn dieser frei ist.</summary>
    // Ohne Verbindung zu GSX helfen die Bedienungstipps nicht -- dann steht
    // dort nur, woran es liegen kann.
    private string[] IdleTips() => _client.IsConnected
        ? [StartupHintText(), Texts.Get("numberTip")]
        : [Texts.Get("disconnectedHint")];

    private void ShowStartupHint()
    {
        MsgTag.Text = "TIP";
        SetMsgAccent("Running");
        ShowMessage(StartupHintText());
    }

    // =========================================================== Aufbau

    private void StartVoice()
    {
        _speech = new Speech(_settings);
        _speech.Log += text => { AddLog(text); _protocol.Note("VOICE: " + text); };

        _dialog = new DialogEngine(_client, _speech)
        {
            AnnounceServices = _settings.AnnounceServices,
            ReadMenus = _settings.ReadMenus
        };
        _dialog.Log += text => { AddLog(text); _protocol.Note("DIALOG: " + text); };

        _speech.Start(_dialog.BaseVocabulary);
    }

    private void StartMenuKey()
    {
        if (_settings.MenuKey <= 0 && _settings.MenuKind == TalkKeyKind.Keyboard) return;

        _menuKey = new PushToTalk(new PushToTalk.KeyBinding(
            _settings.MenuKind, _settings.MenuKey, _settings.MenuModifiers,
            _settings.MenuButton, _settings.MenuDevice));

        _menuKey.Changed += held =>
        {
            if (!held) return;
            Dispatcher.BeginInvoke(() => _ = ToggleMenuAsync());
        };
    }

    private void StartClient()
    {
        _client.Log += text => { AddLog(text); _protocol.Note("GSX: " + text); };
        _client.Frame += (direction, json) => _protocol.Write(direction, json);
        _client.StateChanged += OnStateChanged;

        _client.CommandResult += (id, ok, error) =>
        {
            if (string.IsNullOrEmpty(id)) return;
            AddLog(ok ? $"Command {id}: ok" : $"Command {id} rejected -- {error}");
            if (!ok) Dispatcher.Invoke(() => ShowMessage($"GSX rejected the command: {error}"));
        };

        AddLog($"{AppInfo.Product} {AppInfo.Version} started.");
        if (_protocol.Path is not null) AddLog($"Log file: {_protocol.Path}");

        _ = _client.RunAsync();
    }

    private void Shutdown()
    {
        _settings.Save();
        _menuKey?.Dispose();
        _speech?.Dispose();
        _protocol.Dispose();
        _ = _client.DisposeAsync();
    }

    // =========================================================== Update

    /// <summary>
    /// Schaut still auf GitHub nach, ob es eine neuere Version gibt, und laedt
    /// sie bei Fund schon mal herunter. Installiert wird trotzdem erst nach
    /// Klick auf den Hinweis in der Kopfzeile -- AeroVoice laeuft womoeglich
    /// waehrend eines Fluges, ein ungefragtes Beenden waere die falsche
    /// Ueberraschung an dieser Stelle.
    /// </summary>
    private async Task CheckForUpdatesAsync()
    {
        if (!_settings.CheckForUpdates) return;

        // Erst mal alles andere anlaufen lassen -- die Update-Pruefung ist die
        // unwichtigste Netzwerkanfrage beim Start.
        await Task.Delay(TimeSpan.FromSeconds(8));

        await RunUpdateCheckAsync();
    }

    // Laesst zwei gleichzeitige Anstoesse (stiller Start-Check und Knopf in
    // den Einstellungen) dieselbe laufende Pruefung teilen, statt zweimal
    // parallel dieselbe Update-Datei herunterzuladen.
    private Task<Update.UpdateInfo?>? _updateCheckInFlight;

    /// <summary>
    /// Der eigentliche Ablauf hinter der Update-Pruefung -- gemeinsam genutzt
    /// vom stillen Start-Check und vom Knopf in den Einstellungen, damit beide
    /// Wege dieselbe Kopfzeilen-Badge setzen statt zwei Kopien zu pflegen.
    /// </summary>
    private Task<Update.UpdateInfo?> RunUpdateCheckAsync() =>
        _updateCheckInFlight ??= RunUpdateCheckCoreAsync();

    private async Task<Update.UpdateInfo?> RunUpdateCheckCoreAsync()
    {
        try
        {
            var info = await Update.UpdateChecker.CheckAsync();
            if (info is null) return null;

            AddLog($"Update available: AeroVoice {info.Version} ({info.ReleaseUrl})");

            var path = await Update.UpdateChecker.DownloadAsync(info);
            if (path is null)
            {
                AddLog("Update download failed -- staying on the current version.");
                return null;
            }

            _pendingInstaller = path;
            AddLog($"Update downloaded: {path}");

            Dispatcher.Invoke(() =>
            {
                UpdateBadgeText.Text = string.Format(Texts.Get("updateBadge"), $"v{info.Version}");
                UpdateBadge.ToolTip = Texts.Get("updateReadyHint");
                UpdateBadge.Visibility = Visibility.Visible;
            });

            return info;
        }
        finally
        {
            // Freigeben, statt fuer immer auf dem ersten Ergebnis sitzenzubleiben --
            // ein spaeterer Knopfdruck soll wieder frisch pruefen duerfen.
            _updateCheckInFlight = null;
        }
    }

    /// <summary>Manueller Anstoss aus den Einstellungen -- unabhaengig vom Haekchen "beim Start pruefen".</summary>
    public Task<Update.UpdateInfo?> CheckForUpdatesManuallyAsync() => RunUpdateCheckAsync();

    private void OnInstallUpdate(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_pendingInstaller is null || !System.IO.File.Exists(_pendingInstaller)) return;

        var confirmed = MessageBox.Show(Texts.Get("updateConfirm"), Texts.Get("updateConfirmTitle"),
                                         MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        if (!confirmed) return;

        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(_pendingInstaller) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddLog($"Could not start the update installer: {ex.Message}");
            return;
        }

        Application.Current.Shutdown();
    }

    // =========================================================== GSX-Zustand

    private void OnStateChanged(string reason)
    {
        if (reason == "snapshot" && _client.State["settings"] is null && !_settingsRequested)
        {
            _settingsRequested = true;
            _ = _client.SendCommandAsync(GsxVerbs.SettingsGet);
        }

        ApplyMenuTimeout();
        ApplyOperatorAutoSelect();
        ApplyMuteGsxVoice();
    }

    private bool _audioApplied;

    /// <summary>
    /// Bringt GSX' eigene Sprachhinweise in den vom Schalter gewuenschten
    /// Zustand -- in beide Richtungen.
    ///
    /// Die doppelte Stimme kam NICHT von GSX, sondern von zwei laufenden
    /// AeroVoice-Instanzen (dagegen hilft die Ein-Instanz-Sperre). GSX darf
    /// also ruhig weiter sprechen. Ist der Schalter aus (Vorgabe), wird eine
    /// zuvor abgeschaltete Warnung wieder eingeschaltet, damit nach dem alten
    /// Verhalten nicht alles stumm bleibt. Nur wenn der Nutzer die GSX-Stimme
    /// bewusst abschaltet, wird sie ausgeschaltet. Einmal pro Sitzung.
    /// </summary>
    private void ApplyMuteGsxVoice()
    {
        if (_audioApplied) return;

        var field = AudioWarnings.Find(_client.State["settings"]);
        if (field is null) return;

        _audioApplied = true;

        bool wanted = !_settings.MuteGsxVoice;   // Schalter aus -> GSX spricht (Warnungen an)
        if (field.On == wanted)
        {
            AddLog($"GSX audio warnings already {(wanted ? "on" : "off")} ({field.Label}).");
            return;
        }

        AddLog(wanted
            ? $"Restoring GSX's own voice cues ({field.Label})."
            : $"Muting GSX's own voice cues ({field.Label}) so only AeroVoice speaks.");
        _protocol.Note($"SETTING: GSX audio warnings {(wanted ? "on" : "off")}");

        _ = _client.SendCommandAsync(GsxVerbs.SettingsSet, new JsonObject
        {
            ["key"] = field.Key,
            ["value"] = wanted
        });
    }

    private void ApplyMenuTimeout()
    {
        if (_timeoutApplied || !_settings.ExtendMenuTimeout) return;

        var field = MenuTimeout.Find(_client.State["settings"]);
        if (field is null) return;

        _timeoutApplied = true;
        if (field.Value >= field.Max) return;

        var note = $"Raising the GSX menu timeout from {field.Value:0} to {field.Max:0} {field.Unit}.";
        AddLog(note);
        _protocol.Note("SETTING: " + note);

        _ = _client.SendCommandAsync(GsxVerbs.SettingsSet, new JsonObject
        {
            ["key"] = field.Key,
            ["value"] = field.Max
        });
    }

    private void ApplyOperatorAutoSelect()
    {
        if (!_settings.AutoSelectOperator) return;

        var gate = _client.State["handlerData"]?["gate"];
        if (gate is null) return;

        var name = gate["uiName"]?.ToString() ?? gate["number"]?.ToString() ?? "?";
        if (name == _operatorGate) return;

        _operatorGate = name;
        AddLog($"Letting GSX pick the handling operator at {name}.");

        _ = _client.SendCommandAsync(GsxVerbs.HandlerSet, new JsonObject
        {
            ["target"] = "gate",
            ["name"] = "autoSelectOperator",
            ["value"] = true
        });
    }

    private void SettleMenu()
    {
        var menu = _client.State["menu"];
        var open = _client.State["menuShown"]?.GetValue<bool>() ?? false;

        var signature = (open ? "1|" : "0|") + (menu?.ToJsonString() ?? "");
        var current = (_menuOpen ? "1|" : "0|") + (_menu?.ToJsonString() ?? "");

        if (signature == current) { _menuPending = ""; return; }

        if (signature != _menuPending)
        {
            _menuPending = signature;
            _menuPendingSince = DateTime.UtcNow;
            return;
        }

        if (DateTime.UtcNow - _menuPendingSince < TimeSpan.FromMilliseconds(400)) return;

        _menu = menu?.DeepClone();
        _menuOpen = open;
        _menuPending = "";
        _dialog?.Update(_menu, _menuOpen);
    }

    // =========================================================== Anzeige

    private void Refresh()
    {
        SettleMenu();
        UpdateHeader();
        UpdateFlow();
        UpdateVoiceCard();
        UpdateServices();
        UpdateGsxMessage();
    }

    private string _gsxMsgShown = "";      // aktuell angezeigter GSX-Text ("" = keiner)
    private DateTime _gsxMsgClearAt;       // Zeitpunkt, ab dem geraeumt wird

    /// <summary>Wie lange eine GSX-Meldung nach dem Ausblenden in GSX noch stehen bleibt.</summary>
    private static readonly TimeSpan GsxMsgLinger = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Zeigt die Meldung, die GSX im Simulator einblendet, im Meldungsstreifen.
    ///
    /// GSX schiebt sie ueber den Zustandsschluessel <c>message</c>
    /// (<c>{ text, visible }</c>, §8.3 der Remote-API) -- kein eigenes
    /// Push-Ereignis. Beim UI-Umbau ging das Auslesen verloren, seitdem blieb
    /// der Streifen leer. Nur bei echter Aenderung anfassen, damit nichts
    /// flackert.
    /// </summary>
    private void UpdateGsxMessage()
    {
        // Ohne Verbindung keine GSX-Meldung nachlaufen lassen -- sonst
        // verdeckt sie bis zu GsxMsgLinger den Verbindungshinweis.
        if (!_client.IsConnected) _gsxMsgShown = "";

        var msg = _client.State["message"];
        var visible = msg?["visible"]?.GetValue<bool>() ?? false;
        var text = msg?["text"]?.ToString() ?? "";

        bool hasMsg = visible && !string.IsNullOrWhiteSpace(text);

        if (hasMsg)
        {
            // Neue oder geaenderte Meldung -> anzeigen. Nur bei echter
            // Aenderung anfassen, damit nichts flackert.
            if (text != _gsxMsgShown)
            {
                _gsxMsgShown = text;
                MsgTag.Text = "GSX";
                SetMsgAccent("Accent");
                AddLog($"GSX message: {text}");
                _protocol.Note("GSX: " + text);
                ShowMessage(text);
            }

            // Solange GSX die Meldung zeigt, die Raeumung immer weiter aufschieben.
            _gsxMsgClearAt = DateTime.UtcNow + GsxMsgLinger;
            return;
        }

        // GSX zeigt gerade nichts. Eine bereits gezeigte Meldung noch nachlaufen
        // lassen, statt sie sofort zu entfernen.
        if (_gsxMsgShown.Length > 0)
        {
            if (DateTime.UtcNow < _gsxMsgClearAt) return;
            _gsxMsgShown = "";
        }

        // Der Streifen ist frei -- hier wechseln sich die Tipps ab, statt dass
        // er die meiste Zeit einfach leer bleibt. Der wichtigste: die Nummer
        // vor einem Menuepunkt trifft IMMER, auch bei schwer erkennbaren
        // Namen (Abfertiger, Catering-Firmen, ...).
        UpdateIdleTip();
    }

    private int _tipIndex = -1;
    private DateTime _tipSwitchAt = DateTime.MinValue;
    private static readonly TimeSpan TipInterval = TimeSpan.FromSeconds(14);

    private bool? _tipConnected;

    private void UpdateIdleTip()
    {
        // Verbindung gekommen oder gegangen: sofort den passenden Tipp zeigen,
        // nicht erst nach Ablauf des Intervalls -- sonst stuende "Keine
        // Verbindung" noch neben dem gruenen Chip.
        if (_tipConnected != _client.IsConnected)
        {
            _tipConnected = _client.IsConnected;
            _tipIndex = -1;
            _tipSwitchAt = DateTime.MinValue;
        }

        if (DateTime.UtcNow < _tipSwitchAt && MsgTag.Text == "TIP") return;

        var tips = IdleTips();
        _tipIndex = (_tipIndex + 1) % tips.Length;
        _tipSwitchAt = DateTime.UtcNow + TipInterval;

        MsgTag.Text = "TIP";
        SetMsgAccent("Running");
        ShowMessage(tips[_tipIndex]);
    }

    private string _connKey = "";
    private string _headerSig = "";

    private void UpdateHeader()
    {
        var connected = _client.IsConnected;
        var asks = _dialog?.Pending is { NeedsAnswer: true };

        // Verbindungschip -- NUR neu faerben, wenn sich der Zustand aendert.
        // Bei jedem Bild neue Pinsel zu setzen liess den Chip flackern.
        var key = asks ? "asks" : connected ? (_client.GsxRunning ? "run" : "notready") : "off";

        if (key != _connKey)
        {
            _connKey = key;

            // Farben exakt wie im Design: sehr dezente Flaeche, klarer farbiger
            // Rand, farbiger Text und Punkt (rgba .09 / .24 ueber dem Bg).
            var (dot, back, edge, label) = key switch
            {
                "asks" => ("#A78BFA", "#1A1B2B", "#312E4D", Texts.Get("connAsks")),
                "run" => ("#34D399", "#102223", "#1B4B3D", Texts.Get("connConnected")),
                "notready" => ("#F5A524", "#211D18", "#44341A", Texts.Get("gsxNotReady")),
                _ => ("#F26D6D", "#21181F", "#43262C", Texts.Get("connDisconnected"))
            };

            var accent = new SolidColorBrush(Hex(dot));
            ConnDot.Fill = accent;
            ConnChip.Background = new SolidColorBrush(Hex(back));
            ConnChip.BorderBrush = new SolidColorBrush(Hex(edge));
            ConnText.Text = label;
            ConnText.Foreground = accent;   // Text in der Chipfarbe -- wie in der Vorlage
        }

        // Flugdaten -- ebenfalls nur bei Aenderung schreiben.
        var airport = _client.State["airport"];
        var code = airport?["icao"]?.ToString()
                   ?? (string.IsNullOrWhiteSpace(airport?.ToString()) ? "—" : airport!.ToString());

        var sub = string.Join("  ·  ", new[]
        {
            _client.GetString("parking"),
            _client.GetString("aircraft"),
            _client.GetString("airline")
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

        var sig = code + "|" + sub;
        if (sig == _headerSig) return;
        _headerSig = sig;

        AirportCode.Text = code;
        HeaderSub.Text = sub;
    }

    // ---------------------------------------------------- Turnaround

    private static readonly (string Key, string Service)[] Departure =
    [
        ("Prep", ""), ("Catering", "Catering"), ("Fuel", "Refueling"),
        ("Boarding", "Boarding"), ("Pushback", "Departure")
    ];

    private static readonly (string Key, string Service)[] Arrival =
    [
        ("Approach", ""), ("Park", ""), ("Jetway", "OperateJetways"),
        ("Deboard", "Deboarding"), ("Cleaning", "Cleaning")
    ];

    private static readonly Dictionary<string, (string De, string En)> StationNames = new()
    {
        ["Prep"] = ("Vorbereitung", "Prep"), ["Catering"] = ("Catering", "Catering"),
        ["Fuel"] = ("Tanken", "Fuel"), ["Boarding"] = ("Boarding", "Boarding"),
        ["Pushback"] = ("Pushback", "Pushback"), ["Approach"] = ("Anflug", "Approach"),
        ["Park"] = ("Parken", "Park"), ["Jetway"] = ("Jetway", "Jetway"),
        ["Deboard"] = ("Deboard", "Deboard"), ["Cleaning"] = ("Reinigung", "Cleaning")
    };

    private string _flowSignature = "";

    private void UpdateFlow()
    {
        var stations = _flow == "arrival" ? Arrival : Departure;
        var board = _client.GetServices();

        var sig = _flow + "|" + string.Join(",", stations.Select(s =>
        {
            var svc = board.FirstOrDefault(b => b.Id == s.Service);
            return $"{s.Key}:{svc?.State}:{svc?.Waiting}";
        }));

        if (sig == _flowSignature) return;
        _flowSignature = sig;

        FlowBar.Items.Clear();

        for (var i = 0; i < stations.Length; i++)
        {
            var (key, service) = stations[i];
            var status = StationStatus(service);

            if (i > 0)
                FlowBar.Items.Add(new Border
                {
                    Width = 18, Height = 1, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 6, 0),
                    Background = new SolidColorBrush(status == 2 || StationStatus(stations[i - 1].Service) == 2
                        ? Hex("#1A6B4E") : Hex("#262E3A"))
                });

            var row = new StackPanel { Orientation = Orientation.Horizontal };

            var dot = new Border
            {
                Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
                Background = new SolidColorBrush(status switch
                {
                    2 => Hex("#34D399"), 1 => Hex("#F5A524"), _ => Hex("#2C3542")
                })
            };
            if (status == 1)
            {
                dot.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Hex("#F5A524"), BlurRadius = 8, ShadowDepth = 0, Opacity = 0.5
                };
            }
            row.Children.Add(dot);

            row.Children.Add(new TextBlock
            {
                Text = Station(key),
                FontSize = 10, FontWeight = status == 1 ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = new SolidColorBrush(status == 0 ? Hex("#5C6675") : Hex("#8894A6")),
                VerticalAlignment = VerticalAlignment.Center
            });

            FlowBar.Items.Add(row);
        }

        UpdateSegButtons();
    }

    /// <summary>0 = offen, 1 = aktiv, 2 = fertig.</summary>
    private int StationStatus(string serviceId)
    {
        if (serviceId.Length == 0)
            return _client.IsConnected ? 2 : 0;   // Prep/Approach/Park: an Verbindung geknuepft

        var svc = _client.GetServices().FirstOrDefault(s => s.Id == serviceId);
        if (svc is null) return 0;

        return svc.State switch
        {
            "completed" => 2,
            "requested" or "performing" or "completing" => 1,
            _ => 0
        };
    }

    private static string Station(string key) =>
        StationNames.TryGetValue(key, out var n) ? (Texts.Language == "en" ? n.En : n.De) : key;

    // ---------------------------------------------------- Sprachkarte

    private bool? _lastHeld;
    private string _lastHeard = "\0";
    private string _lastReply = "\0";
    private string _lastKeyLabel = "";

    private void UpdateVoiceCard()
    {
        if (_speech is null) return;

        var held = _speech.IsTalkKeyHeld;

        // Knopf-Optik nur bei Wechsel setzen (kein Flackern pro Bild).
        if (held != _lastHeld)
        {
            _lastHeld = held;

            if (held)
            {
                MicButton.Background = new SolidColorBrush(Color.FromArgb(46, 77, 163, 255));
                MicButton.BorderBrush = new SolidColorBrush(Hex("#4DA3FF"));
                MicIcon.Stroke = new SolidColorBrush(Hex("#7FBEFF"));
                TalkLabel.Text = Texts.Get("talkListening");
                TalkLabel.Foreground = new SolidColorBrush(Hex("#7FBEFF"));
                StartRing();
            }
            else
            {
                MicButton.Background = new SolidColorBrush(Hex("#171F2A"));
                MicButton.BorderBrush = new SolidColorBrush(Hex("#2A3542"));
                MicIcon.Stroke = new SolidColorBrush(Hex("#8894A6"));
                TalkLabel.Text = Texts.Get("talkPTT");
                TalkLabel.Foreground = new SolidColorBrush(Hex("#8894A6"));
                StopRing();
            }
        }

        // Pegel folgt jedem Bild -- das ist der Sinn der Balken.
        UpdateLevelBars(held, _speech.MicrophoneLevel);

        // Taste: kurze Form. Der volle Geraetename wuerde die Zeile sprengen
        // (er stand im Screenshot beidseitig abgeschnitten). Das Mikrofon steht
        // in den Einstellungen, hier gehoert nur die Taste hin.
        var keyLabel = ShortTalkLabel();
        if (keyLabel != _lastKeyLabel) { _lastKeyLabel = keyLabel; TalkKeyLabel.Text = keyLabel; }

        // Dialogzeilen nur bei Aenderung.
        var heard = _dialog?.LastHeard ?? "";
        if (heard != _lastHeard) { _lastHeard = heard; HeardText.Text = heard.Length > 0 ? $"„{heard}“" : ""; }

        var reply = _dialog?.LastReply ?? "";
        if (reply != _lastReply) { _lastReply = reply; ReplyText.Text = reply; }
    }

    private string ShortTalkLabel()
    {
        var hold = Texts.Get("holdWord");

        return _settings.TalkKind == TalkKeyKind.GameController
            ? $"Joystick · Button {_settings.TalkButton + 1} {hold}"
            : $"{PushToTalk.KeyName(_settings.TalkKey)} {hold}";
    }

    // Feste, eingefrorene Pinsel -- werden geteilt, nie pro Bild neu erzeugt.
    private static readonly Brush BarActive = Frozen("#4DA3FF");
    private static readonly Brush BarIdle = Frozen("#212A36");
    private bool _barsListening;

    private void BuildLevelBars()
    {
        for (var i = 0; i < _levelBars.Length; i++)
        {
            var bar = new Border
            {
                Width = 4, Height = 3, CornerRadius = new CornerRadius(1),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 0, 1, 0),
                Background = BarIdle
            };
            _levelBars[i] = bar;
            LevelBars.Items.Add(bar);
        }
    }

    /// <summary>
    /// Der frühere Fassung kostete Leistung: sie erzeugte 24 Pinsel und parste
    /// 24 Farbtexte in JEDEM Bild (~300-mal je Sekunde). Das ruckte die ganze
    /// Oberflaeche. Jetzt werden zwei feste Pinsel geteilt, und die Farbe wird
    /// nur beim Wechsel gesetzt -- pro Bild aendert sich nur die Hoehe.
    /// </summary>
    private void UpdateLevelBars(bool listening, double level)
    {
        if (listening != _barsListening)
        {
            _barsListening = listening;
            var brush = listening ? BarActive : BarIdle;
            foreach (var bar in _levelBars)
            {
                bar.Background = brush;
                if (!listening) bar.Height = 3;
            }
        }

        if (!listening || level < 0) return;

        var n = _levelBars.Length;
        for (var i = 0; i < n; i++)
        {
            var centre = 1 - Math.Abs(i - (n - 1) / 2.0) / ((n - 1) / 2.0);
            var wobble = 0.7 + 0.3 * Math.Abs(Math.Sin(i * 1.7 + level * 20));
            var h = 3 + Math.Sqrt(level) * 17 * (0.35 + 0.65 * centre) * wobble;
            _levelBars[i].Height = Math.Clamp(h, 3, 20);
        }
    }

    private static SolidColorBrush Frozen(string hex)
    {
        var b = new SolidColorBrush(Hex(hex));
        b.Freeze();
        return b;
    }

    private void SetupMicRing()
    {
        _ringScale = new ScaleTransform(1, 1);
        MicRing.RenderTransformOrigin = new Point(0.5, 0.5);
        MicRing.RenderTransform = _ringScale;
    }

    private void StartRing()
    {
        if (_ringOn) return;
        _ringOn = true;

        MicRing.StrokeThickness = 2;

        _ringStory = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };

        var grow = new DoubleAnimation(1, 1.45, TimeSpan.FromSeconds(1.4));
        Storyboard.SetTarget(grow, _ringScale);
        Storyboard.SetTargetProperty(grow, new PropertyPath("ScaleX"));
        var grow2 = grow.Clone();
        Storyboard.SetTargetProperty(grow2, new PropertyPath("ScaleY"));

        var fade = new DoubleAnimation(0.45, 0, TimeSpan.FromSeconds(1.4));
        Storyboard.SetTarget(fade, MicRing);
        Storyboard.SetTargetProperty(fade, new PropertyPath("Opacity"));

        _ringStory.Children.Add(grow);
        _ringStory.Children.Add(grow2);
        _ringStory.Children.Add(fade);
        _ringStory.Begin();
    }

    private void StopRing()
    {
        if (!_ringOn) return;
        _ringOn = false;
        _ringStory?.Stop();
        MicRing.Opacity = 0;
    }

    // ---------------------------------------------------- Dienste

    private static readonly Dictionary<string, string> Icons = new()
    {
        ["Deboarding"] = "M4 20V4h8v16M12 12h9m-3-3 3 3-3 3",
        ["Boarding"] = "M20 20V4h-8v16M12 12H3m3-3-3 3 3 3",
        ["Refueling"] = "M4 20V5a1 1 0 0 1 1-1h6a1 1 0 0 1 1 1v15M3 20h11M6 8h5M15 9v7a2 2 0 0 0 4 0V7l-3-3",
        ["Catering"] = "M2 16V7h11v9M13 10h4l3 3v3h-7M5.5 19a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3zM17.5 19a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3z",
        ["Departure"] = "M20 5v14M16 12H4m4-4-4 4 4 4",
        ["OperateJetways"] = "M3 19V9h9l6 4v6M3 13h9M8 19v-6",
        ["OperateStairs"] = "M3 20h4v-4h4v-4h4V8h4V4",
        ["GPU"] = "M13 3 5 14h6l-1 7 8-11h-6l1-7z",
        ["DeIce"] = "M12 2v20M3.5 7l17 10M20.5 7l-17 10",
        ["Water"] = "M12 3s6 6.4 6 10.4A6 6 0 0 1 6 13.4C6 9.4 12 3 12 3z",
        ["Lavatory"] = "M12 3a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5zM8.5 21v-6h-2l2-5h7l2 5h-2v6z",
        ["Cleaning"] = "m4 20 7-7M13 11l3-3 4 4-3 3zM11 13l-4 1-1 4"
    };

    private string _serviceSignature = "";

    private void UpdateServices()
    {
        var board = _client.GetServices();
        var atGate = _client.AtGate;
        var sorted = SortServices(board);

        var sig = atGate + "|" + string.Join("|", sorted.Select(s =>
            $"{s.Id}{s.State}{s.Waiting}{s.CanTrigger}{s.Progress?.Percent:0}"));

        if (sig == _serviceSignature) return;
        _serviceSignature = sig;

        ServiceList.Items.Clear();
        foreach (var svc in sorted)
            ServiceList.Items.Add(BuildTile(svc, atGate));

        var available = board.Count(s => atGate && s.CanTrigger);
        ServicesCount.Text = string.Format(Texts.Get("countAvailable"), available);
    }

    /// <summary>Sortierung nach Spec: laufend, anforderbar, fertig, uebersprungen.</summary>
    private List<GsxService> SortServices(IReadOnlyList<GsxService> board)
    {
        int Rank(GsxService s) => s.State switch
        {
            "requested" or "performing" or "completing" => 0,
            "available" => 1,
            "completed" => 2,
            _ => 3
        };

        // Abflugtypische Reihenfolge: Deboard/Cleaning nach hinten; bei Ankunft
        // umgekehrt. Nur ein leichter Schub, keine feste Verdrahtung.
        int Bias(GsxService s)
        {
            var late = _flow == "departure"
                ? s.Id is "Deboarding" or "Cleaning"
                : s.Id is "Boarding" or "Departure" or "Refueling";
            return late ? 1 : 0;
        }

        return board
            .Select((s, i) => (s, i))
            .OrderBy(t => Rank(t.s)).ThenBy(t => Bias(t.s)).ThenBy(t => t.i)
            .Select(t => t.s)
            .ToList();
    }

    private UIElement BuildTile(GsxService svc, bool atGate)
    {
        var state = atGate ? svc.State : "unavailable";
        var (bg, border, symbol, nameCol) = TileColours(state, svc.Waiting);

        var usable = atGate && svc.CanTrigger;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Symbol
        if (Icons.TryGetValue(svc.Id, out var path))
        {
            grid.Children.Add(new Path
            {
                Data = Geometry.Parse(path),
                Stroke = new SolidColorBrush(symbol), StrokeThickness = 1.6,
                Fill = Brushes.Transparent, Width = 15, Height = 15, Stretch = Stretch.Uniform,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 9, 0)
            });
        }

        var col = new StackPanel();
        Grid.SetColumn(col, 1);
        col.Children.Add(new TextBlock
        {
            Text = svc.DisplayName.Length > 0 ? svc.DisplayName : svc.Id,
            FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(nameCol), TextTrimming = TextTrimming.CharacterEllipsis
        });
        col.Children.Add(new TextBlock
        {
            Text = StateLabel(state, svc.Waiting).ToUpperInvariant(),
            FontSize = 9, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(symbol), Margin = new Thickness(0, 2, 0, 0)
        });
        grid.Children.Add(col);

        // Inhalt oben, Fortschrittsbalken (2 px) unten an der Kachelkante.
        var stack = new StackPanel();
        stack.Children.Add(grid);

        if (svc.Progress is { Total: > 0 } p)
        {
            var pct = Math.Clamp(p.Current / p.Total, 0, 1);

            var track = new Grid { Height = 2, Margin = new Thickness(0, 7, 0, 0) };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pct, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - pct, GridUnitType.Star) });

            var fill = new Border { CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(symbol) };
            Grid.SetColumn(fill, 0);
            track.Children.Add(fill);
            stack.Children.Add(track);
        }

        var tile = new Border
        {
            Background = new SolidColorBrush(bg),
            BorderBrush = new SolidColorBrush(border), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 0, 6, 6), Child = stack,
            Cursor = usable ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow
        };

        if (usable)
        {
            tile.MouseLeftButtonUp += async (_, _) =>
            {
                AddLog($"Requesting {svc.Id} by click.");
                await _client.TriggerServiceAsync(svc.Id);
            };
            tile.MouseEnter += (_, _) => tile.BorderBrush = new SolidColorBrush(Hex("#3A465A"));
            tile.MouseLeave += (_, _) => tile.BorderBrush = new SolidColorBrush(border);
        }

        return tile;
    }

    private static (Color Bg, Color Border, Color Symbol, Color Name) TileColours(string state, bool waiting)
    {
        if (waiting) return (Hex("#191A18"), Hex("#3A3122"), Hex("#F5A524"), Hex("#E6EBF2"));

        return state switch
        {
            "completed" => (Hex("#131A22"), Hex("#22303A"), Hex("#34D399"), Hex("#E6EBF2")),
            "performing" or "requested" or "completing" =>
                (Hex("#191A18"), Hex("#3A3122"), Hex("#F5A524"), Hex("#E6EBF2")),
            "available" => (Hex("#131A26"), Hex("#25384F"), Hex("#4DA3FF"), Hex("#E6EBF2")),
            _ => (Hex("#10141B"), Hex("#1D242E"), Hex("#4A5464"), Hex("#5C6675"))
        };
    }

    private static string StateLabel(string state, bool waiting)
    {
        var key = state switch
        {
            "completed" => "st_completed",
            "performing" or "completing" => "st_performing",
            "requested" => "st_requested",
            "available" => "st_available",
            "bypassed" => "st_bypassed",
            _ => "st_unavailable"
        };
        return Texts.Get(key);
    }

    // ---------------------------------------------------- GSX-Meldung

    private void ShowMessage(string text)
    {
        MsgText.Text = text;
        MsgStrip.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Faerbt Balken und Kennzeichen des Streifens -- Tipp amber, GSX blau.</summary>
    private void SetMsgAccent(string brushKey)
    {
        if (FindResource(brushKey) is System.Windows.Media.Brush brush)
        {
            MsgBar.Background = brush;
            MsgTag.Foreground = brush;
        }
    }

    // =========================================================== Knoepfe

    private async System.Threading.Tasks.Task ToggleMenuAsync()
    {
        // Ohne Verbindung oder ohne laufendes GSX passiert nichts -- dann
        // nicht den Werkzeugleisten-Tipp als Ursache nennen, sondern die echte.
        if (!_client.IsConnected || !_client.GsxRunning)
        {
            MsgTag.Text = "TIP";
            SetMsgAccent("Running");
            ShowMessage(Texts.Get(_client.IsConnected ? "gsxNotReady" : "disconnectedHint"));
            _tipSwitchAt = DateTime.UtcNow + TipInterval;   // ein volles Intervall stehen lassen
            return;
        }

        var open = _client.State["menuShown"]?.GetValue<bool>() ?? false;

        if (open)
        {
            await _client.SendCommandAsync(GsxVerbs.MenuClose);
            return;
        }

        await _client.ToggleMenuAsync();
        await System.Threading.Tasks.Task.Delay(1500);

        if (_client.State["menuShown"]?.GetValue<bool>() != true)
            ShowMessage(Texts.Get("toolbarHint"));
    }

    private async void OnToggleMenu(object sender, RoutedEventArgs e) => await ToggleMenuAsync();

    private async void OnReload(object sender, RoutedEventArgs e)
    {
        AddLog("Asking GSX for a fresh snapshot.");
        await _client.RequestSnapshotAsync();
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        GearBtn.Tag = "active";
        var window = new SettingsWindow(_settings, _speech) { Owner = this };
        var ok = window.ShowDialog();
        GearBtn.Tag = null;

        if (ok != true) return;

        _settings.Save();
        Texts.Use(_settings.Language);
        Topmost = _settings.AlwaysOnTop;
        _speech?.TalkKey?.Apply(_settings);
        PiperVoice.LengthScale = _settings.SpeechRate;

        if (_dialog is not null)
        {
            _dialog.AnnounceServices = _settings.AnnounceServices;
            _dialog.ReadMenus = _settings.ReadMenus;
        }

        _menuKey?.Dispose();
        _menuKey = null;
        StartMenuKey();

        ApplyTexts();
    }

    private void OnOpenHelp(object sender, RoutedEventArgs e)
    {
        HelpBtn.Tag = "active";
        new HelpWindow { Owner = this }.ShowDialog();
        HelpBtn.Tag = null;
    }

    private void OnLangDe(object sender, RoutedEventArgs e) => SetLanguage("de");
    private void OnLangEn(object sender, RoutedEventArgs e) => SetLanguage("en");

    private void SetLanguage(string lang)
    {
        if (_settings.Language == lang) return;
        _settings.Language = lang;
        _settings.Save();
        Texts.Use(lang);
        ApplyTexts();
    }

    private void OnFlowDeparture(object sender, RoutedEventArgs e) { _flow = "departure"; _flowManual = true; _flowSignature = ""; _serviceSignature = ""; }
    private void OnFlowArrival(object sender, RoutedEventArgs e) { _flow = "arrival"; _flowManual = true; _flowSignature = ""; _serviceSignature = ""; }

    // Fensterknoepfe
    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnCloseWin(object sender, RoutedEventArgs e) => Close();

    // =========================================================== Kleinkram

    private void ApplyTexts()
    {
        ServicesHeading.Text = Texts.Get("servicesUpper");
        MenuButton.Content = Texts.Get("toggleMenu");
        ReloadButton.Content = Texts.Get("reload");
        FlowDep.Content = Texts.Get("flowDeparture");
        FlowArr.Content = Texts.Get("flowArrival");
        LangDe.Content = "DE";
        LangEn.Content = "EN";

        UpdateSegButtons();
        UpdateLangButtons();

        // Aenderungs-Caches leeren, damit nach einem Sprachwechsel alles neu
        // gezeichnet wird.
        _serviceSignature = "";
        _flowSignature = "";
        _connKey = "";
        _headerSig = "";
        _lastHeld = null;
        _lastKeyLabel = "";
        _lastHeard = "\0";
        _lastReply = "\0";

        // Ein Tipp (Tag "TIP") stand bisher fest in der Sprache, in der er
        // einmal erzeugt wurde -- ein Sprachwechsel liess ihn in der alten
        // Sprache stehen. Eine echte GSX-Meldung (Tag "GSX") ist immer
        // Englisch und bleibt unangetastet. Den GERADE gezeigten Tipp neu
        // zeichnen, nicht auf den ersten zurueckspringen.
        if (MsgTag.Text == "TIP" && _tipIndex >= 0)
        {
            var tips = IdleTips();
            ShowMessage(tips[Math.Min(_tipIndex, tips.Length - 1)]);
        }
    }

    private void UpdateLangButtons()
    {
        var de = _settings.Language != "en";
        LangDe.Background = new SolidColorBrush(de ? Hex("#232C39") : Colors.Transparent);
        LangDe.Foreground = new SolidColorBrush(de ? Hex("#E6EBF2") : Hex("#8894A6"));
        LangEn.Background = new SolidColorBrush(!de ? Hex("#232C39") : Colors.Transparent);
        LangEn.Foreground = new SolidColorBrush(!de ? Hex("#E6EBF2") : Hex("#8894A6"));
    }

    private void UpdateSegButtons()
    {
        var dep = _flow == "departure";
        FlowDep.Background = new SolidColorBrush(dep ? Hex("#232C39") : Colors.Transparent);
        FlowDep.Foreground = new SolidColorBrush(dep ? Hex("#E6EBF2") : Hex("#8894A6"));
        FlowArr.Background = new SolidColorBrush(!dep ? Hex("#232C39") : Colors.Transparent);
        FlowArr.Foreground = new SolidColorBrush(!dep ? Hex("#E6EBF2") : Hex("#8894A6"));
    }

    // Farbtexte einmal parsen und merken. ColorConverter ist langsam; ihn in
    // heissen Pfaden wiederholt aufzurufen war eine der Latenzquellen.
    //
    // Lazy angelegt (??=): die festen Pegel-Pinsel (BarActive/BarIdle) rufen
    // Hex() schon waehrend der statischen Feld-Initialisierung auf -- da darf
    // der Cache nicht von der Feld-Reihenfolge abhaengen, sonst stuerzt das
    // Fenster beim Laden ab.
    private static Dictionary<string, Color>? _colorCache;

    private static Color Hex(string hex)
    {
        _colorCache ??= new Dictionary<string, Color>();

        if (!_colorCache.TryGetValue(hex, out var c))
        {
            c = (Color)ColorConverter.ConvertFromString(hex);
            _colorCache[hex] = c;
        }
        return c;
    }

    private void AddLog(string text)
    {
        Diagnostics.AppLog.Info("APP", text);

        lock (_logLock)
        {
            _log.Add($"{DateTime.Now:HH:mm:ss}  {text}");
            if (_log.Count > 400) _log.RemoveRange(0, _log.Count - 400);
        }
    }
}
