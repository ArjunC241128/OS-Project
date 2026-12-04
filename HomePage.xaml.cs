using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace SchedSim;

public sealed partial class HomePage : Page
{
    public List<HomeCard> Cards { get; }

    public HomePage()
    {
        Cards = new List<HomeCard>
        {
            Make("scheduling", "Process Scheduling",
                 "FCFS, SJF, SRTF, Round Robin, Priority and Hybrid, with Gantt charts and per-process results.",
                 "\uE916", true, 0x2B, 0x6C, 0xB0),
            Make("deadlock", "Deadlock Handling",
                 "Banker's algorithm: safe-state check, safe sequence and resource request testing.",
                 "\uE72E", true, 0xB2, 0x4A, 0x2B),
            Make("memory", "Memory Management",
                 "Page replacement, First, Best and Worst Fit allocation, and address translation.",
                 "\uE964", true, 0x2F, 0x7D, 0x5B),
            Make("disk", "Disk Management",
                 "FCFS, SSTF, SCAN, C-SCAN, LOOK and C-LOOK with a head-movement chart.",
                 "\uEDA2", true, 0x4B, 0x55, 0x63),
            Make("taskmgr", "Task Manager",
                 "Live view of the processes running on this PC: CPU, memory, disk and network, with End task.",
                 "\uE9D9", true, 0x1F, 0x7A, 0x8C),
            Make("files", "File System",
                 "Contiguous, linked and indexed file allocation, with a disk block map and read costs.",
                 "\uE8B7", true, 0x94, 0x64, 0x14),
        };

        InitializeComponent();
    }

    private static HomeCard Make(string key, string title, string description, string icon,
                                 bool available, byte r, byte g, byte b) => new()
    {
        Key = key,
        Title = title,
        Description = description,
        Icon = icon,
        Available = available,
        StatusText = available ? "" : "Coming soon",
        CardOpacity = available ? 1.0 : 0.8,
        Gradient = new SolidColorBrush(Windows.UI.Color.FromArgb(255, r, g, b)),
    };

    private void Card_Click(object sender, RoutedEventArgs e)
    {
        string? key = (sender as Button)?.Tag as string;
        switch (key)
        {
            case "scheduling":
                ComingSoonBar.IsOpen = false;
                Frame.Navigate(typeof(SchedulingPage), null, new EntranceNavigationTransitionInfo());
                break;
            case "files":
                ComingSoonBar.IsOpen = false;
                Frame.Navigate(typeof(FileSystemPage), null, new EntranceNavigationTransitionInfo());
                break;
            case "taskmgr":
                ComingSoonBar.IsOpen = false;
                Frame.Navigate(typeof(TaskManagerPage), null, new EntranceNavigationTransitionInfo());
                break;
            case "disk":
                ComingSoonBar.IsOpen = false;
                Frame.Navigate(typeof(DiskPage), null, new EntranceNavigationTransitionInfo());
                break;
            case "memory":
                ComingSoonBar.IsOpen = false;
                Frame.Navigate(typeof(MemoryPage), null, new EntranceNavigationTransitionInfo());
                break;
            case "deadlock":
                ComingSoonBar.IsOpen = false;
                Frame.Navigate(typeof(DeadlockPage), null, new EntranceNavigationTransitionInfo());
                break;
            default:
                var card = Cards.FirstOrDefault(c => c.Key == key);
                ComingSoonBar.Title = card?.Title ?? "Coming soon";
                ComingSoonBar.Message = "This topic is still under development and will be added in a future update. Try Process Scheduling, Deadlock Handling, Memory Management or Disk Management for now.";
                ComingSoonBar.IsOpen = true;
                break;
        }
    }
}
