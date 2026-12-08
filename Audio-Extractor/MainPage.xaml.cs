using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
    private AudioFormat? _selectedFormat;
    private CancellationTokenSource? _cancellationTokenSource;

    public MainPage()
    {
        InitializeComponent();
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

        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            await LoadVideoFileAsync(file.Path);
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
        if (string.IsNullOrEmpty(_selectedVideoPath) || _selectedFormat == null)
            return;

        var directory = Path.GetDirectoryName(_selectedVideoPath) ?? "";
        var fileNameWithoutExt = Path.GetFileNameWithoutExtension(_selectedVideoPath);
        var outputPath = Path.Combine(directory, $"{fileNameWithoutExt}_audio{_selectedFormat.Extension}");

        OutputFilePathTextBox.Text = outputPath;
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
        ExtractButton.IsEnabled = !string.IsNullOrWhiteSpace(OutputFilePathTextBox.Text) &&
                                 _selectedFormat != null &&
                                 !string.IsNullOrEmpty(_selectedVideoPath);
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
            picker.SuggestedFileName = Path.GetFileNameWithoutExtension(_selectedVideoPath) + "_audio";
        }

        var file = await picker.PickSaveFileAsync();
        if (file != null)
        {
            OutputFilePathTextBox.Text = file.Path;
        }
    }

    private async void ExtractButton_Click(object sender, RoutedEventArgs e)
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
            ProgressScrollViewer.Visibility = Visibility.Visible;
            ProgressTextBox.Text = "";
            ResultInfoBar.IsOpen = false;

            // Get selected track index
            var trackIndex = 0;
            if (_audioTracks.Count > 1 && AudioTrackComboBox.SelectedItem is AudioTrackInfo selectedTrack)
            {
                trackIndex = selectedTrack.Index;
            }

            // Create cancellation token
            _cancellationTokenSource = new CancellationTokenSource();

            // Create progress reporter
            var progress = new Progress<string>(message =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ProgressTextBox.Text += message + Environment.NewLine;
                    
                    // Auto-scroll to bottom
                    var scrollViewer = FindScrollViewer(ProgressTextBox);
                    scrollViewer?.ChangeView(null, scrollViewer.ScrollableHeight, null);
                });
            });

            // Extract audio
            var (success, message) = await _ffmpegService.ExtractAudioAsync(
                _selectedVideoPath,
                OutputFilePathTextBox.Text,
                _selectedFormat,
                trackIndex,
                progress,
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

    private static ScrollViewer? FindScrollViewer(DependencyObject obj)
    {
        for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(obj); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(obj, i);
            if (child is ScrollViewer scrollViewer)
                return scrollViewer;
            
            var result = FindScrollViewer(child);
            if (result != null)
                return result;
        }
        return null;
    }
}
