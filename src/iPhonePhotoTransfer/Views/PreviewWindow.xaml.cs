using System.Windows;
using iPhonePhotoTransfer.Models;
using iPhonePhotoTransfer.Services;
using iPhonePhotoTransfer.ViewModels;

namespace iPhonePhotoTransfer.Views;

public partial class PreviewWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly MediaItem _item;

    public PreviewWindow(MainViewModel vm, MediaItem item)
    {
        InitializeComponent();
        _vm = vm;
        _item = item;

        NameText.Text = item.Name;
        DateText.Text = item.DateText;
        SizeText.Text = item.SizeText;
        FormatText.Text = item.Extension;
        CloudText.Text = item.IsICloudOnly ? "Yes" : "No";
        DeleteBtn.Visibility = item.Source == MediaSourceKind.Device ? Visibility.Visible : Visibility.Collapsed;

        Loaded += async (_, _) => await LoadAsync();
    }

    private void ShowHint(string text)
    {
        Bar.Visibility = Visibility.Collapsed;
        Hint.Text = text;
    }

    private async Task LoadAsync()
    {
        if (_item.IsVideo) { ShowHint("Video preview is not available. Use Download to copy it to your PC."); return; }
        if (_item.Source == MediaSourceKind.CloudOnly || (_item.Source == MediaSourceKind.ICloudFolder && _item.IsICloudOnly))
        {
            ShowHint("This item is stored in iCloud. Download it to see the full-resolution photo.");
            return;
        }

        string? local = null;
        bool temp = false;
        try
        {
            if (_item.Source == MediaSourceKind.ICloudFolder) local = _item.FullPath;
            else
            {
                local = Path.Combine(AppPaths.Temp, Guid.NewGuid().ToString("N") + Path.GetExtension(_item.Name));
                temp = true;
                using var fs = File.Create(local);
                await _vm.Device.DownloadAsync(_item.FullPath, fs);
            }

            string path = local;
            var meta = await Task.Run(() => ImageTools.ReadMeta(path));
            var image = await Task.Run(() => ImageTools.LoadScaled(path, 1800));

            if (image == null) { ShowHint("This format cannot be previewed. Install \"HEIF Image Extensions\" from the Microsoft Store."); }
            else { Img.Source = image; Loading.Visibility = Visibility.Collapsed; }

            if (meta.Width > 0) DimText.Text = $"{meta.Width} x {meta.Height}";
            if (!string.IsNullOrWhiteSpace(meta.DateTaken)) DateText.Text = meta.DateTaken;
            if (!string.IsNullOrWhiteSpace(meta.Location)) LocText.Text = meta.Location;
        }
        catch (Exception ex)
        {
            Log.Error("Preview", ex);
            ShowHint("Could not load the preview: " + ex.Message);
        }
        finally
        {
            if (temp && local != null) try { File.Delete(local); } catch { }
        }
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        Close();
        await _vm.TransferSingleAsync(_item, null, false);
    }

    private async void Copy_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose where to copy this item" };
        if (dlg.ShowDialog(this) != true) return;
        Close();
        await _vm.TransferSingleAsync(_item, dlg.FolderName, false);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        Close();
        await _vm.TransferSingleAsync(_item, null, true);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        Close();
        await _vm.DeleteItemsAsync(new[] { _item });
    }
}
