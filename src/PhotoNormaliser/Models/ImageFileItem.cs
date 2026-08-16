using System.IO;
using System.Windows.Media;
using PhotoNormaliser.Common;

namespace PhotoNormaliser.Models;

public sealed class ImageFileItem : ObservableObject
{
    private static readonly SolidColorBrush PendingBrush = Freeze(0x8A, 0x8A, 0x8A);
    private static readonly SolidColorBrush ProcessingBrush = Freeze(0x3D, 0x8B, 0xF2);
    private static readonly SolidColorBrush DoneBrush = Freeze(0x2E, 0xA0, 0x4B);
    private static readonly SolidColorBrush WarningBrush = Freeze(0xD9, 0x8B, 0x1F);
    private static readonly SolidColorBrush ErrorBrush = Freeze(0xD9, 0x33, 0x33);

    public ImageFileItem(string fullPath)
    {
        FullPath = fullPath;
        FileName = Path.GetFileName(fullPath);
        Extension = Path.GetExtension(fullPath).TrimStart('.').ToUpperInvariant();
        try
        {
            OriginalSizeBytes = new FileInfo(fullPath).Length;
        }
        catch
        {
            OriginalSizeBytes = 0;
        }
    }

    public string FullPath { get; }
    public string FileName { get; }
    public string Extension { get; }
    public long OriginalSizeBytes { get; }
    public string OriginalSizeDisplay => FormatUtils.FormatBytes(OriginalSizeBytes);

    private long _outputSizeBytes;
    public long OutputSizeBytes
    {
        get => _outputSizeBytes;
        set
        {
            if (SetProperty(ref _outputSizeBytes, value))
            {
                OnPropertyChanged(nameof(OutputSizeDisplay));
            }
        }
    }

    public string OutputSizeDisplay => OutputSizeBytes > 0 ? FormatUtils.FormatBytes(OutputSizeBytes) : "–";

    private ProcessStatus _status = ProcessStatus.Pending;
    public ProcessStatus Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusBrush));
            }
        }
    }

    public string StatusText => Status switch
    {
        ProcessStatus.Pending => "Pending",
        ProcessStatus.Processing => "Processing…",
        ProcessStatus.Done => "Done",
        ProcessStatus.Warning => "Done",
        ProcessStatus.Skipped => "Skipped",
        ProcessStatus.Error => "Error",
        _ => string.Empty
    };

    public Brush StatusBrush => Status switch
    {
        ProcessStatus.Pending => PendingBrush,
        ProcessStatus.Processing => ProcessingBrush,
        ProcessStatus.Done => DoneBrush,
        ProcessStatus.Warning => WarningBrush,
        ProcessStatus.Skipped => PendingBrush,
        ProcessStatus.Error => ErrorBrush,
        _ => PendingBrush
    };

    private string _message = string.Empty;
    public string Message
    {
        get => _message;
        set => SetProperty(ref _message, value);
    }

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
