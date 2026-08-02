using System.Linq;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace GsxVoice.Voice;

/// <summary>
/// Schaut in der Registry nach, welche Stimmen und Spracherkennungen das
/// System wirklich hat.
///
/// Hintergrund: Windows fuehrt zwei getrennte Verzeichnisse.
///   ...\Microsoft\Speech\...          -- die alte SAPI-Welt
///   ...\Microsoft\Speech_OneCore\...  -- die moderne, die Windows 10/11 nutzt
///
/// Die klassische .NET-Schnittstelle System.Speech kennt nur das erste. Auf
/// einem heutigen Windows stehen die Stimmen aber fast nur noch im zweiten --
/// deshalb meldet System.Speech dort "keine Stimmen", obwohl der Rechner
/// problemlos spricht. Genau das ist hier passiert, und diese Diagnose macht
/// es sichtbar, statt uns raten zu lassen.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SpeechDiagnosis
{
    private static readonly (string Label, string Path)[] Hives =
    [
        ("Voices (legacy SAPI)", @"SOFTWARE\Microsoft\Speech\Voices\Tokens"),
        ("Voices (modern, OneCore)", @"SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens"),
        ("Recognizers (legacy SAPI)", @"SOFTWARE\Microsoft\Speech\Recognizers\Tokens"),
        ("Recognizers (modern, OneCore)", @"SOFTWARE\Microsoft\Speech_OneCore\Recognizers\Tokens")
    ];

    public static void Report(Action<string> log)
    {
        foreach (var (label, path) in Hives)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(path);

                if (key is null)
                {
                    log($"{label}: registry key not present");
                    continue;
                }

                var names = key.GetSubKeyNames();

                if (names.Length == 0)
                {
                    log($"{label}: empty");
                    continue;
                }

                // Die Anzeigenamen sind aussagekraeftiger als die Schluesselnamen.
                var display = names.Select(name =>
                {
                    using var entry = key.OpenSubKey(name);
                    return entry?.GetValue("")?.ToString() ?? name;
                });

                log($"{label}: {names.Length} -- {string.Join(" | ", display)}");
            }
            catch (Exception ex)
            {
                log($"{label}: nicht lesbar ({ex.GetType().Name})");
            }
        }
    }
}
