using System.Collections.ObjectModel;
using System.Text;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;

namespace SchedSim;

public sealed partial class SchedulingPage : Page
{
    private enum Mode { Fcfs, Sjf, Srtf, RoundRobin, Priority, Hybrid }

    public ObservableCollection<ProcessRow> Rows { get; } = new();
    public ObservableCollection<ResultRow> ResultRows { get; } = new();
    public ObservableCollection<CompareRow> CompareRows { get; } = new();
    public ObservableCollection<ResourceRow> ResourceRows { get; } = new();
    public ObservableCollection<string> Log { get; } = new();

    private Mode _mode = Mode.RoundRobin;
    private bool ShowsPriority => _mode is Mode.Priority or Mode.Hybrid;
    // starvation is only meaningful when some processes can be overtaken for a long time
    private bool ShowsStarvation => _mode != Mode.RoundRobin && _mode != Mode.Fcfs;
    private bool UsesQuantum => _mode is Mode.RoundRobin or Mode.Hybrid;
    private bool _ready;
    private bool _hasRun;
    private SimResult? _last;
    private Dictionary<int, string> _names = new();
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _playTimer;
    private readonly Random _rng = new();

    // Gantt blocks (kept so playback can reveal them over time)
    private readonly List<Border> _blocks = new();
    private readonly List<int> _blockStarts = new();
    private readonly List<double> _blockOpacity = new();
    private Border? _marker;

