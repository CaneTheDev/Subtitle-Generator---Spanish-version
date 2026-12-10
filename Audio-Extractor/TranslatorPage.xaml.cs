using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using AudioExtractor.Models;
using AudioExtractor.Services;
using Windows.Storage.Pickers;

namespace AudioExtractor;

public sealed partial class TranslatorPage : Page
{
    private static readonly HashSet<string> SupportedExts = new(StringComparer.OrdinalIgnoreCase)
        { ".srt", ".txt" };

    private readonly List<string> _queuedFiles = new();
    private readonly List<PasswordBox> _apiKeyBoxes = new();
    private TranslatorSettings _settings = new();
    private CancellationTokenSource? _cts;
    private bool _initialized;
    private bool _suppressSave;

    public TranslatorPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        Loaded += TranslatorPage_Loaded;
    }

    private void TranslatorPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;

        _suppressSave = true;
        try
        {
            _settings = TranslatorSettingsService.Load();

            PopulateModelCombo(DefaultModelCombo, _settings.DefaultModel);
            PopulateModelCombo(FallbackModelCombo, _settings.FallbackModel);

            EntriesPerChunkBox.Value = _settings.EntriesPerChunk;
            SentencesPerChunkBox.Value = _settings.SentencesPerChunk;
            MaxRetriesBox.Value = _settings.MaxRetries;
            RetryDelayBox.Value = _settings.RetryDelaySeconds;
            TimeoutBox.Value = _settings.TimeoutSeconds;

            if (!string.IsNullOrWhiteSpace(_settings.LastOutputFolder))
            {
                OutputFolderTextBox.Text = _settings.LastOutputFolder;
            }

            if (_settings.ApiKeys.Count > 0)
            {
                foreach (var key in _settings.ApiKeys)
                {
                    AddApiKeyRow(key);
                }
            }
            else
            {
                AddApiKeyRow(string.Empty);
            }
        }
        finally
        {
            _suppressSave = false;
        }

        UpdateKeyStatus();
        UpdateTranslateButtonState();
    }

    private static void PopulateModelCombo(ComboBox combo, string selectedModel)
    {
        combo.Items.Clear();
        foreach (var model in GeminiModelPresets.Models)
        {
            combo.Items.Add(model);
        }

        if (!string.IsNullOrWhiteSpace(selectedModel))
        {
            if (!GeminiModelPresets.Models.Contains(selectedModel, StringComparer.Ordinal))
            {
                combo.Items.Add(selectedModel);
            }
            combo.SelectedItem = selectedModel;
            combo.Text = selectedModel;
        }
        else if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private void AddApiKeyRow(string initialValue)
    {
        var rowGrid = new Grid
        {
            ColumnSpacing = 8
        };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        };
        Grid.SetColumn(label, 0);

        var passwordBox = new PasswordBox
        {
            PlaceholderText = "Paste Gemini API key...",
            PasswordRevealMode = PasswordRevealMode.Peek,
            Password = initialValue
        };
        passwordBox.PasswordChanged += (_, _) =>
        {
            UpdateKeyStatus();
            SaveSettings();
            UpdateTranslateButtonState();
        };
        Grid.SetColumn(passwordBox, 1);

        var removeButton = new Button
        {
            Content = "Remove"
        };
        removeButton.Click += (_, _) =>
        {
            _apiKeyBoxes.Remove(passwordBox);
            ApiKeysPanel.Children.Remove(rowGrid);
            RenumberApiKeyRows();
            UpdateKeyStatus();
            SaveSettings();
            UpdateTranslateButtonState();
        };
        Grid.SetColumn(removeButton, 2);

        rowGrid.Children.Add(label);
        rowGrid.Children.Add(passwordBox);
        rowGrid.Children.Add(removeButton);

        _apiKeyBoxes.Add(passwordBox);
        ApiKeysPanel.Children.Add(rowGrid);
        RenumberApiKeyRows();
    }

    private void RenumberApiKeyRows()
    {
        for (int i = 0; i < ApiKeysPanel.Children.Count; i++)
        {
            if (ApiKeysPanel.Children[i] is Grid rowGrid &&
                rowGrid.Children.Count > 0 &&
                rowGrid.Children[0] is TextBlock label)
            {
                label.Text = $"Key #{i + 1}";
            }
        }
    }

    private List<string> GetNonEmptyApiKeys()
    {
        return _apiKeyBoxes
            .Select(b => b.Password.Trim())
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private void UpdateKeyStatus()
    {
        int count = GetNonEmptyApiKeys().Count;
        if (count == 0)
        {
            KeyStatusInfoBar.Severity = InfoBarSeverity.Warning;
            KeyStatusInfoBar.Message = "No API key configured yet. Add at least one Gemini API key or import a .env file.";
        }
        else if (count == 1)
        {
            KeyStatusInfoBar.Severity = InfoBarSeverity.Informational;
            KeyStatusInfoBar.Message = "1 API key configured. Click '+ Add API Key' to add backup keys for automatic rotation on rate limits.";
        }
        else
        {
            KeyStatusInfoBar.Severity = InfoBarSeverity.Success;
            KeyStatusInfoBar.Message = $"{count} API keys configured — will rotate automatically on 429 rate limits and 503 errors.";
        }
    }

    private void SaveSettings()
    {
        if (_suppressSave || !_initialized) return;

        _settings.ApiKeys = GetNonEmptyApiKeys();
        _settings.DefaultModel = GetComboText(DefaultModelCombo, "gemini-3.5-flash-lite");
        _settings.FallbackModel = GetComboText(FallbackModelCombo, "gemini-3.1-flash-lite");
        _settings.EntriesPerChunk = double.IsNaN(EntriesPerChunkBox.Value) ? 80 : (int)EntriesPerChunkBox.Value;
        _settings.SentencesPerChunk = double.IsNaN(SentencesPerChunkBox.Value) ? 100 : (int)SentencesPerChunkBox.Value;
        _settings.MaxRetries = double.IsNaN(MaxRetriesBox.Value) ? 4 : (int)MaxRetriesBox.Value;
        _settings.RetryDelaySeconds = double.IsNaN(RetryDelayBox.Value) ? 5 : (int)RetryDelayBox.Value;
        _settings.TimeoutSeconds = double.IsNaN(TimeoutBox.Value) ? 180 : (int)TimeoutBox.Value;
        _settings.LastOutputFolder = OutputFolderTextBox.Text.Trim();

        TranslatorSettingsService.Save(_settings);
    }

    private static string GetComboText(ComboBox combo, string fallback)
    {
        var text = (combo.SelectedItem?.ToString() ?? combo.Text ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace(text) ? fallback : text;
    }

    private void AddApiKeyButton_Click(object sender, RoutedEventArgs e)
    {
        AddApiKeyRow(string.Empty);
        UpdateKeyStatus();
    }

    private async void ImportEnvButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        picker.FileTypeFilter.Add(".env");
        picker.FileTypeFilter.Add("*");

        var file = await picker.PickSingleFileAsync();
        if (file == null) return;

        try
        {
            var (apiKeys, defaultModel, fallbackModel, intSettings) = TranslatorSettingsService.ParseEnvFile(file.Path);

            _suppressSave = true;
            try
            {
                var existing = GetNonEmptyApiKeys();
                var merged = existing.Concat(apiKeys).Distinct(StringComparer.Ordinal).ToList();

                _apiKeyBoxes.Clear();
                ApiKeysPanel.Children.Clear();

                if (merged.Count > 0)
                {
                    foreach (var key in merged)
                    {
                        AddApiKeyRow(key);
                    }
                }
                else
                {
                    AddApiKeyRow(string.Empty);
                }

                if (!string.IsNullOrWhiteSpace(defaultModel))
                    PopulateModelCombo(DefaultModelCombo, defaultModel);

                if (!string.IsNullOrWhiteSpace(fallbackModel))
                    PopulateModelCombo(FallbackModelCombo, fallbackModel);

                if (intSettings.TryGetValue("ENTRIES_PER_CHUNK", out int epc))
                    EntriesPerChunkBox.Value = epc;
                if (intSettings.TryGetValue("SENTENCES_PER_CHUNK", out int spc))
                    SentencesPerChunkBox.Value = spc;
                if (intSettings.TryGetValue("MAX_RETRIES", out int mr))
                    MaxRetriesBox.Value = mr;
                if (intSettings.TryGetValue("RETRY_DELAY_SECONDS", out int rds))
                    RetryDelayBox.Value = rds;
                if (intSettings.TryGetValue("TIMEOUT_SECONDS", out int ts))
                    TimeoutBox.Value = ts;
            }
            finally
            {
                _suppressSave = false;
            }

            UpdateKeyStatus();
            SaveSettings();
            UpdateTranslateButtonState();
            AppendLog($"Imported {apiKeys.Count} key(s) from {file.Name}");
        }
        catch (Exception ex)
        {
            AppendLog($"Failed to import .env file: {ex.Message}");
        }
    }

    private void ModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SaveSettings();
    }

    private void ModelCombo_LostFocus(object sender, RoutedEventArgs e)
    {
        SaveSettings();
    }

    private void AdvancedSetting_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        SaveSettings();
    }

    private void OutputFolderTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SaveSettings();
        UpdateTranslateButtonState();
    }

    private async void AddFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        picker.FileTypeFilter.Add(".srt");
        picker.FileTypeFilter.Add(".txt");

        var files = await picker.PickMultipleFilesAsync();
        if (files == null || files.Count == 0) return;

        AddFilesToQueue(files.Select(f => f.Path));
    }

    private async void SelectFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder == null) return;

        var files = Directory.EnumerateFiles(folder.Path)
            .Where(f => SupportedExts.Contains(Path.GetExtension(f)))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

        AddFilesToQueue(files);

        if (string.IsNullOrWhiteSpace(OutputFolderTextBox.Text))
        {
            OutputFolderTextBox.Text = Path.Combine(folder.Path, "output");
        }
    }

    private void AddFilesToQueue(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (!_queuedFiles.Contains(p, StringComparer.OrdinalIgnoreCase))
            {
                _queuedFiles.Add(p);
            }
        }

        if (string.IsNullOrWhiteSpace(OutputFolderTextBox.Text) && _queuedFiles.Count > 0)
        {
            var firstDir = Path.GetDirectoryName(_queuedFiles[0]) ?? string.Empty;
            OutputFolderTextBox.Text = Path.Combine(firstDir, "output");
        }

        UpdateQueueUI();
    }

    private void ClearQueueButton_Click(object sender, RoutedEventArgs e)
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
            UpdateTranslateButtonState();
        }
    }

    private void UpdateQueueUI()
    {
        QueueInfoBar.IsOpen = _queuedFiles.Count > 0;
        if (_queuedFiles.Count > 0)
        {
            int srtCount = _queuedFiles.Count(f => f.EndsWith(".srt", StringComparison.OrdinalIgnoreCase));
            int txtCount = _queuedFiles.Count - srtCount;
            QueueInfoBar.Message = $"{_queuedFiles.Count} file(s) queued ({srtCount} .srt, {txtCount} .txt)";
        }

        UpdateTranslateButtonState();
    }

    private void UpdateTranslateButtonState()
    {
        TranslateButton.IsEnabled =
            _queuedFiles.Count > 0 &&
            GetNonEmptyApiKeys().Count > 0 &&
            !string.IsNullOrWhiteSpace(OutputFolderTextBox.Text) &&
            _cts == null;
    }

    private async void TranslateButton_Click(object sender, RoutedEventArgs e)
    {
        var apiKeys = GetNonEmptyApiKeys();
        if (_queuedFiles.Count == 0 || apiKeys.Count == 0) return;

        string outputDir = OutputFolderTextBox.Text.Trim();
        Directory.CreateDirectory(outputDir);

        string defaultModel = GetComboText(DefaultModelCombo, "gemini-3.5-flash-lite");
        string fallbackModel = GetComboText(FallbackModelCombo, "gemini-3.1-flash-lite");
        int entriesPerChunk = double.IsNaN(EntriesPerChunkBox.Value) ? 80 : (int)EntriesPerChunkBox.Value;
        int sentencesPerChunk = double.IsNaN(SentencesPerChunkBox.Value) ? 100 : (int)SentencesPerChunkBox.Value;
        int maxRetries = double.IsNaN(MaxRetriesBox.Value) ? 4 : (int)MaxRetriesBox.Value;
        int retryDelaySec = double.IsNaN(RetryDelayBox.Value) ? 5 : (int)RetryDelayBox.Value;
        int timeoutSec = double.IsNaN(TimeoutBox.Value) ? 180 : (int)TimeoutBox.Value;

        SaveSettings();

        _cts = new CancellationTokenSource();
        UpdateTranslateButtonState();
        CancelButton.IsEnabled = true;

        CurrentFilePanel.Visibility = Visibility.Visible;
        BatchSummaryPanel.Visibility = Visibility.Visible;
        LogTextBox.Text = string.Empty;

        var logProgress = new Progress<string>(AppendLog);
        var chunkProgress = new Progress<double>(pct =>
        {
            FileProgressBar.Value = pct;
            CurrentFilePercent.Text = $"{pct:F0}%";
        });

        try
        {
            AppendLog($"Using model: {defaultModel} (fallback: {fallbackModel})");
            AppendLog($"Loaded {apiKeys.Count} API key(s) | {entriesPerChunk} SRT entries/chunk | {retryDelaySec}s retry delay | {timeoutSec}s timeout");

            var client = new GeminiTranslatorClient(
                apiKeys,
                defaultModel,
                fallbackModel,
                maxRetries,
                TimeSpan.FromSeconds(retryDelaySec),
                TimeSpan.FromSeconds(timeoutSec));

            var srtTranslator = new SrtTranslator(client, entriesPerChunk);
            var txtTranslator = new TxtTranslator(client, sentencesPerChunk);
            var srtReader = new SrtReader();

            int total = _queuedFiles.Count;
            int completed = 0;

            var batchSw = System.Diagnostics.Stopwatch.StartNew();

            foreach (var inputPath in _queuedFiles)
            {
                _cts.Token.ThrowIfCancellationRequested();

                string fileName = Path.GetFileName(inputPath);
                CurrentFileText.Text = fileName;
                CurrentFilePercent.Text = "0%";
                FileProgressBar.Value = 0;

                BatchSummaryText.Text = $"Translating file {completed + 1} of {total}...";
                BatchProgressBar.Value = (completed / (double)total) * 100.0;

                AppendLog($"Processing: {fileName}");

                var fileSw = System.Diagnostics.Stopwatch.StartNew();

                try
                {
                    string content = await File.ReadAllTextAsync(inputPath, Encoding.UTF8, _cts.Token);
                    string translatedContent;

                    if (fileName.EndsWith(".srt", StringComparison.OrdinalIgnoreCase))
                    {
                        var entries = srtReader.Parse(content);
                        var translatedEntries = await srtTranslator.TranslateAsync(entries, logProgress, chunkProgress, _cts.Token);
                        translatedContent = srtReader.Rebuild(translatedEntries);
                    }
                    else
                    {
                        translatedContent = await txtTranslator.TranslateAsync(content, logProgress, chunkProgress, _cts.Token);
                    }

                    string outputPath = Path.Combine(outputDir, fileName);
                    await File.WriteAllTextAsync(outputPath, translatedContent, new UTF8Encoding(false), _cts.Token);
                    
                    fileSw.Stop();
                    AppendLog($"✓ Translated in {fileSw.Elapsed.TotalSeconds:F1}s: {fileName} -> {outputPath}");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    fileSw.Stop();
                    AppendLog($"✗ Error processing {fileName}: {ex.Message}");
                }

                completed++;
                BatchProgressBar.Value = (completed / (double)total) * 100.0;

                double avgSecPerFile = batchSw.Elapsed.TotalSeconds / completed;
                var remaining = TimeSpan.FromSeconds(avgSecPerFile * (total - completed));
                string etaText = remaining.TotalMinutes >= 1
                    ? $"~{(int)remaining.TotalMinutes}m {remaining.Seconds:D2}s left"
                    : $"~{remaining.Seconds}s left";

                BatchSummaryText.Text = completed < total
                    ? $"Completed {completed}/{total} ({etaText})"
                    : $"Completed {total} file(s) in {batchSw.Elapsed.TotalSeconds:F1}s";
            }

            batchSw.Stop();
            BatchSummaryText.Text = $"Completed {completed} of {total} file(s) in {batchSw.Elapsed.TotalSeconds:F1}s";
            AppendLog("Translation complete!");
        }
        catch (OperationCanceledException)
        {
            BatchSummaryText.Text = "Translation cancelled";
            AppendLog("Translation cancelled by user.");
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            CancelButton.IsEnabled = false;
            UpdateTranslateButtonState();
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        CancelButton.IsEnabled = false;
    }

    private void AppendLog(string message)
    {
        if (string.IsNullOrEmpty(LogTextBox.Text))
        {
            LogTextBox.Text = message;
        }
        else
        {
            LogTextBox.Text += Environment.NewLine + message;
        }

        LogTextBox.SelectionStart = LogTextBox.Text.Length;
        LogTextBox.SelectionLength = 0;
    }
}
