using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AudioExtractor;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        AppWindow.SetIcon("Assets/AppIcon.ico");

        // Select the first tab (Audio Extractor) by default
        MainNav.SelectedItem = MainNav.MenuItems[0];
    }

    private void MainNav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item)
        {
            switch (item.Tag?.ToString())
            {
                case "audio":
                    RootFrame.Navigate(typeof(MainPage));
                    break;
                case "video":
                    RootFrame.Navigate(typeof(VideoOptimizerPage));
                    break;
                case "translator":
                    RootFrame.Navigate(typeof(TranslatorPage));
                    break;
            }
        }
    }
}
