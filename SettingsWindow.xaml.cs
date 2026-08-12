using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GsxVoice.Setup;
using GsxVoice.Settings;
using GsxVoice.Ui;
using GsxVoice.Voice;
using NAudio.CoreAudioApi;

namespace GsxVoice;

/// <summary>
/// Die Einstellungen.
///
/// Bewusst alles auf einer Seite: es sind wenige Punkte, und Reiter zwingen
/// nur zum Suchen. Der Pegelbalken laeuft waehrenddessen mit -- so hoert man
/// nicht nur, dass ein Mikrofon gewaehlt ist, man sieht auch, dass es einen
/// hoert.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Speech? _speech;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };

    // Eine eigene Abfrage nur fuers Belegen. Die Sprechtaste selbst wird dabei
    // nicht angefasst -- sonst waere sie waehrend der Einstellungen tot.
    private PushToTalk? _capture;
    private bool _captureIsMenuKey;

    private IReadOnlyList<MMDevice> _devices = [];
    private bool _loading = true;

    public SettingsWindow(AppSettings settings, Speech? speech)
    {
        InitializeComponent();

        _settings = settings;
        _speech = speech;

        ApplyTexts();
        LoadValues();

        _timer.Tick += (_, _) => Tick();
        _timer.Start();

        Closed += (_, _) =>
        {
            _timer.Stop();
            _capture?.Dispose();
        };
    }

    private void ApplyTexts()
    {
        Title = Texts.Get("settings");
        LanguageHeading.Text = Texts.Get("language").ToUpperInvariant();
        TalkHeading.Text = Texts.Get("talkKey").ToUpperInvariant();
        MenuKeyHeading.Text = Texts.Get("menu").ToUpperInvariant();
        MicHeading.Text = Texts.Get("microphone").ToUpperInvariant();
        BehaviourHeading.Text = Texts.Get("settings").ToUpperInvariant();
        SetupHeading.Text = Texts.Get("setup").ToUpperInvariant();

        RebindButton.Content = Texts.Get("rebind");
        MenuKeyButton.Content = Texts.Get("rebind");
        MenuKeyClearButton.Content = Texts.Get("clear");
        RequireTalkBox.Content = Texts.Get("requireTalkKey");
        AutoOperatorBox.Content = Texts.Get("autoOperator");
        AutoOperatorHint.Text = Texts.Get("autoOperatorHint");
        ExtendTimeoutBox.Content = Texts.Get("extendTimeout");
        AnnounceBox.Content = Texts.Get("announceServices");
        MuteGsxBox.Content = Texts.Get("muteGsx");
        MuteGsxHint.Text = Texts.Get("muteGsxHint");
        ReadMenusBox.Content = Texts.Get("readMenus");
        AlwaysOnTopBox.Content = Texts.Get("alwaysOnTop");
        CheckUpdatesBox.Content = Texts.Get("checkUpdates");
        UpdateHeading.Text = Texts.Get("updateSectionHeading").ToUpperInvariant();
        UpdateVersionText.Text = $"{Texts.Get("currentVersion")}: v{AppInfo.Version}";
        CheckUpdateButton.Content = Texts.Get("checkForUpdatesNow");
        RateLabel.Text = Texts.Get("speechRate");
        FasterLabel.Text = Texts.Get("faster");
        SlowerLabel.Text = Texts.Get("slower");
        SoundButton.Content = Texts.Get("soundSettings");
        GateRuleText.Text = Texts.Get("gateRule");

        SetupIntro.Text = Texts.Get("setupIntro");
        VoiceModelLabel.Text = Texts.Get("voiceModel");
        SpeechModelLabel.Text = Texts.Get("speechModel");
        SpeechModelSizeLabel.Text = Texts.Get("speechModelSize");
        DownloadButton.Content = Texts.Get("download");
        DeleteUnusedModelsButton.Content = Texts.Get("deleteUnusedModels");

        SaveButton.Content = Texts.Get("save");
        CancelButton.Content = Texts.Get("cancel");
        AboutButton.Content = Texts.Get("about");
    }

    private void OnAbout(object sender, RoutedEventArgs e) =>
        new AboutWindow { Owner = this }.ShowDialog();

    private void LoadValues()
    {
        LanguageBox.SelectedIndex = _settings.Language == "en" ? 1 : 0;

        TalkValue.Text = _settings.TalkDisplay;
        ShowMenuKey();

        RequireTalkBox.IsChecked = _settings.RequireTalkKey;
        AutoOperatorBox.IsChecked = _settings.AutoSelectOperator;
        ExtendTimeoutBox.IsChecked = _settings.ExtendMenuTimeout;
        AnnounceBox.IsChecked = _settings.AnnounceServices;
        MuteGsxBox.IsChecked = _settings.MuteGsxVoice;
        ReadMenusBox.IsChecked = _settings.ReadMenus;
        AlwaysOnTopBox.IsChecked = _settings.AlwaysOnTop;
        CheckUpdatesBox.IsChecked = _settings.CheckForUpdates;
        RateSlider.Value = _settings.SpeechRate;

        ShowControllers();
        LoadMicrophones();
        LoadModelSizeOptions();
        UpdateModelState();

        _loading = false;
    }

    /// <summary>
    /// Fuellt die Auswahl der Whisper-Modellgroesse aus <see cref="ModelInstaller.WhisperModels"/>
    /// -- eine einzige Quelle fuer Groessen und Vorgabe, statt sie ein zweites
    /// Mal im XAML zu pflegen. Die Beschriftung kommt aus <see cref="Texts"/>,
    /// wie jeder andere UI-Text auch.
    /// </summary>
    private void LoadModelSizeOptions()
    {
        SpeechModelSizeBox.Items.Clear();

        foreach (var model in ModelInstaller.WhisperModels)
            SpeechModelSizeBox.Items.Add(new ComboBoxItem { Content = ModelSizeText(model.Key), Tag = model.Key });

        var index = Array.FindIndex(ModelInstaller.WhisperModels, m => m.Key == _settings.WhisperModelSize);
        SpeechModelSizeBox.SelectedIndex = index >= 0 ? index : 1;   // "base" als Ausweichwert
    }

    private static string ModelSizeText(string key) => Texts.Get(key switch
    {
        "tiny" => "modelSizeTiny",
        "small" => "modelSizeSmall",
        _ => "modelSizeBase"
    });

    private string SelectedModelKey() =>
        (SpeechModelSizeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? _settings.WhisperModelSize;

    /// <summary>
    /// Dateinamen, die beim Aufraeumen NICHT geloescht werden duerfen: die in
    /// den Einstellungen gewaehlte Groesse, UND die Groesse, die Whisper
    /// gerade tatsaechlich geladen hat -- die koennen auseinanderfallen, wenn
    /// die neu gewaehlte Groesse noch gar nicht heruntergeladen wurde.
    /// </summary>
    private IEnumerable<string> ModelFileNamesToKeep()
    {
        yield return ModelInstaller.ModelFor(SelectedModelKey()).FileName;

        var active = _speech?.ActiveWhisperModelName;
        if (!string.IsNullOrEmpty(active)) yield return active + ".bin";
    }

    /// <summary>
    /// Zeigt die Menuetaste. Der Loeschknopf erscheint nur, wenn es etwas zu
    /// loeschen gibt -- ein "Loeschen" neben "nicht belegt" ist eine Frage,
    /// die sich niemand stellen sollte.
    /// </summary>
    private void ShowMenuKey()
    {
        var set = _settings.MenuDisplay.Length > 0;

        MenuKeyValue.Text = set ? _settings.MenuDisplay : Texts.Get("notSet");
        MenuKeyValue.Foreground = (System.Windows.Media.Brush)FindResource(set ? "Text" : "TextDim");
        MenuKeyClearButton.Visibility = set ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Wird mein Stick ueberhaupt gesehen?
    ///
    /// Dafuer reicht die Anzahl. Die vollstaendige Liste stand hier zuerst,
    /// war aber nutzlos: Windows meldet mehrere Sticks unter demselben
    /// Treibernamen, und vier Zeilen "Microsoft-PC-Joysticktreiber"
    /// beantworten keine Frage. Steht dort eine Null, weiss man, dass es am
    /// Geraet liegt und nicht am Belegen -- mehr muss die Zeile nicht leisten.
    /// </summary>
    private void ShowControllers()
    {
        var found = PushToTalk.Controllers();

        ControllerText.Text = found.Count > 0
            ? $"{Texts.Get("controllers")}: {found.Count}"
            : $"{Texts.Get("controllers")}: {Texts.Get("noControllers")}";
    }

    private void LoadMicrophones()
    {
        try
        {
            _devices = Recorder.List();
            MicBox.Items.Clear();

            foreach (var device in _devices)
                MicBox.Items.Add(device.FriendlyName);

            var index = _devices.ToList().FindIndex(d => d.ID == _settings.MicrophoneId);
            MicBox.SelectedIndex = index >= 0 ? index : 0;
        }
        catch (Exception)
        {
            // Ohne Audiogeraete bleibt die Liste leer -- das Programm laeuft weiter.
        }
    }

    private void Tick()
    {
        if (_speech is not null)
        {
            var level = _speech.MicrophoneLevel;
            var width = (LevelBar.Parent as FrameworkElement)?.ActualWidth ?? 0;

            LevelBar.Width = level < 0 ? 0 : Math.Clamp(Math.Sqrt(level) * width, 0, width);
        }
    }

    // --------------------------------------------------------- Belegen

    /// <summary>
    /// Wartet auf die naechste Taste oder den naechsten Knopf.
    ///
    /// Dieselbe Abfrage bedient beide Belegungen; welche gemeint ist, steht in
    /// <see cref="_captureIsMenuKey"/>.
    /// </summary>
    private void BeginCapture(bool forMenuKey)
    {
        _captureIsMenuKey = forMenuKey;

        _capture?.Dispose();
        _capture = new PushToTalk(new PushToTalk.KeyBinding(TalkKeyKind.Keyboard, 0, KeyModifiers.None, 0, ""));
        _capture.Captured += OnCaptured;
        _capture.BeginCapture();

        if (forMenuKey) MenuKeyValue.Text = Texts.Get("pressNow");
        else TalkValue.Text = Texts.Get("pressNow");
    }

    private void OnCaptured(TalkKeyKind kind, int code, KeyModifiers modifiers, string device, string label)
    {
        Dispatcher.Invoke(() =>
        {
            if (_captureIsMenuKey)
            {
                _settings.MenuKind = kind;
                _settings.MenuDevice = device;
                _settings.MenuLabel = label;
                _settings.MenuModifiers = modifiers;

                if (kind == TalkKeyKind.Keyboard) _settings.MenuKey = code;
                else _settings.MenuButton = code;

                ShowMenuKey();
            }
            else
            {
                _settings.TalkKind = kind;
                _settings.TalkDevice = device;
                _settings.TalkLabel = label;
                _settings.TalkModifiers = modifiers;

                if (kind == TalkKeyKind.Keyboard) _settings.TalkKey = code;
                else _settings.TalkButton = code;

                TalkValue.Text = label;
                _speech?.TalkKey?.Apply(_settings);
            }

            _capture?.Dispose();
            _capture = null;
        });
    }

    private void OnRebind(object sender, RoutedEventArgs e) => BeginCapture(forMenuKey: false);

    private void OnRebindMenuKey(object sender, RoutedEventArgs e) => BeginCapture(forMenuKey: true);

    private void OnClearMenuKey(object sender, RoutedEventArgs e)
    {
        _settings.MenuKey = 0;
        _settings.MenuModifiers = KeyModifiers.None;
        _settings.MenuButton = 0;
        _settings.MenuDevice = "";
        _settings.MenuLabel = "";
        _settings.MenuKind = TalkKeyKind.Keyboard;

        ShowMenuKey();
    }

    // --------------------------------------------------------- Aktionen

    private void OnMicChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _speech is null) return;
        if (MicBox.SelectedIndex < 0 || MicBox.SelectedIndex >= _devices.Count) return;

        _speech.UseMicrophone(_devices[MicBox.SelectedIndex]);
    }

    private void OnOpenSound(object sender, RoutedEventArgs e) => _speech?.OpenSoundSettings();

    /// <summary>
    /// Wird sofort gespeichert, statt auf den Speichern-Knopf zu warten --
    /// genau wie bei der Mikrofonwahl (<see cref="OnMicChanged"/>): der
    /// Download-Knopf gleich darunter muss ab jetzt die neu gewaehlte Groesse
    /// meinen, nicht die zuletzt gespeicherte.
    ///
    /// Liegt die neu gewaehlte Groesse schon auf der Platte (z. B. zurueck zu
    /// einer vorher schon geladenen Groesse gewechselt), wird sofort
    /// umgeschaltet -- ohne Neustart, aus demselben Grund wie beim
    /// Modell-Download selbst.
    /// </summary>
    private void OnSpeechModelSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;

        var key = SelectedModelKey();
        if (key == _settings.WhisperModelSize) return;

        _settings.WhisperModelSize = key;
        _settings.Save();

        UpdateModelState();

        if (ModelInstaller.HasSpeech(key))
            _speech?.Reload();
    }

    /// <summary>
    /// Stoesst dieselbe Pruefung an, die auch beim Start still im Hintergrund
    /// laeuft -- nur eben auf Wunsch und mit sichtbarem Ergebnis, auch wenn
    /// nichts Neues da ist. Die eigentliche Arbeit (pruefen, laden, Badge
    /// setzen) macht das Hauptfenster, damit es nur eine Stelle dafuer gibt.
    /// </summary>
    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        if (Owner is not MainWindow main) return;

        CheckUpdateButton.IsEnabled = false;
        UpdateStatusText.Text = Texts.Get("checkingForUpdates");
        UpdateStatusText.Visibility = Visibility.Visible;

        try
        {
            var info = await main.CheckForUpdatesManuallyAsync();

            UpdateStatusText.Text = info is null
                ? Texts.Get("noUpdateAvailable")
                : string.Format(Texts.Get("updateFoundAndDownloaded"), $"v{info.Version}");
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        DownloadButton.IsEnabled = false;
        DownloadBar.Visibility = Visibility.Visible;

        var progress = new Progress<(string What, double Percent)>(p =>
        {
            DownloadText.Text = $"{p.What}   {p.Percent:0} %";
            DownloadBar.Value = p.Percent;
        });

        var ok = await ModelInstaller.InstallAsync(SelectedModelKey(), progress);

        DownloadBar.Visibility = Visibility.Collapsed;
        DownloadText.Text = ok ? Texts.Get("setupDone") : DownloadText.Text;
        DownloadButton.IsEnabled = !ok;

        // Sofort in Betrieb nehmen. Ein "bitte neu starten" waere die
        // bequemere Loesung -- aber eine, die man beim Fliegen nicht befolgen
        // will, weil die Verbindung zu GSX dabei wegfaellt.
        if (ok)
        {
            _speech?.Reload();
            LoadMicrophones();
        }

        UpdateModelState();
    }

    private void UpdateModelState()
    {
        var hasSpeech = ModelInstaller.HasSpeech(SelectedModelKey());

        VoiceModelState.Text = ModelInstaller.HasVoice
            ? Texts.Get("installed") : Texts.Get("missing");

        SpeechModelState.Text = hasSpeech
            ? Texts.Get("installed") : Texts.Get("missing");

        VoiceModelState.Foreground = (System.Windows.Media.Brush)FindResource(
            ModelInstaller.HasVoice ? "Done" : "Running");

        SpeechModelState.Foreground = (System.Windows.Media.Brush)FindResource(
            hasSpeech ? "Done" : "Running");

        DownloadButton.IsEnabled = !ModelInstaller.HasVoice || !hasSpeech;

        DeleteUnusedModelsButton.Visibility =
            ModelInstaller.UnusedSpeechModelsBytes(ModelFileNamesToKeep()) > 0
                ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Bis zu drei Modellgroessen liessen sich sonst anhaeufen, sobald jemand
    /// mehrere ausprobiert -- genau das Gegenteil von "mit dem Speicher
    /// haushalten". Geloescht wird nur, was weder die gewaehlte noch die
    /// gerade tatsaechlich geladene Groesse ist (siehe <see cref="ModelFileNamesToKeep"/>),
    /// die laufende Spracherkennung kann also nie mitten drin den Boden unter
    /// den Fuessen verlieren.
    /// </summary>
    private void OnDeleteUnusedModels(object sender, RoutedEventArgs e)
    {
        var keep = ModelFileNamesToKeep().ToArray();
        var bytes = ModelInstaller.UnusedSpeechModelsBytes(keep);
        if (bytes == 0) return;

        var confirmed = MessageBox.Show(
            string.Format(Texts.Get("deleteUnusedModelsConfirm"), bytes / 1_000_000),
            Texts.Get("deleteUnusedModels"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        if (!confirmed) return;

        ModelInstaller.DeleteUnusedSpeechModels(keep);
        UpdateModelState();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        _settings.Language = (LanguageBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "de";
        _settings.RequireTalkKey = RequireTalkBox.IsChecked == true;
        _settings.AutoSelectOperator = AutoOperatorBox.IsChecked == true;
        _settings.ExtendMenuTimeout = ExtendTimeoutBox.IsChecked == true;
        _settings.AnnounceServices = AnnounceBox.IsChecked == true;
        _settings.MuteGsxVoice = MuteGsxBox.IsChecked == true;
        _settings.ReadMenus = ReadMenusBox.IsChecked == true;
        _settings.AlwaysOnTop = AlwaysOnTopBox.IsChecked == true;
        _settings.CheckForUpdates = CheckUpdatesBox.IsChecked == true;
        _settings.SpeechRate = Math.Round(RateSlider.Value, 2);

        if (MicBox.SelectedIndex >= 0 && MicBox.SelectedIndex < _devices.Count)
        {
            _settings.MicrophoneId = _devices[MicBox.SelectedIndex].ID;
            _settings.MicrophoneName = _devices[MicBox.SelectedIndex].FriendlyName;
        }

        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        _capture?.CancelCapture();
        DialogResult = false;
    }
}
