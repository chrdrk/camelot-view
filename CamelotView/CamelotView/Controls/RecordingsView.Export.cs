using System.IO;
using System.Text;
using System.Windows;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Controls;

/// <summary>
/// The exports of the Recordings view: the list in CSV and a clip of the selected
/// interval. With the fixed folder (<c>--output-dir</c>, see <see cref="OutputFolder"/>) the
/// files go there with the default name, without "Save as".
/// </summary>
public partial class RecordingsView
{
    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_search.Segments.Count == 0) return;
        var fileName = RecordingExportText.CsvFileName(_search.ResultDay);
        try
        {
            // With the fixed folder (--output-dir) it writes there with the default name, without asking
            var path = OutputFolder.PathFor(fileName);
            if (path == null)
            {
                var dialog = new Microsoft.Win32.SaveFileDialog { Title = RecordingsText.ExportListDialogTitle, Filter = "CSV (*.csv)|*.csv", FileName = fileName };
                if (dialog.ShowDialog() != true) return;
                path = dialog.FileName;
            }
            File.WriteAllText(path, RecordingsCsv.Build(_search.Segments), new UTF8Encoding(true));
            _search.Status.Set(TextLookup.Format(RecordingsText.ListExported, Path.GetFileName(path)));
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("Recordings", "Exporting the list failed", ex);
            _search.Status.Set(TextLookup.Format(RecordingsText.ListExportFailed, ex.Message), error: true);
        }
    }

    // ------------------------------------------------------------------ clip export

    private void ExportClip_Click(object sender, RoutedEventArgs e)
    {
        if (_config == null || _clipExport.IsActive || _exportDialogOpen) return;
        if (SegmentsGrid.SelectedItem is not RecordingSegment seg) return;

        var (start, stop) = RecordingRanges.ForSegment(seg);
        // The dialog is modal, but UI automation can invoke the button anyway:
        // explicit block until the decision is made
        _exportDialogOpen = true;
        UpdateActionButtons();
        try
        {
            var question = RecordingExportText.LongClipQuestion((stop - start).TotalSeconds, _config.GetFastPlaybackUrl(seg.Channel, start, stop) != null);
            if (question != null && MessageBox.Show(question, RecordingsText.LongExportCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            var path = ChooseClipPath(RecordingExportText.ClipFileName(seg.ChannelName, seg.Channel, start));
            if (path != null) StartClipExport(_config, seg.Channel, start, stop, path);
        }
        finally
        {
            _exportDialogOpen = false;
            UpdateActionButtons();
        }
    }

    /// <summary>
    /// Where to save the clip: in the fixed folder (--output-dir) with the default name, otherwise
    /// what the user chooses starting from Videos\CamelotView. Null if the user gives up or the folder cannot be created.
    /// </summary>
    private string? ChooseClipPath(string fileName)
    {
        try
        {
            var fixedPath = OutputFolder.PathFor(fileName);
            if (fixedPath != null) return fixedPath;
        }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex))
        {
            Log.Warning("ClipExport", $"Folder {OutputFolder.Fixed}: {ex.Message}");
            _search.Status.Set(TextLookup.Format(RecordingsText.ExportNotStarted, ex.Message), error: true);
            return null;
        }

        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "CamelotView");
        try { Directory.CreateDirectory(dir); }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex)) { Log.Warning("ClipExport", $"Folder {dir}: {ex.Message}"); dir = string.Empty; }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = RecordingsText.ExportClipDialogTitle,
            Filter = RecordingsText.ClipFileFilter,
            DefaultExt = ".mp4",
            AddExtension = true,
            FileName = fileName
        };
        if (dir.Length > 0) dialog.InitialDirectory = dir;
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private void StartClipExport(AppConfig config, int channel, DateTime start, DateTime stop, string path)
    {
        // Only one RTSP session to the device: the playback has to be closed first
        StopPlayback();
        try
        {
            _clipExport.Start(config.GetPlaybackUrl(channel, start, stop), (stop - start).TotalSeconds, path,
                config.GetFastPlaybackUrl(channel, start, stop), start, stop);
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ExpectedFailures.IsNetwork(ex) || ExpectedFailures.IsFileSystem(ex))
        {
            Log.Error("ClipExport", "Start failed", ex);
            _search.Status.Set(TextLookup.Format(RecordingsText.ExportNotStarted, ex.Message), error: true);
            return;
        }

        ClipExportPanel.Visibility = Visibility.Visible;
        ClipProgressTrack.Visibility = Visibility.Visible;
        ClipCancelButton.Visibility = Visibility.Visible;
        ClipExportStatusText.Foreground = Tone(false);
        UpdateActionButtons();
        UpdateClipExportUi();
        _clipTimer.Start();
    }

    private void ClipExportCancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_clipExport.IsActive) return;
        ClipCancelButton.IsEnabled = false;
        ClipExportStatusText.Text = RecordingsText.StatusCancelling;
        _clipExport.Cancel();
    }

    /// <summary>
    /// Estimated progress: the server sends at real-time speed and does not update the time
    /// of the player, so it is the local stopwatch relative to the duration of the interval.
    /// </summary>
    private void UpdateClipExportUi()
    {
        if (!_clipExport.IsActive) return;
        SetClipProgress(_clipExport.Progress);
        ClipExportStatusText.Text = RecordingExportText.Progress(_clipExport.HasStarted, _clipExport.ElapsedSeconds,
            _clipExport.DurationSeconds, _clipExport.Progress, _clipExport.FileBytes);
    }

    private void OnClipExportFinished(ClipExportResult r)
    {
        _clipTimer.Stop();
        SetClipProgress(r.Outcome == ClipExportOutcome.Cancelled ? _clipExport.Progress : 1);
        ClipCancelButton.Visibility = Visibility.Collapsed;
        ClipCancelButton.IsEnabled = true;

        var (text, error) = RecordingExportText.Finished(r);
        ClipExportStatusText.Text = text;
        ClipExportStatusText.Foreground = Tone(error);
        _search.Status.Set(text, error);
        UpdateActionButtons();
    }

    private void SetClipProgress(double fraction)
    {
        // At the first call the panel has just been made visible and has not been
        // measured yet: fall back on the declared width
        var track = ClipProgressTrack.ActualWidth > 0 ? ClipProgressTrack.ActualWidth : ClipProgressTrack.Width;
        ClipProgressFill.Width = Math.Max(0, track * Math.Clamp(fraction, 0, 1));
    }
}
