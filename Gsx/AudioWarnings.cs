using System;
using System.Text.Json.Nodes;

namespace GsxVoice.Gsx;

/// <summary>
/// Findet die GSX-Einstellung "Play audio warnings".
///
/// Das ist die eigene Sprachausgabe von GSX -- die Stimme, die waehrend der
/// Abfertigung Hinweise gibt (Handbuch, Audio-Einstellungen: "Enable or Disable
/// the Voice cues during various operations"). Genau die ueberlagert sich mit
/// dem Vorlesen von AeroVoice, sodass zwei Stimmen gleichzeitig reden.
///
/// Das kohaerente Modell: AeroVoice ist die Stimme, GSX' eigene Sprachhinweise
/// sind aus. AeroVoice schaltet sie beim Verbinden ab -- ueber dieselbe
/// Einstellungs-Schnittstelle wie die Menuezeit. Der Feldname wird zur Laufzeit
/// gesucht statt fest verdrahtet, weil er zwischen GSX-Versionen wechseln kann.
/// </summary>
public static class AudioWarnings
{
    /// <summary>Ein gefundener Schalter samt aktuellem Zustand.</summary>
    public sealed record Field(string Key, string Label, bool On);

    public static Field? Find(JsonNode? settings)
    {
        if (settings?["tabs"] is not JsonArray tabs) return null;

        foreach (var tab in tabs)
        {
            var field = FindIn(tab?["fields"]) ?? FindInSubtabs(tab?["subtabs"]);
            if (field is not null) return field;
        }

        return null;
    }

    private static Field? FindInSubtabs(JsonNode? subtabs)
    {
        if (subtabs is not JsonArray list) return null;

        foreach (var subtab in list)
        {
            var field = FindIn(subtab?["fields"]);
            if (field is not null) return field;
        }

        return null;
    }

    private static Field? FindIn(JsonNode? fields)
    {
        if (fields is not JsonArray list) return null;

        foreach (var entry in list)
        {
            var label = entry?["label"]?.ToString() ?? "";
            if (label.Length == 0) continue;

            // Tolerant gesucht: "Play audio warnings" bzw. "voice cues" --
            // Hauptsache, es geht um die gesprochenen Hinweise von GSX.
            var isWarnings = Has(label, "audio") && Has(label, "warning");
            var isVoiceCue = Has(label, "voice") && (Has(label, "cue") || Has(label, "warning"));
            if (!isWarnings && !isVoiceCue) continue;

            var key = entry!["key"]?.ToString();
            if (string.IsNullOrEmpty(key)) continue;

            return new Field(key, label, IsOn(entry["value"]));
        }

        return null;
    }

    private static bool Has(string text, string part) =>
        text.Contains(part, StringComparison.OrdinalIgnoreCase);

    /// <summary>Deutet den Wert eines Ankreuzfelds als an/aus -- egal ob bool oder 0/1.</summary>
    private static bool IsOn(JsonNode? value)
    {
        if (value is null) return false;

        try { return value.GetValue<bool>(); } catch (Exception) { }
        try { return value.GetValue<int>() != 0; } catch (Exception) { }

        var text = value.ToString();
        return text is "1" or "true" or "True" or "on";
    }
}
