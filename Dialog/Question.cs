using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GsxVoice.Dialog;

/// <summary>Um was fuer ein Menue handelt es sich?</summary>
public enum QuestionKind
{
    /// <summary>Das Hauptmenue -- eine Liste von Diensten, keine Rueckfrage.</summary>
    ServiceMenu,

    /// <summary>Eine echte Rueckfrage, auf die GSX eine Antwort erwartet.</summary>
    Question
}

/// <summary>
/// Ein GSX-Menue, aufbereitet zum Vorlesen.
///
/// Entscheidend ist die Unterscheidung zwischen Hauptmenue und Rueckfrage.
/// Das Hauptmenue steht bei GSX die meiste Zeit offen -- wuerde das Programm
/// das jedes Mal vorlesen, waere es nach zwei Minuten unertraeglich. Eine
/// Rueckfrage dagegen blockiert den Ablauf, bis jemand antwortet, und genau
/// die soll man hoeren, auch wenn man gerade nicht auf den Bildschirm schaut.
/// </summary>
public sealed class Question
{
    public required QuestionKind Kind { get; init; }
    public required string Title { get; init; }
    public required IReadOnlyList<string> Entries { get; init; }
    public required IReadOnlyList<bool> Disabled { get; init; }

    /// <summary>Fingerabdruck, um dieselbe Frage nicht zweimal vorzulesen.</summary>
    public required string Signature { get; init; }

    public bool NeedsAnswer => Kind == QuestionKind.Question;

    /// <summary>
    /// Das Hauptmenue -- und nur das. Alles andere gilt als Rueckfrage.
    ///
    /// Vorher lief es umgekehrt: eine Liste von Schluesselwoertern sollte
    /// Rueckfragen erkennen. Das musste schiefgehen, weil GSX weit mehr
    /// Menuetitel hat, als man vorhersehen kann -- und jedes uebersehene Menue
    /// blieb stumm. Andersherum kann nichts durchrutschen: was nicht das
    /// bekannte Hauptmenue ist, wird vorgelesen.
    /// </summary>
    private static readonly Regex MainMenu = new(
        @"activate services|ground services|additional services|main menu|" +
        @"customize|settings|price list|invoice",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Question? From(JsonNode? menu, bool menuShown)
    {
        if (!menuShown || menu is null) return null;

        if (menu["entries"] is not JsonArray rawEntries || rawEntries.Count == 0)
            return null;

        var entries = rawEntries.Select(e => e?.ToString() ?? "").ToArray();

        var disabled = menu["disabled"] is JsonArray rawDisabled
            ? rawDisabled.Select(d => d?.GetValue<bool>() ?? false).ToArray()
            : new bool[entries.Length];

        var title = menu["title"]?.ToString() ?? "";

        var kind = MainMenu.IsMatch(title) ? QuestionKind.ServiceMenu : QuestionKind.Question;

        return new Question
        {
            Kind = kind,
            Title = title,
            Entries = entries,
            Disabled = disabled,
            Signature = title + "|" + string.Join("|", entries)
        };
    }

    /// <summary>
    /// Die Frage samt durchnummerierten Moeglichkeiten, so wie sie vorgelesen
    /// wird. Beispiel:
    ///
    ///   "Select pushback direction. One: Southeast On Apron.
    ///    Two: Southwest On Apron. Three: QuickEdit Pushback. Five: Straight
    ///    pushback."
    /// </summary>
    public string SpokenPrompt()
    {
        var options = new List<string>();

        for (var i = 0; i < Entries.Count && i < MenuRules.Numbers.Length; i++)
        {
            if (i < Disabled.Count && Disabled[i]) continue;

            var text = MenuRules.Describe(Entries[i]);
            if (text.Length == 0) continue;

            options.Add($"{Capitalize(MenuRules.Numbers[i])}: {text}");
        }

        if (options.Count == 0)
            return $"{Heading()}. Please choose in the simulator.";

        // Lange Listen -- vor allem die Standliste eines grossen Flughafens --
        // werden nicht vorgelesen. Vierzig Positionen am Stueck hoert sich
        // niemand an, und bis die Aufzaehlung durch waere, ist die Liste in
        // GSX laengst wieder zu. Stattdessen ein Satz, der sagt, was zu tun
        // ist -- die Liste selbst steht ohnehin im Simulator.
        if (Entries.Count > 8)
            return $"{Heading()}. {Entries.Count} options in the sim. " +
                   "Say the number or the name.";

        // Kurze Abfragen -- "Complete now / Abort service / Back" -- haben in
        // GSX eine eigene, sehr knappe Zeit. Sie vorzulesen ist sinnlos: bis
        // die Aufzaehlung durch ist, hat GSX das Fenster schon geschlossen und
        // den Standard genommen. Deshalb hier nur ein kurzer Zuruf; auf dem
        // Bildschirm stehen die Punkte samt F-Tasten ohnehin, und ein
        // Tastendruck ist in dem Moment schneller als jeder Satz.
        return options.Count <= 3
            ? "Quick prompt. Choose in the sim."
            : $"{Heading()}. {string.Join(". ", options)}.";
    }

    /// <summary>Der Titel, auf das Wesentliche gekuerzt.</summary>
    private string Heading()
    {
        var text = Title;

        // Flughafen und Position weglassen -- beim zehnten Mal will das
        // niemand mehr hoeren.
        var cut = text.IndexOf(" at ", StringComparison.OrdinalIgnoreCase);
        if (cut > 0) text = text[..cut];

        return text.Length > 100 ? text[..100] : text;
    }

    private static string Capitalize(string word) =>
        word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];

    /// <summary>
    /// Die waehlbaren Eintraege im Klartext -- gedacht als Whisper-Prompt, damit
    /// die Spracherkennung genau die Woerter bevorzugt hoert, die gerade als
    /// Antwort infrage kommen (allen voran Standnummern, die zur Bauzeit
    /// niemand kennen konnte).
    ///
    /// Anders als <see cref="SpokenPrompt"/> faellt hier keine lange Liste weg:
    /// vorgelesen wird nur eine Kurzfassung, aber HOEREN soll Whisper jede
    /// moegliche Standnummer, auch die nicht vorgelesenen. Leer, wenn nichts
    /// waehlbar ist.
    /// </summary>
    public string RecognitionHint()
    {
        var texts = new List<string>();

        for (var i = 0; i < Entries.Count; i++)
        {
            if (i < Disabled.Count && Disabled[i]) continue;

            var text = MenuRules.Describe(Entries[i]);
            if (text.Length > 0) texts.Add(text);
        }

        return string.Join(". ", texts);
    }
}
