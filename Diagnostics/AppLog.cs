using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GsxVoice.Diagnostics;

/// <summary>Wie schwer wiegt eine Zeile?</summary>
public enum LogLevel
{
    Debug,   // Kleinklein, das man nur bei der Fehlersuche will
    Info,    // Der normale Ablauf
    Warn,    // Etwas lief schief, aber es geht weiter
    Error    // Etwas ging nicht
}

/// <summary>
/// Das Protokoll der Anwendung -- eine ordentliche Logdatei, nicht nur ein
/// Textstrom.
///
/// Worauf es bei einem Log ankommt, das im Fehlerfall wirklich hilft:
///
///   * Ein Kopf mit allem, was man sonst muehsam erfragen muesste -- Version,
///     Windows, Rechner, .NET, Sprache. Neun von zehn Rueckfragen ("welche
///     Version denn?") sind damit schon beantwortet.
///   * Zeitstempel bis zur Millisekunde, denn bei GSX entscheiden Sekunden.
///   * Eine Stufe (INFO/WARN/ERROR) und ein Bereich (GSX, VOICE, LICENSE ...),
///     damit man in einer langen Datei das Wesentliche findet.
///   * Rollierung: pro Tag eine Datei, alte werden nach zwei Wochen entfernt.
///     So laeuft die Platte nicht voll, und man hat trotzdem die Historie.
///   * Aushaltbar bei Fehlern: kann das Log nicht schreiben (kein Schreibrecht),
///     laeuft das Programm weiter. Ein Logger, der die App mitreisst, ist das
///     Gegenteil von hilfreich.
///
/// Bewusst kein Fremdpaket (Serilog, NLog). Das hier ist klein, hat keine
/// Abhaengigkeiten, die beim Single-File-Bundling Aerger machen, und man sieht
/// auf einen Blick, was es tut.
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();
    private static readonly ConcurrentQueue<string> Recent = new();
    private const int RecentMax = 500;

    private static string _folder = "";
    private static string _file = "";
    private static DateOnly _fileDay;
    private static bool _ready;

    /// <summary>Ab welcher Stufe geschrieben wird. Debug nur, wenn man es einschaltet.</summary>
    public static LogLevel Minimum { get; set; } = LogLevel.Info;

    /// <summary>Wird bei jeder neuen Zeile gerufen -- fuer die Anzeige im Fenster.</summary>
    public static event Action<string>? LineWritten;

    /// <summary>Der Ordner, in dem die Logs liegen. Leer, wenn nicht schreibbar.</summary>
    public static string Folder => _folder;

    /// <summary>Die aktuelle Datei.</summary>
    public static string CurrentFile => _file;

    /// <summary>
    /// Richtet das Log ein und schreibt den Kopf. Einmal beim Start rufen.
    /// </summary>
    public static void Start(string appVersion)
    {
        try
        {
            var baseDir = Path.GetDirectoryName(Environment.ProcessPath)
                          ?? Directory.GetCurrentDirectory();

            _folder = Path.Combine(baseDir, "logs");
            Directory.CreateDirectory(_folder);

            OpenForToday();
            CleanOldFiles();

            _ready = true;

            WriteHeader(appVersion);
        }
        catch (Exception)
        {
            // Ohne Schreibrecht bleibt es bei der Bildschirmanzeige. Das
            // Programm laeuft weiter -- ein stiller Verlust des Logs ist
            // besser als ein lautes Ende der App.
            _ready = false;
        }
    }

    private static void OpenForToday()
    {
        _fileDay = DateOnly.FromDateTime(DateTime.Now);
        _file = Path.Combine(_folder, $"gsxvoice-{_fileDay:yyyy-MM-dd}.log");
    }

    private static void WriteHeader(string appVersion)
    {
        var header = new StringBuilder();

        header.AppendLine("========================================================");
        header.AppendLine($" {AppInfo.FullName}   v{appVersion}");
        header.AppendLine($" {AppInfo.HeartEnglish}");
        header.AppendLine("--------------------------------------------------------");
        header.AppendLine($" Started : {DateTime.Now:yyyy-MM-dd HH:mm:ss} (local)");
        header.AppendLine($" OS      : {Environment.OSVersion} ({(Environment.Is64BitOperatingSystem ? "x64" : "x86")})");
        header.AppendLine($" Runtime : .NET {Environment.Version}");
        header.AppendLine($" Machine : {SafeMachine()}");
        header.AppendLine($" Culture : {System.Globalization.CultureInfo.CurrentCulture.Name}");
        header.AppendLine($" Cores   : {Environment.ProcessorCount}");
        header.AppendLine("========================================================");

        AppendRaw(header.ToString().TrimEnd());
        AppendRaw("");
    }

    private static string SafeMachine()
    {
        // Der Rechnername kann heikel sein (echter Name des Nutzers). Fuer die
        // Fehlersuche reicht er trotzdem und bleibt lokal auf der Platte.
        try { return Environment.MachineName; }
        catch (Exception) { return "?"; }
    }

    // ----------------------------------------------------------- Schreiben

    public static void Debug(string area, string message) => Write(LogLevel.Debug, area, message);
    public static void Info(string area, string message) => Write(LogLevel.Info, area, message);
    public static void Warn(string area, string message) => Write(LogLevel.Warn, area, message);
    public static void Error(string area, string message) => Write(LogLevel.Error, area, message);

    /// <summary>Eine Ausnahme samt Aufrufkette festhalten.</summary>
    public static void Error(string area, string message, Exception ex) =>
        Write(LogLevel.Error, area, $"{message} -- {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");

    public static void Write(LogLevel level, string area, string message)
    {
        if (level < Minimum) return;

        var line = $"{DateTime.Now:HH:mm:ss.fff}  {Tag(level)}  [{area}]  {message}";

        // Fuer die Anzeige immer merken, auch wenn die Datei nicht geht.
        Remember(line);
        LineWritten?.Invoke(line);

        AppendRaw(line);
    }

    private static string Tag(LogLevel level) => level switch
    {
        LogLevel.Debug => "DEBUG",
        LogLevel.Info => "INFO ",
        LogLevel.Warn => "WARN ",
        _ => "ERROR"
    };

    private static void AppendRaw(string line)
    {
        if (!_ready) return;

        lock (Gate)
        {
            try
            {
                RollIfNewDay();
                File.AppendAllText(_file, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception)
            {
                // Einmaliger Schreibfehler (Datei gesperrt o.ae.) -- die Zeile
                // ist im Speicher, das Programm laeuft weiter.
            }
        }
    }

    /// <summary>
    /// Ueber Mitternacht hinweg in eine neue Datei wechseln. Wer stundenlang
    /// fliegt, soll die Zeilen des naechsten Tages nicht in der Datei von
    /// gestern suchen.
    /// </summary>
    private static void RollIfNewDay()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (today == _fileDay) return;

        OpenForToday();
        CleanOldFiles();
    }

    /// <summary>Loescht Logs, die aelter als zwei Wochen sind.</summary>
    private static void CleanOldFiles()
    {
        try
        {
            var limit = DateTime.Now.AddDays(-14);

            foreach (var path in Directory.EnumerateFiles(_folder, "gsxvoice-*.log"))
                if (File.GetLastWriteTime(path) < limit)
                    try { File.Delete(path); } catch (Exception) { /* egal */ }
        }
        catch (Exception)
        {
            // Aufraeumen ist Kuer, kein Muss.
        }
    }

    private static void Remember(string line)
    {
        Recent.Enqueue(line);
        while (Recent.Count > RecentMax && Recent.TryDequeue(out _)) { }
    }

    /// <summary>Die letzten Zeilen -- fuer das Log-Fenster in der App.</summary>
    public static IReadOnlyList<string> Tail(int count = 200) =>
        Recent.Reverse().Take(count).Reverse().ToList();

    /// <summary>Alles zusammen, zum Kopieren in einen Fehlerbericht.</summary>
    public static string Dump() => string.Join(Environment.NewLine, Recent);
}
