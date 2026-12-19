using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using AudioExtractor.Models;
using AudioExtractor.Services;
using Windows.Storage.Pickers;

namespace AudioExtractor;

public sealed partial class VideoOptimizerPage : Page
{
    private static readonly HashSet<string> VideoExts = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".avi", ".mov", ".m4v", ".webm" };

    private readonly VideoOptimizerService _optimizer = new();
    private readonly List<string> _queuedFiles = new();
    private VideoPreset? _selectedPreset;
    private CancellationTokenSource? _cts;
    private bool _presetsLoaded;

    public VideoOptimizerPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        Loaded += VideoOptimizerPage_Loaded;
    }

    private async void VideoOptimizerPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_presetsLoaded) return;
        _presetsLoaded = true;

        var (hasH264Qsv, hasHevcQsv, is64Bit) = await _optimizer.InspectEnvironmentAsync();

        HardwareInfoBar.Severity = (hasH264Qsv || hasHevcQsv) ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
        
        string ffmpegStatus = FFmpegLocator.IsBundled 
            ? "Using bundled 64-bit FFmpeg" 
            : (is64Bit ? "Using system 64-bit FFmpeg" : "⚠ Using 32-bit FFmpeg (slower)");
        
        HardwareInfoBar.Message = (hasH264Qsv || hasHevcQsv)
            ? $"Intel Quick Sync detected (H.264: {hasH264Qsv}, HEVC: {hasHevcQsv}) — {ffmpegStatus}"
            : $"Intel Quick Sync not active — using CPU encoders. {ffmpegStatus}";

        var presets = VideoPresets.GetAvailable(hasH264Qsv, hasHevcQsv);
        PresetRadioButtons.ItemsSource = presets;
        PresetRadioButtons.SelectedItem = presets.FirstOrDefault(p => p.IsRecommended) ?? presets[0];

        // Populate ThreadsCombo
        int cpuCount = Environment.ProcessorCount;
        ThreadsCombo.Items.Add(new ComboBoxItem { Content = $"Auto (All {cpuCount} threads)", Tag = 0 });
        ThreadsCombo.Items.Add(new ComboBoxItem { Content = $"75% ({cpuCount * 3 / 4} threads)", Tag = cpuCount * 3 / 4 });
        ThreadsCombo.Items.Add(new ComboBoxItem { Content = $"50% ({cpuCount / 2} threads - Cool & Quiet)", Tag = cpuCount / 2 });
        ThreadsCombo.SelectedIndex = 0;
    }

    private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        
        foreach (var ext in VideoExts) 
            picker.FileTypeFilter.Add(ext);

        var files = await picker.PickMultipleFilesAsync();
        if (files == null || files.Count == 0) return;

        AddVideosToQueue(files.Select(f => f.Path));
    }

    private async void SelectFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder == null) return;

        var files = Directory.EnumerateFiles(folder.Path)
            .Where(f => VideoExts.Contains(Path.GetExtension(f)))
            .OrderBy(f => f);

        AddVideosToQueue(files);
        OutputFolderTextBox.Text = Path.Combine(folder.Path, "Optimized");
    }

    private void AddVideosToQueue(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (!_queuedFiles.Contains(p, StringComparer.OrdinalIgnoreCase))
                _queuedFiles.Add(p);
        }

        if (string.IsNullOrWhiteSpace(OutputFolderTextBox.Text) && _queuedFiles.Count > 0)
        {
            var firstDir = Path.GetDirectoryName(_queuedFiles[0]) ?? "";
            OutputFolderTextBox.Text = Path.Combine(firstDir, "Optimized");
        }

        UpdateQueueUI();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        _queuedFiles.Clear();
        UpdateQueueUI();
    }

    private async void BrowseOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder != null)
        {
            OutputFolderTextBox.Text = folder.Path;
            UpdateQueueUI();
        }
    }

    private void PresetRadioButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedPreset = PresetRadioButtons.SelectedItem as VideoPreset;
        UpdateQueueUI();
    }

    private void UpdateQueueUI()
    {
        QueueInfoBar.IsOpen = _queuedFiles.Count > 0;
        
        if (_queuedFiles.Count > 0)
        {
            double totalGb = _queuedFiles.Where(File.Exists).Sum(f => new FileInfo(f).Length) / (1024.0 * 1024.0 * 1024.0);
            QueueInfoBar.Message = $"{_queuedFiles.Count} episode(s) queued ({totalGb:F2} GB total)";
        }

        StartButton.IsEnabled = _queuedFiles.Count > 0 &&
                                _selectedPreset != null &&
                                !string.IsNullOrWhiteSpace(OutputFolderTextBox.Text) &&
                                _cts == null;
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedPreset == null || _queuedFiles.Count == 0) return;

        var outDir = OutputFolderTextBox.Text.Trim();
        Directory.CreateDirectory(outDir);

        // Get resource options
        var speedPreset = ((ComboBoxItem)SpeedPresetCombo.SelectedItem)?.Tag?.ToString() ?? "fast";
        var maxThreads = (int)(((ComboBoxItem)ThreadsCombo.SelectedItem)?.Tag ?? 0);
        var priorityStr = ((ComboBoxItem)PriorityCombo.SelectedItem)?.Tag?.ToString() ?? "BelowNormal";
        var priority = Enum.Parse<ProcessPriorityClass>(priorityStr);

        var resources = new OptimizationResourceOptions
        {
            CpuSpeedPreset = speedPreset,
            MaxCpuThreads = maxThreads,
            Priority = priority
        };

        _cts = new CancellationTokenSource();
        StartButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        CurrentFilePanel.Visibility = Visibility.Visible;
        BatchSummaryPanel.Visibility = Visibility.Visible;
        LogTextBox.Text = "";

        int succeeded = 0, skipped = 0, failed = 0;

        try
        {
            for (int i = 0; i < _queuedFiles.Count; i++)
            {
                if (_cts.IsCancellationRequested) break;

                var inputPath = _queuedFiles[i];
                var outPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(inputPath) + ".mp4");

                // Update batch summary
                BatchSummaryText.Text = $"Processing file {i + 1} of {_queuedFiles.Count}";
                BatchProgressBar.Value = (i * 100.0) / _queuedFiles.Count;

                if (File.Exists(outPath))
                {
                    skipped++;
                    AppendLog($"[{i + 1}/{_queuedFiles.Count}] ⏭ Skipped (already exists): {Path.GetFileName(outPath)}");
                    
                    // Update current file status
                    CurrentFileText.Text = $"[{i + 1}/{_queuedFiles.Count}] {Path.GetFileName(inputPath)}";
                    CurrentFilePercent.Text = "SKIPPED";
                    CurrentFileStatus.Text = "File already exists in output folder";
                    FileProgressBar.Value = 100;
                    
                    continue;
                }

                CurrentFileText.Text = $"[{i + 1}/{_queuedFiles.Count}] {Path.GetFileName(inputPath)}";
                CurrentFilePercent.Text = "0%";
                CurrentFileStatus.Text = "Analyzing video...";
                FileProgressBar.Value = 0;
                
                AppendLog($"[{i + 1}/{_queuedFiles.Count}] Starting: {Path.GetFileName(inputPath)}");

                var pctProgress = new Progress<VideoProgressUpdate>(u =>
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        FileProgressBar.Value = u.Percent;
                        CurrentFilePercent.Text = $"{u.Percent:F1}%";
                        CurrentFileStatus.Text = string.IsNullOrEmpty(u.Speed) 
                            ? u.EtaText 
                            : $"{u.Speed} • {u.EtaText}";
                    });
                });

                var logProgress = new Progress<string>(msg =>
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        AppendLog("   " + msg);
                    });
                });

                var (ok, msg) = await _optimizer.OptimizeVideoAsync(
                    inputPath, outPath, _selectedPreset, resources, pctProgress, logProgress, _cts.Token);

                if (ok)
                {
                    succeeded++;
                    CurrentFilePercent.Text = "✓ DONE";
                    CurrentFileStatus.Text = msg;
                    AppendLog($"   ✓ Done: {msg}");
                }
                else
                {
                    failed++;
                    CurrentFilePercent.Text = "✗ FAILED";
                    CurrentFileStatus.Text = msg;
                    AppendLog($"   ✗ {msg}");
                }
            }

            // Final summary
            BatchProgressBar.Value = 100;
            BatchSummaryText.Text = $"Batch complete — {succeeded} optimized, {skipped} skipped, {failed} failed";
            CurrentFileText.Text = "All files processed";
            CurrentFilePercent.Text = "";
            CurrentFileStatus.Text = $"Total: {succeeded} successful, {skipped} skipped, {failed} failed";
        }
        catch (Exception ex)
        {
            AppendLog($"✗ Unexpected error: {ex.Message}");
            CurrentFileStatus.Text = ex.Message;
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            CancelButton.IsEnabled = false;
            UpdateQueueUI();
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        CancelButton.IsEnabled = false;
        AppendLog("Cancelling current encode (UI stays open)...");
    }

    private void AppendLog(string line)
    {
        LogTextBox.Text += line + Environment.NewLine;
        
        // Auto-scroll to bottom
        LogScrollViewer.ChangeView(null, LogScrollViewer.ScrollableHeight, null, false);
    }
}
