using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using iPhonePhotoTransfer.Models;
using iPhonePhotoTransfer.ViewModels;

namespace iPhonePhotoTransfer.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        Loaded += async (_, _) => await _vm.StartAsync();
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, CancelEventArgs e) => _vm.Dispose();

    /// <summary>Single click toggles selection, double click opens the preview.</summary>
    private void Tile_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: MediaItem item }) return;
        if (e.ClickCount >= 2)
        {
            item.IsSelected = false;
            new PreviewWindow(_vm, item) { Owner = this }.ShowDialog();
        }
        else item.IsSelected = !item.IsSelected;
    }

    private void ExportBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };

        var jpg = new MenuItem { Header = "Export as JPG (convert HEIC)" };
        jpg.Click += (_, _) => _vm.ExportJpgCommand.Execute(null);
        var orig = new MenuItem { Header = "Export originals" };
        orig.Click += (_, _) => _vm.ExportOriginalsCommand.Execute(null);

        menu.Items.Add(jpg);
        menu.Items.Add(orig);
        menu.IsOpen = true;
    }
}
