using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace SchedSim;

/// <summary>A live task manager: real processes and real CPU, memory, disk and network numbers from this PC.</summary>
public sealed partial class TaskManagerPage : Page
{
    private const int History = 60;

    public ObservableCollection<ProcRow> Rows { get; } = new();
    private readonly Dictionary<string, ProcRow> _byKey = new();
    private readonly TaskSampler _sampler = new();

    private DispatcherQueueTimer? _timer;
    private bool _ready, _busy, _paused;
    private TaskSample? _last;

    private string _sortKey = "cpu";
    private bool _sortDesc = true;
    private string _perfKey = "cpu";
    private bool _diskIsPercent = true;

    private readonly List<double> _hCpu = new(), _hMem = new(), _hDisk = new(), _hNet = new();

    private static readonly Windows.UI.Color Violet = Windows.UI.Color.FromArgb(255, 0x6B, 0x4E, 0x9B);

    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "dwm",
        "Memory Compression", "Secure System",
    };

    private record Entry(string Key, string BaseName, string Type, double Cpu, double Mem, double Disk,
                         int Threads, List<int> Pids, int FirstPid);

    public TaskManagerPage()
    {
        InitializeComponent();
        UpdateHeaders();
        SelectTile();
        _ready = true;
    }

    // ---------- page lifetime: only sample while this page is on screen ----------
    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _timer ??= DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick -= Timer_Tick;
        _timer.Tick += Timer_Tick;
        _timer.Start();
        Poll();
    }

    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        _timer?.Stop();
        base.OnNavigatedFrom(e);
    }

    private void Timer_Tick(DispatcherQueueTimer sender, object args) => Poll();

    private void Poll()
    {
        if (_busy || _paused) return;
        _busy = true;
        var dq = DispatcherQueue;
        Task.Run(() =>
        {
            TaskSample? sample = null;
            string? error = null;
            try { sample = _sampler.Sample(); }
            catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }

            dq.TryEnqueue(() =>
            {
                _busy = false;
                if (sample != null) Apply(sample);
                else ShowMessage(InfoBarSeverity.Error, "Could not read process information", error ?? "");
            });
        });
    }

    // ---------- toolbar ----------
    private void Section_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        bool perf = SectionBox.SelectedIndex == 1;
        ProcSection.Visibility = perf ? Visibility.Collapsed : Visibility.Visible;
        PerfSection.Visibility = perf ? Visibility.Visible : Visibility.Collapsed;
        if (perf) DrawPerf();
    }

    private void Filter_Changed(object sender, TextChangedEventArgs e)
    {
        if (_ready) RefreshRows();
    }

    private void Type_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) RefreshRows();
    }

    private void Group_Click(object sender, RoutedEventArgs e)
    {
        Rows.Clear();
        _byKey.Clear();
        RefreshRows();
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        _paused = PauseToggle.IsChecked == true;
        PauseToggle.Content = _paused ? "Resume updates" : "Pause updates";
        if (!_paused) Poll();
    }

    private void ProcList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        EndTaskButton.IsEnabled = ProcList.SelectedItem != null;
    }

    private void ShowMessage(InfoBarSeverity severity, string title, string message)
    {
        MessageBar.Severity = severity;
        MessageBar.Title = title;
        MessageBar.Message = message;
        MessageBar.IsOpen = true;
    }

    // ---------- new numbers arrived ----------
    private static void Push(List<double> list, double v)
    {
        list.Add(v);
        if (list.Count > History) list.RemoveAt(0);
    }

    private void Apply(TaskSample s)
    {
        _last = s;
        var sys = s.Sys;

        _diskIsPercent = sys.DiskActive >= 0;
        Push(_hCpu, sys.Cpu);
        Push(_hMem, sys.MemPercent);
        Push(_hDisk, _diskIsPercent ? sys.DiskActive : sys.DiskIoMBps);
        Push(_hNet, sys.NetMbps);

        CpuCard.Text = $"{sys.Cpu:0}%";
        MemCard.Text = $"{sys.MemPercent:0}%";
        DiskCard.Text = _diskIsPercent ? $"{sys.DiskActive:0}%" : $"{sys.DiskIoMBps:0.0} MB/s";
        NetCard.Text = FormatMbps(sys.NetMbps);

        RefreshRows();
        if (PerfSection.Visibility == Visibility.Visible) DrawPerf();
    }

    // ---------- process list ----------
    private void RefreshRows()
    {
        if (_last == null) return;
        long totalMem = (long)Math.Max(1UL, _last.Sys.MemTotal);
        string q = (SearchBox.Text ?? "").Trim();
        string typeFilter = TypeBox.SelectedIndex switch
        {
            1 => "Apps",
            2 => "Background processes",
            3 => "Windows processes",
            _ => "",
        };
        bool group = GroupCheck.IsChecked == true;

        var src = _last.Procs.Where(p =>
            (typeFilter == "" || p.Type == typeFilter) &&
            (q == "" || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || p.Pid.ToString().Contains(q)));

        List<Entry> entries;
        if (group)
        {
            entries = src.GroupBy(p => p.Name.ToLowerInvariant()).Select(g =>
            {
                var items = g.ToList();
                string type = items.Any(i => i.Type == "Apps") ? "Apps"
                            : items.All(i => i.Type == "Windows processes") ? "Windows processes"
                            : "Background processes";
                return new Entry(g.Key, items[0].Name, type, items.Sum(i => i.Cpu), items.Sum(i => i.Mem),
                                 items.Sum(i => i.DiskMBps), items.Sum(i => i.Threads),
                                 items.Select(i => i.Pid).ToList(), items.Min(i => i.Pid));
            }).ToList();
        }
        else
        {
            entries = src.Select(p => new Entry(p.Pid.ToString(), p.Name, p.Type, p.Cpu, p.Mem, p.DiskMBps,
                                                p.Threads, new List<int> { p.Pid }, p.Pid)).ToList();
        }

        var keep = new HashSet<string>(entries.Select(e => e.Key));
        foreach (var key in _byKey.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            Rows.Remove(_byKey[key]);
            _byKey.Remove(key);
        }

        foreach (var e in entries)
        {
            if (!_byKey.TryGetValue(e.Key, out var row))
            {
                row = new ProcRow { Key = e.Key };
                _byKey[e.Key] = row;
            }
            Fill(row, e, totalMem);
        }

        var ordered = _byKey.Values.ToList();
        ordered.Sort(Compare);

        // bring the visible collection into the same order without resetting scroll or selection
        for (int i = 0; i < ordered.Count; i++)
        {
            if (i < Rows.Count && ReferenceEquals(Rows[i], ordered[i])) continue;
            int idx = Rows.IndexOf(ordered[i]);
            if (idx < 0) Rows.Insert(i, ordered[i]);
            else Rows.Move(idx, i);
        }
        while (Rows.Count > ordered.Count) Rows.RemoveAt(Rows.Count - 1);
    }

    private int Compare(ProcRow a, ProcRow b)
    {
        int c = _sortKey switch
        {
            "name" => string.Compare(a.BaseName, b.BaseName, StringComparison.OrdinalIgnoreCase),
            "pid" => a.FirstPid.CompareTo(b.FirstPid),
            "mem" => a.MemBytes.CompareTo(b.MemBytes),
            "disk" => a.Disk.CompareTo(b.Disk),
            "threads" => a.Threads.CompareTo(b.Threads),
            _ => a.Cpu.CompareTo(b.Cpu),
        };
        if (c == 0) c = string.Compare(a.BaseName, b.BaseName, StringComparison.OrdinalIgnoreCase);
        if (c == 0) c = a.FirstPid.CompareTo(b.FirstPid);
        return _sortDesc ? -c : c;
    }

    private static void Fill(ProcRow row, Entry e, long totalMem)
    {
        row.Pids = e.Pids;
        row.BaseName = e.BaseName;
        row.FirstPid = e.FirstPid;
        row.Cpu = e.Cpu;
        row.MemBytes = e.Mem;
        row.Disk = e.Disk;
        row.Threads = e.Threads;

        int n = e.Pids.Count;
        row.Name = n > 1 ? $"{e.BaseName} ({n})" : e.BaseName;
        row.PidText = n > 1 ? $"{n} processes" : e.FirstPid.ToString();
        row.TypeText = e.Type;
        row.CpuText = e.Cpu < 0.05 ? "0%" : $"{e.Cpu:0.#}%";
        row.MemText = FormatBytes((long)e.Mem);
        row.DiskText = e.Disk < 0.05 ? "0 MB/s" : $"{e.Disk:0.#} MB/s";
        row.ThreadsText = e.Threads.ToString();

        // heat-map shading like Task Manager: darker cell = heavier use
        int ca = (int)(Math.Clamp(e.Cpu / 60.0, 0, 1) * 95);
        if (row.CpuBrush == null || ca != row.CpuAlpha) { row.CpuAlpha = ca; row.CpuBrush = Theme.Tint(Theme.Ochre, (byte)ca); }
        int ma = (int)(Math.Clamp(e.Mem / totalMem / 0.15, 0, 1) * 95);
        if (row.MemBrush == null || ma != row.MemAlpha) { row.MemAlpha = ma; row.MemBrush = Theme.Tint(Theme.Ochre, (byte)ma); }
        int da = (int)(Math.Clamp(e.Disk / 30.0, 0, 1) * 95);
        if (row.DiskBrush == null || da != row.DiskAlpha) { row.DiskAlpha = da; row.DiskBrush = Theme.Tint(Theme.Ochre, (byte)da); }
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        string key = (string)((Button)sender).Tag;
        if (key == _sortKey) _sortDesc = !_sortDesc;
        else
        {
            _sortKey = key;
            _sortDesc = key != "name" && key != "pid";   // numbers: biggest first; names and IDs: A to Z
        }
        UpdateHeaders();
        RefreshRows();
    }

    private void UpdateHeaders()
    {
        string arrow = _sortDesc ? "  ▼" : "  ▲";
        HdrName.Text = "Name" + (_sortKey == "name" ? arrow : "");
        HdrPid.Text = "Process ID" + (_sortKey == "pid" ? arrow : "");
        HdrCpu.Text = "CPU" + (_sortKey == "cpu" ? arrow : "");
        HdrMem.Text = "Memory" + (_sortKey == "mem" ? arrow : "");
        HdrDisk.Text = "Disk" + (_sortKey == "disk" ? arrow : "");
        HdrThreads.Text = "Threads" + (_sortKey == "threads" ? arrow : "");
    }

    // ---------- End task ----------
    private async void EndTask_Click(object sender, RoutedEventArgs e)
    {
        if (ProcList.SelectedItem is not ProcRow row) return;
        var pids = row.Pids.ToList();

        if (Protected.Contains(row.BaseName))
        {
            ShowMessage(InfoBarSeverity.Warning, $"{row.BaseName} cannot be ended",
                        "This is a core Windows process. Ending it would crash or restart your PC, so it is blocked here.");
            return;
        }
        if (pids.Contains(Environment.ProcessId))
        {
            ShowMessage(InfoBarSeverity.Warning, "That is this app", "Close the Operating Systems Simulation window to end it.");
            return;
        }

        var dialog = new ContentDialog
        {
            Title = pids.Count > 1 ? $"End all {pids.Count} '{row.BaseName}' processes?" : $"End '{row.BaseName}'?",
            Content = "Any unsaved data in the program will be lost. If it is a system process, Windows may become unstable.",
            PrimaryButtonText = "End task",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        int ended = 0;
        var errors = new List<string>();
        foreach (int pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.Kill();
                ended++;
            }
            catch (Exception ex) { errors.Add($"{pid}: {ex.Message}"); }
        }

        if (errors.Count == 0)
            ShowMessage(InfoBarSeverity.Success, "Task ended", $"{ended} process{(ended == 1 ? "" : "es")} ended.");
        else
            ShowMessage(InfoBarSeverity.Warning, $"Ended {ended}, could not end {errors.Count}",
                        errors[0] + "  Some processes need the app to run as administrator.");
        Poll();
    }

    // ---------- Performance ----------
    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        _perfKey = (string)((Button)sender).Tag;
        SelectTile();
        DrawPerf();
    }

    private void SelectTile()
    {
        var on = Theme.Solid(Theme.Blue);
        var off = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xD6, 0xD2, 0xC8));
        void Mark(Button b, string key)
        {
            bool sel = _perfKey == key;
            b.BorderBrush = sel ? on : off;
            b.BorderThickness = new Thickness(sel ? 2 : 1);
        }
        Mark(TileCpu, "cpu");
        Mark(TileMem, "mem");
        Mark(TileDisk, "disk");
        Mark(TileNet, "net");
    }

    private static double NiceMax(double v)
    {
        foreach (double s in new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000 })
            if (v <= s) return s;
        return Math.Ceiling(v / 1000) * 1000;
    }

    private static double AutoMax(List<double> data) => NiceMax(Math.Max(1, (data.Count == 0 ? 0 : data.Max()) * 1.15));

    private static void DrawSeries(Canvas c, List<double> data, double max, Windows.UI.Color color, bool big)
    {
        c.Children.Clear();
        double w = c.Width, h = c.Height;

        c.Children.Add(new Rectangle { Width = w, Height = h, Stroke = Theme.Tint(Theme.Gray, 170), StrokeThickness = 1, Fill = new SolidColorBrush(Microsoft.UI.Colors.White) });
        if (big)
        {
            var grid = Theme.Tint(Theme.Gray, 60);
            for (int k = 1; k < 4; k++)
                c.Children.Add(new Line { X1 = 0, X2 = w, Y1 = h * k / 4, Y2 = h * k / 4, Stroke = grid, StrokeThickness = 1 });
            for (int k = 1; k < 6; k++)
                c.Children.Add(new Line { X1 = w * k / 6, X2 = w * k / 6, Y1 = 0, Y2 = h, Stroke = grid, StrokeThickness = 1 });
        }

        int n = data.Count;
        if (n < 2) return;

        double step = w / (History - 1);
        var pts = new PointCollection();
        var fill = new PointCollection();
        for (int i = 0; i < n; i++)
        {
            double x = w - (n - 1 - i) * step;
            double y = h - 1 - Math.Clamp(data[i] / max, 0, 1) * (h - 2);
            pts.Add(new Windows.Foundation.Point(x, y));
            fill.Add(new Windows.Foundation.Point(x, y));
        }
        fill.Insert(0, new Windows.Foundation.Point(w - (n - 1) * step, h - 1));
        fill.Add(new Windows.Foundation.Point(w, h - 1));

        c.Children.Add(new Polygon { Points = fill, Fill = Theme.Tint(color, big ? (byte)55 : (byte)45) });
        c.Children.Add(new Polyline { Points = pts, Stroke = Theme.Solid(color), StrokeThickness = big ? 2 : 1.5 });
    }

    private static string FormatBytes(long bytes)
    {
        double mb = bytes / 1048576.0;
        return mb >= 1024 ? $"{mb / 1024:0.0} GB" : mb >= 100 ? $"{mb:0} MB" : $"{mb:0.#} MB";
    }

    private static string Gb(ulong bytes) => $"{bytes / 1073741824.0:0.0} GB";
    private static string FormatMbps(double v) => v >= 100 ? $"{v:0} Mbps" : $"{v:0.0} Mbps";

    private static string Uptime(TimeSpan t) => $"{(int)t.TotalDays}:{t.Hours:00}:{t.Minutes:00}:{t.Seconds:00}";

    private void DrawPerf()
    {
        if (_last == null) return;
        var s = _last.Sys;

        double diskMax = _diskIsPercent ? 100 : AutoMax(_hDisk);
        double netMax = AutoMax(_hNet);
        DrawSeries(CpuSpark, _hCpu, 100, Theme.Blue, false);
        DrawSeries(MemSpark, _hMem, 100, Theme.Green, false);
        DrawSeries(DiskSpark, _hDisk, diskMax, Theme.Ochre, false);
        DrawSeries(NetSpark, _hNet, netMax, Violet, false);

        string mhz = TaskSampler.CpuMhz > 0 ? $"   {TaskSampler.CpuMhz / 1000.0:0.00} GHz" : "";
        CpuTile.Text = $"{s.Cpu:0}%{mhz}";
        MemTile.Text = $"{Gb(s.MemTotal - s.MemAvail)} / {Gb(s.MemTotal)} ({s.MemPercent:0}%)";
        DiskTile.Text = _diskIsPercent ? $"{s.DiskActive:0}% active" : $"{s.DiskIoMBps:0.0} MB/s";
        NetTile.Text = $"S {s.NetSendMbps:0.0}  R {s.NetRecvMbps:0.0} Mbps";

        List<double> data; double max; Windows.UI.Color color;
        string title, subtitle, value, axis;
        var details = new List<(string Label, string Value)>();

        switch (_perfKey)
        {
            case "mem":
                data = _hMem; max = 100; color = Theme.Green;
                title = "Memory";
                subtitle = $"{Gb(s.MemTotal)} physical memory installed";
                value = $"{s.MemPercent:0}%";
                axis = "Memory usage over the last 60 seconds. Scale: 0 to 100%.";
                details.Add(("In use", Gb(s.MemTotal - s.MemAvail)));
                details.Add(("Available", Gb(s.MemAvail)));
                details.Add(("Total", Gb(s.MemTotal)));
                details.Add(("Utilization", $"{s.MemPercent:0.#}%"));
                break;
            case "disk":
                data = _hDisk; max = diskMax; color = Theme.Ochre;
                title = "Disk";
                subtitle = _diskIsPercent ? "All physical disks" : "Windows disk counters are not available, so process I/O speed is shown";
                value = _diskIsPercent ? $"{s.DiskActive:0}%" : $"{s.DiskIoMBps:0.0} MB/s";
                axis = _diskIsPercent ? "Disk active time over the last 60 seconds. Scale: 0 to 100%."
                                      : $"Combined file I/O of all processes over the last 60 seconds. Scale: 0 to {max:0.#} MB/s.";
                details.Add(("Active time", _diskIsPercent ? $"{s.DiskActive:0.#}%" : "not available"));
                details.Add(("Read speed", _diskIsPercent ? $"{s.DiskReadMBps:0.0} MB/s" : "not available"));
                details.Add(("Write speed", _diskIsPercent ? $"{s.DiskWriteMBps:0.0} MB/s" : "not available"));
                details.Add(("Process I/O", $"{s.DiskIoMBps:0.0} MB/s"));
                break;
            case "net":
                data = _hNet; max = netMax; color = Violet;
                title = "Network";
                subtitle = "All connected adapters (IPv4 traffic)";
                value = FormatMbps(s.NetMbps);
                axis = $"Network throughput over the last 60 seconds. Scale: 0 to {max:0.#} Mbps.";
                details.Add(("Send", FormatMbps(s.NetSendMbps)));
                details.Add(("Receive", FormatMbps(s.NetRecvMbps)));
                details.Add(("Total", FormatMbps(s.NetMbps)));
                break;
            default:
                data = _hCpu; max = 100; color = Theme.Blue;
                title = "CPU";
                subtitle = TaskSampler.CpuName;
                value = $"{s.Cpu:0}%";
                axis = "% utilization over the last 60 seconds. Scale: 0 to 100%.";
                details.Add(("Utilization", $"{s.Cpu:0.#}%"));
                details.Add(("Processes", s.Processes.ToString()));
                details.Add(("Threads", s.Threads.ToString("N0")));
                details.Add(("Up time", Uptime(s.Uptime)));
                details.Add(("Logical processors", Environment.ProcessorCount.ToString()));
                details.Add(("Base speed", TaskSampler.CpuMhz > 0 ? $"{TaskSampler.CpuMhz / 1000.0:0.00} GHz" : "n/a"));
                break;
        }

        PerfTitle.Text = title;
        PerfSubtitle.Text = subtitle;
        PerfValue.Text = value;
        PerfAxisNote.Text = axis;
        DrawSeries(PerfCanvas, data, max, color, true);

        var g = new Grid { ColumnSpacing = 28, RowSpacing = 14 };
        for (int c = 0; c < 3; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int rows = (details.Count + 2) / 3;
        for (int r = 0; r < rows; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < details.Count; i++)
        {
            var cell = new StackPanel { Spacing = 0 };
            cell.Children.Add(new TextBlock { Text = details[i].Label, FontSize = 13, Opacity = 0.9 });
            cell.Children.Add(new TextBlock { Text = details[i].Value, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            Grid.SetRow(cell, i / 3);
            Grid.SetColumn(cell, i % 3);
            g.Children.Add(cell);
        }
        DetailsHost.Child = g;
    }
}
