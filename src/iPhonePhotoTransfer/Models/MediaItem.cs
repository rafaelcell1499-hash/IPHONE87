using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using iPhonePhotoTransfer.Services;

namespace iPhonePhotoTransfer.Models;

public enum MediaSourceKind
{
    /// <summary>File physically present on the iPhone (DCIM, via USB).</summary>
    Device,
    /// <summary>File inside the "iCloud Photos" folder created by iCloud for Windows.</summary>
    ICloudFolder,
    /// <summary>Known from the photo index but not stored on the iPhone (iCloud only).</summary>
    CloudOnly
}

public partial class MediaItem : ObservableObject
{
    public string Name { get; init; } = "";
    public string FullPath { get; init; } = "";
    /// <summary>"100APPLE/IMG_0001.HEIC" - used to match the photo index.</summary>
    public string Key { get; init; } = "";
    public MediaSourceKind Source { get; init; }
    public long Size { get; init; }
    public DateTime? Date { get; init; }
    public bool IsVideo { get; init; }

    public bool IsHidden { get; set; }
    public bool IsDeleted { get; set; }
    public bool IsICloudOnly { get; set; }
    public List<string> Albums { get; } = new();

    public string Extension => Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
    public string SizeText => Size > 0 ? Fmt.Bytes(Size) : "-";
    public string DateText => Date?.ToString("g") ?? "-";

    [ObservableProperty] private bool isSelected;

    private ImageSource? _thumbnail;
    private bool _thumbRequested;

    /// <summary>Lazy: the first read (when the tile becomes visible) schedules the thumbnail load.</summary>
    public ImageSource? Thumbnail
    {
        get
        {
            if (!_thumbRequested)
            {
                _thumbRequested = true;
                _ = ThumbnailService.LoadAsync(this);
            }
            return _thumbnail;
        }
        set { _thumbnail = value; OnPropertyChanged(); }
    }
}
