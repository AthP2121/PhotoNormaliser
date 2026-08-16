using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using PhotoNormaliser.Common;
using PhotoNormaliser.Models;
using PhotoNormaliser.Services;

namespace PhotoNormaliser.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    public const double MinTargetMb = 0.05;
    public const double MaxTargetMb = 20.0;

    private readonly object _pathLock = new();
    private HashSet<string> _reservedPaths = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;

    public MainViewModel()
    {
        AddFilesCommand = new RelayCommand(AddFiles, () => !IsProcessing);
        AddFolderCommand = new RelayCommand(AddFolder, () => !IsProcessing);
        RemoveItemCommand = new RelayCommand(param =>
        {
            if (param is ImageFileItem item)
            {
                Files.Remove(item);
            }
        }, _ => !IsProcessing);
        ClearAllCommand = new RelayCommand(() => Files.Clear(), () => !IsProcessing && Files.Count > 0);
        StartCommand = new AsyncRelayCommand(StartAsync, () => !IsProcessing && Files.Count > 0);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsProcessing);
        OpenOutputFolderCommand = new RelayCommand(OpenOutputFolder, () => CanOpenOutputFolder);

        Files.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasFiles));
    }

    public ObservableCollection<ImageFileItem> Files { get; } = new();

    public bool HasFiles => Files.Count > 0;

    public ICommand AddFilesCommand { get; }
    public ICommand AddFolderCommand { get; }
    public ICommand RemoveItemCommand { get; }
    public ICommand ClearAllCommand { get; }
    public ICommand StartCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand OpenOutputFolderCommand { get; }

    private OutputFormat _selectedFormat = OutputFormat.Jpeg;
    public OutputFormat SelectedFormat
    {
        get => _selectedFormat;
        set => SetProperty(ref _selectedFormat, value);
    }

    public bool IsJpegSelected
    {
        get => SelectedFormat == OutputFormat.Jpeg;
        set
        {
            if (value)
            {
                SelectedFormat = OutputFormat.Jpeg;
            }
        }
    }

    public bool IsPngSelected
    {
        get => SelectedFormat == OutputFormat.Png;
        set
        {
            if (value)
            {
                SelectedFormat = OutputFormat.Png;
            }
        }
    }

    private double _targetSizeMb = 2.0;
    public double TargetSizeMb
    {
        get => _targetSizeMb;
        set
        {
            double clamped = Math.Clamp(value, MinTargetMb, MaxTargetMb);
            if (SetProperty(ref _targetSizeMb, clamped))
            {
                OnPropertyChanged(nameof(TargetSizeBytes));
                _targetSizeText = FormatMbForUnit(_targetSizeMb, _targetSizeUnit);
                OnPropertyChanged(nameof(TargetSizeText));
            }
        }
    }

    public long TargetSizeBytes => (long)(TargetSizeMb * 1024 * 1024);

    private string _targetSizeText = "2";
    public string TargetSizeText
    {
        get => _targetSizeText;
        set
        {
            if (_targetSizeText == value)
            {
                return;
            }

            _targetSizeText = value;
            OnPropertyChanged();

            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && parsed > 0)
            {
                double mb = _targetSizeUnit == "KB" ? parsed / 1024.0 : parsed;
                TargetSizeMb = mb;
            }
            else
            {
                _targetSizeText = FormatMbForUnit(_targetSizeMb, _targetSizeUnit);
                OnPropertyChanged(nameof(TargetSizeText));
            }
        }
    }

    private string _targetSizeUnit = "MB";
    public string[] AvailableUnits { get; } = { "KB", "MB" };

    public string TargetSizeUnit
    {
        get => _targetSizeUnit;
        set
        {
            if (SetProperty(ref _targetSizeUnit, value))
            {
                _targetSizeText = FormatMbForUnit(_targetSizeMb, _targetSizeUnit);
                OnPropertyChanged(nameof(TargetSizeText));
            }
        }
    }

    private static string FormatMbForUnit(double mb, string unit)
    {
        double val = unit == "KB" ? mb * 1024.0 : mb;
        return unit == "KB"
            ? Math.Round(val).ToString(CultureInfo.InvariantCulture)
            : val.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private string _outputFolderName = "Normalised";
    public string OutputFolderName
    {
        get => _outputFolderName;
        set => SetProperty(ref _outputFolderName, string.IsNullOrWhiteSpace(value) ? "Normalised" : value.Trim());
    }

    private bool _includeSubfolders;
    public bool IncludeSubfolders
    {
        get => _includeSubfolders;
        set => SetProperty(ref _includeSubfolders, value);
    }

    private bool _isProcessing;
    public bool IsProcessing
    {
        get => _isProcessing;
        set
        {
            if (SetProperty(ref _isProcessing, value))
            {
                OnPropertyChanged(nameof(CanEditList));
            }
        }
    }

    public bool CanEditList => !IsProcessing;

    private int _processedCount;
    public int ProcessedCount
    {
        get => _processedCount;
        set
        {
            if (SetProperty(ref _processedCount, value))
            {
                OnPropertyChanged(nameof(ProgressPercent));
                OnPropertyChanged(nameof(ProgressLabel));
            }
        }
    }

    private int _totalCount;
    public int TotalCount
    {
        get => _totalCount;
        set
        {
            if (SetProperty(ref _totalCount, value))
            {
                OnPropertyChanged(nameof(ProgressPercent));
                OnPropertyChanged(nameof(ProgressLabel));
            }
        }
    }

    public double ProgressPercent => TotalCount > 0 ? ProcessedCount * 100.0 / TotalCount : 0;

    public string ProgressLabel => TotalCount > 0 ? $"{ProcessedCount} / {TotalCount}" : string.Empty;

    private string _statusMessage = "Add some photos or a folder to get started.";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    private string? _lastOutputFolder;
    public string? LastOutputFolder
    {
        get => _lastOutputFolder;
        set
        {
            if (SetProperty(ref _lastOutputFolder, value))
            {
                OnPropertyChanged(nameof(CanOpenOutputFolder));
            }
        }
    }

    public bool CanOpenOutputFolder => !string.IsNullOrEmpty(LastOutputFolder) && Directory.Exists(LastOutputFolder);

    private void AddFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = "Select photos",
            Filter = "Image files|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.heif|All files|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            AddPaths(dialog.FileNames);
        }
    }

    private void AddFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Select a folder of photos" };

        if (dialog.ShowDialog() == true)
        {
            AddMixedPaths(new[] { dialog.FolderName });
        }
    }

    public void AddMixedPaths(IEnumerable<string> rawPaths)
    {
        var collected = new List<string>();
        foreach (string p in rawPaths)
        {
            if (Directory.Exists(p))
            {
                var option = IncludeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                collected.AddRange(Directory.EnumerateFiles(p, "*", option)
                    .Where(ImageProcessingService.IsSupported)
                    .Where(f => !ContainsOutputFolderSegment(f)));
            }
            else if (File.Exists(p) && ImageProcessingService.IsSupported(p))
            {
                collected.Add(p);
            }
        }

        AddPaths(collected);
    }

    private bool ContainsOutputFolderSegment(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir))
        {
            return false;
        }

        return dir.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment.Equals(OutputFolderName, StringComparison.OrdinalIgnoreCase));
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        var existing = new HashSet<string>(Files.Select(f => f.FullPath), StringComparer.OrdinalIgnoreCase);
        int added = 0, skipped = 0;

        foreach (string path in paths)
        {
            if (existing.Contains(path))
            {
                continue;
            }

            if (!ImageProcessingService.IsSupported(path))
            {
                skipped++;
                continue;
            }

            Files.Add(new ImageFileItem(path));
            existing.Add(path);
            added++;
        }

        StatusMessage = $"{Files.Count} photo(s) queued." +
                         (skipped > 0 ? $" ({skipped} unsupported file(s) skipped.)" : string.Empty);
    }

    private async Task StartAsync()
    {
        if (Files.Count == 0)
        {
            StatusMessage = "Add some photos first.";
            return;
        }

        IsProcessing = true;
        ProcessedCount = 0;
        TotalCount = Files.Count;
        StatusMessage = "Processing…";

        lock (_pathLock)
        {
            _reservedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        _cts = new CancellationTokenSource();
        CancellationToken ct = _cts.Token;

        string extension = SelectedFormat == OutputFormat.Jpeg ? ".jpg" : ".png";
        long targetBytes = TargetSizeBytes;
        var dispatcher = Application.Current.Dispatcher;

        long totalOriginal = 0, totalOutput = 0;
        int successCount = 0, errorCount = 0, cancelledCount = 0;
        string? lastOutputDir = null;

        var semaphore = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount - 1));
        var tasks = new List<Task>();

        foreach (ImageFileItem item in Files)
        {
            await semaphore.WaitAsync(ct).ConfigureAwait(false);

            tasks.Add(Task.Run(async () =>
            {
                try
                {
                    dispatcher.Invoke(() => item.Status = ProcessStatus.Processing);

                    string sourceDir = Path.GetDirectoryName(item.FullPath)!;
                    string outputDir = Path.Combine(sourceDir, OutputFolderName);
                    string baseName = Path.GetFileNameWithoutExtension(item.FullPath);
                    string destPath = ReserveUniquePath(Path.Combine(outputDir, baseName + extension));

                    ProcessOutcome outcome = await ImageProcessingService
                        .ProcessAsync(item.FullPath, destPath, SelectedFormat, targetBytes, allowDownscale: true, ct)
                        .ConfigureAwait(false);

                    dispatcher.Invoke(() =>
                    {
                        item.OutputSizeBytes = outcome.OutputSizeBytes;
                        item.Message = outcome.Note ?? string.Empty;
                        item.Status = outcome.Note is null ? ProcessStatus.Done : ProcessStatus.Warning;
                    });

                    Interlocked.Add(ref totalOriginal, item.OriginalSizeBytes);
                    Interlocked.Add(ref totalOutput, outcome.OutputSizeBytes);
                    Interlocked.Increment(ref successCount);
                    lastOutputDir = outputDir;
                }
                catch (OperationCanceledException)
                {
                    dispatcher.Invoke(() =>
                    {
                        item.Status = ProcessStatus.Skipped;
                        item.Message = "Cancelled";
                    });
                    Interlocked.Increment(ref cancelledCount);
                }
                catch (Exception ex)
                {
                    dispatcher.Invoke(() =>
                    {
                        item.Status = ProcessStatus.Error;
                        item.Message = ex.Message;
                    });
                    Interlocked.Increment(ref errorCount);
                }
                finally
                {
                    semaphore.Release();
                    dispatcher.Invoke(() => ProcessedCount++);
                }
            }, CancellationToken.None));
        }

        await Task.WhenAll(tasks).ConfigureAwait(true);

        IsProcessing = false;
        LastOutputFolder = lastOutputDir;

        StatusMessage = cancelledCount > 0 && successCount == 0
            ? "Cancelled."
            : $"Done — {successCount} converted" +
              (errorCount > 0 ? $", {errorCount} failed" : string.Empty) +
              (cancelledCount > 0 ? $", {cancelledCount} cancelled" : string.Empty) +
              $". {FormatUtils.FormatBytes(totalOriginal)} → {FormatUtils.FormatBytes(totalOutput)}.";
    }

    private string ReserveUniquePath(string desiredPath)
    {
        lock (_pathLock)
        {
            string dir = Path.GetDirectoryName(desiredPath)!;
            string name = Path.GetFileNameWithoutExtension(desiredPath);
            string ext = Path.GetExtension(desiredPath);

            string candidate = desiredPath;
            int i = 1;
            while (_reservedPaths.Contains(candidate) || File.Exists(candidate))
            {
                candidate = Path.Combine(dir, $"{name} ({i}){ext}");
                i++;
            }

            _reservedPaths.Add(candidate);
            return candidate;
        }
    }

    private void OpenOutputFolder()
    {
        if (LastOutputFolder != null && Directory.Exists(LastOutputFolder))
        {
            Process.Start(new ProcessStartInfo { FileName = LastOutputFolder, UseShellExecute = true });
        }
    }
}
