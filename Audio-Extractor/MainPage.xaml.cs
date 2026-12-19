using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using AudioExtractor.Models;
using AudioExtractor.Services;
using Windows.Storage.Pickers;
using Windows.Storage;

namespace AudioExtractor;

/// <summary>
/// The main content page displayed inside the application window.
/// Add your UI logic, event handlers, and data binding here.
/// </summary>
public sealed partial class MainPage : Page
{
    private readonly FFmpegService _ffmpegService = new();
    private List<AudioTrackInfo> _audioTracks = new();
    private string? _selectedVideoPath;
    private List<string> _selectedVideoPaths = new();
    private AudioFormat? _selectedFormat;
    private CancellationTokenSource? _cancellationTokenSource;
    private bool _isBatchMode = false;

    /// <summary>
    /// Gets the base filename without extension, preserving the full name before the extension.
    /// This ensures video.mp4 -> video, and video.part1.mp4 -> video.part1
    /// </summary>
    private static string GetBaseFileName(string filePath)
    {
        return Path.GetFileNameWithoutExtension(filePath);
    }

    public MainPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        Loaded += MainPage_Loaded;
    }

    private async void MainPage_Loaded(object sender, RoutedEventArgs e)
    {
        // Check FFmpeg availability
        var ffmpegAvailable = await FFmpegService.CheckFFmpegAvailableAsync();
        if (!ffmpegAvailable)
        {
            FFmpegStatusBar.IsOpen = true;
        }

        // Load audio formats
        FormatRadioButtons.ItemsSource = AudioFormats.All;
        FormatRadioButtons.SelectedItem = AudioFormats.GetRecommended();
    }

    private async void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        
        // Get the window handle
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        picker.FileTypeFilter.Add(".mp4");
        picker.FileTypeFilter.Add(".mkv");
        picker.FileTypeFilter.Add(".avi");
        picker.FileTypeFilter.Add(".mov");
        picker.FileTypeFilter.Add(".wmv");
        picker.FileTypeFilter.Add(".flv");
        picker.FileTypeFilter.Add(".webm");
        picker.FileTypeFilter.Add(".m4v");
        picker.FileTypeFilter.Add("*");

        var files = await picker.PickMultipleFilesAsync();
        if (files != null && files.Count > 0)
        {
            _selectedVideoPaths = files.Select(f => f.Path).ToList();
            _isBatchMode = files.Count > 1;

            if (_isBatchMode)
            {
                // Batch mode
                VideoFilePathTextBox.Text = $"{files.Count} files selected";
                await LoadBatchModeAsync();
            }
            else
            {
                // Single file mode
                await LoadVideoFileAsync(files[0].Path);
            }
        }
    }

    private async Task LoadBatchModeAsync()
    {
        try
        {
            FileInfoBar.IsOpen = true;
            FileInfoBar.Severity = InfoBarSeverity.Informational;
            FileInfoBar.Message = $"Ready to process {_selectedVideoPaths.Count} video files in batch mode.";

            // Hide audio track selection in batch mode
            AudioTrackPanel.Visibility = Visibility.Collapsed;
            
            // Show format selection
            ShowFormatSelection();
        }
        catch (Exception ex)
        {
            FileInfoBar.Severity = InfoBarSeverity.Error;
            FileInfoBar.Message = $"Error: {ex.Message}";
            HideAllPanels();
        }
    }

    private async Task LoadVideoFileAsync(string filePath)
    {
        try
        {
            _selectedVideoPath = filePath;
            VideoFilePathTextBox.Text = filePath;

            FileInfoBar.IsOpen = true;
            FileInfoBar.Severity = InfoBarSeverity.Informational;
            FileInfoBar.Message = "Analyzing video file...";

            // Get audio tracks
            _audioTracks = await _ffmpegService.GetAudioTracksAsync(filePath);

            if (_audioTracks.Count == 0)
            {
                FileInfoBar.Severity = InfoBarSeverity.Error;
                FileInfoBar.Message = "No audio tracks found in this video file.";
                HideAllPanels();
                return;
            }

            FileInfoBar.Message = $"✅ Found {_audioTracks.Count} audio track(s)";

            // Show audio track selection if multiple tracks
            if (_audioTracks.Count > 1)
            {
                AudioTrackPanel.Visibility = Visibility.Visible;
                AudioTrackComboBox.ItemsSource = _audioTracks;
                AudioTrackComboBox.DisplayMemberPath = nameof(AudioTrackInfo.DisplayName);
                
                // Auto-select Spanish track if available
                var spanishTrack = _audioTracks.FirstOrDefault(t => 
                    t.Language.Equals("spa", StringComparison.OrdinalIgnoreCase) ||
                    t.Language.Equals("es", StringComparison.OrdinalIgnoreCase));
                
                AudioTrackComboBox.SelectedItem = spanishTrack ?? _audioTracks[0];
            }
            else
            {
                AudioTrackPanel.Visibility = Visibility.Collapsed;
                // Auto-proceed with single track
                ShowFormatSelection();
            }
        }
        catch (Exception ex)
        {
            FileInfoBar.Severity = InfoBarSeverity.Error;
            FileInfoBar.Message = $"Error analyzing file: {ex.Message}";
            HideAllPanels();
        }
    }

    private void AudioTrackComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AudioTrackComboBox.SelectedItem != null)
        {
            ShowFormatSelection();
        }
    }

    private void ShowFormatSelection()
    {
        FormatPanel.Visibility = Visibility.Visible;
        UpdateOutputPath();
    }

    private void FormatRadioButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedFormat = FormatRadioButtons.SelectedItem as AudioFormat;
        UpdateOutputPath();
    }

    private void UpdateOutputPath()
    {
        if (_selectedFormat == null)
            return;

        if (_isBatchMode)
        {
            // In batch mode, show the output directory
            if (_selectedVideoPaths.Count > 0)
            {
                var directory = Path.GetDirectoryName(_selectedVideoPaths[0]) ?? "";
                OutputFilePathTextBox.Text = $"Same location as source files ({directory})";
                OutputFilePathTextBox.IsReadOnly = true;
            }
        }
        else
        {
            // Single file mode
            if (string.IsNullOrEmpty(_selectedVideoPath))
                return;

            var directory = Path.GetDirectoryName(_selectedVideoPath) ?? "";
            var fileNameWithoutExt = GetBaseFileName(_selectedVideoPath);
            var outputPath = Path.Combine(directory, $"{fileNameWithoutExt}{_selectedFormat.Extension}");

            OutputFilePathTextBox.Text = outputPath;
            OutputFilePathTextBox.IsReadOnly = false;
        }

        OutputPanel.Visibility = Visibility.Visible;
        ExtractPanel.Visibility = Visibility.Visible;
        UpdateExtractButtonState();
    }

    private void OutputFilePathTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateExtractButtonState();
    }

    private void UpdateExtractButtonState()
    {
        if (_isBatchMode)
        {
            ExtractButton.IsEnabled = _selectedFormat != null && _selectedVideoPaths.Count > 0;
        }
        else
        {
            ExtractButton.IsEnabled = !string.IsNullOrWhiteSpace(OutputFilePathTextBox.Text) &&
                                     _selectedFormat != null &&
                                     !string.IsNullOrEmpty(_selectedVideoPath);
        }
    }

    private async void SaveAsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFormat == null)
            return;

        var picker = new FileSavePicker();
        
        // Get the window handle
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        picker.FileTypeChoices.Add(_selectedFormat.Name, new List<string> { _selectedFormat.Extension });
        
        if (!string.IsNullOrEmpty(_selectedVideoPath))
        {
            picker.SuggestedFileName = GetBaseFileName(_selectedVideoPath);
        }

        var file = await picker.PickSaveFileAsync();
        if (file != null)
        {
            OutputFilePathTextBox.Text = file.Path;
        }
    }

    private async void ExtractButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFormat == null)
            return;

        if (_isBatchMode)
        {
            await ExtractBatchAsync();
        }
        else
        {
            await ExtractSingleAsync();
        }
    }

    private async Task ExtractBatchAsync()
    {
        if (_selectedFormat == null || _selectedVideoPaths.Count == 0)
            return;

        try
        {
            // Prepare UI
            ExtractButton.IsEnabled = false;
            ExtractionProgressBar.Visibility = Visibility.Visible;
            ProgressScrollViewer.Visibility = Visibility.Visible;
            ProgressTextBox.Text = "";
            ResultInfoBar.IsOpen = false;

            // Create cancellation token
            _cancellationTokenSource = new CancellationTokenSource();

            var successCount = 0;
            var failCount = 0;
            var totalFiles = _selectedVideoPaths.Count;

            // Create progress reporters
            IProgress<string> logProgress = new Progress<string>(message =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ProgressTextBox.Text += message + Environment.NewLine;
                    ProgressScrollViewer.ChangeView(null, ProgressScrollViewer.ScrollableHeight, null, false);
                });
            });

            IProgress<AudioProgressUpdate> percentProgress = new Progress<AudioProgressUpdate>(update =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (update.Percent > 0)
                    {
                        ExtractionProgressBar.IsIndeterminate = false;
                        ExtractionProgressBar.Value = update.Percent;
                        
                        string progressText = $"{update.Percent:F1}% • {update.TimeProcessed}";
                        if (!string.IsNullOrEmpty(update.Speed))
                            progressText += $" • {update.Speed} • {update.EtaText}";
                        
                        ProgressStatusText.Text = progressText;
                    }
                });
            });

            logProgress.Report($"=== Starting batch extraction of {totalFiles} files ===\n");

            // Process each file
            for (int i = 0; i < _selectedVideoPaths.Count; i++)
            {
                if (_cancellationTokenSource.Token.IsCancellationRequested)
                    break;

                var videoPath = _selectedVideoPaths[i];
                var directory = Path.GetDirectoryName(videoPath) ?? "";
                var fileNameWithoutExt = GetBaseFileName(videoPath);
                var outputPath = Path.Combine(directory, $"{fileNameWithoutExt}{_selectedFormat.Extension}");

                logProgress.Report($"\n[{i + 1}/{totalFiles}] Processing: {Path.GetFileName(videoPath)}");

                try
                {
                    // Get first audio track (default track 0 for batch mode)
                    var (success, message) = await _ffmpegService.ExtractAudioAsync(
                        videoPath,
                        outputPath,
                        _selectedFormat,
                        0, // Always use first audio track in batch mode
                        logProgress,
                        percentProgress,
                        _cancellationTokenSource.Token);

                    if (success)
                    {
                        successCount++;
                        logProgress.Report($"✅ Success: {Path.GetFileName(outputPath)}");
                    }
                    else
                    {
                        failCount++;
                        logProgress.Report($"❌ Failed: {message}");
                    }
                }
                catch (Exception ex)
                {
                    failCount++;
                    logProgress.Report($"❌ Error: {ex.Message}");
                }
            }

            logProgress.Report($"\n=== Batch extraction complete ===");
            logProgress.Report($"✅ Successful: {successCount}");
            logProgress.Report($"❌ Failed: {failCount}");

            // Show result
            ResultInfoBar.IsOpen = true;
            if (failCount == 0)
            {
                ResultInfoBar.Severity = InfoBarSeverity.Success;
                ResultInfoBar.Title = "Batch Extraction Complete";
                ResultInfoBar.Message = $"Successfully extracted audio from all {successCount} files!";
            }
            else if (successCount > 0)
            {
                ResultInfoBar.Severity = InfoBarSeverity.Warning;
                ResultInfoBar.Title = "Batch Extraction Completed with Errors";
                ResultInfoBar.Message = $"Extracted {successCount} files successfully, {failCount} failed.";
            }
            else
            {
                ResultInfoBar.Severity = InfoBarSeverity.Error;
                ResultInfoBar.Title = "Batch Extraction Failed";
                ResultInfoBar.Message = $"All {failCount} files failed to extract.";
            }

            if (successCount > 0)
            {
                // Offer to open folder
                ResultInfoBar.ActionButton = new Button
                {
                    Content = "Open Folder"
                };
                ResultInfoBar.ActionButton.Click += (s, args) =>
                {
                    var directory = Path.GetDirectoryName(_selectedVideoPaths[0]);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        System.Diagnostics.Process.Start("explorer.exe", directory);
                    }
                };
            }
        }
        catch (Exception ex)
        {
            ResultInfoBar.IsOpen = true;
            ResultInfoBar.Severity = InfoBarSeverity.Error;
            ResultInfoBar.Title = "Error";
            ResultInfoBar.Message = ex.Message;
        }
        finally
        {
            ExtractButton.IsEnabled = true;
            ExtractionProgressBar.Visibility = Visibility.Collapsed;
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = null;
        }
    }

    private async Task ExtractSingleAsync()
    {
        if (string.IsNullOrEmpty(_selectedVideoPath) || 
            _selectedFormat == null || 
            string.IsNullOrWhiteSpace(OutputFilePathTextBox.Text))
            return;

        try
        {
            // Prepare UI
            ExtractButton.IsEnabled = false;
            ExtractionProgressBar.Visibility = Visibility.Visible;
            ExtractionProgressBar.IsIndeterminate = true;
            ProgressScrollViewer.Visibility = Visibility.Visible;
            ProgressTextBox.Text = "";
            ProgressStatusText.Text = "Initializing...";
            ResultInfoBar.IsOpen = false;

            // Get selected track index
            var trackIndex = 0;
            if (_audioTracks.Count > 1 && AudioTrackComboBox.SelectedItem is AudioTrackInfo selectedTrack)
            {
                trackIndex = selectedTrack.Index;
            }

            // Create cancellation token
            _cancellationTokenSource = new CancellationTokenSource();

            // Create progress reporters
            IProgress<string> logProgress = new Progress<string>(message =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ProgressTextBox.Text += message + Environment.NewLine;
                    ProgressScrollViewer.ChangeView(null, ProgressScrollViewer.ScrollableHeight, null, false);
                });
            });

            IProgress<AudioProgressUpdate> percentProgress = new Progress<AudioProgressUpdate>(update =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (update.Percent > 0)
                    {
                        ExtractionProgressBar.IsIndeterminate = false;
                        ExtractionProgressBar.Value = update.Percent;
                        
                        string progressText = $"{update.Percent:F1}% • {update.TimeProcessed}";
                        if (!string.IsNullOrEmpty(update.Speed))
                            progressText += $" • {update.Speed} • {update.EtaText}";
                        
                        ProgressStatusText.Text = progressText;
                    }
                });
            });

            // Extract audio
            var (success, message) = await _ffmpegService.ExtractAudioAsync(
                _selectedVideoPath,
                OutputFilePathTextBox.Text,
                _selectedFormat,
                trackIndex,
                logProgress,
                percentProgress,
                _cancellationTokenSource.Token);

            // Show result
            ResultInfoBar.IsOpen = true;
            ResultInfoBar.Severity = success ? InfoBarSeverity.Success : InfoBarSeverity.Error;
            ResultInfoBar.Title = success ? "Extraction Complete" : "Extraction Failed";
            ResultInfoBar.Message = message;

            if (success)
            {
                // Offer to open folder
                ResultInfoBar.ActionButton = new Button
                {
                    Content = "Open Folder"
                };
                ResultInfoBar.ActionButton.Click += (s, args) =>
                {
                    var directory = Path.GetDirectoryName(OutputFilePathTextBox.Text);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        System.Diagnostics.Process.Start("explorer.exe", directory);
                    }
                };
            }
        }
        catch (Exception ex)
        {
            ResultInfoBar.IsOpen = true;
            ResultInfoBar.Severity = InfoBarSeverity.Error;
            ResultInfoBar.Title = "Error";
            ResultInfoBar.Message = ex.Message;
        }
        finally
        {
            ExtractButton.IsEnabled = true;
            ExtractionProgressBar.Visibility = Visibility.Collapsed;
            ExtractionProgressBar.IsIndeterminate = true;
            ProgressStatusText.Text = "";
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = null;
        }
    }

    private void HideAllPanels()
    {
        AudioTrackPanel.Visibility = Visibility.Collapsed;
        FormatPanel.Visibility = Visibility.Collapsed;
        OutputPanel.Visibility = Visibility.Collapsed;
        ExtractPanel.Visibility = Visibility.Collapsed;
    }
}
