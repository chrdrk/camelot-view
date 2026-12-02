using System.Globalization;
using System.Text.RegularExpressions;

namespace CamelotView.Services;

/// <summary>Quanto è noto il firmware di un registratore rispetto a quelli su cui il programma è stato provato.</summary>
public enum FirmwareSupport
{
    /// <summary>La versione su cui il programma è stato sviluppato e provato.</summary>
    Tested,

    /// <summary>Mai provata su un apparecchio, ma con la stessa interfaccia nei file del firmware.</summary>
    SameInterface,

    /// <summary>Mai vista: può funzionare o no.</summary>
    Untested
}

/// <summary>Il giudizio su una versione di firmware, con la frase da mostrare all'utente.</summary>
public sealed record FirmwareVerdict(FirmwareSupport Level, string Version, string Message);

/// <summary>
/// Dice all'utente se il firmware del registratore a cui si è collegato è fra quelli provati.
///
/// Si ragiona sulla versione e non sul modello perché il modello commerciale i dispositivi non
/// lo dichiarano (lo stesso firmware sta in apparecchi venduti con sigle diverse), mentre la
/// versione sì, ed è lei a decidere quale interfaccia c'è. L'elenco viene dal confronto dei
/// firmware della serie 100 descritto in COMPATIBILITY.md: 1.2.2 provato su un IPNVR116D,
/// 1.3.3 confrontato sui file. La linea «4.0» del 2015-2016 non arriva fin qui: non ha
/// l'interfaccia web che il programma usa, quindi l'accesso fallisce prima.
/// </summary>
public static partial class FirmwareCompatibility
{
    private static readonly Version TestedVersion = new(1, 2, 2);

    [GeneratedRegex(@"(\d+)\.(\d+)(?:\.(\d+))?", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    /// <summary>
    /// Legge il numero di versione dentro la stringa dichiarata dal dispositivo, qualunque cosa
    /// abbia intorno (prefissi, date, sigle). Null se non c'è un numero riconoscibile.
    /// </summary>
    public static Version? ParseVersion(string? declared)
    {
        if (string.IsNullOrWhiteSpace(declared)) return null;
        var match = VersionPattern().Match(declared);
        if (!match.Success) return null;

        static int Part(Group g) => g.Success && int.TryParse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        return new Version(Part(match.Groups[1]), Part(match.Groups[2]), Part(match.Groups[3]));
    }

    /// <summary>Il giudizio sul firmware di un registratore, dalla versione che dichiara.</summary>
    public static FirmwareVerdict ForRecorder(string? declaredVersion)
    {
        var version = ParseVersion(declaredVersion);
        if (version == null)
        {
            return new FirmwareVerdict(FirmwareSupport.Untested, string.Empty,
                "Il registratore non dichiara la versione del firmware: non si sa se è fra quelle provate.");
        }

        var text = version.ToString(3);
        if (version == TestedVersion)
        {
            return new FirmwareVerdict(FirmwareSupport.Tested, text,
                $"Firmware {text}: è la versione su cui il programma è stato provato.");
        }

        if (version.Major == 1 && version.Minor is 2 or 3)
        {
            return new FirmwareVerdict(FirmwareSupport.SameInterface, text,
                $"Firmware {text}: non provato su un apparecchio, ma della stessa linea di quello provato ({TestedVersion}), " +
                "con la stessa interfaccia. Se qualcosa non funziona, segnalalo indicando questa versione.");
        }

        return new FirmwareVerdict(FirmwareSupport.Untested, text,
            $"Firmware {text}: mai provato con questo programma. Alcune funzioni potrebbero non andare: " +
            "se funziona (o no), segnalalo indicando questa versione.");
    }
}
