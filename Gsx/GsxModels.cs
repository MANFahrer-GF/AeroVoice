using System.Text.Json.Serialization;

namespace GsxVoice.Gsx;

/// <summary>
/// Quellcode-generierter JSON-Kontext. Dadurch kommt der Serializer ohne
/// Reflection aus -- das macht die .exe kleiner (Trimming ist moeglich) und
/// den Start schneller.
/// </summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GsxService))]
[JsonSerializable(typeof(GsxProgress))]
internal partial class GsxJsonContext : JsonSerializerContext;

/// <summary>
/// Ein Eintrag aus dem "services"-Array des Snapshots (Remote-API-Guide §8.1).
/// GSX liefert IMMER alle registrierten Services, nicht nur die aktiven --
/// so kann man ein vollstaendiges Service-Board zeichnen.
/// </summary>
public sealed class GsxService
{
    /// <summary>Stabile ID, z.B. "Refueling". Genau die wird bei service.trigger benutzt.</summary>
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    /// <summary>Kurzer Anzeigename, z.B. "Refuel".</summary>
    [JsonPropertyName("displayName")] public string DisplayName { get; set; } = "";

    /// <summary>available | unavailable | bypassed | requested | performing | completed | completing</summary>
    [JsonPropertyName("state")] public string State { get; set; } = "";

    /// <summary>Numerischer Zustand 1-7, siehe <see cref="GsxServiceState"/>.</summary>
    [JsonPropertyName("stateRaw")] public int StateRaw { get; set; }

    [JsonPropertyName("stateText")] public string? StateText { get; set; }
    [JsonPropertyName("icon")] public string? Icon { get; set; }

    /// <summary>Ob der Service gerade angefordert werden darf.</summary>
    [JsonPropertyName("canTrigger")] public bool CanTrigger { get; set; }

    [JsonPropertyName("canBypass")] public bool CanBypass { get; set; }

    /// <summary>Handling-/Catering-/Tank-Operator, sofern schon bekannt.</summary>
    [JsonPropertyName("operator")] public string? Operator { get; set; }

    /// <summary>true = wartet auf etwas (z.B. eine Tuer). Ueberlagert die Farbe mit Gelb.</summary>
    [JsonPropertyName("waiting")] public bool Waiting { get; set; }

    [JsonPropertyName("statusText")] public string? StatusText { get; set; }

    [JsonPropertyName("progress")] public GsxProgress? Progress { get; set; }

    /// <summary>Vorformatierter Fortschritt, z.B. "120/180".</summary>
    [JsonPropertyName("progressText")] public string? ProgressText { get; set; }
}

/// <summary>Fortschritt eines Services, z.B. { current: 120, total: 180, unit: "pax" }.</summary>
public sealed class GsxProgress
{
    [JsonPropertyName("current")] public double Current { get; set; }
    [JsonPropertyName("total")] public double Total { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }

    public double Percent => Total > 0 ? Math.Clamp(Current / Total * 100.0, 0, 100) : 0;
}

/// <summary>
/// Service-Zustaende (Remote-API-Guide, Anhang A).
/// </summary>
public static class GsxServiceState
{
    public const int Available = 1;   // anforderbar          (GSX-Farbe: blau)
    public const int Unavailable = 2; // noch nicht moeglich  (grau)
    public const int Bypassed = 3;    // uebersprungen        (grau)
    public const int Requested = 4;   // angefordert          (orange)
    public const int Performing = 5;  // laeuft               (orange)
    public const int Completed = 6;   // fertig               (gruen)
    public const int Completing = 7;  // wird abgeschlossen   (orange)
}

/// <summary>
/// Die kanonischen Service-IDs (Remote-API-Guide, Anhang B).
/// ACHTUNG: Der Guide sagt ausdruecklich, dass man diese Liste nicht fest
/// verdrahten soll -- welche Services es gibt, haengt von Flugzeug und Sim ab.
/// Immer ueber das services-Array iterieren. Die Konstanten sind nur fuer
/// bequemes, tippfehlerfreies Ansprechen einzelner Services gedacht.
/// </summary>
public static class GsxServiceIds
{
    public const string Deboarding = "Deboarding";
    public const string Boarding = "Boarding";
    public const string Refueling = "Refueling";
    public const string Catering = "Catering";
    public const string Departure = "Departure";        // Pushback
    public const string OperateJetways = "OperateJetways";
    public const string OperateStairs = "OperateStairs";
    public const string Gpu = "GPU";
    public const string DeIce = "DeIce";
    public const string Water = "Water";                // nur MSFS
    public const string Lavatory = "Lavatory";          // nur MSFS
    public const string Cleaning = "Cleaning";          // nur MSFS
}

/// <summary>Die Verben, die der Client an GSX schicken kann (Guide §10).</summary>
public static class GsxVerbs
{
    public const string StateGet = "state.get";
    public const string ServiceTrigger = "service.trigger";
    public const string MenuOpen = "menu.open";
    public const string MenuToggle = "menu.toggle";
    public const string MenuClose = "menu.close";
    public const string MenuPick = "menu.pick";
    public const string PromptAnswer = "prompt.answer";
    public const string CommandRun = "command.run";
    public const string InputSubmit = "input.submit";
    public const string InputCancel = "input.cancel";
    public const string MenuSearch = "menu.search";
    public const string GateSelect = "gate.select";
    public const string HandlerSet = "handler.set";
    public const string SettingsGet = "settings.get";
    public const string SettingsSet = "settings.set";
}
