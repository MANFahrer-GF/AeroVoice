using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace GsxVoice.Dialog;

/// <summary>
/// Bereitet GSX-Menueeintraege zum Vorlesen auf und ordnet Gesprochenes zu.
///
/// Die Entscheidung fuer Englisch macht diese Klasse erfreulich kurz. GSX-Menues
/// SIND englisch -- sie zu uebersetzen hiess, eine Liste zu pflegen, die nie
/// vollstaendig wird: selbstvergebene Namen fuer eigene Pushback-Routen,
/// Abfertiger wie "Swissport", flughafenspezifische Beschriftungen. Wird der
/// Eintrag stattdessen woertlich vorgelesen, funktioniert das an jedem
/// Flughafen, in jeder GSX-Version, auch mit Eintraegen, die es heute noch gar
/// nicht gibt.
///
/// Geantwortet wird auf zwei Wegen: mit der Nummer ("number two") oder mit
/// einem markanten Wort aus dem Eintrag ("southeast"). Die Stichwoerter kommen
/// aus dem Menuetext selbst -- auch dafuer braucht es keine gepflegte Liste.
/// </summary>
public static class MenuRules
{
    /// <summary>Zahlwoerter, Position 0 = "one".</summary>
    public static readonly string[] Numbers =
    [
        "one", "two", "three", "four", "five", "six",
        "seven", "eight", "nine", "ten", "eleven", "twelve"
    ];

    /// <summary>
    /// Woerter, die in fast jedem Eintrag stehen und deshalb nichts
    /// unterscheiden. Als Stichwort waeren sie wertlos oder sogar gefaehrlich.
    ///
    /// "gate" und "parking" standen frueher mit hier drin -- die Annahme war,
    /// sie kaemen in fast jedem Eintrag einer Standliste vor ("Gate 130",
    /// "Gate 131", ...) und waeren dort wertlos. Das stimmt fuer reine
    /// Standlisten (dort entscheidet ohnehin die Nummer ueber ResolveCode,
    /// bevor die Stichwortsuche je zum Zug kommt), zerstoert aber das
    /// GSX-Hauptmenue "Select Position", wo "Gate" und "Parking" selbst die
    /// obersten, echten Kategorien sind ("Gate (47 suitable parkings)" vs.
    /// "Parking (27 suitable parkings)") -- ohne die beiden Woerter als
    /// Stichwort waren diese Eintraege ueberhaupt nicht mehr auseinanderzuhalten.
    /// </summary>
    private static readonly HashSet<string> Noise = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "from", "this", "that",
        "pushback", "service", "services", "request",
        "manual", "stop", "max", "min", "select", "operate", "use",
        "position", "airplane", "aircraft", "plane",

