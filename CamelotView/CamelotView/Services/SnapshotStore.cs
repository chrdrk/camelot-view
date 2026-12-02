using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Dove finiscono le istantanee (dal vivo e dalle registrazioni) e come si
/// portano fuori dall'applicazione: file PNG in Immagini, copia negli appunti
/// per incollarle subito altrove, apertura della cartella in Esplora file.
/// </summary>
public static class SnapshotStore
{
    /// <summary>Cartella delle istantanee: Immagini\CamelotView, o la cartella fissa data con «--output-dir».</summary>
    public static string Folder => OutputFolder.Fixed ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "CamelotView");

    /// <summary>
    /// Percorso del file per un'istantanea della telecamera indicata, creando la
    /// cartella se manca. Il nome della telecamera viene ripulito dai caratteri
    /// non ammessi nei nomi di file (i nomi arrivano dall'NVR o dall'utente).
    /// </summary>
    public static string NewPath(string? cameraName, DateTime time)
    {
        Directory.CreateDirectory(Folder);
        var safe = string.Concat((cameraName ?? string.Empty).Split(Path.GetInvalidFileNameChars())).Trim();
        if (safe.Length == 0)
            safe = RecordingsText.SnapshotFallbackName;
        return Path.Combine(Folder, $"{safe}_{time.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.png");
    }

    /// <summary>
    /// Copia l'immagine negli appunti. Ritorna false se non riesce (file non
    /// leggibile, appunti occupati da un altro programma): l'istantanea resta
    /// comunque salvata su disco. Con la cartella fissa («--output-dir») non copia: gli appunti
    /// sono dell'utente, e chi usa quella cartella (prove, chiosco) li lascia stare.
    /// </summary>
    public static bool CopyToClipboard(string imagePath)
    {
        if (OutputFolder.Fixed != null) return false;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // legge tutto e non tiene aperto il file
            image.UriSource = new Uri(imagePath);
            image.EndInit();
            image.Freeze();
            Clipboard.SetImage(image);
            return true;
        }
        catch (Exception ex) when (ExpectedFailures.IsInterop(ex) || ExpectedFailures.IsFileSystem(ex) || ex is FormatException)
        {
            Log.Warning("Snapshot", $"Copia negli appunti non riuscita: {ex.Message}");
            return false;
        }
    }

    /// <summary>Apre la cartella delle istantanee, selezionando il file se indicato.</summary>
    public static void OpenFolder(string? selectFile = null)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var arguments = selectFile != null && File.Exists(selectFile)
                ? $"/select,\"{selectFile}\""
                : $"\"{Folder}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) when (ExpectedFailures.IsProcessStart(ex) || ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("Snapshot", $"Apertura cartella non riuscita: {ex.Message}");
        }
    }
}