    // Simulated resource profile per process (not entered by the user)
    private readonly double _totalRamMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024.0);
    private int _profileSeed = 1;
    private readonly Dictionary<int, (double Mem, double Disk)> _profiles = new();

    private static readonly byte[][] Palette = Theme.Palette;

    public SchedulingPage()
    {
        InitializeComponent();

        // Starts empty with every value at zero; a fresh page is created each time the lab is opened.

        _ready = true;
        ApplyAlgorithmUi();
    }

    // stop the playback timer when the user leaves this page
    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        StopPlayback();
        base.OnNavigatedFrom(e);
    }

    // ---------- x:Bind helpers ----------
    public string FormatInt(double v) => ((int)v).ToString();

    // ---------- Fixed brushes (theme resources can't be looked up from code) ----------
    private static SolidColorBrush IdleBrush() => new(Windows.UI.Color.FromArgb(255, 0xE4, 0xE1, 0xD8));
    private static SolidColorBrush MutedTextBrush() => new(Windows.UI.Color.FromArgb(255, 0x3F, 0x46, 0x50));
    private static SolidColorBrush GridBrush() => new(Windows.UI.Color.FromArgb(60, 0x80, 0x88, 0x92));
    private static SolidColorBrush SwitchBrush() => new(Windows.UI.Color.FromArgb(255, 0xB2, 0x4A, 0x2B));

    private static SolidColorBrush StateBrush(string state) => state switch
    {
        "Running" => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x2F, 0x7D, 0x5B)),
        "Ready" => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x94, 0x64, 0x14)),
        "Terminated" => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x5B, 0x6B, 0xA8)),
        _ => new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x7A, 0x80, 0x8A)),
    };

    private static SolidColorBrush BrushFor(int pid)
    {
        var c = Palette[(pid - 1) % Palette.Length];
        return new SolidColorBrush(Windows.UI.Color.FromArgb(255, c[0], c[1], c[2]));
    }

    private string LabelOf(int pid) =>
        _names.TryGetValue(pid, out var n) && !string.IsNullOrWhiteSpace(n) ? $"P{pid} {n}" : $"P{pid}";

    // ---------- Algorithm switch ----------
    private static readonly string[] AlgoNotes =
    {
        "Runs processes strictly in arrival order, each to completion. Simple and fair by arrival, but one long job makes everyone behind it wait (convoy effect).",
        "Among the processes that have arrived, runs the one with the shortest burst, to completion. Gives a low average waiting time, but long jobs can be passed over again and again.",
        "Preemptive SJF: whenever a process arrives with less time remaining than the running one, it takes the CPU. Lowest average waiting time of these algorithms, but long jobs can starve.",
        "Each process runs for at most one quantum, then goes to the back of the queue. Fair and responsive; the quantum sets the balance.",
        "Runs the most urgent process (lowest number) first. Choose preemptive or non-preemptive, and optionally add aging.",
        "Most urgent priority first; processes with the same priority take Round Robin turns using the quantum.",
    };

    private void AlgoBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _mode = (Mode)Math.Max(0, AlgoBox.SelectedIndex);
        ApplyAlgorithmUi();
        LiveRerun();
    }

    private void ApplyAlgorithmUi()
    {
        QuantumCard.Visibility = UsesQuantum ? Visibility.Visible : Visibility.Collapsed;
        PriorityCard.Visibility = ShowsPriority ? Visibility.Visible : Visibility.Collapsed;
        PreemptiveSwitch.Visibility = _mode == Mode.Priority ? Visibility.Visible : Visibility.Collapsed;
        PriorityHeader.Visibility = ShowsPriority ? Visibility.Visible : Visibility.Collapsed;
        AlgoNote.Text = AlgoNotes[(int)_mode];
        foreach (var r in Rows)
            r.PriorityVisibility = ShowsPriority ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- Process list ----------
    private void CountBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_ready || double.IsNaN(sender.Value)) return;
        int n = (int)Math.Clamp(Math.Round(sender.Value), 0, 12);

        while (Rows.Count > n) Rows.RemoveAt(Rows.Count - 1);
        while (Rows.Count < n)
        {
            int pid = Rows.Count + 1;
            Rows.Add(new ProcessRow(pid, 0, 0, 0)
            {
                PriorityVisibility = ShowsPriority ? Visibility.Visible : Visibility.Collapsed
            });
        }
    }

    private void Randomize_Click(object sender, RoutedEventArgs e)
    {
        var vis = ShowsPriority ? Visibility.Visible : Visibility.Collapsed;
        int n = Rows.Count;
        if (n == 0) { StatusText.Text = "Set the number of processes first."; return; }
        Rows.Clear();
        for (int i = 1; i <= n; i++)
            Rows.Add(new ProcessRow(i, _rng.Next(0, 8), _rng.Next(1, 10), _rng.Next(1, 6)) { PriorityVisibility = vis });
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        StopPlayback();
        _last = null;
        _hasRun = false;
        ResultRows.Clear();
        CompareRows.Clear();
        ResourceRows.Clear();
        Log.Clear();
        GanttCanvas.Children.Clear();
        AxisCanvas.Children.Clear();
        LegendPanel.Children.Clear();
        _blocks.Clear();
        _blockStarts.Clear();
        _blockOpacity.Clear();
        _marker = null;
        InsightBar.IsOpen = false;
        VerdictText.Text = "";
        SystemText.Text = "";
        TimeText.Text = "t = 0";
        AvgWaitText.Text = AvgTatText.Text = AvgRespText.Text = CpuUtilText.Text = SwitchText.Text = "-";
        SwitchSubText.Text = "";
        StatusText.Text = "Set up your processes, then press Run.";
    }

    // ---------- Live updates when a setting changes after a run ----------
    private void Param_Changed(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e) => LiveRerun();
    private void Param_Toggled(object sender, RoutedEventArgs e) => LiveRerun();

    private void LiveRerun()
    {
        if (!_ready || !_hasRun) return;
        try { RunSimulation(false); }
        catch (Exception ex) { StatusText.Text = "Error: " + ex.GetType().Name + " - " + ex.Message; }
    }

    // ---------- Run ----------
    private static int Clean(double v, int min) => double.IsNaN(v) ? min : Math.Max(min, (int)Math.Round(v));

    private void Run_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            RunSimulation(true);
        }
        catch (Exception ex)
        {
            // show the problem instead of closing the window
            StatusText.Text = "Error: " + ex.GetType().Name + " - " + ex.Message;
        }
    }

    private void RunSimulation(bool animate)
    {
        if (Rows.Count == 0)
        {
            StatusText.Text = "Set the number of processes above (at least 1), then enter their times.";
            return;
        }

        var bad = Rows.FirstOrDefault(r => double.IsNaN(r.Burst) || r.Burst < 1);
        if (bad != null)
        {
            StatusText.Text = $"Enter a burst time of at least 1 for {bad.Label}.";
            return;
        }

        var inputs = Rows
            .Select(r => new ProcessInput(r.Pid, Clean(r.Arrival, 0), Clean(r.Burst, 1), Clean(r.Priority, 0), r.Name ?? ""))
            .ToList();

        const int cost = 0; // context-switch cost removed: switches are free
        int q = (int)QuantumSlider.Value;
        bool aging = AgingSwitch.IsOn;
        int step = (int)AgingStepSlider.Value;
        string ageTag = aging ? " with aging" : "";

        SimResult result;
        string title;
        switch (_mode)
        {
            case Mode.Fcfs:
                result = Scheduler.Fcfs(inputs);
                title = "First Come, First Served (FCFS)";
                break;
            case Mode.Sjf:
                result = Scheduler.Sjf(inputs);
                title = "Shortest Job First (non-preemptive)";
                break;
            case Mode.Srtf:
                result = Scheduler.Srtf(inputs);
                title = "Shortest Remaining Time First (preemptive)";
                break;
            case Mode.Priority:
                bool pre = PreemptiveSwitch.IsOn;
                result = Scheduler.Priority(inputs, pre, cost, aging, step);
                title = (pre ? "Priority (preemptive)" : "Priority (non-preemptive)") + ageTag;
                break;
            case Mode.Hybrid:
                result = Scheduler.Hybrid(inputs, q, cost, aging, step);
                title = $"Hybrid: Priority + Round Robin, quantum {q}" + ageTag;
                break;
            default:
                result = Scheduler.RoundRobin(inputs, q, cost);
                title = $"Round Robin, quantum {q}";
                break;
        }

        _hasRun = true;
        Show(result, title, inputs, cost, animate);
    }

    private void Show(SimResult result, string title, List<ProcessInput> inputs, int cost, bool animate)
    {
        _last = result;
        _names = inputs.ToDictionary(i => i.Pid, i => i.Name);
        var res = result.Results;
        bool play = animate && AnimateSwitch.IsOn;

        AvgWaitText.Text = result.AvgWaiting.ToString("F2");
        AvgTatText.Text = result.AvgTurnaround.ToString("F2");
        AvgRespText.Text = result.AvgResponse.ToString("F2");
        CpuUtilText.Text = result.CpuUtilization.ToString("F1") + " %";
        SwitchText.Text = result.ContextSwitches.ToString();
        SwitchSubText.Text = "times the CPU changed process";
        StatusText.Text = $"{title}, finished at t = {result.TotalTime}";

        var starvedPids = result.Starved.Select(s => s.Pid).ToHashSet();

        ResultRows.Clear();
        foreach (var r in res)
        {
            ResultRows.Add(new ResultRow
            {
                Label = LabelOf(r.Pid) + (ShowsStarvation && starvedPids.Contains(r.Pid) ? "  ⚠" : ""),
                Brush = BrushFor(r.Pid),
                Arrival = r.Arrival,
                Burst = r.Burst,
                PriorityText = ShowsPriority ? r.Priority.ToString() : "-",
                Completion = r.Completion,
                Turnaround = r.Turnaround,
                Waiting = r.Waiting,
                Response = r.Response,
            });
        }

        Log.Clear();
        foreach (var s in result.Segments.Where(x => !string.IsNullOrEmpty(x.Note)))
            Log.Add($"t = {s.Start}:  {s.Note}");

        UpdateInsight(result);
        BuildLegend(res, cost > 0);
        DrawGantt(result, hide: play);

        // time scrubber: restart from 0 for a fresh animated run, otherwise keep the position
        TimeSlider.Maximum = Math.Max(1, result.TotalTime);
        if (play) TimeSlider.Value = 0;
        else TimeSlider.Value = Math.Min(TimeSlider.Value, TimeSlider.Maximum);
        UpdateResources();

        BuildCompare(inputs, cost);

        if (play) StartPlayback(fromStart: true);
        else StopPlayback();
    }

    // ---------- Insight bar (starvation / fairness) ----------
    private void UpdateInsight(SimResult result)
    {
        var starved = result.Starved;
        string who = string.Join(", ", starved.Select(s => LabelOf(s.Pid)));
        string agingTip = AgingSwitch.IsOn
            ? "Aging is on but its interval may be too long; try a smaller value."
            : "Turn on Aging so waiting processes gradually become more urgent.";

        if (_mode == Mode.RoundRobin)
        {
            InsightBar.Severity = InfoBarSeverity.Informational;
            InsightBar.Title = "Round Robin cannot starve a process";
            InsightBar.Message = $"Every process gets the CPU within one full round. The price: more context switches ({result.ContextSwitches} here) and a longer turnaround for long jobs. Move the quantum slider and the results update live.";
        }
        else if (_mode == Mode.Fcfs)
        {
            var longest = result.Results.OrderByDescending(r => r.Burst).First();
            InsightBar.Severity = InfoBarSeverity.Informational;
            InsightBar.Title = "FCFS: arrival order decides everything";
            InsightBar.Message = $"{LabelOf(longest.Pid)} has the longest burst ({longest.Burst}). Any short process that arrives just behind a long one has to wait for it to finish (the convoy effect). Compare with SJF or SRTF in the table below.";
        }
        else if ((_mode == Mode.Sjf || _mode == Mode.Srtf) && starved.Count > 0)
        {
            InsightBar.Severity = InfoBarSeverity.Warning;
            InsightBar.Title = "Long jobs can starve";
            InsightBar.Message = $"{who} waited at least {Scheduler.StarvationFactor}x their own run time because shorter jobs kept going first. SJF and SRTF have no aging, so a steady stream of short jobs can delay a long one indefinitely.";
        }
        else if (_mode == Mode.Sjf || _mode == Mode.Srtf)
        {
            InsightBar.Severity = InfoBarSeverity.Success;
            InsightBar.Title = _mode == Mode.Srtf ? "Shortest remaining time first" : "Shortest job first";
            InsightBar.Message = "Short jobs finish quickly, which keeps the average waiting time low. No process was starved with these inputs; add a long job and several late short arrivals to see it happen.";
        }
        else if (starved.Count > 0)
        {
            InsightBar.Severity = InfoBarSeverity.Warning;
            InsightBar.Title = "Starvation risk";
            InsightBar.Message = $"{who} waited at least {Scheduler.StarvationFactor}x their own run time while more urgent work kept the CPU. " + agingTip;
        }
        else if (_mode == Mode.Hybrid)
        {
            InsightBar.Severity = InfoBarSeverity.Success;
            InsightBar.Title = "Urgent first, equals share fairly";
            InsightBar.Message = "Hybrid runs the most urgent priority first, and processes with the same priority take Round Robin turns, so equal processes are treated fairly. Lower priorities can still wait; Aging protects them.";
        }
        else
        {
            InsightBar.Severity = InfoBarSeverity.Success;
            InsightBar.Title = "No starvation";
            InsightBar.Message = AgingSwitch.IsOn
                ? "No process waited unreasonably long. Switch Aging off to see what happens without it."
                : "Every process got the CPU in reasonable time with these inputs. Add late, urgent arrivals to see starvation appear.";
        }
        InsightBar.IsOpen = true;
    }

    // ---------- Compare algorithms ----------
    private static CompareRow ToRow(string name, SimResult r) => new()
    {
        Name = name,
        AvgWait = r.AvgWaiting.ToString("F2"),
        AvgTat = r.AvgTurnaround.ToString("F2"),
        AvgResp = r.AvgResponse.ToString("F2"),
        Switches = r.ContextSwitches.ToString(),
        Util = r.CpuUtilization.ToString("F1") + " %",
    };

    private void BuildCompare(List<ProcessInput> inputs, int cost)
    {
        int q = (int)QuantumSlider.Value;
        bool aging = AgingSwitch.IsOn;
        int step = (int)AgingStepSlider.Value;
        string ageTag = aging ? " + aging" : "";

        var rr = Scheduler.RoundRobin(inputs, q, cost);
        var pp = Scheduler.Priority(inputs, true, cost, aging, step);
        var pn = Scheduler.Priority(inputs, false, cost, aging, step);
        var hy = Scheduler.Hybrid(inputs, q, cost, aging, step);

        var entries = new List<(string Name, SimResult R)>
        {
            ("FCFS", Scheduler.Fcfs(inputs)),
            ("SJF (non-preemptive)", Scheduler.Sjf(inputs)),
            ("SRTF (preemptive)", Scheduler.Srtf(inputs)),
            ($"Round Robin (quantum {q})", rr),
            ("Priority, preemptive" + ageTag, pp),
            ("Priority, non-preemptive" + ageTag, pn),
            ($"Hybrid priority + RR (q={q})" + ageTag, hy),
        };

        CompareRows.Clear();
        foreach (var entry in entries) CompareRows.Add(ToRow(entry.Name, entry.R));

        var bestWait = entries.MinBy(x => x.R.AvgWaiting);
        var bestResp = entries.MinBy(x => x.R.AvgResponse);
        var fewestSw = entries.MinBy(x => x.R.ContextSwitches);

        var urgent = inputs.OrderBy(i => i.Priority).ThenBy(i => i.Arrival).ThenBy(i => i.Pid).First();
        int urgRr = rr.Results.First(x => x.Pid == urgent.Pid).Response;
        int urgPp = pp.Results.First(x => x.Pid == urgent.Pid).Response;
        int urgHy = hy.Results.First(x => x.Pid == urgent.Pid).Response;

        var sb = new StringBuilder();
        sb.Append($"Lowest average waiting: {bestWait.Name}. Fastest first response: {bestResp.Name}. Fewest context switches: {fewestSw.Name}.");
        sb.Append($"  The most urgent process ({LabelOf(urgent.Pid)}) first gets the CPU after {urgRr} unit(s) under Round Robin, {urgPp} under preemptive priority and {urgHy} under Hybrid.");
        var starvedPrio = pp.Starved.Select(s => LabelOf(s.Pid)).ToList();
        if (starvedPrio.Count > 0)
            sb.Append($"  The price of pure priority: {string.Join(", ", starvedPrio)} waited a very long time (starvation risk).");
        sb.Append("  Rule of thumb: SJF and SRTF minimize average waiting (but can starve long jobs), FCFS is simplest (but short jobs queue behind long ones), Round Robin favors responsiveness for everyone, priority favors urgent work, and Hybrid gives urgent work first while equals take fair turns.");
        VerdictText.Text = sb.ToString();
    }

    private void ZoomSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_ready && _last != null) DrawGantt(_last, hide: false);
    }

    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        if (_last == null) return;
        DrawGantt(_last, hide: true);
        StartPlayback(fromStart: true);
    }

    private void BuildLegend(List<ProcessResult> res, bool showSwitch)
    {
        LegendPanel.Children.Clear();
        foreach (var r in res)
            LegendPanel.Children.Add(Chip(BrushFor(r.Pid), LabelOf(r.Pid)));
        LegendPanel.Children.Add(Chip(IdleBrush(), "Idle"));
        if (showSwitch) LegendPanel.Children.Add(Chip(SwitchBrush(), "Context switch"));
    }

    private static StackPanel Chip(Brush brush, string text)
    {
        var chip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        chip.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = brush });
        chip.Children.Add(new TextBlock { Text = text, FontSize = 12 });
        return chip;
    }

    private void DrawGantt(SimResult result, bool hide)
    {
        GanttCanvas.Children.Clear();
        AxisCanvas.Children.Clear();
        _blocks.Clear();
        _blockStarts.Clear();
        _blockOpacity.Clear();

        double scale = ZoomSlider.Value;
        double width = result.TotalTime * scale + 24;
        GanttCanvas.Width = width;
        AxisCanvas.Width = width;

        var times = new SortedSet<int> { 0 };

        foreach (var s in result.Segments)
        {
            bool idle = s.Pid == 0;
            bool sw = s.Pid < 0;

            var label = new TextBlock
            {
                Text = idle ? "idle" : sw ? "" : $"P{s.Pid}",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = idle ? MutedTextBrush() : new SolidColorBrush(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            double target = idle ? 0.35 : 1.0;
            var block = new Border
            {
                Width = Math.Max(4, (s.End - s.Start) * scale - 3),
                Height = sw ? 30 : 52,
                CornerRadius = new CornerRadius(8),
                Background = idle ? IdleBrush() : sw ? SwitchBrush() : BrushFor(s.Pid),
                Opacity = hide ? 0 : target,
                Child = label,
            };
            block.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(260) };

            string tip = idle ? $"CPU idle: {s.Start} to {s.End}"
                : sw ? $"Context switch (overhead): {s.Start} to {s.End}"
                : $"{LabelOf(s.Pid)}: {s.Start} to {s.End}  ({s.End - s.Start} units)";
            ToolTipService.SetToolTip(block, tip);

            Canvas.SetLeft(block, s.Start * scale);
            Canvas.SetTop(block, sw ? 14 : 3);
            GanttCanvas.Children.Add(block);
            _blocks.Add(block);
            _blockStarts.Add(s.Start);
            _blockOpacity.Add(target);
            times.Add(s.Start);
            times.Add(s.End);
        }

        foreach (int tm in times)
        {
            var tb = new TextBlock { Text = tm.ToString(), FontSize = 12, Foreground = MutedTextBrush() };
            Canvas.SetLeft(tb, tm * scale - 3);
            AxisCanvas.Children.Add(tb);
        }

        // vertical "now" marker that follows the time slider
        _marker = new Border
        {
            Width = 2,
            Height = 58,
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(230, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(1),
            IsHitTestVisible = false,
        };
        GanttCanvas.Children.Add(_marker);
        MoveMarker();
    }

    private void MoveMarker()
    {
        if (_marker == null) return;
        Canvas.SetLeft(_marker, TimeSlider.Value * ZoomSlider.Value - 1);
    }

    // ---------- Playback (moves time forward; reveals Gantt blocks as they start) ----------
    private void RevealUpTo(int t)
    {
        for (int i = 0; i < _blocks.Count; i++)
            if (_blockStarts[i] <= t) _blocks[i].Opacity = _blockOpacity[i];
    }

    private void StartPlayback(bool fromStart)
    {
        StopPlayback();
        if (_last == null) return;
        if (fromStart || TimeSlider.Value >= TimeSlider.Maximum) TimeSlider.Value = 0;
        RevealUpTo((int)TimeSlider.Value);

        _playTimer = DispatcherQueue.CreateTimer();
        _playTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(60, 1000 - SpeedSlider.Value));
        _playTimer.IsRepeating = true;
        _playTimer.Tick += (timer, _) =>
        {
            if (TimeSlider.Value >= TimeSlider.Maximum)
            {
                RevealUpTo(int.MaxValue);
                StopPlayback();
                return;
            }
            TimeSlider.Value += 1;
            RevealUpTo((int)TimeSlider.Value);
        };
        _playTimer.Start();
        PlayText.Text = "Pause";
    }

    private void StopPlayback()
    {
        _playTimer?.Stop();
        _playTimer = null;
        PlayText.Text = "Play";
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_last == null) return;
        if (_playTimer != null) StopPlayback();
        else StartPlayback(fromStart: false);
    }

    private void TimeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!_ready) return;
        UpdateResources();
    }

    // ---------- Task-Manager-style resource view ----------
    private (double Mem, double Disk) ProfileFor(int pid)
    {
        if (!_profiles.TryGetValue(pid, out var p))
        {
            var rng = new Random(pid * 7919 + _profileSeed * 104729);
            double mem = Math.Round(1.5 + rng.NextDouble() * 7.5, 1);  // 1.5 .. 9 % of RAM
            double disk = 5 + rng.Next(0, 66);                          // 5 .. 70 % disk activity
            p = (mem, disk);
            _profiles[pid] = p;
        }
        return p;
    }

    private void Reprofile_Click(object sender, RoutedEventArgs e)
    {
        _profileSeed++;
        _profiles.Clear();
        UpdateResources();
    }

    private void UpdateResources()
    {
        MoveMarker();
        if (_last == null) return;

        int t = (int)TimeSlider.Value;
        TimeText.Text = $"t = {t}";

        double memSum = 0, diskNow = 0;
        ResourceRows.Clear();
        foreach (var r in _last.Results)
        {
            bool onCpu = _last.Segments.Any(s => s.Pid == r.Pid && s.Start <= t && t < s.End);
            string state = r.Arrival > t ? "New"
                : r.Completion <= t ? "Terminated"
                : onCpu ? "Running" : "Ready";

            var prof = ProfileFor(r.Pid);
            double cpuTime = _last.Segments
                .Where(s => s.Pid == r.Pid && s.Start < t)
                .Sum(s => Math.Min(s.End, t) - s.Start);
            double share = t > 0 ? 100.0 * cpuTime / t : 0;

            double mem = (state == "Ready" || state == "Running") ? prof.Mem : 0;   // loaded in RAM
            double disk = state == "Running" ? prof.Disk : 0;                       // only active on the CPU
            memSum += mem;
            diskNow += disk;

            ResourceRows.Add(new ResourceRow
            {
                Label = LabelOf(r.Pid),
                Brush = BrushFor(r.Pid),
                StateText = state,
                StateBrush = StateBrush(state),
                CpuNowText = state == "Running" ? "100 %" : "0 %",
                CpuShareText = $"{share:F1} %",
                CpuShareValue = share,
                MemText = mem > 0 ? $"{mem:F1} %  ({mem / 100.0 * _totalRamMb:F0} MB)" : "0 %",
                MemValue = mem,
                DiskText = $"{disk:F0} %",
                DiskValue = disk,
            });
        }

        var segNow = _last.Segments.FirstOrDefault(s => s.Start <= t && t < s.End);
        string cpuLine = segNow == null ? "All processes have finished."
            : segNow.Pid > 0 ? $"CPU is running {LabelOf(segNow.Pid)}."
            : segNow.Pid == 0 ? "CPU is idle: nothing has arrived yet."
            : "CPU is switching context (pure overhead).";
        double busy = _last.Segments.Where(s => s.Pid > 0 && s.Start < t).Sum(s => Math.Min(s.End, t) - s.Start);
        double usedSoFar = t > 0 ? 100.0 * busy / t : 0;

        SystemText.Text = $"{cpuLine}   CPU used so far: {usedSoFar:F1} % of elapsed time   |   Memory in use: {memSum:F1} % of {_totalRamMb:F0} MB   |   Disk activity: {Math.Min(100, diskNow):F0} %";
    }

    // ---------- Export ----------
    private static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    private void CopyCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_last == null)
        {
            StatusText.Text = "Run a simulation first, then copy the results.";
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("Process,Name,Arrival,Burst,Priority,Completion,Turnaround,Waiting,Response");
        foreach (var r in _last.Results)
        {
            _names.TryGetValue(r.Pid, out var name);
            sb.AppendLine($"P{r.Pid},{Csv(name ?? "")},{r.Arrival},{r.Burst},{r.Priority},{r.Completion},{r.Turnaround},{r.Waiting},{r.Response}");
        }

        var pkg = new DataPackage();
        pkg.SetText(sb.ToString());
        Clipboard.SetContent(pkg);
        StatusText.Text = "Results copied to the clipboard as CSV. Paste them into Excel or a report.";
    }
}
