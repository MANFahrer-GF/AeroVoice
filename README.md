# AeroVoice — Voice Control for GSX Pro

![AeroVoice — voice control for GSX Pro](Assets/hero.png)

A small Windows desktop app that lets you operate **GSX Pro** (Ground Services X) in
**Microsoft Flight Simulator 2020 / 2024** entirely by voice — hold a push-to-talk key,
speak, and AeroVoice reads out GSX's menus and answers them for you.

Free hobby project by **Thomas Kant**, Gifhorn, Germany. Source is visible for
learning and reference — see [`URHEBERRECHT.md`](URHEBERRECHT.md) for the terms of use.

*(Deutsche Beschreibung: [siehe unten](#deutsch)).*

## Features

- **Push-to-talk voice control** — hold the key, speak, release. Bind it to a single
  keyboard key/joystick button, or a modifier combo like Ctrl+Shift+X if your keys are
  already taken by other add-ons — same for the GSX-menu key.
- **GSX menus read aloud**, including every available option.
- **Flexible, context-aware recognition** — spoken option name, spoken number, or
  letter/NATO codes for stand and apron positions ("Apron Delta", "Stand D12"). Whisper
  gets the current airport's actual live menu entries as extra context, not just a
  fixed example list.
- **Choice of recognition model size** (Tiny/Base/Small) in Settings — trade download
  size against accuracy, with a one-click way to remove a size you're no longer using.
- **More than single services** — "start services" requests catering, water and
  lavatory one after another (refueling stays with your aircraft's EFB), "prepare gate
  alpha twelve" sets up a stand directly without paging the GSX list, "boarding status"
  reads the progress ("84 of 180 passengers") and "status" lists everything running,
  "reload simbrief" refreshes the plan, and "cockpit to ground" gets a "go ahead".
- **Live ground-services overview** with progress bars.
- **GSX on-screen messages** mirrored into the app, kept legible longer than in the sim.
- **Bilingual UI (DE/EN)** — spoken commands are always English, exactly like GSX expects.
- **Fully offline** — speech recognition ([Whisper.net](https://github.com/sandrohanea/whisper.net))
  and speech output ([Piper](https://github.com/rhasspy/piper)) both run locally. No
  account, no cloud, no telemetry.
- **Self-updating** — checks GitHub Releases on startup (or on demand via Settings) and
  offers to install a newer version when one is found (see
  [`Update/UpdateChecker.cs`](Update/UpdateChecker.cs)).

## Requirements

- Windows 10 (21H2+) or Windows 11, 64-bit
- Microsoft Flight Simulator 2020 or 2024
- **GSX Pro** installed and running (this app only controls GSX — it is useless without it)
- A microphone and a free joystick/HOTAS button or keyboard key for push-to-talk

## Getting the app

Grab the latest installer from the [Releases page](../../releases) — no admin rights
needed, it installs to your user profile. The speech models (a few hundred MB) are
downloaded once on first launch.

New here? See [`GETTING_STARTED.md`](GETTING_STARTED.md) for a walkthrough from
install to your first voice command.

## Building from source

```
dotnet publish -c Release -r win-x64 --self-contained true \
    -p:PublishSingleFile=true -p:EnableWindowsTargeting=true
```

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). The build
copies Whisper's native DLLs next to the published `.exe` automatically (see the
`CopyWhisperNativeLibraries` target in `GsxVoice.csproj`) — Whisper.net looks for them
as loose files in `runtimes\win-x64\`, which a single-file publish would otherwise embed
into the `.exe` where Whisper can't find them.

The `installer/` folder holds the [NSIS](https://nsis.sourceforge.io/) script used to
build the Windows installer.

## How it talks to GSX

AeroVoice connects to GSX Pro's built-in **Couatl Remote API v2**
(`ws://127.0.0.1:8744`, documented in the GSX manual) — a WebSocket + JSON interface.
It subscribes once, receives a full state snapshot, and then only patches. No
SimConnect, no WASM module, no LVars.

## Project layout

| Path | What's there |
|---|---|
| `Gsx/` | GSX Remote API client, reconnect handling, state model |
| `Dialog/` | Turns a GSX menu into a spoken question and matches spoken answers back to it |
| `Voice/` | Push-to-talk, microphone capture, Whisper (listening), Piper (speaking) |
| `Setup/` | One-time download of the speech/recognition models |
| `Update/` | Startup update check against GitHub Releases |
| `Ui/` | Bilingual UI text table |
| `Settings/` | Persisted user settings (`einstellungen.json` next to the `.exe`) |
| `installer/` | NSIS installer script and assets |

## License

Source-visible, **not** open source — see [`URHEBERRECHT.md`](URHEBERRECHT.md) for the
full German/English terms. In short: you're welcome to read the code, but modification
and redistribution need Thomas Kant's explicit consent.

## Feedback

Bug reports and suggestions are welcome via [Issues](../../issues).

## Support

AeroVoice is free and always will be — no ads, no telemetry, no subscription. If it
made a rushed turnaround a little easier and you'd like to say thanks, you're welcome
to send a coffee via PayPal: **[cloud@kant.ovh](https://www.paypal.com/donate/?business=cloud@kant.ovh&currency_code=EUR)**.
Never expected, always appreciated.

---

## Deutsch

AeroVoice ist eine kleine Windows-Anwendung, die GSX Pro (Ground Services X) in MSFS
2020/2024 komplett per Sprache bedienbar macht. Sprechtaste halten, sprechen, GSX-Menüs
werden automatisch vorgelesen und die gesprochene Antwort wird erkannt und an GSX
weitergegeben — alles läuft lokal auf dem eigenen Rechner, ohne Internet, Konto oder
Cloud (bis auf den einmaligen Download der Sprachmodelle und die Prüfung auf neue
Versionen).

Sprechtaste und GSX-Menütaste lassen sich auch als Tastenkombination belegen (z. B.
Strg+Umschalt+X), falls die Einzeltasten schon anderweitig vergeben sind. Die
Spracherkennung bekommt außerdem live die tatsächlichen Menüpunkte des aktuellen
Flughafens als Kontext — die Größe des Erkennungsmodells (Tiny/Base/Small) lässt sich
in den Einstellungen frei wählen.

Seit 1.3.0: „start services“ fordert Catering, Wasser und Toilette nacheinander an (die
Betankung bleibt beim EFB des Flugzeugs), „prepare gate alpha twelve“ richtet eine
Position direkt ein, ohne durch die GSX-Liste zu blättern, „boarding status“ liest den
Fortschritt vor („status“ allein alle laufenden Dienste), „reload simbrief“ lädt den
Flugplan neu, und auf „cockpit to ground“ antwortet der Boden mit „go ahead“.

**Voraussetzungen:** Windows 10/11 64-Bit, MSFS 2020 oder 2024, GSX Pro (zwingend
erforderlich), ein Mikrofon, eine freie Sprechtaste (Joystick-Button oder Tastatur).

Die fertige Installer-`.exe` gibt es auf der [Releases-Seite](../../releases). Lizenz
und Nutzungsbedingungen stehen in [`URHEBERRECHT.md`](URHEBERRECHT.md) — der Quelltext
ist einsehbar, aber nicht frei; Änderungen und Weitergabe nur mit ausdrücklicher
Zustimmung von Thomas Kant.

**Unterstützung:** AeroVoice ist kostenlos und bleibt es auch — keine Werbung, keine
Telemetrie, kein Abo. Wer sich bedanken möchte, kann das gerne per PayPal tun:
[cloud@kant.ovh](https://www.paypal.com/donate/?business=cloud@kant.ovh&currency_code=EUR).
Nie erwartet, immer willkommen.
