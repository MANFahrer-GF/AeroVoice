using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using GsxVoice.Settings;

namespace GsxVoice.Voice;

/// <summary>
/// Die Sprechtaste -- wahlweise eine Taste der Tastatur oder ein Knopf am
/// Joystick.
///
/// Warum beides: im Cockpit wird geredet. Mit dem Copiloten, mit der Lotsin,
/// mit sich selbst. Ein dauerhaft offenes Mikrofon wuerde frueher oder spaeter
/// etwas ausloesen, das niemand wollte. Und wer einen Stick oder ein Yoke hat,
/// will die Funktaste dort haben, wo im echten Flugzeug auch eine sitzt --
/// nicht auf der Tastatur, die beim Fliegen ausser Reichweite ist.
///
/// Abgefragt wird global, nicht ueber das Fenster. Das ist entscheidend:
/// waehrend man fliegt, hat der Simulator den Fokus, und ein Tastendruck
/// erreicht dieses Programm nie.
///
/// Fuer den Joystick wird die alte Multimedia-Schnittstelle benutzt
/// (joyGetPosEx aus winmm.dll) und ausdruecklich NICHT das modernere
/// Windows.Gaming.Input. Der Grund ist praktisch geworden: die moderne
/// Schnittstelle liefert einem gewoehnlichen Fensterprogramm nur dann
/// Knopfdruecke, wenn dessen Fenster im Vordergrund ist -- beim Fliegen ist
/// das aber immer der Simulator, und genau deshalb wurde am Stick nichts
/// erkannt. joyGetPosEx liest den Zustand unabhaengig vom Fokus, kommt ohne
/// Zusatzbibliothek aus und kennt jedes Geraet, das Windows als Joystick
/// fuehrt -- Yokes, Sticks, Schubhebel, Gamepads.
/// </summary>
public sealed class PushToTalk : IDisposable
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    // ------------------------------------------------------ Joystick (winmm)

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfoEx
    {
        public int Size;
        public int Flags;
        public int X, Y, Z, R, U, V;
        public int Buttons;        // Bitmuster: Bit 0 = Knopf 1
        public int ButtonNumber;
        public int Pov;
        public int Reserved1, Reserved2;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JoyCaps
    {
        public ushort Mid;
        public ushort Pid;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;

        public uint Xmin, Xmax, Ymin, Ymax, Zmin, Zmax;
        public uint NumButtons;
        public uint PeriodMin, PeriodMax;
        public uint Rmin, Rmax, Umin, Umax, Vmin, Vmax;
        public uint Caps, MaxAxes, NumAxes, MaxButtons;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string RegKey;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string OemVxD;
    }

    [DllImport("winmm.dll")]
    private static extern int joyGetPosEx(int id, ref JoyInfoEx info);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "joyGetDevCapsW")]
    private static extern int joyGetDevCaps(IntPtr id, ref JoyCaps caps, int size);

    private const int JoyOk = 0;
    private const int ReturnAll = 0x000000FF;
    private const int MaxDevices = 16;

    private readonly CancellationTokenSource _stop = new();

    private TalkKeyKind _kind;
    private int _key;
    private KeyModifiers _modifiers;
    private int _button;
    private string _device = "";

    /// <summary>Wird die Sprechtaste gerade gehalten?</summary>
    public bool IsHeld { get; private set; }

    private DateTime _releasedAt = DateTime.MinValue;

    /// <summary>Meldet Druck und Loslassen.</summary>
    public event Action<bool>? Changed;

    /// <summary>
    /// Waehrend des Neubelegens: meldet die erste erkannte Betaetigung.
    /// Die Werte passen unmittelbar in die Einstellungen. Modifiers ist bei
    /// einem Joystick-Knopf immer <see cref="KeyModifiers.None"/> -- ein
    /// Knopf kennt keine Umschalttasten.
    /// </summary>
    public event Action<TalkKeyKind, int, KeyModifiers, string, string>? Captured;

    /// <summary>Lauscht gerade auf eine neue Belegung?</summary>
    public bool IsCapturing { get; private set; }

    /// <summary>Was Windows gerade an Joysticks kennt -- fuer die Anzeige.</summary>
    public static IReadOnlyList<string> Controllers()
    {
        var found = new List<string>();

        for (var id = 0; id < MaxDevices; id++)
        {
            if (!Read(id, out _)) continue;
            if (ButtonCount(id) == 0) continue;

            // Mit Nummer davor, weil Windows fuer mehrere Sticks oft denselben
            // Treibernamen liefert -- ohne die Nummer stuende sechsmal dasselbe da.
            found.Add($"{id + 1}: {DeviceName(id)} ({ButtonCount(id)} buttons)");
        }

        return found;
    }

    public PushToTalk(AppSettings settings)
    {
        Apply(settings);
        _ = Task.Run(PollAsync);
    }

    /// <summary>
    /// Fuer eine zweite, freie Belegung -- etwa die Taste, die das GSX-Menue
    /// aufruft. Dieselbe Abfrage, nur mit anderen Werten.
    /// </summary>
    public PushToTalk(KeyBinding binding)
    {
        Apply(binding);
        _ = Task.Run(PollAsync);
    }

    /// <summary>Eine Belegung, losgeloest von den Einstellungen.</summary>
    public sealed record KeyBinding(TalkKeyKind Kind, int Key, KeyModifiers Modifiers, int Button, string Device);

    /// <summary>Uebernimmt eine geaenderte Belegung ohne Neustart.</summary>
    public void Apply(AppSettings settings) =>
        Apply(new KeyBinding(settings.TalkKind, settings.TalkKey, settings.TalkModifiers,
                             settings.TalkButton, settings.TalkDevice));

    public void Apply(KeyBinding binding)
    {
        _kind = binding.Kind;
        _key = binding.Key;
        _modifiers = binding.Modifiers;
        _button = binding.Button;
        _device = binding.Device;
    }

    // Was beim Start des Belegens schon gedrueckt war. Ohne diese Aufnahme
    // gewinnt jeder Knopf, der ohnehin dauerhaft "gedrueckt" meldet -- und
    // davon gibt es reichlich: mehrere Sticks melden sich unter demselben
    // Windows-Treiber, und deren ungenutzte Bits stehen fest auf 1. Das
    // Belegen war dadurch sofort vorbei, ohne dass jemand etwas angefasst hat.
    private readonly int[] _baselineButtons = new int[MaxDevices];
    private readonly bool[] _baselineKeys = new bool[256];

    // Eine Umschalttaste (links/rechts Strg/Umschalt/Alt), die fuer sich
    // allein gedrueckt wurde und noch darauf wartet, ob eine zweite Taste
    // dazukommt (dann wird daraus eine Kombination) oder ob sie zuerst
    // losgelassen wird (dann gilt sie allein als Belegung). -1 = keine.
    private int _armedModifierCode = -1;

    /// <summary>Beginnt, auf eine neue Belegung zu warten.</summary>
    public void BeginCapture()
    {
        for (var id = 0; id < MaxDevices; id++)
            _baselineButtons[id] = Read(id, out var info) ? Mask(id, info.Buttons) : 0;

        for (var code = 0; code < 256; code++)
            _baselineKeys[code] = (GetAsyncKeyState(code) & 0x8000) != 0;

        _armedModifierCode = -1;
        IsCapturing = true;
    }

    public void CancelCapture() => IsCapturing = false;

    /// <summary>
    /// Blendet Bits jenseits der wirklich vorhandenen Knoepfe aus.
    /// Windows fuellt den Rest gern mit Einsen.
    /// </summary>
    private static int Mask(int id, int buttons)
    {
        var count = ButtonCount(id);
        if (count <= 0) return 0;
        if (count >= 32) return buttons;

        return buttons & ((1 << count) - 1);
    }

    /// <summary>
    /// Gilt das gerade Gehoerte als gewollt?
    ///
    /// Die Nachlauffrist ist wichtig: die Erkennung liefert ihr Ergebnis erst
    /// einen Moment nach dem letzten Wort, und da hat man die Taste meist schon
    /// losgelassen. Ohne diese Frist ginge fast jedes Kommando verloren.
    /// </summary>
    public bool WasSpokenDeliberately =>
        IsHeld || DateTime.UtcNow - _releasedAt < TimeSpan.FromSeconds(3);

    // -------------------------------------------------------------- Abfrage

    private async Task PollAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                if (IsCapturing) Capture();
                else Update(_kind == TalkKeyKind.Keyboard ? KeyHeld() : ButtonHeld());
            }
            catch (Exception)
            {
                // Ein fehlgeschlagener Abruf darf nichts weiter tun, als beim
                // naechsten Durchgang wiederholt zu werden.
            }

            try { await Task.Delay(30, _stop.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private void Update(bool held)
    {
        if (held == IsHeld) return;

        IsHeld = held;
        if (!held) _releasedAt = DateTime.UtcNow;

        Changed?.Invoke(held);
    }

    /// <summary>
    /// Das oberste Bit sagt: Taste ist im Moment unten -- bei einer
    /// Kombination muessen mindestens die geforderten Zusatztasten dabei
    /// sein, nicht exakt nur die. Bewusst keine Gleichheit: sonst wuerde eine
    /// ganz gewoehnliche, unbelegte Sprechtaste ("V" ohne Zusatz) ploetzlich
    /// nicht mehr ausloesen, sobald zufaellig noch irgendeine Umschalttaste
    /// mit unten ist (Hand am HOTAS-Knopf, der Strg ausloest, o. Ae.) --
    /// eine Verschlechterung fuer jede bestehende einfache Belegung.
    /// </summary>
    private bool KeyHeld() => _key > 0 && IsDown(_key) && CurrentModifiers().HasFlag(_modifiers);

    private static bool IsDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    /// <summary>Welche Umschalttasten sind gerade unten -- unabhaengig von links/rechts.</summary>
    private static KeyModifiers CurrentModifiers()
    {
        var modifiers = KeyModifiers.None;
        if (IsDown(0x11)) modifiers |= KeyModifiers.Ctrl;
        if (IsDown(0x10)) modifiers |= KeyModifiers.Shift;
        if (IsDown(0x12)) modifiers |= KeyModifiers.Alt;
        return modifiers;
    }

    private bool ButtonHeld()
    {
        var id = FindDevice();
        if (id < 0) return false;

        return Read(id, out var info) && (Mask(id, info.Buttons) & (1 << _button)) != 0;
    }

    /// <summary>
    /// Die Nummer des belegten Geraets.
    ///
    /// Gesucht wird ueber Hersteller- und Produktnummer, nicht ueber die
    /// Position in der Liste: steckt man ein Geraet um oder schaltet eines
    /// zu, verschieben sich die Nummern -- und die Sprechtaste laege
    /// anschliessend auf einem anderen Geraet.
    /// </summary>
    private int FindDevice()
    {
        var fallback = -1;

        for (var id = 0; id < MaxDevices; id++)
        {
            if (!Read(id, out _) || ButtonCount(id) == 0) continue;

            if (_device.Length == 0) return id;

            var identifier = Identify(id);

            if (identifier == _device) return id;

            // Gleicher Geraetetyp an anderer Position -- merken, aber weitersuchen.
            if (fallback < 0 && TypeOf(identifier) == TypeOf(_device)) fallback = id;
        }

        return fallback;
    }

    private static bool Read(int id, out JoyInfoEx info)
    {
        info = new JoyInfoEx
        {
            Size = Marshal.SizeOf<JoyInfoEx>(),
            Flags = ReturnAll
        };

        return joyGetPosEx(id, ref info) == JoyOk;
    }

    private static bool Caps(int id, out JoyCaps caps)
    {
        caps = default;
        return joyGetDevCaps(id, ref caps, Marshal.SizeOf<JoyCaps>()) == JoyOk;
    }

    /// <summary>
    /// Erkennungsname eines Geraets: Hersteller- und Produktnummer, dahinter
    /// die Windows-Nummer.
    ///
    /// Beides zusammen, weil keines allein reicht. Mehrere Sticks desselben
    /// Herstellers teilen sich dieselben Nummern -- dann entscheidet die
    /// Position. Und die Position allein taugt nicht, weil sie sich beim
    /// Umstecken verschiebt; deshalb wird beim Suchen zuerst das Ganze
    /// verglichen und erst danach nur der Geraetetyp.
    /// </summary>
    private static string Identify(int id) =>
        Caps(id, out var caps) ? $"{caps.Mid:X4}:{caps.Pid:X4}#{id}" : $"joy{id}";

    private static string TypeOf(string identifier)
    {
        var cut = identifier.IndexOf('#');
        return cut > 0 ? identifier[..cut] : identifier;
    }

    private static string DeviceName(int id) =>
        Caps(id, out var caps) && caps.Name.Length > 0 ? caps.Name : $"Joystick {id + 1}";

    private static int ButtonCount(int id) =>
        Caps(id, out var caps) ? (int)caps.NumButtons : 32;

    // ------------------------------------------------------------ Belegen

    // Links/rechts Strg, Umschalt, Alt -- die einzigen Codes, die als
    // Zusatztaste einer Kombination zaehlen, nie als deren Hauptaste. Die
    // generischen Codes (0x10/0x11/0x12, "irgendein Strg") tauchen absichtlich
    // nicht mit auf: fuer eine ALLEINSTEHENDE Belegung soll immer die genaue
    // Seite gemerkt werden ("Rechte Strg", nicht nur "Strg").
    private static readonly int[] SideModifierCodes = [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5];

    private static bool IsModifierCode(int code) => code is 0x10 or 0x11 or 0x12 || SideModifierCodes.Contains(code);

    /// <summary>
    /// Sucht die erste Betaetigung -- Taste oder Knopf. Was zuerst kommt,
    /// gewinnt. So muss man sich nicht vorher entscheiden, ob man Tastatur
    /// oder Joystick belegen will.
    /// </summary>
    private void Capture()
    {
        // Joystick zuerst. Wer den Stick belegen will, haelt dabei oft noch
        // eine Hand auf der Tastatur; die Reihenfolge entscheidet dann, was
        // gewinnt -- und gemeint ist in diesem Moment der Stick.
        for (var id = 0; id < MaxDevices; id++)
        {
            if (!Read(id, out var info)) continue;

            var now = Mask(id, info.Buttons);

            // Nur was seit dem Beginn NEU dazugekommen ist.
            var fresh = now & ~_baselineButtons[id];
            if (fresh == 0) continue;

            for (var button = 0; button < 32; button++)
            {
                if ((fresh & (1 << button)) == 0) continue;

                IsCapturing = false;

                Captured?.Invoke(TalkKeyKind.GameController, button, KeyModifiers.None, Identify(id),
                                 $"{id + 1}: {DeviceName(id)} -- button {button + 1}");
                return;
            }
        }

        // Tastatur, "richtige" Tasten zuerst -- alles ausser Maustasten, der
        // Abbruchtaste und den Umschalttasten selbst (die zaehlen nur als
        // Zusatz, siehe unten). Kommt hier etwas, ist eine gerade gehaltene
        // Umschalttaste automatisch Teil der Belegung: "Strg+Umschalt+X"
        // entsteht, indem man Strg und Umschalt haelt und dann X drueckt --
        // die beiden Umschalttasten muessen dafuer nicht extra "neu" sein.
        for (var code = 0x08; code <= 0xFE; code++)
        {
            if (code is >= 0x01 and <= 0x06) continue;   // Maus
            if (IsModifierCode(code)) continue;

            if ((GetAsyncKeyState(code) & 0x8000) == 0) continue;
            if (_baselineKeys[code]) continue;           // hielt schon vorher

            if (code == 0x1B) { IsCapturing = false; return; }   // Esc bricht ab

            IsCapturing = false;
            var modifiers = CurrentModifiers();
            Captured?.Invoke(TalkKeyKind.Keyboard, code, modifiers, "",
                             ModifierPrefix(modifiers) + KeyName(code));
            return;
        }

        // Keine "richtige" Taste dazugekommen. Eine Umschalttaste ganz allein
        // gilt weiterhin als eigene Belegung -- aber erst, wenn sie wieder
        // losgelassen wird: sonst wuerde "Strg+Umschalt+X" nie als Kombination
        // ankommen, weil "Strg" schon nach dem ersten Sekundenbruchteil fuer
        // sich alleine gewonnen haette.
        //
        // Der Stand vom BEGINN dieses Durchlaufs wird fuer den Loslass-Test
        // festgehalten, bevor die Schleife ihn evtl. selbst veraendert: haelt
        // man zwei Umschalttasten gleichzeitig, wuerde eine spaeter im Array
        // stehende sonst die zuerst gemerkte noch WAEHREND desselben
        // Durchlaufs ueberschreiben -- das Loslassen der ersten Taste faende
        // dann nie mehr sein Gegenstueck und verpuffte stillschweigend.
        var armedAtStart = _armedModifierCode;

        foreach (var code in SideModifierCodes)
        {
            var down = (GetAsyncKeyState(code) & 0x8000) != 0;

            if (down && !_baselineKeys[code])
            {
                _armedModifierCode = code;
            }
            else if (!down && armedAtStart == code)
            {
                IsCapturing = false;
                _armedModifierCode = -1;
                Captured?.Invoke(TalkKeyKind.Keyboard, code, KeyModifiers.None, "", KeyName(code));
                return;
            }
        }
    }

    /// <summary>"Ctrl+Shift+" vor dem Tastennamen, leer ohne Zusatztasten.</summary>
    public static string ModifierPrefix(KeyModifiers modifiers)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(KeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");

        return parts.Count > 0 ? string.Join("+", parts) + "+" : "";
    }

    /// <summary>Ein lesbarer Name fuer die gaengigen Tasten.</summary>
    public static string KeyName(int code) => code switch
    {
        0xA0 => "Left Shift",
        0xA1 => "Right Shift",
        0xA2 => "Left Ctrl",
        0xA3 => "Right Ctrl",
        0xA4 => "Left Alt",
        0xA5 => "Right Alt",
        0x20 => "Space",
        0x09 => "Tab",
        0x14 => "Caps Lock",
        0x0D => "Enter",
        0x2D => "Insert",
        >= 0x60 and <= 0x69 => $"Numpad {code - 0x60}",
        >= 0x70 and <= 0x87 => $"F{code - 0x6F}",
        >= 0x30 and <= 0x39 => $"{(char)code}",
        >= 0x41 and <= 0x5A => $"{(char)code}",
        _ => $"Key 0x{code:X2}"
    };

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
