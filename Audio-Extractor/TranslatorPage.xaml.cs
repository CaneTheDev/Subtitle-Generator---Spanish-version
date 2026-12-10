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

            PopulateModelCombo(Model1Combo, _settings.Model1);
            PopulateModelCombo(Model2Combo, _settings.Model2);
            PopulateModelCombo(Model3Combo, _settings.Model3);
            PopulateModelCombo(Model4Combo, _settings.Model4);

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
        _settings.Model1 = GetComboText(Model1Combo, "gemini-3.5-flash-lite");
        _settings.Model2 = GetComboText(Model2Combo, "gemini-3.6-flash");
        _settings.Model3 = GetComboText(Model3Combo, "gemini-3.5-flash");
        _settings.Model4 = GetComboText(Model4Combo, "");
        _settings.EntriesPerChunk = double.IsNaN(EntriesPerChunkBox.Value) ? 80 : (int)EntriesPerChunkBox.Value;
        _settings.SentencesPerChunk = double.IsNaN(SentencesPerChunkBox.Value) ? 100 : (int)SentencesPerChunkBox.Value;
        _settings.MaxRetries = double.IsNaN(MaxRetriesBox.Value) ? 4 : (int)MaxRetriesBox.Value;
        _settings.RetryDelaySeconds = double.IsNaN(RetryDelayBox.Value) ? 3 : (int)RetryDelayBox.Value;
        _settings.TimeoutSeconds = double.IsNaN(TimeoutBox.Value) ? 60 : (int)TimeoutBox.Value;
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
                    PopulateModelCombo(Model1Combo, defaultModel);

                if (!string.IsNullOrWhiteSpace(fallbackModel))
                    PopulateModelCombo(Model2Combo, fallbackModel);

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

        // Build comma-separated model chain from user's four selections
        var modelChain = new List<string>();
        foreach (var combo in new[] { Model1Combo, Model2Combo, Model3Combo, Model4Combo })
        {
            var model = GetComboText(combo, string.Empty);
            if (!string.IsNullOrWhiteSpace(model) && !modelChain.Contains(model, StringComparer.OrdinalIgnoreCase))
            {
                modelChain.Add(model);
            }
        }

        if (modelChain.Count == 0)
        {
            AppendLog("Error: At least one model must be specified.");
            return;
        }

        string primaryModels = string.Join(",", modelChain.Take(2)); // First two as primary chain
        string fallbackModels = modelChain.Count > 2 ? string.Join(",", modelChain.Skip(2)) : string.Empty; // Remaining as fallback

        int entriesPerChunk = double.IsNaN(EntriesPerChunkBox.Value) ? 80 : (int)EntriesPerChunkBox.Value;
        int sentencesPerChunk = double.IsNaN(SentencesPerChunkBox.Value) ? 100 : (int)SentencesPerChunkBox.Value;
        int maxRetries = double.IsNaN(MaxRetriesBox.Value) ? 4 : (int)MaxRetriesBox.Value;
        int retryDelaySec = double.IsNaN(RetryDelayBox.Value) ? 3 : (int)RetryDelayBox.Value;
        int timeoutSec = double.IsNaN(TimeoutBox.Value) ? 60 : (int)TimeoutBox.Value;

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

        int total = _queuedFiles.Count;
        int successful = 0;
        int failed = 0;

        try
        {
            AppendLog($"Using models: {string.Join(" → ", modelChain)}");
            AppendLog($"Loaded {apiKeys.Count} API key(s) | {entriesPerChunk} SRT entries/chunk | {retryDelaySec}s retry delay | {timeoutSec}s timeout");

            var client = new GeminiTranslatorClient(
                apiKeys,
                primaryModels, // First two models
                fallbackModels, // Remaining models
                maxRetries,
                TimeSpan.FromSeconds(retryDelaySec),
                TimeSpan.FromSeconds(timeoutSec));

            var srtTranslator = new SrtTranslator(client, entriesPerChunk);
            var txtTranslator = new TxtTranslator(client, sentencesPerChunk);
            var srtReader = new SrtReader();

            int completed = 0;

            var batchSw = System.Diagnostics.Stopwatch.StartNew();

            AppendLog($"");
            AppendLog($"=== Starting Batch Translation ===");
            AppendLog($"Total files in queue: {total}");
            AppendLog($"Output directory: {outputDir}");
            AppendLog($"");

            foreach (var inputPath in _queuedFiles)
            {
                _cts.Token.ThrowIfCancellationRequested();

                string fileName = Path.GetFileName(inputPath);
                CurrentFileText.Text = fileName;
                CurrentFilePercent.Text = "0%";
                FileProgressBar.Value = 0;

                BatchSummaryText.Text = $"Translating file {completed + 1} of {total}...";
                BatchProgressBar.Value = (completed / (double)total) * 100.0;

                AppendLog($"");
                AppendLog($"=== File {completed + 1}/{total}: {fileName} ===");
                AppendLog($"  Input: {inputPath}");

                var fileSw = System.Diagnostics.Stopwatch.StartNew();

                try
                {
                    string content = await File.ReadAllTextAsync(inputPath, Encoding.UTF8, _cts.Token);
                    string translatedContent;

                    if (fileName.EndsWith(".srt", StringComparison.OrdinalIgnoreCase))
                    {
                        var entries = srtReader.Parse(content);
                        AppendLog($"  Loaded {entries.Count} subtitle entries");
                        AppendLog($"  Starting translation...");
                        
                        var translatedEntries = await srtTranslator.TranslateAsync(entries, logProgress, chunkProgress, _cts.Token);
                        
                        AppendLog($"  Translation complete! Rebuilding SRT format...");
                        translatedContent = srtReader.Rebuild(translatedEntries);
                        AppendLog($"  SRT rebuilt: {translatedContent.Length:N0} characters");
                    }
                    else
                    {
                        AppendLog($"  Starting TXT translation...");
                        translatedContent = await txtTranslator.TranslateAsync(content, logProgress, chunkProgress, _cts.Token);
                        AppendLog($"  Translation complete: {translatedContent.Length:N0} characters");
                    }

                    // Write output immediately after translation completes
                    string outputPath = Path.Combine(outputDir, fileName);
                    AppendLog($"  Writing to: {outputPath}");
                    
                    // Ensure output directory exists
                    Directory.CreateDirectory(outputDir);
                    
                    await File.WriteAllTextAsync(outputPath, translatedContent, new UTF8Encoding(false), _cts.Token);
                    
                    // Verify file was written
                    if (File.Exists(outputPath))
                    {
                        var fileInfo = new FileInfo(outputPath);
                        AppendLog($"  File written successfully: {fileInfo.Length:N0} bytes");
                    }
                    else
                    {
                        throw new IOException($"File write appeared to succeed but file not found: {outputPath}");
                    }
                    
                    fileSw.Stop();
                    successful++;
                    
                    // Reset progress to 100% on success
                    FileProgressBar.Value = 100;
                    CurrentFilePercent.Text = "100%";
                    
                    AppendLog($"✓ SUCCESS: Completed in {fileSw.Elapsed.TotalSeconds:F1}s");
                    AppendLog($"  Output saved to: {outputPath}");
                }
                catch (OperationCanceledException)
                {
                    fileSw.Stop();
                    AppendLog($"⚠ CANCELLED: Translation cancelled on {fileName}");
                    throw;
                }
                catch (Exception ex)
                {
                    fileSw.Stop();
                    failed++;
                    
                    // Reset progress to show failure
                    FileProgressBar.Value = 0;
                    CurrentFilePercent.Text = "FAILED";
                    
                    AppendLog($"✗ FAILED: {fileName} after {fileSw.Elapsed.TotalSeconds:F1}s");
                    AppendLog($"  Error type: {ex.GetType().Name}");
                    AppendLog($"  Error message: {ex.Message}");
                    if (ex.InnerException != null)
                    {
                        AppendLog($"  Inner exception: {ex.InnerException.Message}");
                    }
                }

                completed++;
                BatchProgressBar.Value = (completed / (double)total) * 100.0;

                double avgSecPerFile = batchSw.Elapsed.TotalSeconds / completed;
                var remaining = TimeSpan.FromSeconds(avgSecPerFile * (total - completed));
                string etaText = remaining.TotalMinutes >= 1
                    ? $"~{(int)remaining.TotalMinutes}m {remaining.Seconds:D2}s left"
                    : $"~{remaining.Seconds}s left";

                BatchSummaryText.Text = completed < total
                    ? $"Completed {completed}/{total} ({successful} ok, {failed} failed) — {etaText}"
                    : $"Completed {total} file(s) in {batchSw.Elapsed.TotalSeconds:F1}s";
            }

            batchSw.Stop();
            
            AppendLog($"");
            AppendLog($"=== Batch Complete ===");
            
            if (failed > 0)
            {
                BatchSummaryText.Text = $"Completed with errors: {successful}/{total} succeeded, {failed} failed — {batchSw.Elapsed.TotalSeconds:F1}s total";
                AppendLog($"❌ Translation finished with errors:");
                AppendLog($"   ✓ Succeeded: {successful}");
                AppendLog($"   ✗ Failed: {failed}");
                AppendLog($"   Total time: {batchSw.Elapsed.TotalSeconds:F1}s");
            }
            else
            {
                BatchSummaryText.Text = $"All files completed successfully: {successful}/{total} — {batchSw.Elapsed.TotalSeconds:F1}s total";
                AppendLog($"✅ Translation complete! All {successful} files succeeded.");
                AppendLog($"   Total time: {batchSw.Elapsed.TotalSeconds:F1}s");
                AppendLog($"   Output folder: {outputDir}");
            }
        }
        catch (OperationCanceledException)
        {
            int processed = successful + failed;
            BatchSummaryText.Text = $"Cancelled: {successful} succeeded, {failed} failed of {processed} attempted";
            AppendLog($"⚠ Translation cancelled by user. Processed {processed} of {total} files.");
        }
        catch (Exception ex)
        {
            BatchSummaryText.Text = $"Fatal error: {ex.Message}";
            AppendLog($"❌ Fatal error: {ex.Message}");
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