        // Zweibuchstabige Fuellwoerter. Sie zaehlen erst, seit auch kurze
        // Woerter als Stichwort gelten -- ohne diese Liste wuerde ein "on"
        // im Gesagten auf jeden zweiten Eintrag passen.
        "on", "in", "at", "to", "of", "by", "up", "is", "it", "as",
        "an", "or", "do", "go", "my", "me", "we", "he", "so", "be"
    };

    /// <summary>
    /// Der Eintrag, wie er vorgelesen und mit Gesagtem verglichen wird.
    ///
    /// Entfernt werden nur Klammerzusaetze MIT Komma, wie "(manual stop,
    /// max 100 m)" -- echte Nebensaechlichkeiten, die niemand hoeren will.
    /// Kurze Klammerzusaetze OHNE Komma bleiben stehen: eine Auswertung
    /// aller 187 lokal installierten Flughafenprofile (13.761 Push-Eintraege,
    /// siehe WhisperEngine.Vocabulary) zeigte 143 Gates, an denen zwei
    /// verschiedene Push-Positionen nur durch genau so einen kurzen
    /// Klammerzusatz auseinanderzuhalten sind -- "N - (>West)" vs.
    /// "N - (>East)", "Nose Right/Tail Left (RIGHT)" vs. "... (LEFT)".
    /// Ohne diese Ausnahme waeren solche Paare fuer Whisper UND beim
    /// Vorlesen ununterscheidbar geworden.
    /// </summary>
    public static string Describe(string entry)
    {
        var cleaned = Regex.Replace(entry, @"\s*\([^),]*,[^)]*\)", "");
        cleaned = Regex.Replace(cleaned, @"\s{2,}", " ").Trim();

        return cleaned.Length > 0 ? cleaned : entry.Trim();
    }

    /// <summary>
    /// Die Stichwoerter eines Eintrags -- direkt aus seinem Text gewonnen.
    /// "Southeast On Apron" ergibt "southeast" und "apron".
    /// </summary>
    /// <remarks>
    /// Ab zwei Buchstaben, nicht erst ab drei. Der Grund ist ein Eintrag, den
    /// es in fast jeder GSX-Rueckfrage gibt: "No". Mit der alten Grenze hatte
    /// dieser Eintrag ueberhaupt kein Stichwort, fiel damit aus der Bewertung
    /// heraus und liess sich nicht ansprechen -- waehrend "Yes" mit seinen drei
    /// Buchstaben funktionierte. Die kurzen Fuellwoerter faengt die Noise-Liste ab.
    /// </remarks>
    public static IEnumerable<string> SpokenWordsFor(string entry) =>
        Regex.Matches(Describe(entry), @"[A-Za-z]{2,}")
            .Select(m => m.Value.ToLowerInvariant())
            .Where(w => !Noise.Contains(w));

    /// <summary>
    /// Benachbarte Wortpaare eines Eintrags, zusammengeschrieben.
    ///
    /// Unverzichtbar am normalen Gate: dort heissen die beiden Richtungen
    /// "Nose Right/Tail Left" und "Nose Left/Tail Right" -- exakt dieselben
    /// vier Woerter, nur anders angeordnet. Einzelne Woerter koennen die also
    /// grundsaetzlich nicht unterscheiden. Das Paar "nose right" dagegen kommt
    /// nur in einem der beiden vor.
    /// </summary>
    public static IEnumerable<string> PairsFor(string entry)
    {
        var words = Regex.Matches(Describe(entry), @"[A-Za-z]{2,}")
            .Select(m => m.Value.ToLowerInvariant())
            .ToArray();

        for (var i = 0; i + 1 < words.Length; i++)
            yield return words[i] + words[i + 1];
    }

    /// <summary>
    /// Zerlegt einen Satz in vergleichbare Woerter -- und fuegt benachbarte
    /// Woerter zusaetzlich zusammen.
    ///
    /// Der Grund steht in der Praxis: Whisper schreibt "South-East on apron",
    /// GSX nennt den Eintrag "Southeast On Apron". Getrennt geschrieben passt
    /// "south" als Wortanfang auf Southeast UND Southwest -- Gleichstand, also
    /// keine Zuordnung. Mit dem zusammengesetzten "southeast" ist es eindeutig.
    /// </summary>
    public static string[] Tokenize(string text)
    {
        var single = Regex.Matches(text.ToLowerInvariant(), @"[a-z]{2,}")
            .Select(m => m.Value)
            .ToList();

        var all = new List<string>(single);

        for (var i = 0; i + 1 < single.Count; i++)
            all.Add(single[i] + single[i + 1]);

        return all.Distinct().ToArray();
    }

    /// <summary>
    /// Passen zwei Woerter aufeinander? Bewusst grosszuegig: gesprochen wird
    /// "refueling", im Menue steht "Refuel" -- das soll zusammenfinden.
    /// </summary>
    private static bool WordsMatch(string a, string b)
    {
        // Wortgleichheit zaehlt immer -- auch bei "no". Die Laengengrenzen
        // darunter betreffen nur das grosszuegige Anfangsvergleichen; dort
        // waeren kurze Woerter tatsaechlich zu unscharf.
        if (a == b) return true;

        if (a.Length < 3 || b.Length < 3) return false;

        var shorter = a.Length <= b.Length ? a : b;
        var longer = a.Length <= b.Length ? b : a;

        if (shorter.Length < 4) return false;
        if (!longer.StartsWith(shorter, StringComparison.Ordinal)) return false;

        // Der Wortstamm darf nur eine Endung entfernt sein: "refuel" zu
        // "refueling" ist dasselbe Wort, "south" zu "southeast" aber nicht --
        // dort faengt ein anderes Wort an. Ohne diese Grenze passt "south"
        // gleichzeitig auf Southeast und Southwest, und die Zuordnung wird
        // mehrdeutig.
        return longer.Length - shorter.Length <= 3;
    }

    /// <summary>
    /// Sucht den Eintrag zu einem frei gesprochenen Satz.
    ///
    /// Erst die Nummer, falls eine genannt wurde. Sonst wird gezaehlt, wie
    /// viele bedeutungstragende Woerter eines Eintrags im Gesagten vorkommen.
    /// Der beste gewinnt -- aber nur, wenn er eindeutig vorn liegt. Bei
    /// Gleichstand passiert nichts, denn ein falsch verstandener Pushback ist
    /// schlimmer als eine Rueckfrage.
    /// </summary>
    public static int Resolve(IReadOnlyList<string> entries, IReadOnlyList<bool> disabled,
                              string spoken)
    {
        // Zahlwoerter zuerst zu Ziffern machen. "gate one thirty" wird so zu
        // "gate 130" -- und damit vergleichbar mit dem, was im Menue steht.
        spoken = NormalizeNumbers(spoken);

        // NATO-Alphabet zu blossen Buchstaben. "Apron Alpha" bzw. "Apron Alfa"
        // wird so zu "Apron A" -- genau wie GSX seine Stand-Buchstaben im Menue
        // schreibt.
        spoken = NormalizeLetters(spoken);

        // Buchstabe und Zahl zu einem Code zusammenfuegen. "Stand D12" wird
        // gesprochen als "stand delta twelve" -- nach den beiden Schritten
        // oben "stand d 12", zwei einzelne Woerter, die zu keinem Eintrag mehr
        // passen. Erst als "d12" ist es wieder derselbe Code wie im Menue.
        spoken = MergeLetterDigitCodes(spoken);

        // Ja und Nein sind ein Sonderfall und werden vor allem anderen
        // beantwortet. Sie sind die kuerzesten Woerter im ganzen Menue, und
        // gerade sie muessen sitzen: an ihnen haengt der Abbruch eines
        // laufenden Dienstes. Ausserdem schreibt Whisper sie in vielen
        // Varianten -- "Nope.", "Negative", "Yeah" --, die eine reine
        // Wortsuche nicht abdeckt.
        var yesNo = ResolveYesNo(entries, disabled, spoken);
        if (yesNo >= 0) return yesNo;

        // Standnummern vor Menuepositionen. Eine Gate-Liste besteht fast nur
        // aus Zahlen ("Gate 130", "A12", "25L"), und die stehen im Eintrag,
        // nicht an seiner Position. Ohne diesen Schritt wurde an einer solchen
        // Liste gar nichts erkannt: die Stichwortsuche sieht nur Buchstaben.
        var codeMatches = ResolveCode(entries, disabled, spoken);
        if (codeMatches.Count == 1) return codeMatches[0];

        // Ein genannter Code kann mehrdeutig bleiben ("Z1" passt auf sechs
        // Push-Positionen) -- die Stichwortsuche gleich danach entscheidet
        // dann nur noch innerhalb dieser engeren Auswahl, statt ueber alle
        // Eintraege. Wurde gar kein Code genannt, bleibt es bei allen.
        var candidateIndices = codeMatches.Count > 1
            ? (IReadOnlyList<int>)codeMatches
            : Enumerable.Range(0, entries.Count).ToList();

        // Eine genannte Nummer schlaegt den Rest -- als Wort ODER als
        // Ziffer. Whisper schreibt Gesprochenes naemlich gern als Ziffer:
        // aus "two" wird "2". Wer nur nach Buchstaben sucht, findet dann gar
        // nichts, und die Antwort verpufft.
        var spokenNumber = FindNumber(spoken);

        if (spokenNumber >= 0)
            return spokenNumber < entries.Count && !IsDisabled(disabled, spokenNumber)
                ? spokenNumber
                : -1;

        var words = Tokenize(spoken);
        if (words.Length == 0) return -1;

        // Fuer den Fall, dass ein Eintrag einen eigenen Standbuchstaben hat
        // ("Gate A"), gleich unten: der Buchstabe selbst ist fuer die
        // Stichwortsuche unsichtbar (siehe SpokenWordsFor), "Gate" und
        // "Gate A" teilen sich sonst identische Stichwoerter.
        var spokenLetters = LetterCodesIn(spoken);

        var best = -1;
        var bestScore = 0;
        var bestCoverage = 0.0;
        var tie = false;

        foreach (var i in candidateIndices)
        {
            if (IsDisabled(disabled, i)) continue;

            // Was gefaehrlich werden kann, wird nur ueber seine Nummer
            // gewaehlt -- nie auf ein zufaellig passendes Wort hin.
            if (NeedsDeliberateChoice(entries[i])) continue;

            // Ein Eintrag mit eigenem Standbuchstaben ("Gate A", "Apron B")
            // gewinnt nur, wenn genau der auch gesagt wurde -- sonst waere er
            // von seinem buchstabenlosen Geschwister ("Gate") nie zu
            // unterscheiden: beide teilen dieselben Stichwoerter.
            if (LetterCodeOf(entries[i]) is { } letter && !spokenLetters.Contains(letter)) continue;

            var keywords = SpokenWordsFor(entries[i]).ToArray();
            if (keywords.Length == 0) continue;

            var single = keywords.Count(k => words.Any(w => WordsMatch(k, w)));

            // Ein getroffenes Wortpaar wiegt doppelt: es belegt nicht nur, dass
            // die Woerter vorkommen, sondern auch in welcher Reihenfolge.
            var pairs = PairsFor(entries[i])
                .Count(pair => words.Any(w => WordsMatch(pair, w)));

            var score = single + 2 * pairs;
            if (score == 0) continue;

            // Bei Gleichstand gewinnt der Eintrag, von dem ein groesserer Teil
            // vorkommt. "quick edit" trifft auf "QuickEdit Pushback" und auf
            // "QuickEdit Pushback on Map" gleich oft -- gemeint ist aber
            // offensichtlich der ohne Karte, denn von dem wurde alles gesagt.
            var coverage = (double)single / keywords.Length;

            if (score > bestScore || (score == bestScore && coverage > bestCoverage))
            {
                tie = false;
                bestScore = score;
                bestCoverage = coverage;
                best = i;
            }
            else if (score == bestScore && Math.Abs(coverage - bestCoverage) < 0.001)
            {
                tie = true;
            }
        }

        return bestScore > 0 && !tie ? best : -1;
    }

    private static readonly Regex SaidYes = new(
        @"\b(yes|yeah|yep|yup|yah|ok|okay|roger|affirmative|affirm|correct|confirmed?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SaidNo = new(
        @"\b(no|nope|nah|negative|don'?t|do not)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Bewusst nur Eintraege, die WIRKLICH mit Ja oder Nein anfangen. Ein
    // "Abort service" bleibt aussen vor: es soll niemand mit einem
    // hingeworfenen "no" einen laufenden Dienst abbrechen, der das nicht
    // gemeint hat. Wer abbrechen will, sagt die Nummer.
    private static readonly Regex YesEntry = new(
        @"^\W*(yes|ok|okay)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NoEntry = new(
        @"^\W*(no|nope)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Beantwortet eine Ja/Nein-Rueckfrage. Gibt -1 zurueck, wenn entweder
    /// nichts Eindeutiges gesagt wurde oder das Menue gar keine solche Frage
    /// ist.
    /// </summary>
    private static int ResolveYesNo(IReadOnlyList<string> entries,
                                    IReadOnlyList<bool> disabled, string spoken)
    {
        var yes = SaidYes.IsMatch(spoken);
        var no = SaidNo.IsMatch(spoken);

        if (yes == no) return -1;   // beides oder nichts -- dann lieber nicht raten

        var wanted = yes ? YesEntry : NoEntry;
        var found = -1;

        for (var i = 0; i < entries.Count; i++)
        {
            if (IsDisabled(disabled, i)) continue;
            if (!wanted.IsMatch(entries[i])) continue;

            if (found >= 0) return -1;   // zweimal Ja im selben Menue: nicht raten
            found = i;
        }

        return found;
    }

    // ------------------------------------------------------ Standnummern

    private static readonly Dictionary<string, int> NumberWords =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["zero"] = 0, ["oh"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3,
            ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8,
            ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12,
            ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15,
            ["sixteen"] = 16, ["seventeen"] = 17, ["eighteen"] = 18,
            ["nineteen"] = 19, ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40,
            ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80,
            ["ninety"] = 90
        };

    /// <summary>
    /// Macht aus gesprochenen Zahlen Ziffern und zieht aufeinanderfolgende
    /// Ziffern zusammen.
    ///
    /// Das ist der Schritt, der Standnummern ueberhaupt erst vergleichbar
    /// macht. Ein Stand heisst im Menue "Gate 130"; gesprochen wird er als
    /// "gate one thirty" oder "gate one three zero". Beides wird hier zu
    /// "gate 130". Whisper selbst schreibt mal so, mal so -- darauf kann man
    /// sich nicht verlassen.
    /// </summary>
    public static string NormalizeNumbers(string spoken)
    {
        var pieces = Regex.Split(spoken.Trim(), @"[\s\-]+")
            .Select(piece => piece.Trim())
            .Where(piece => piece.Length > 0)
            .Select(piece =>
            {
                var bare = piece.Trim('.', ',', ';', ':', '!', '?');

                return NumberWords.TryGetValue(bare, out var value)
                    ? value.ToString()
                    : piece;
            })
            .ToList();

        var result = new List<string>();

        foreach (var piece in pieces)
        {
            var isDigits = piece.Length > 0 && piece.All(char.IsDigit);

            if (isDigits && result.Count > 0 && result[^1].All(char.IsDigit))
                result[^1] += piece;          // "1" + "30" ergibt "130"
            else
                result.Add(piece);
        }

        return string.Join(" ", result);
    }

    // ------------------------------------------------------- NATO-Alphabet

    /// <summary>
    /// Das internationale Buchstabieralphabet. Piloten und Lotsen buchstabieren
    /// so ("Apron Alpha"), GSX schreibt im Menue aber nur den blossen
    /// Buchstaben ("Apron A"). Gaengige Schreibweisen (Alfa/Alpha,
    /// Juliett/Juliet, Whiskey/Whisky, X-ray/Xray) sind beide vertreten.
    /// </summary>
    private static readonly Dictionary<string, char> NatoLetters =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["alpha"] = 'a', ["alfa"] = 'a',
            ["bravo"] = 'b',
            ["charlie"] = 'c',
            ["delta"] = 'd',
            ["echo"] = 'e',
            ["foxtrot"] = 'f',
            ["golf"] = 'g',
            ["hotel"] = 'h',
            ["india"] = 'i',
            ["juliett"] = 'j', ["juliet"] = 'j',
            ["kilo"] = 'k',
            ["lima"] = 'l',
            ["mike"] = 'm',
            ["november"] = 'n',
            ["oscar"] = 'o',
            ["papa"] = 'p',
            ["quebec"] = 'q',
            ["romeo"] = 'r',
            ["sierra"] = 's',
            ["tango"] = 't',
            ["uniform"] = 'u',
            ["victor"] = 'v',
            ["whiskey"] = 'w', ["whisky"] = 'w',
            ["xray"] = 'x',
            ["yankee"] = 'y',
            ["zulu"] = 'z'
        };

    /// <summary>Ersetzt gesprochene NATO-Woerter durch den blossen Buchstaben.</summary>
    public static string NormalizeLetters(string spoken) =>
        Regex.Replace(spoken, @"[A-Za-z]+", m =>
            NatoLetters.TryGetValue(m.Value, out var letter) ? letter.ToString() : m.Value);

    /// <summary>
    /// Fuegt einen einzelnen Buchstaben und eine unmittelbar danach genannte
    /// Zahl zu einem Code zusammen: "d" + "12" wird "d12" -- genau wie GSX
    /// seine Standnummern schreibt. Nur einzelne Buchstaben zaehlen ("gate
    /// two" bleibt unangetastet, "gate" ist kein einzelner Buchstabe).
    /// </summary>
    public static string MergeLetterDigitCodes(string spoken)
    {
        var pieces = Regex.Split(spoken.Trim(), @"[\s\-]+")
            .Where(p => p.Length > 0)
            .ToList();

        var result = new List<string>();

        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            var isSingleLetter = piece.Length == 1 && char.IsLetter(piece[0]);
            var nextIsDigits = i + 1 < pieces.Count && pieces[i + 1].Length > 0 &&
                                pieces[i + 1].All(char.IsDigit);

            if (isSingleLetter && nextIsDigits)
            {
                result.Add(piece + pieces[i + 1]);
                i++;   // die Zahl wurde mit verbraucht
            }
            else
            {
                result.Add(piece);
            }
        }

        return string.Join(" ", result);
    }

    /// <summary>Woerter, mit denen GSX Positionen benennt (auch fuer "prepare gate ...").</summary>
    internal const string GateWords = "gate|stand|parking|spot|bay|remote|apron|terminal|dock|ramp|pier";

    private static readonly Regex GateWord = new(
        @"\b(" + GateWords + @")\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Woerter, die ausdruecklich die Menueposition meinen.
    ///
    /// Die Trennung ist die Abmachung, nach der das Ganze funktioniert:
    /// "number two" ist der zweite Punkt der Liste -- die Zahl, die im Menue
    /// davorsteht. "gate two" dagegen ist der Stand mit der Nummer 2. Wer
    /// eines der beiden Woerter sagt, bekommt genau das und nichts anderes.
    /// </summary>
    private static readonly Regex PositionWord = new(
        @"\b(number|option|item|entry|position|choice|point)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CodeToken = new(
        @"[a-z]*[0-9]+[a-z0-9]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string[] CodesIn(string text) =>
        CodeToken.Matches(text).Select(m => m.Value.ToLowerInvariant()).ToArray();

    // Das Wort, das im Eintrag unmittelbar vor der Nummer steht.
    private static readonly Regex LabelBeforeCode = new(
        @"([A-Za-z]{2,})\s+(?=[A-Za-z]*[0-9])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Wurde die Nummer als Standnummer angekuendigt?
    ///
    /// Zaehlen tut zweierlei: die ueblichen Woerter (gate, stand, ramp ...)
    /// und -- wichtiger -- das Wort, das im Menue selbst vor der Nummer steht.
    /// Denn wie ein Stand heisst, entscheidet der Flughafen, nicht wir: an dem
    /// einen ist es "Gate 130", am naechsten "Ramp 5" oder "Pier B12". Wer
    /// vorliest, was auf dem Bildschirm steht, sagt genau dieses Wort -- und
    /// dann muss es auch gelten.
    /// </summary>
    private static bool IsNamed(IReadOnlyList<string> entries, string spoken)
    {
        // "number ..." schlaegt alles: das ist die Position, Punkt.
        if (PositionWord.IsMatch(spoken)) return false;

        if (GateWord.IsMatch(spoken)) return true;

        var said = Regex.Matches(spoken.ToLowerInvariant(), @"[a-z]{2,}")
            .Select(m => m.Value)
            .ToHashSet();

        foreach (var entry in entries)
            foreach (Match match in LabelBeforeCode.Matches(Describe(entry)))
                if (said.Contains(match.Groups[1].Value.ToLowerInvariant()))
                    return true;

        return false;
    }

    /// <summary>
    /// Traegt die Mehrheit der Eintraege selbst eine Zahl ("Gate 130",
    /// "Ramp 7")? Dann ist die Liste erkennbar eine Standliste, keine
    /// gewoehnliche Auswahl -- siehe <see cref="ResolveCode"/>.
    /// </summary>
    private static bool LooksLikeCodedList(IReadOnlyList<string> entries) =>
        entries.Count > 0 &&
        entries.Count(e => CodesIn(Describe(e)).Length > 0) > entries.Count / 2;

    /// <summary>
    /// Grenzt die moeglichen Eintraege ueber eine genannte Stand- oder
    /// Positionsnummer ein -- "gate 130", "stand A12", oder (an einer
    /// erkennbaren Standliste, siehe <see cref="LooksLikeCodedList"/>) auch
    /// eine blosse Zahl.
    ///
    /// Liefert nicht zwingend genau einen Treffer: "Z1" allein kann auf
    /// mehrere Push-Positionen passen, die sich nur durch einen zusaetzlich
    /// genannten Einzelbuchstaben unterscheiden ("Facing S Z1" vs.
    /// "Facing N Z1") -- der schraenkt weiter ein, entscheidet aber nicht
    /// zwingend allein (bleiben z. B. noch "Z1 Blue" und "Z1 Orange" uebrig,
    /// macht das erst die anschliessende Stichwortsuche zu Ende, beschraenkt
    /// auf genau diese engere Auswahl statt auf alle Eintraege). Leer, wenn
    /// gar kein Code genannt wurde oder keiner passt -- dann entscheidet die
    /// Stichwortsuche allein, ueber alle Eintraege.
    /// </summary>
    private static List<int> ResolveCode(IReadOnlyList<string> entries,
                                         IReadOnlyList<bool> disabled, string spoken)
    {
        // Ausdruecklich benannt ("gate 130") gilt immer. Ohne das Wort davor
        // gilt eine Zahl nur dann noch als Standnummer, wenn die Liste
        // erkennbar eine Standliste ist. Sonst bliebe eine blosse Zahl an
        // einer langen Standliste leise eine falsche Menueposition, nur weil
        // Whisper "gate"/"stand" unter Motorenlaerm verschluckt hat -- an
        // einer kurzen, gewoehnlichen Auswahl (Pushback-Richtungen, Ja/Nein)
        // bleibt es dagegen wie gehabt bei der Position.
        if (!IsNamed(entries, spoken) && !LooksLikeCodedList(entries)) return [];

        var spokenCodes = CodesIn(spoken);
        var spokenLetters = LetterCodesIn(spoken);
        if (spokenCodes.Length == 0 && spokenLetters.Length == 0) return [];

        var candidates = Enumerable.Range(0, entries.Count)
            .Where(i => !IsDisabled(disabled, i) && !NeedsDeliberateChoice(entries[i]))
            .ToList();

        if (spokenCodes.Length > 0)
        {
            candidates = candidates
                .Where(i => spokenCodes.Any(code => CodesIn(Describe(entries[i])).Contains(code)))
                .ToList();

            if (candidates.Count == 0) return [];   // genannter Code kommt nirgends vor
        }

        if (spokenLetters.Length == 0) return candidates;

        // Einzelne Standbuchstaben ("Apron A", "Apron B", ...). Ein einzelner
        // Buchstabe ist zu kurz, um als gewoehnliches Stichwort zu zaehlen --
        // ohne diesen eigenen Weg landeten "Apron A" bis "Apron U" alle unter
        // demselben Stichwort "apron" und liessen sich nicht auseinanderhalten.
        // Endet ein Eintrag auf genau den genannten Buchstaben, ist das der
        // eindeutigste aller Faelle und gilt unbedingt.
        var byTrailingLetter = candidates
            .Where(i => LetterCodeOf(entries[i]) is { } letter && spokenLetters.Contains(letter))
            .ToList();

        if (byTrailingLetter.Count > 0) return byTrailingLetter;

        // Kein Eintrag ENDET auf den genannten Buchstaben -- aber vielleicht
        // STEHT er mittendrin ("Facing S Z1"). Nur zum Einschraenken einer
        // bereits per Code vorausgewaehlten Menge, nie als alleiniger Weg
        // (ein einzelner Buchstabe irgendwo im Satz waere dafuer zu unspezifisch).
        if (spokenCodes.Length > 0)
        {
            var narrowed = candidates
                .Where(i => spokenLetters.Any(letter => LetterCodesIn(Describe(entries[i])).Contains(letter)))
                .ToList();

            if (narrowed.Count > 0) return narrowed;
        }

        return candidates;
    }

    // Der Buchstabe darf am Ende noch eine Klammer-Ergaenzung hinter sich
    // haben -- "Gate A (1 suitable parkings)" ist genauso ein Standbuchstabe
    // wie "Apron A", nur dass GSX hier eine Zaehl-Angabe anhaengt, die fuers
    // Erkennen selbst keine Rolle spielt.
    private static readonly Regex TrailingLetter = new(
        @"(?:^|\s)([A-Za-z])(?:\s*\([^)]*\))*\s*$", RegexOptions.Compiled);

    /// <summary>
    /// Der einzelne Buchstabe, mit dem ein Eintrag endet -- "Apron A" und
    /// "Gate A (1 suitable parkings)" ergeben beide "a". Null, wenn der
    /// Eintrag (bis auf eine etwaige Klammer-Ergaenzung am Schluss) nicht auf
    /// genau einen frei stehenden Buchstaben endet (also fast immer).
    /// </summary>
    private static string? LetterCodeOf(string entry)
    {
        var match = TrailingLetter.Match(Describe(entry));
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    /// <summary>Frei stehende einzelne Buchstaben im Gesagten, z. B. das "a" in "apron a".</summary>
    private static string[] LetterCodesIn(string text) =>
        Regex.Matches(text.ToLowerInvariant(), @"\b[a-z]\b")
            .Select(m => m.Value)
            .ToArray();

    /// <summary>
    /// Sucht eine genannte Position, geschrieben als Wort oder als Ziffer.
    /// Gibt den Index ab 0 zurueck, sonst -1.
    /// </summary>
    public static int FindNumber(string spoken)
    {
        // Ziffern zuerst -- die sind eindeutig.
        var digits = Regex.Match(spoken, @"\b([0-9]{1,2})\b");

        if (digits.Success && int.TryParse(digits.Groups[1].Value, out var value) &&
            value >= 1 && value <= Numbers.Length)
            return value - 1;

        foreach (var word in Regex.Matches(spoken.ToLowerInvariant(), @"[a-z]+").Select(m => m.Value))
        {
            var index = Array.FindIndex(Numbers,
                n => string.Equals(n, word, StringComparison.OrdinalIgnoreCase));

            if (index >= 0) return index;
        }

        return -1;
    }

    private static bool IsDisabled(IReadOnlyList<bool> disabled, int index) =>
        index < disabled.Count && disabled[index];

    /// <summary>
    /// Eintraege, die man nicht versehentlich ausloesen darf.
    ///
    /// "Pull" zieht das Flugzeug vorwaerts; das Handbuch warnt ausdruecklich,
    /// dass eine Fehlauswahl in ein Gebaeude fuehren kann. Ein Abbruch laesst
    /// sich ebenfalls schlecht rueckgaengig machen. Beides bleibt waehlbar --
    /// aber nur ueber die Nummer, also bewusst.
    /// </summary>
    public static bool NeedsDeliberateChoice(string entry) =>
        Regex.IsMatch(entry, @"\bpull\b|\babort\b|\bcancel\b|\bdelete\b",
                      RegexOptions.IgnoreCase);
}
