using System.IO;
using System.Text;
using System.Windows;
using CamelotView.Localization;
using CamelotView.Models;
using CamelotView.Services;
using CamelotView.ViewModels;

namespace CamelotView.Controls;

/// <summary>
/// Le esportazioni della vista Registrazioni: l'elenco in CSV e una clip dell'intervallo
/// selezionato. Con la cartella fissa (<c>--output-dir</c>, vedi <see cref="OutputFolder"/>) i
/// file vanno lì con il nome di serie, senza «Salva con nome».
/// </summary>
public partial class RecordingsView
{
    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_search.Segments.Count == 0) return;
        var fileName = RecordingExportText.CsvFileName(_search.ResultDay);
        try
        {
            // Con la cartella fissa (--output-dir) si scrive lì con il nome di serie, senza chiedere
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
            Log.Warning("Recordings", "Esportazione dell'elenco non riuscita", ex);
            _search.Status.Set(TextLookup.Format(RecordingsText.ListExportFailed, ex.Message), error: true);
        }
    }

    // ------------------------------------------------------------------ esportazione clip

    private void ExportClip_Click(object sender, RoutedEventArgs e)
    {
        if (_config == null || _clipExport.IsActive || _exportDialogOpen) return;
        if (SegmentsGrid.SelectedItem is not RecordingSegment seg) return;

        var (start, stop) = RecordingRanges.ForSegment(seg);
        // Il dialogo è modale, ma l'automazione UI può comunque invocare il pulsante:
        // blocco esplicito finché non si è deciso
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
    /// Dove salvare la clip: nella cartella fissa (--output-dir) con il nome di serie, altrimenti
    /// quello che sceglie l'utente partendo da Video\CamelotView. Null se rinuncia o la cartella non si crea.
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
            Log.Warning("ClipExport", $"Cartella {OutputFolder.Fixed}: {ex.Message}");
            _search.Status.Set(TextLookup.Format(RecordingsText.ExportNotStarted, ex.Message), error: true);
            return null;
        }

        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "CamelotView");
        try { Directory.CreateDirectory(dir); }
        catch (Exception ex) when (ExpectedFailures.IsFileSystem(ex)) { Log.Warning("ClipExport", $"Cartella {dir}: {ex.Message}"); dir = string.Empty; }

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
        // Una sola sessione RTSP verso il dispositivo: la riproduzione va chiusa prima
        StopPlayback();
        try
        {
            _clipExport.Start(config.GetPlaybackUrl(channel, start, stop), (stop - start).TotalSeconds, path,
                config.GetFastPlaybackUrl(channel, start, stop), start, stop);
        }
        catch (Exception ex) when (ExpectedFailures.IsVlc(ex) || ExpectedFailures.IsNetwork(ex) || ExpectedFailures.IsFileSystem(ex))
        {
            Log.Error("ClipExport", "Avvio fallito", ex);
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
    /// Avanzamento stimato: il server invia a velocità reale e non aggiorna il tempo
    /// del player, quindi è il cronometro locale rapportato alla durata dell'intervallo.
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
        // Alla prima chiamata il pannello è appena stato reso visibile e non è ancora
        // stato misurato: ripiega sulla larghezza dichiarata
        var track = ClipProgressTrack.ActualWidth > 0 ? ClipProgressTrack.ActualWidth : ClipProgressTrack.Width;
        ClipProgressFill.Width = Math.Max(0, track * Math.Clamp(fraction, 0, 1));
    }
}
