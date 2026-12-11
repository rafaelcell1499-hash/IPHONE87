using System.Windows;
using iPhonePhotoTransfer.Services;
using iPhonePhotoTransfer.Views;

namespace iPhonePhotoTransfer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled UI exception", args.Exception);
            MessageBox.Show("Unexpected error: " + args.Exception.Message + "\n\nDetails were written to the log folder.",
                "iPhone Photo Transfer", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) => { Log.Error("Unobserved task exception", args.Exception); args.SetObserved(); };

        new MainWindow().Show();
    }
}
