using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CamelotView.Localization;

namespace CamelotView.Services;

/// <summary>
/// Where the snapshots end up (from the live view and from the recordings) and how they
/// are taken out of the application: PNG file in Pictures, copy to the clipboard
/// to paste them elsewhere right away, opening of the folder in File Explorer.
/// </summary>
public static class SnapshotStore
{
    /// <summary>Folder of the snapshots: Pictures\CamelotView, or the fixed folder given with "--output-dir".</summary>
    public static string Folder => OutputFolder.Fixed ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "CamelotView");

    /// <summary>
    /// Path of the file for a snapshot of the given camera, creating the
    /// folder if it is missing. The camera name is cleaned of the characters
    /// not allowed in file names (the names come from the NVR or from the user).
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
    /// Copies the image to the clipboard. Returns false if it fails (file not
    /// readable, clipboard held by another program): the snapshot stays
    /// saved on disk anyway. With the fixed folder ("--output-dir") it does not copy: the clipboard
    /// belongs to the user, and whoever uses that folder (tests, kiosk) leaves it alone.
    /// </summary>
    public static bool CopyToClipboard(string imagePath)
    {
        if (OutputFolder.Fixed != null) return false;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad; // reads everything and does not keep the file open
            image.UriSource = new Uri(imagePath);
            image.EndInit();
            image.Freeze();
            Clipboard.SetImage(image);
            return true;
        }
        catch (Exception ex) when (ExpectedFailures.IsInterop(ex) || ExpectedFailures.IsFileSystem(ex) || ex is FormatException)
        {
            Log.Warning("Snapshot", $"Copy to the clipboard failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>Opens the snapshots folder, selecting the file if given.</summary>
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
            Log.Warning("Snapshot", $"Opening the folder failed: {ex.Message}");
        }
    }
}
