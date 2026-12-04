using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace SchedSim;

/// <summary>App shell: custom title bar, Back/Home bar and a Frame that hosts the pages.</summary>
public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Modern window chrome: Mica backdrop + content extended into the title bar
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        // solid off-white background (no Mica) for a calm, high-contrast lab look
        AppWindow.Resize(new SizeInt32(1480, 900));

        // Minimize / maximize / close buttons: dark glyphs on the off-white title bar so they are always visible
        if (Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported())
        {
            var bar = AppWindow.TitleBar;
            var ink = Windows.UI.Color.FromArgb(255, 0x1B, 0x1F, 0x24);
            bar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            bar.ButtonForegroundColor = ink;
            bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(255, 0xE4, 0xE1, 0xD8);
            bar.ButtonHoverForegroundColor = ink;
            bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(255, 0xD0, 0xCC, 0xC0);
            bar.ButtonPressedForegroundColor = ink;
            bar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            bar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(255, 0x6B, 0x72, 0x80);
        }

        ContentFrame.Navigated += ContentFrame_Navigated;
        ContentFrame.Navigate(typeof(HomePage));
    }

    private void ContentFrame_Navigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        bool isHome = e.SourcePageType == typeof(HomePage);
        NavBar.Visibility = isHome ? Visibility.Collapsed : Visibility.Visible;
        BackButton.IsEnabled = ContentFrame.CanGoBack;

        if (e.SourcePageType == typeof(SchedulingPage)) CrumbText.Text = "Home  >  Process Scheduling";
        else if (e.SourcePageType == typeof(DeadlockPage)) CrumbText.Text = "Home  >  Deadlock Handling";
        else if (e.SourcePageType == typeof(MemoryPage)) CrumbText.Text = "Home  >  Memory Management";
        else if (e.SourcePageType == typeof(DiskPage)) CrumbText.Text = "Home  >  Disk Management";
        else if (e.SourcePageType == typeof(TaskManagerPage)) CrumbText.Text = "Home  >  Task Manager";
        else if (e.SourcePageType == typeof(FileSystemPage)) CrumbText.Text = "Home  >  File System";
        else CrumbText.Text = "";
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (ContentFrame.CanGoBack) ContentFrame.GoBack();
    }

    private void Home_Click(object sender, RoutedEventArgs e)
    {
        // the home page is the first entry in the back stack
        while (ContentFrame.CanGoBack) ContentFrame.GoBack();
    }
}
