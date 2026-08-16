using System.Windows;
using Wpf.Ui.Appearance;

namespace PhotoNormaliser;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ApplicationTheme startTheme = ApplicationThemeManager.GetSystemTheme() == SystemTheme.Dark
            ? ApplicationTheme.Dark
            : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(startTheme);

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        SystemThemeWatcher.Watch(mainWindow);
        mainWindow.Show();
    }
}
