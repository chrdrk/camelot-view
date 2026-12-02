using System.IO;

namespace CamelotView.Services;

/// <summary>
/// La cartella fissa per ciò che il programma salva su richiesta (elenco CSV e clip delle
/// Registrazioni, istantanee), data all'avvio con «--output-dir &lt;cartella&gt;». Con la cartella
/// fissa i file vanno lì con il nome di serie, senza la finestra «Salva con nome» e senza copia
/// negli appunti: serve alle prove e a chi usa il programma in chiosco. Senza, tutto come sempre.
/// </summary>
public static class OutputFolder
{
    /// <summary>La cartella fissa, o null se non è stata data.</summary>
    public static string? Fixed { get; private set; }

    /// <summary>Usa la cartella data per questa esecuzione (null: nessuna cartella fissa).</summary>
    public static void Use(string? folder) => Fixed = folder == null ? null : Path.GetFullPath(folder);

    /// <summary>
    /// Il percorso di un file con il nome dato nella cartella fissa, creando la cartella se manca;
    /// null se la cartella fissa non c'è (chi chiama chiede all'utente dove salvare).
    /// </summary>
    public static string? PathFor(string fileName)
    {
        if (Fixed == null) return null;
        Directory.CreateDirectory(Fixed);
        return Path.Combine(Fixed, fileName);
    }
}
