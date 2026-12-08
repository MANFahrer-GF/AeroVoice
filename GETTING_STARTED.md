# AeroVoice — First Steps

A short walkthrough from "just downloaded it" to "talking to GSX." Everything
here is also available inside the app itself under **Help** (top right).

## Before you install

- Windows 10 (21H2+) or Windows 11, 64-bit
- Microsoft Flight Simulator 2020 or 2024
- **GSX Pro** installed — AeroVoice only controls GSX, it does nothing without it
- A microphone
- A spare keyboard key or joystick/HOTAS/yoke button for push-to-talk

## 1. Install

Download the installer from the [Releases page](../../releases) —
`AeroVoiceSetup.exe`. No admin rights needed, it installs into your user
profile. Run it, click through the wizard, launch AeroVoice.

## 2. One-time setup

Before AeroVoice can hear or say anything, open **Settings** (gear icon, top
right) and set up four things:

- **Microphone** — pick the right device. The level bar underneath should
  visibly move while you speak. If it doesn't: either the wrong device is
  selected, or Windows is blocking access (*Privacy & security → Microphone →
  turn on access for apps and desktop apps*).
- **Push-to-talk** — click **Rebind** and press the key or controller/yoke
  button you want to use. Without this, AeroVoice won't react to anything.
- **GSX menu key** *(optional but recommended)* — opens and closes the GSX
  menu directly, without having to click inside MSFS.
- **Setup** (bottom of Settings) — check that *Voice (Piper)* and *Speech
  recognition (Whisper)* both show **installed**. If either shows
  **missing**, click **Download now** — about 220 MB, one time only,
  everything runs offline afterwards. Without this, AeroVoice listens but
  doesn't understand anything.

You can also switch the interface language (German/English) at the top of
Settings — this only changes the UI text, spoken commands are always English
because that's what GSX itself expects.

## 3. Before each flight

1. Open the GSX menu once in MSFS via its toolbar icon. This has to be done
   by hand once per flight — GSX then remembers it for the rest of the
   flight.
2. If you assigned a GSX menu key in Settings, it now opens/closes that menu
   instantly by key press or controller button, no need to click inside MSFS.
3. Hold the push-to-talk key, say the command, release it. AeroVoice only
   listens while the key is held — no always-on listening, no false hits
   from cockpit background noise.
4. AeroVoice reads every GSX menu item and every follow-up question out
   loud, so you don't have to look at the screen during ground handling.

## How AeroVoice reacts to speech

Hold the talk key → the card shows **LISTENING**. Release it → AeroVoice
briefly processes the recording (**processing …**). If a GSX menu item is
recognized, AeroVoice picks it and shows the last action; for a real
follow-up question from GSX it also reads the answer out loud.

Say numbers like gate or stand numbers **with the word in front**, e.g.
*"gate 130"* or *"ramp 7"* — otherwise AeroVoice can't match the number to a
field and ignores it. **"Yes"** and **"No"** are recognized for yes/no
questions, even as a short call.

If nothing, or nothing clear, was understood, simply nothing happens —
AeroVoice would rather click nothing than the wrong thing.

## Recognized commands

The commands themselves are always spoken in English — exactly as GSX shows
them in its own menu:

```
request refueling · request boarding · request deboarding · request catering
request pushback · request jetway · request stairs · request ground power
request de-icing · request water service · request lavatory service
request cabin cleaning

start services   (catering, water and lavatory one after another; no refueling)
prepare gate / stand / parking + code (e.g. "prepare gate alpha twelve")
status · boarding status · refueling status · ...
reload simbrief · cockpit to ground

pushback: nose left · nose right · tail left · tail right
southeast on apron · southwest on apron · straight pushback

yes · no · gate / stand / ramp + number (e.g. "gate 130")
```

## Tips & troubleshooting

- **No sound with the announcements?** Under Settings → *Setup*, check that
  voice and speech recognition both show **installed** — if not, click
  **Download now**.
- **Speech not recognized even though the microphone is set correctly?**
  Also check under *Setup* that speech recognition itself really shows
  **installed**, not just the voice.
- **GSX suddenly stopped talking?** Check *"Turn off GSX's own voice"* under
  Settings — if it's checked by mistake, uncheck it to let GSX speak
  normally again.
- **Sounds doubled?** Check Task Manager for AeroVoice running twice by
  mistake — AeroVoice prevents this on its own, but it's worth a look if it
  ever happens.
- **The header says "Disconnected"?** Then AeroVoice can't reach GSX. Is
  MSFS with GSX running? The remote control server must be enabled in GSX's
  in-sim panel.
- **Still stuck?** A log for troubleshooting always sits in the `logs`
  folder next to the program, also reachable via *About → Open log folder*.
  Open an [Issue](../../issues) with what you were doing and what the log
  shows.

## Updating later

AeroVoice checks GitHub for a newer version automatically shortly after
startup, and downloads it in the background if found — a small badge appears
next to the "AeroVoice" title, click it to install (with confirmation first,
since it needs to close and restart). You can also trigger this manually
any time via **Settings → Check now**.
