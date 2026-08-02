using System.Reflection;

namespace GsxVoice;

/// <summary>
/// Feste Eckdaten des Programms an einer Stelle -- Name, Version, Herkunft,
/// Copyright.
///
/// Steht bewusst nicht verstreut im Code: Name und Version brauchen das Log,
/// das Ueber-Fenster, die Update-Pruefung und die Lizenzabfrage. Aendert man
/// etwas davon, soll das an genau einem Ort passieren.
///
/// Der interne Name der Assembly bleibt "GsxVoice" (Dateien, Namensraum) --
/// nach aussen heisst das Programm aber AeroVoice.
/// </summary>
public static class AppInfo
{
    /// <summary>Der Markenname -- in beiden Sprachen gleich.</summary>
    public const string Product = "AeroVoice";

    /// <summary>Untertitel, ebenfalls unveraendert in beiden Sprachen.</summary>
    public const string Subtitle = "for GSX Pro";

    /// <summary>Name samt Untertitel, wie im Titel und im Ueber-Fenster.</summary>
    public const string FullName = "AeroVoice — for GSX Pro";

    public const string Author = "Thomas Kant";
    public const string Town = "Gifhorn";

    /// <summary>Die Version, aus der Assembly gelesen (steht in der .csproj).</summary>
    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v
            ? $"{v.Major}.{v.Minor}.{v.Build}"
            : "1.0.0";

    /// <summary>
    /// Die Herz-Zeile fuer das Log -- immer Englisch, weil das Log immer
    /// Englisch ist. Fuer die Anzeige gibt es die uebersetzte Fassung in Texts.
    /// </summary>
    public const string HeartEnglish = "Crafted with love in Gifhorn by Thomas Kant";

    public static string Copyright => $"© {Year} {Author}, {Town}.";

    // Feste Jahreszahl statt DateTime.Now.Year: ein Copyright springt nicht
    // jaehrlich um, es nennt das Jahr der Ausgabe.
    private const int Year = 2026;
}
