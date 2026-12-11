using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using iPhonePhotoTransfer.Models;
using iPhonePhotoTransfer.Services;

namespace iPhonePhotoTransfer.ViewModels;

public partial class NavEntry : ObservableObject
{
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    public string Glyph { get; init; } = "";
    [ObservableProperty] private string count = "";
}

public sealed class AlbumCard
{
    public string Name { get; init; } = "";
    public List<MediaItem> Items { get; } = new();
    public MediaItem? Cover => Items.FirstOrDefault(i => !i.IsVideo) ?? Items.FirstOrDefault();
    public string CountText => $"{Items.Count:N0} items";
}

public sealed record StorageRow(string Label, string SizeText, string PercentText, string Color);

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IPhoneService _device = new();
    private readonly TransferService _transfer;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly ImportHistory _history = ImportHistory.Load();

    private List<MediaItem> _deviceItems = new();
    private List<MediaItem> _cloudOnly = new();
    private List<MediaItem> _icloudItems = new();
    private string? _icloudRoot;
    private LibraryIndex? _index;
    private CancellationTokenSource? _xferCts, _toastCts;
    private string _previousSection = "home";
    private bool _bulk, _syncing, _navSync, _polling, _scanned;

    public MainViewModel()
    {
        _transfer = new TransferService(_device);
        ThumbnailService.Device = _device;
        NavItems = new ObservableCollection<NavEntry>
        {
            new() { Key = "home",    Title = "Device",           Glyph = "\uE80F" },
            new() { Key = "all",     Title = "All Photos",       Glyph = "\uE91B" },
            new() { Key = "videos",  Title = "Videos",           Glyph = "\uE714" },
            new() { Key = "albums",  Title = "Albums",           Glyph = "\uE8F1" },
            new() { Key = "hidden",  Title = "Hidden",           Glyph = "\uE7B3" },
            new() { Key = "deleted", Title = "Recently Deleted", Glyph = "\uE74D" },
            new() { Key = "icloud",  Title = "iCloud Photos",    Glyph = "\uE753" },
            new() { Key = "storage", Title = "Storage",          Glyph = "\uEDA2" },
        };
        _navSync = true; SelectedNav = NavItems[0]; _navSync = false;
        UpdatePcDisk();
    }

    // ------------------------------------------------------------------ observable state
    public ObservableCollection<NavEntry> NavItems { get; }
    public string[] TypeFilters { get; } = { "All", "Photos", "Videos", "iCloud-only" };
    public string[] SortOptions { get; } = { "Date", "Name", "Size" };
    public IPhoneService Device => _device;
    public AppSettings Settings => AppSettings.Current;
    public string AppVersion => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    [ObservableProperty] private NavEntry? selectedNav;
    [ObservableProperty] private DeviceState state = DeviceState.NotConnected;
    [ObservableProperty] private string section = "home";
    [ObservableProperty] private string currentView = "connect";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string busyText = "";

    [ObservableProperty] private string deviceTitle = "No device";
    [ObservableProperty] private string deviceSub = "Connect your iPhone";
    [ObservableProperty] private string deviceStorageText = "";
    [ObservableProperty] private double deviceUsedRatio;
    [ObservableProperty] private string pcDiskText = "";
    [ObservableProperty] private double pcUsedRatio;
    [ObservableProperty] private string homeSummary = "";

    [ObservableProperty] private IReadOnlyList<MediaItem> visibleItems = Array.Empty<MediaItem>();
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string typeFilter = "All";
    [ObservableProperty] private string sortBy = "Date";
    [ObservableProperty] private bool sortDescending = true;
    [ObservableProperty] private double thumbSize = 150;
    [ObservableProperty] private int selectedCount;
    [ObservableProperty] private string selectedSizeText = "";
    [ObservableProperty] private bool allSelected;

    [ObservableProperty] private List<AlbumCard> albums = new();
    [ObservableProperty] private AlbumCard? selectedAlbum;

    [ObservableProperty] private string statusLeft = "";
    [ObservableProperty] private string statusMid = "";
    [ObservableProperty] private string statusRight = "";

    [ObservableProperty] private bool isTransferring;
    [ObservableProperty] private bool isPaused;
    [ObservableProperty] private string transferTitle = "";
    [ObservableProperty] private string overallText = "";
    [ObservableProperty] private string transferDestination = "";
    [ObservableProperty] private List<TransferEntry> transferEntries = new();

    [ObservableProperty] private bool toastVisible;
    [ObservableProperty] private string toastTitle = "";
    [ObservableProperty] private string toastBody = "";
    [ObservableProperty] private bool toastIsError;
    [ObservableProperty] private string? toastFolder;

    [ObservableProperty] private List<StorageRow> storageRows = new();
    [ObservableProperty] private string storageTotalText = "";

    [ObservableProperty] private AppSettings editSettings = AppSettings.Current.Clone();
    [ObservableProperty] private int settingsTab;
    [ObservableProperty] private List<BackupInfo> backups = new();
    [ObservableProperty] private string indexMessage = "No photo index loaded.";
    [ObservableProperty] private string driverStatus = "";
    [ObservableProperty] private string cacheSizeText = "";

    public Size TileSize => new(ThumbSize + 8, ThumbSize + 8);

    partial void OnSelectedNavChanged(NavEntry? value) { if (!_navSync && value != null) Navigate(value.Key); }
    partial void OnSearchTextChanged(string value) => Apply();
    partial void OnTypeFilterChanged(string value) => Apply();
    partial void OnSortByChanged(string value) => Apply();
    partial void OnSortDescendingChanged(bool value) => Apply();
    partial void OnThumbSizeChanged(double value) => OnPropertyChanged(nameof(TileSize));

    partial void OnAllSelectedChanged(bool value)
    {
        if (_syncing) return;
        _bulk = true;
        foreach (var i in VisibleItems) i.IsSelected = value;
        _bulk = false;
        UpdateSelection();
    }

    // ------------------------------------------------------------------ lifecycle
    public async Task StartAsync()
    {
        AppPaths.CleanTemp();
        _timer.Tick += async (_, _) => await PollAsync();
        _timer.Start();
        await LoadICloudFolderAsync();
        await PollAsync();
        UpdateView();
        UpdateStatus();
    }

    public void Dispose()
    {
        _timer.Stop();
        _xferCts?.Cancel();
        _device.Dispose();
    }

    private async Task PollAsync()
    {
        if (_polling || IsBusy || IsTransferring) return;
        _polling = true;
        try
        {
            var before = State;
            var now = await _device.RefreshAsync();
            if (now == before && (now != DeviceState.Ready || _scanned)) return;

            State = now;
            if (now == DeviceState.Ready)
            {
                if (!_scanned) await LoadLibraryAsync();
            }
            else
            {
                _scanned = false;
                ClearDeviceData();
            }
            UpdateDeviceCard();
            UpdateView();
        }
        catch (Exception ex) { Log.Error("Poll", ex); }
        finally { _polling = false; }
    }

    private void ClearDeviceData()
    {
        _deviceItems = new(); _cloudOnly = new(); _index = null;
        Albums = new();
        SelectedAlbum = null;
        if (Section is "all" or "videos" or "albums" or "album" or "hidden" or "deleted") Section = "home";
        RebuildCounts();
        Apply();
        DeviceTitle = "No device";
        DeviceSub = "Connect your iPhone";
        DeviceStorageText = "";
        DeviceUsedRatio = 0;
    }

    private async Task LoadLibraryAsync()
    {
        IsBusy = true;
        BusyText = "Reading photos from iPhone...";
        try
        {
            var items = await _device.ScanAsync(new Progress<int>(n => BusyText = $"Reading photos... {n:N0}"));
            foreach (var i in items) Hook(i);
            _deviceItems = items;
            _scanned = true;

            await TryLoadIndexAsync();
            ApplyIndex();
            RebuildCounts();
            UpdateDeviceCard();
            UpdateStorage();
            Apply();
            UpdateStatus();

            if (Settings.AutoImport)
            {
                IsBusy = false;
                await ImportNewAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Loading library", ex);
            State = DeviceState.Error;
        }
        finally { IsBusy = false; UpdateView(); }
    }

    private async Task LoadICloudFolderAsync()
    {
        _icloudRoot = ICloudFolderService.FindRoot();
        if (_icloudRoot == null) return;
        var root = _icloudRoot;
        _icloudItems = await Task.Run(() => ICloudFolderService.Scan(root));
        foreach (var i in _icloudItems) Hook(i);
        RebuildCounts();
    }

    private async Task TryLoadIndexAsync()
    {
        var path = Settings.IndexBackupPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) { _index = null; return; }
        try
        {
            _index = await Task.Run(() => BackupLibraryReader.Read(path));
            IndexMessage = $"Photo index loaded: {_index.Records.Count:N0} items, {_index.AlbumCount} albums.";
        }
        catch (Exception ex)
        {
            _index = null;
            IndexMessage = "Could not read the photo index: " + ex.Message;
            Log.Error("Reading index", ex);
        }
    }

    private void ApplyIndex()
    {
        foreach (var i in _deviceItems) { i.IsHidden = false; i.IsDeleted = false; i.IsICloudOnly = false; i.Albums.Clear(); }
        _cloudOnly = new();
        Albums = new();
        if (_index == null) return;

        var map = new Dictionary<string, MediaItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in _deviceItems) map.TryAdd(i.Key, i);

        var cards = new Dictionary<string, AlbumCard>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in _index.Records)
        {
            if (!map.TryGetValue(r.Key, out var item))
            {
                item = new MediaItem
                {
                    Name = r.File, FullPath = r.Dir + "/" + r.File, Key = r.Key,
                    Source = MediaSourceKind.CloudOnly, Date = r.Date, IsVideo = r.IsVideo, IsICloudOnly = true
                };
                Hook(item);
                _cloudOnly.Add(item);
            }
            item.IsHidden = r.Hidden;
            item.IsDeleted = r.Trashed;
            foreach (var a in r.Albums)
            {
                item.Albums.Add(a);
                if (!cards.TryGetValue(a, out var card)) cards[a] = card = new AlbumCard { Name = a };
                card.Items.Add(item);
            }
        }
        Albums = cards.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private void Hook(MediaItem item) => item.PropertyChanged += OnItemPropertyChanged;

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MediaItem.IsSelected) && !_bulk) UpdateSelection();
    }

    // ------------------------------------------------------------------ view / list logic
    private IEnumerable<MediaItem> AllLoaded => _deviceItems.Concat(_cloudOnly).Concat(_icloudItems);

    private NavEntry Nav(string key) => NavItems.First(n => n.Key == key);

    private void RebuildCounts()
    {
        Nav("all").Count = _deviceItems.Count(i => !i.IsHidden && !i.IsDeleted).ToString("N0");
        Nav("videos").Count = _deviceItems.Count(i => i.IsVideo && !i.IsHidden && !i.IsDeleted).ToString("N0");
        Nav("albums").Count = _index == null ? "" : Albums.Count.ToString("N0");
        Nav("hidden").Count = _index == null ? "" : _deviceItems.Concat(_cloudOnly).Count(i => i.IsHidden && !i.IsDeleted).ToString("N0");
        Nav("deleted").Count = _index == null ? "" : _deviceItems.Concat(_cloudOnly).Count(i => i.IsDeleted).ToString("N0");
        Nav("icloud").Count = (_icloudItems.Count + _cloudOnly.Count(i => !i.IsHidden && !i.IsDeleted)).ToString("N0");

        int photos = _deviceItems.Count(i => !i.IsVideo), videos = _deviceItems.Count(i => i.IsVideo);
        HomeSummary = $"{photos:N0} photos  -  {videos:N0} videos";
    }

    private void Apply()
    {
        IEnumerable<MediaItem> src = Section switch
        {
            "all" => _deviceItems.Where(i => !i.IsHidden && !i.IsDeleted),
            "videos" => _deviceItems.Where(i => i.IsVideo && !i.IsHidden && !i.IsDeleted),
            "hidden" => _deviceItems.Concat(_cloudOnly).Where(i => i.IsHidden && !i.IsDeleted),
            "deleted" => _deviceItems.Concat(_cloudOnly).Where(i => i.IsDeleted),
            "icloud" => _icloudItems.Concat(_cloudOnly.Where(i => !i.IsHidden && !i.IsDeleted)),
            "album" => SelectedAlbum?.Items ?? new List<MediaItem>(),
            _ => Enumerable.Empty<MediaItem>()
        };

        src = TypeFilter switch
        {
            "Photos" => src.Where(i => !i.IsVideo),
            "Videos" => src.Where(i => i.IsVideo),
            "iCloud-only" => src.Where(i => i.IsICloudOnly),
            _ => src
        };

        if (!string.IsNullOrWhiteSpace(SearchText))
            src = src.Where(i => i.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase));

        IOrderedEnumerable<MediaItem> sorted = (SortBy, SortDescending) switch
        {
            ("Name", true) => src.OrderByDescending(i => i.Name),
            ("Name", false) => src.OrderBy(i => i.Name),
            ("Size", true) => src.OrderByDescending(i => i.Size),
            ("Size", false) => src.OrderBy(i => i.Size),
            (_, true) => src.OrderByDescending(i => i.Date ?? DateTime.MinValue),
            _ => src.OrderBy(i => i.Date ?? DateTime.MinValue)
        };

        VisibleItems = sorted.ToList();
        UpdateSelection();
    }

    private void UpdateView()
    {
        string v;
        if (Section == "settings") v = "settings";
        else if (Section == "icloud")
            v = _icloudRoot == null && _icloudItems.Count == 0 && _cloudOnly.Count == 0 ? "icloudsetup" : "gallery";
        else if (State != DeviceState.Ready) v = "connect";
        else v = Section switch
        {
            "home" => "home",
            "all" => _deviceItems.Count == 0 && !IsBusy ? "nophotos" : "gallery",
            "videos" or "album" => "gallery",
            "hidden" or "deleted" => _index == null ? "indexcta" : "gallery",
            "albums" => _index == null ? "indexcta" : "albums",
            "storage" => "storage",
            _ => "home"
        };
        CurrentView = v;
    }

    private void UpdateSelection()
    {
        int n = 0; long bytes = 0;
        foreach (var i in AllLoaded) if (i.IsSelected) { n++; bytes += i.Size; }
        SelectedCount = n;
        SelectedSizeText = Fmt.Bytes(bytes);

        _syncing = true;
        AllSelected = VisibleItems.Count > 0 && VisibleItems.All(i => i.IsSelected);
        _syncing = false;
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        StatusLeft = SelectedCount > 0
            ? $"{SelectedCount:N0} selected  -  {SelectedSizeText}"
            : $"{VisibleItems.Count:N0} items";
        StatusMid = State == DeviceState.Ready && _device.Info.Total > 0
            ? $"iPhone free space: {Fmt.Bytes(_device.Info.Free)} of {Fmt.Bytes(_device.Info.Total)}" : "";
        int cloud = AllLoaded.Count(i => i.IsICloudOnly);
        StatusRight = cloud > 0 ? $"{cloud:N0} items in iCloud pending download" : "";
    }

    private void UpdateDeviceCard()
    {
        if (State != DeviceState.Ready) return;
        var i = _device.Info;
        DeviceTitle = i.Name;
        DeviceSub = string.Join("  -  ", new[] { i.Model, string.IsNullOrWhiteSpace(i.Firmware) ? "" : "iOS " + i.Firmware }.Where(s => !string.IsNullOrWhiteSpace(s)));
        UpdateStorage();
    }

    private void UpdateStorage()
    {
        var info = _device.Info;
        long photos = _deviceItems.Where(i => !i.IsVideo).Sum(i => i.Size);
        long videos = _deviceItems.Where(i => i.IsVideo).Sum(i => i.Size);
        long total = (long)info.Total, free = (long)info.Free;
        long other = Math.Max(0, total - free - photos - videos);

        string Pct(long v) => total > 0 ? $"{v * 100.0 / total:0.0}%" : "";
        StorageRows = new()
        {
            new("Photos", Fmt.Bytes(photos), Pct(photos), "#3B82F6"),
            new("Videos", Fmt.Bytes(videos), Pct(videos), "#8B5CF6"),
            new("Other (apps, system)", Fmt.Bytes(other), Pct(other), "#9CA3AF"),
            new("Free", Fmt.Bytes(free), Pct(free), "#34D399"),
        };
        StorageTotalText = total > 0 ? Fmt.Bytes(total) + " total" : "Capacity not reported by the device";
        DeviceStorageText = total > 0 ? $"{Fmt.Bytes(total - free)} used of {Fmt.Bytes(total)}" : $"{Fmt.Bytes(photos + videos)} of media";
        DeviceUsedRatio = total > 0 ? (double)(total - free) / total : 0;
        UpdatePcDisk();
    }

    private void UpdatePcDisk()
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(AppSettings.Current.DestinationFolder));
            var d = new DriveInfo(root!);
            PcDiskText = $"This PC ({d.Name.TrimEnd('\\')})  {Fmt.Bytes(d.AvailableFreeSpace)} free of {Fmt.Bytes(d.TotalSize)}";
            PcUsedRatio = 1.0 - (double)d.AvailableFreeSpace / d.TotalSize;
        }
        catch { PcDiskText = ""; }
    }

    private void ClearSelection()
    {
        _bulk = true;
        foreach (var i in AllLoaded) i.IsSelected = false;
        _bulk = false;
    }

    // ------------------------------------------------------------------ navigation
    [RelayCommand]
    private void Navigate(string key)
    {
        if (key is "settings" or "about")
        {
            if (Section != "settings") _previousSection = Section;
            Section = "settings";
            if (key == "about") SettingsTab = 3; else if (SettingsTab == 3) SettingsTab = 0;
            BeginEditSettings();
            _navSync = true; SelectedNav = null; _navSync = false;
            UpdateView(); UpdateStatus();
            return;
        }

        ClearSelection();
        Section = key;
        if (key != "album") SelectedAlbum = null;
        _navSync = true;
        SelectedNav = NavItems.FirstOrDefault(n => n.Key == (key == "album" ? "albums" : key));
        _navSync = false;
        Apply();
        UpdateView();
    }

    [RelayCommand]
    private void OpenAlbum(AlbumCard? card)
    {
        if (card == null) return;
        ClearSelection();
        SelectedAlbum = card;
        Section = "album";
        Apply();
        UpdateView();
    }

    [RelayCommand] private void BackToAlbums() => Navigate("albums");
    [RelayCommand] private void ToggleSort() => SortDescending = !SortDescending;

    [RelayCommand]
    private void GoToIndexSetup()
    {
        Navigate("settings");
        SettingsTab = 2;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        _scanned = false;
        State = DeviceState.NotConnected;
        await PollAsync();
    }

    // ------------------------------------------------------------------ transfers
    private List<MediaItem> SelectedItems() => AllLoaded.Where(i => i.IsSelected).ToList();

    private string HistoryKey(MediaItem i) =>
        i.Source == MediaSourceKind.Device ? $"{_device.Info.Name}|{i.Key}|{i.Size}" : $"icloud|{i.Name}|{i.Size}";

    [RelayCommand] private Task DownloadSelectedAsync() => StartTransferAsync(SelectedItems(), Settings.ResolvedDestination());
    [RelayCommand] private Task DownloadAllAsync() => StartTransferAsync(VisibleItems.ToList(), Settings.ResolvedDestination());

    [RelayCommand]
    private async Task CopyToFolderAsync()
    {
        var folder = PickFolder("Choose where to copy the selected items");
        if (folder != null) await StartTransferAsync(SelectedItems(), folder);
    }

    [RelayCommand]
    private Task ExportJpgAsync() => StartTransferAsync(SelectedItems(), Settings.ResolvedDestination(),
        o => { o.ConvertHeicToJpg = true; o.KeepOriginals = false; o.DeleteFromIPhone = false; });

    [RelayCommand]
    private Task ExportOriginalsAsync() => StartTransferAsync(SelectedItems(), Settings.ResolvedDestination(),
        o => { o.ConvertHeicToJpg = false; o.KeepOriginals = true; o.DeleteFromIPhone = false; });

    [RelayCommand]
    private async Task ImportNewAsync()
    {
        var fresh = _deviceItems.Where(i => !i.IsDeleted && !_history.Contains(HistoryKey(i))).ToList();
        if (fresh.Count == 0) { ShowToast("Nothing new to import", "All photos on this iPhone were already imported.", false, null); return; }
        await StartTransferAsync(fresh, Settings.ResolvedDestination());
    }

    public Task TransferSingleAsync(MediaItem item, string? folder, bool jpg)
    {
        return StartTransferAsync(new List<MediaItem> { item }, folder ?? Settings.ResolvedDestination(),
            jpg ? o => { o.ConvertHeicToJpg = true; o.KeepOriginals = false; o.DeleteFromIPhone = false; } : null);
    }

    private async Task StartTransferAsync(IReadOnlyList<MediaItem> items, string folder, Action<TransferOptions>? tweak = null)
    {
        if (IsTransferring) return;
        var opt = TransferOptions.From(Settings);
        tweak?.Invoke(opt);

        var list = items.Where(i => Settings.IncludeICloudItems || !i.IsICloudOnly).ToList();
        if (list.Count == 0)
        {
            ShowToast("Nothing to transfer", "Select some photos first (and check that \"Include iCloud items\" is enabled for iCloud-only photos).", true, null);
            return;
        }

        long need = list.Sum(i => i.Size);
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!);
            long required = (long)(need * 1.05) + 100L * 1024 * 1024;
            if (drive.AvailableFreeSpace < required)
            {
                ShowToast("Insufficient disk space", $"You need at least {Fmt.Bytes(required)} free space.", true, null);
                return;
            }
        }
        catch (Exception ex) { Log.Error("Disk check", ex); }

        if (opt.DeleteFromIPhone && list.Any(i => i.Source == MediaSourceKind.Device))
        {
            var ask = MessageBox.Show(
                $"After copying, the originals will be deleted from your iPhone.\n\nContinue and permanently remove up to {list.Count:N0} items from the iPhone?",
                "Delete from iPhone after copy", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (ask != MessageBoxResult.Yes) return;
        }

        var entries = list.Select(i => new TransferEntry { Name = i.Name }).ToList();
        TransferEntries = entries;
        TransferTitle = list.Any(i => i.IsICloudOnly) ? "Downloading from iCloud..." : "Copying photos...";
        OverallText = $"0 of {list.Count:N0} items";
        TransferDestination = folder;
        IsPaused = false;
        _transfer.SetPaused(false);
        IsTransferring = true;
        ThumbnailService.Paused = true;
        _xferCts = new CancellationTokenSource();

        TransferResult result;
        try
        {
            result = await _transfer.RunAsync(list, entries, folder, opt,
                done => Application.Current.Dispatcher.Invoke(() => { OverallText = $"{done:N0} of {list.Count:N0} items"; }),
                _xferCts.Token);
        }
        catch (Exception ex)
        {
            Log.Error("Transfer", ex);
            IsTransferring = false; ThumbnailService.Paused = false;
            ShowToast("Transfer failed", ex.Message, true, null);
            return;
        }

        IsTransferring = false;
        ThumbnailService.Paused = false;

        _bulk = true;
        foreach (var i in result.Succeeded) { _history.Add(HistoryKey(i)); i.IsSelected = false; }
        _bulk = false;
        _history.Save();
        if (result.DeletedFromDevice.Count > 0) RemoveFromDevice(result.DeletedFromDevice);
        UpdateSelection();
        UpdatePcDisk();

        int ok = result.Succeeded.Count;
        if (result.Cancelled) ShowToast("Transfer cancelled", $"{ok:N0} items were copied before cancelling.", false, folder);
        else if (result.Failed > 0) ShowToast($"{ok:N0} copied, {result.Failed:N0} failed", result.LastError ?? "See the log for details.", true, folder);
        else ShowToast($"{ok:N0} photos copied successfully", $"Saved to: {folder}", false, folder);
    }

    private void RemoveFromDevice(IReadOnlyCollection<MediaItem> removed)
    {
        var set = new HashSet<MediaItem>(removed);
        _deviceItems = _deviceItems.Where(i => !set.Contains(i)).ToList();
        foreach (var a in Albums) a.Items.RemoveAll(set.Contains);
        RebuildCounts();
        UpdateStorage();
        Apply();
        UpdateView();
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        await DeleteItemsAsync(SelectedItems());
    }

    public async Task DeleteItemsAsync(IEnumerable<MediaItem> items)
    {
        var sel = items.Where(i => i.Source == MediaSourceKind.Device).ToList();
        if (sel.Count == 0) { ShowToast("Nothing to delete", "Select photos stored on the iPhone first.", true, null); return; }

        var ask = MessageBox.Show(
            $"Permanently delete {sel.Count:N0} item(s) from your iPhone?\n\nMake sure you have copied them first. This cannot be undone from this app.",
            "Delete from iPhone", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ask != MessageBoxResult.Yes) return;

        IsBusy = true; BusyText = "Deleting...";
        var done = new List<MediaItem>();
        string? error = null;
        foreach (var i in sel)
        {
            try { await _device.DeleteAsync(i.FullPath); done.Add(i); }
            catch (Exception ex) { error = ex.Message; Log.Error("Delete " + i.Name, ex); }
        }
        RemoveFromDevice(done);
        IsBusy = false;
        if (error != null) ShowToast("Some items could not be deleted", error, true, null);
        else ShowToast($"{done.Count:N0} items deleted", "Removed from your iPhone.", false, null);
    }

    [RelayCommand]
    private void TogglePause()
    {
        IsPaused = !IsPaused;
        _transfer.SetPaused(IsPaused);
    }

    [RelayCommand] private void CancelTransfer() => _xferCts?.Cancel();

    // ------------------------------------------------------------------ settings
    public void BeginEditSettings()
    {
        EditSettings = AppSettings.Current.Clone();
        Backups = BackupLibraryReader.Discover(EditSettings.CustomBackupRoot);
        DriverStatus = Process.GetProcessesByName("AppleMobileDeviceService").Length > 0
            ? "Apple Mobile Device Service is running."
            : "Apple Mobile Device Service was not detected. Install \"Apple Devices\" from the Microsoft Store (or iTunes).";
        CacheSizeText = Fmt.Bytes(ThumbnailService.CacheSize());
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        bool indexChanged = EditSettings.IndexBackupPath != AppSettings.Current.IndexBackupPath;
        AppSettings.Current = EditSettings;
        EditSettings = AppSettings.Current.Clone();
        UpdatePcDisk();
        if (indexChanged && _scanned) await ReloadIndexAsync();
        ShowToast("Settings saved", "", false, null);
        Navigate(_previousSection == "settings" ? "home" : _previousSection);
    }

    [RelayCommand] private void CancelSettings() => Navigate(_previousSection == "settings" ? "home" : _previousSection);

    [RelayCommand]
    private async Task LoadIndexAsync()
    {
        var cur = AppSettings.Current;
        cur.IndexBackupPath = EditSettings.IndexBackupPath;
        cur.CustomBackupRoot = EditSettings.CustomBackupRoot;
        AppSettings.Current = cur;
        await ReloadIndexAsync();
    }

    private async Task ReloadIndexAsync()
    {
        IsBusy = true; BusyText = "Reading photo index...";
        try
        {
            await TryLoadIndexAsync();
            ApplyIndex();
            RebuildCounts();
            Apply();
        }
        finally { IsBusy = false; UpdateView(); }
    }

    [RelayCommand]
    private void BrowseDestination()
    {
        var f = PickFolder("Choose the destination folder");
        if (f == null) return;
        EditSettings.DestinationFolder = f;
        OnPropertyChanged(nameof(EditSettings));
    }

    [RelayCommand]
    private void BrowseBackupRoot()
    {
        var f = PickFolder("Choose the folder that contains your iPhone backups");
        if (f == null) return;
        EditSettings.CustomBackupRoot = f;
        Backups = BackupLibraryReader.Discover(f);
        OnPropertyChanged(nameof(EditSettings));
    }

    [RelayCommand]
    private void ClearCache()
    {
        ThumbnailService.ClearCache();
        CacheSizeText = Fmt.Bytes(ThumbnailService.CacheSize());
    }

    private static string? PickFolder(string title)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    // ------------------------------------------------------------------ misc commands
    [RelayCommand] private void OpenLogs() => Open(AppPaths.Logs);
    [RelayCommand] private void OpenDestination() => Open(Directory.Exists(Settings.DestinationFolder) ? Settings.DestinationFolder : Path.GetDirectoryName(Settings.DestinationFolder) ?? "");
    [RelayCommand] private void OpenToastFolder() { if (!string.IsNullOrEmpty(ToastFolder)) Open(ToastFolder!); }
    [RelayCommand] private void CloseToast() => ToastVisible = false;
    [RelayCommand] private void FreeUpSpace() => Open("ms-settings:storagesense");
    [RelayCommand] private void OpenICloudStore() => Open("ms-windows-store://pdp/?productid=9PKTQ5699M62");
    [RelayCommand] private void OpenAppleDevicesStore() => Open("ms-windows-store://pdp/?productid=9NP83LWLPZ9K");
    [RelayCommand] private void LearnMore() => Open("https://support.apple.com/en-us/108000");

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Open " + target, ex); }
    }

    private void ShowToast(string title, string body, bool error, string? folder)
    {
        ToastTitle = title; ToastBody = body; ToastIsError = error; ToastFolder = folder; ToastVisible = true;
        _toastCts?.Cancel();
        var cts = _toastCts = new CancellationTokenSource();
        _ = Task.Delay(9000, cts.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled) Application.Current?.Dispatcher.Invoke(() => { ToastVisible = false; });
        });
    }
}
