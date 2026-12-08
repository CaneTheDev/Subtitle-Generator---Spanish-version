using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace AudioExtractor;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;
    
    /// <summary>
    /// Gets the main window of the application.
    /// </summary>
    public static Window MainWindow { get; private set; } = null!;
    
    /// <summary>
    /// Initializes the singleton application object.  This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        // This is a self-contained unpackaged app: the Windows App SDK binaries are
        // app-local, so bootstrapper/DeploymentManager initialization is neither
        // needed nor supported here. The generated auto-initializers handle WinRT
        // activation. See https://learn.microsoft.com/windows/apps/package-and-deploy/project-properties
        InitializeComponent();
        
        // Add unhandled exception handlers
        UnhandledException += App_UnhandledException;
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Log($"Unhandled exception: {e.Exception}", "crash.log");
        e.Handled = false; // Let it crash so we can see it
    }

    private void CurrentDomain_UnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        Log($"Domain unhandled exception: {e.ExceptionObject as Exception}", "crash.log");
    }

    private static void Log(string message, string fileName)
    {
        var line = $"[{DateTime.Now}] {message}";
        System.Diagnostics.Debug.WriteLine(line);
        // dotnet run keeps these attached to the terminal, so failures are visible live.
        Console.Error.WriteLine(line);
        try
        {
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName),
                line + Environment.NewLine);
        }
        catch
        {
            // Never let logging mask the original failure.
        }
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow();
            MainWindow = _window;
            _window.Activate();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"OnLaunched exception: {ex}");
            System.IO.File.WriteAllText(
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "launch-crash.log"),
                $"[{DateTime.Now}] OnLaunched Exception:\n{ex}\n\n{ex.StackTrace}");
            throw;
        }
    }
}
