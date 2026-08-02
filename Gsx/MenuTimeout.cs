using System.Text.Json.Nodes;

namespace GsxVoice.Gsx;

/// <summary>
/// Haelt die GSX-Menues laenger offen.
///
/// GSX blendet ein Menue nach einer eingestellten Zeit von selbst aus. Fuer die
/// Maus ist das sinnvoll, fuer Sprache zu knapp: Taste druecken, Satz sprechen,
/// loslassen, Umschrift -- da vergehen leicht fuenf Sekunden, und dann ist das
/// Menue schon weg und die Antwort laeuft ins Leere.
///
/// Die Einstellung dafuer heisst in GSX "Menu timeout" und laesst sich ueber die
/// Remote API setzen. Weil die Feldnamen nicht dokumentiert sind und sich
/// zwischen Versionen aendern koennen, wird das Formular zur Laufzeit
/// durchsucht statt einen Schluessel fest einzutragen.
///
/// Eine Einschraenkung bleibt: laut Handbuch haben einige Menues eigene,
/// kuerzere Zeiten -- die Sicherheitsabfrage beim Ziehen etwa laeuft nach
/// wenigen Sekunden von selbst auf "Nein". Diese Einstellung erreicht nur die
/// normalen Menues.
/// </summary>
public static class MenuTimeout
{
    /// <summary>Ein gefundenes Zeitfeld aus den GSX-Einstellungen.</summary>
    public sealed record Field(string Key, string Label, double Value, double Min, double Max, string Unit);

    /// <summary>
    /// Sucht das Zeitfeld im Einstellungsformular. Gibt null zurueck, wenn die
    /// Einstellungen noch nicht da sind oder das Feld nicht existiert.
    /// </summary>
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
            if (entry?["type"]?.ToString() != "range") continue;

            var label = entry["label"]?.ToString() ?? "";

            // "Menu timeout" -- bewusst tolerant gesucht, damit eine
            // umformulierte Beschriftung nicht gleich alles lahmlegt.
            if (!label.Contains("menu", StringComparison.OrdinalIgnoreCase) ||
                !label.Contains("timeout", StringComparison.OrdinalIgnoreCase))
                continue;

            var key = entry["key"]?.ToString();
            if (string.IsNullOrEmpty(key)) continue;

            return new Field(
                key,
                label,
                Number(entry["value"]),
                Number(entry["min"]),
                Number(entry["max"]),
                entry["unit"]?.ToString() ?? "");
        }

        return null;
    }

    private static double Number(JsonNode? node)
    {
        try { return node?.GetValue<double>() ?? 0; }
        catch (Exception) { return double.TryParse(node?.ToString(), out var v) ? v : 0; }
    }
}
