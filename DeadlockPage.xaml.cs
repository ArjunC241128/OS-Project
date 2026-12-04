using System.Collections.ObjectModel;
using System.Text;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SchedSim;

public sealed partial class DeadlockPage : Page
{
    private const int MaxP = 8, MaxR = 6;
    private const double CellW = 68;

    private int _n = 0, _m = 0;
    private readonly int[,] _alloc = new int[MaxP, MaxR];
    private readonly int[,] _max = new int[MaxP, MaxR];
    private readonly int[] _avail = new int[MaxR];

    private readonly TextBlock?[,] _needCells = new TextBlock?[MaxP, MaxR];
    private readonly TextBlock?[] _totalCells = new TextBlock?[MaxR];
    private NumberBox[] _requestBoxes = Array.Empty<NumberBox>();

    private bool _ready;
    private bool _building;
    private bool _hasRun;
    private int _pendingPid = -1;
    private int[]? _pendingReq;
    private readonly Random _rng = new();

    public ObservableCollection<StepRow> StepRows { get; } = new();

    private static readonly byte[][] Palette = Theme.Palette;

    public DeadlockPage()
    {
        InitializeComponent();
        RebuildAll();   // starts empty: 0 processes, 0 resources, all matrices zero
        _ready = true;
    }

    // ---------- small helpers ----------
    private static SolidColorBrush MutedBrush() => new(Windows.UI.Color.FromArgb(255, 0x3F, 0x46, 0x50));
    private static SolidColorBrush PidBrush(int pid)
    {
        var c = Palette[pid % Palette.Length];
        return new SolidColorBrush(Windows.UI.Color.FromArgb(255, c[0], c[1], c[2]));
    }

    private static int ToInt(double v) => double.IsNaN(v) ? 0 : (int)Math.Clamp(Math.Round(v), 0, 99);

    // ---------- examples ----------
    private void ExampleSafe_Click(object sender, RoutedEventArgs e) => LoadSafeExample(runNow: true);
    private void ExampleUnsafe_Click(object sender, RoutedEventArgs e) => LoadUnsafeExample(runNow: true);

    private void LoadSafeExample(bool runNow = false) => Load(
        new[] { new[] { 0, 1, 0 }, new[] { 2, 0, 0 }, new[] { 3, 0, 2 }, new[] { 2, 1, 1 }, new[] { 0, 0, 2 } },
        new[] { new[] { 7, 5, 3 }, new[] { 3, 2, 2 }, new[] { 9, 0, 2 }, new[] { 2, 2, 2 }, new[] { 4, 3, 3 } },
        new[] { 3, 3, 2 }, runNow);

    private void LoadUnsafeExample(bool runNow = false) => Load(
        new[] { new[] { 1, 0 }, new[] { 0, 1 }, new[] { 1, 1 }, new[] { 1, 1 } },
        new[] { new[] { 1, 1 }, new[] { 1, 1 }, new[] { 3, 3 }, new[] { 3, 3 } },
        new[] { 1, 0 }, runNow);

    private void Load(int[][] alloc, int[][] max, int[] avail, bool runNow)
    {
        Array.Clear(_alloc, 0, _alloc.Length);
        Array.Clear(_max, 0, _max.Length);
        Array.Clear(_avail, 0, _avail.Length);

        _n = alloc.Length;
        _m = avail.Length;
        for (int i = 0; i < _n; i++)
            for (int j = 0; j < _m; j++)
            {
                _alloc[i, j] = alloc[i][j];
                _max[i, j] = max[i][j];
            }
        for (int j = 0; j < _m; j++) _avail[j] = avail[j];

        _building = true;
        ProcBox.Value = _n;
        ResBox.Value = _m;
        _building = false;

        RebuildAll();
        if (runNow) RunCheck();
    }

    private void Randomize_Click(object sender, RoutedEventArgs e)
    {
        Array.Clear(_alloc, 0, _alloc.Length);
        Array.Clear(_max, 0, _max.Length);
        Array.Clear(_avail, 0, _avail.Length);

        for (int i = 0; i < _n; i++)
            for (int j = 0; j < _m; j++)
            {
                _max[i, j] = _rng.Next(1, 8);
                _alloc[i, j] = _rng.Next(0, _max[i, j] + 1);
            }
        for (int j = 0; j < _m; j++) _avail[j] = _rng.Next(0, 5);

        RebuildAll();
        RunCheck();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Array.Clear(_alloc, 0, _alloc.Length);
        Array.Clear(_max, 0, _max.Length);
        Array.Clear(_avail, 0, _avail.Length);
        _hasRun = false;
        ResultCard.Visibility = Visibility.Collapsed;
        ProblemBar.IsOpen = false;
        RequestBar.IsOpen = false;
        ApplyGrantButton.Visibility = Visibility.Collapsed;
        _pendingReq = null;
        RebuildAll();
    }

    private void Count_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_ready || _building) return;
        if (double.IsNaN(ProcBox.Value) || double.IsNaN(ResBox.Value)) return;

        _n = (int)Math.Clamp(Math.Round(ProcBox.Value), 0, MaxP);
        _m = (int)Math.Clamp(Math.Round(ResBox.Value), 0, MaxR);
        RebuildAll();
        if (_hasRun) RunCheck();
    }

    private void Check_Click(object sender, RoutedEventArgs e) => RunCheck();

    // ---------- building the matrices ----------
    private void RebuildAll()
    {
        _building = true;

        AllocHost.Child = MakeGrid(_n, _m, i => $"P{i}", (i, j) => MakeBox(_alloc, i, j), 40);
        MaxHost.Child = MakeGrid(_n, _m, i => $"P{i}", (i, j) => MakeBox(_max, i, j), 40);

        NeedHost.Child = MakeGrid(_n, _m, i => $"P{i}", (i, j) =>
        {
            var t = new TextBlock
            {
                Width = CellW,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 15,
            };
            _needCells[i, j] = t;
            return t;
        }, 40);

        AvailHost.Child = MakeGrid(2, _m, i => i == 0 ? "Avail" : "Total", (i, j) =>
        {
            if (i == 0)
            {
                var b = NewBox(_avail[j]);
                int col = j;
                b.ValueChanged += (s, a) =>
                {
                    if (_building) return;
                    if (double.IsNaN(s.Value)) { s.Value = 0; return; }
                    _avail[col] = ToInt(s.Value);
                    OnDataChanged();
                };
                return b;
            }
            var t = new TextBlock
            {
                Width = CellW,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 15,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            };
            _totalCells[j] = t;
            return t;
        }, 52);

        // request panel
        int keep = Math.Max(0, ReqProcessBox.SelectedIndex);
        ReqProcessBox.Items.Clear();
        for (int i = 0; i < _n; i++) ReqProcessBox.Items.Add($"P{i}");
        ReqProcessBox.SelectedIndex = Math.Min(keep, _n - 1);

        var boxes = new NumberBox[_m];
        RequestHost.Child = MakeGrid(1, _m, _ => "Request", (i, j) =>
        {
            boxes[j] = NewBox(0);
            return boxes[j];
        }, 70);
        _requestBoxes = boxes;

        _building = false;
        RefreshNeed();
    }

    private static NumberBox NewBox(int value) => new()
    {
        Value = value,
        Minimum = 0,
        Maximum = 99,
        Width = CellW,
        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
    };

    private NumberBox MakeBox(int[,] data, int i, int j)
    {
        var b = NewBox(data[i, j]);
        b.ValueChanged += (s, a) =>
        {
            if (_building) return;
            if (double.IsNaN(s.Value)) { s.Value = 0; return; }
            data[i, j] = ToInt(s.Value);
            OnDataChanged();
        };
        return b;
    }

    private static Grid MakeGrid(int rows, int cols, Func<int, string> rowLabel,
                                 Func<int, int, FrameworkElement> cell, double headerWidth)
    {
        var g = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(headerWidth) });
        for (int j = 0; j < cols; j++)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellW) });
        for (int r = 0; r <= rows; r++)
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int j = 0; j < cols; j++)
        {
            var h = new TextBlock
            {
                Text = Banker.Res(j),
                HorizontalAlignment = HorizontalAlignment.Center,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Opacity = 0.9,
            };
            Grid.SetRow(h, 0);
            Grid.SetColumn(h, j + 1);
            g.Children.Add(h);
        }

        for (int i = 0; i < rows; i++)
        {
            var rl = new TextBlock
            {
                Text = rowLabel(i),
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            };
            Grid.SetRow(rl, i + 1);
            Grid.SetColumn(rl, 0);
            g.Children.Add(rl);

            for (int j = 0; j < cols; j++)
            {
                var c = cell(i, j);
                Grid.SetRow(c, i + 1);
                Grid.SetColumn(c, j + 1);
                g.Children.Add(c);
            }
        }
        return g;
    }

    private void RefreshNeed()
    {
        for (int i = 0; i < _n; i++)
            for (int j = 0; j < _m; j++)
            {
                var t = _needCells[i, j];
                if (t == null) continue;
                int need = _max[i, j] - _alloc[i, j];
                t.Text = need.ToString();
                if (need < 0) t.Foreground = new SolidColorBrush(Colors.OrangeRed);
                else t.ClearValue(TextBlock.ForegroundProperty);
            }

        for (int j = 0; j < _m; j++)
        {
            var t = _totalCells[j];
            if (t == null) continue;
            int total = _avail[j];
            for (int i = 0; i < _n; i++) total += _alloc[i, j];
            t.Text = total.ToString();
        }
    }

    private void OnDataChanged()
    {
        RefreshNeed();
        _pendingReq = null;
        ApplyGrantButton.Visibility = Visibility.Collapsed;
        RequestBar.IsOpen = false;
        if (_hasRun) RunCheck();
    }

    // ---------- safety check ----------
    private List<string> Validate()
    {
        var problems = new List<string>();
        for (int i = 0; i < _n; i++)
            for (int j = 0; j < _m; j++)
                if (_max[i, j] < _alloc[i, j])
                    problems.Add($"P{i}: maximum claim for {Banker.Res(j)} ({_max[i, j]}) is smaller than what it already holds ({_alloc[i, j]}).");
        return problems;
    }

    private bool ShowProblems(List<string> problems)
    {
        if (problems.Count == 0)
        {
            ProblemBar.IsOpen = false;
            return false;
        }
        string text = string.Join("\n", problems.Take(4));
        if (problems.Count > 4) text += $"\n...and {problems.Count - 4} more.";
        ProblemBar.Message = text;
        ProblemBar.IsOpen = true;
        return true;
    }

    private void RunCheck()
    {
        try
        {
            if (_n == 0 || _m == 0)
            {
                ResultCard.Visibility = Visibility.Collapsed;
                ProblemBar.Message = "Set the number of processes and resource types first, then enter Allocation, Max and Available.";
                ProblemBar.IsOpen = true;
                return;
            }
            if (ShowProblems(Validate()))
            {
                ResultCard.Visibility = Visibility.Collapsed;
                return;
            }

            var need = Banker.ComputeNeed(_alloc, _max, _n, _m);
            var result = Banker.CheckSafety(_alloc, need, _avail, _n, _m);
            _hasRun = true;
            ShowResult(result, need);
        }
        catch (Exception ex)
        {
            ProblemBar.Message = "Error: " + ex.GetType().Name + " - " + ex.Message;
            ProblemBar.IsOpen = true;
        }
    }

    private void ShowResult(BankerResult r, int[,] need)
    {
        ResultCard.Visibility = Visibility.Visible;
        bool safe = r.Safe;

        var accent = safe
            ? Theme.Green
            : Theme.Red;
        StatusCard.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(40, accent.R, accent.G, accent.B));
        StatusCard.BorderBrush = new SolidColorBrush(accent);
        StatusIcon.Text = safe ? "\u2713" : "\u2715";
        StatusTitle.Text = safe ? "The system is in a SAFE state" : "The system is in an UNSAFE state";
        StatusDetail.Text = safe
            ? "There is an order in which every process can finish, so deadlock can be avoided."
            : "No safe sequence exists. If the stuck processes now ask for their maximum needs, they can wait for each other forever (deadlock).";

        // sequence chips
        SequenceTitle.Text = safe ? "SAFE SEQUENCE" : "PROCESSES THAT CAN STILL FINISH (IN THIS ORDER)";
        SequencePanel.Children.Clear();
        if (r.Sequence.Count == 0)
            SequencePanel.Children.Add(new TextBlock { Text = "None: no process can even start.", Opacity = 0.9 });
        else
            AddChips(SequencePanel, r.Sequence, arrows: true, danger: false);

        StuckTitle.Visibility = safe ? Visibility.Collapsed : Visibility.Visible;
        StuckPanel.Visibility = safe ? Visibility.Collapsed : Visibility.Visible;
        StuckPanel.Children.Clear();
        if (!safe) AddChips(StuckPanel, r.Stuck, arrows: false, danger: true);

        // step table
        StepRows.Clear();
        for (int k = 0; k < r.Steps.Count; k++)
        {
            var s = r.Steps[k];
            StepRows.Add(new StepRow
            {
                Step = (k + 1).ToString(),
                Process = $"P{s.Pid}",
                Check = $"Need {Banker.Vec(s.Need)} ≤ Work {Banker.Vec(s.WorkBefore)}: yes",
                WorkAfter = $"{Banker.Vec(s.WorkBefore)} + Allocation {Banker.Vec(s.Alloc)} = {Banker.Vec(s.WorkAfter)}",
            });
        }
        if (!safe)
        {
            StepRows.Add(new StepRow
            {
                Step = "X",
                Process = string.Join(", ", r.Stuck.Select(p => "P" + p)),
                Check = $"No remaining process has Need ≤ Work {Banker.Vec(r.FinalWork)}",
                WorkAfter = "The algorithm stops here.",
            });
        }

        // plain-language explanation
        var sb = new StringBuilder();
        if (safe)
        {
            sb.Append("Every process can finish one after another. Work starts as the Available vector and grows each time a process returns its allocation, so every later process finds enough resources. ");
            sb.Append("A safe state does not mean no process will ever wait; it means the OS always has a way out. This is why the OS only grants a request if the new state is still safe.");
        }
        else
        {
            foreach (int p in r.Stuck)
            {
                var shorts = new List<string>();
                var needRow = new int[_m];
                for (int j = 0; j < _m; j++)
                {
                    needRow[j] = need[p, j];
                    if (need[p, j] > r.FinalWork[j])
                        shorts.Add($"{Banker.Res(j)} (needs {need[p, j]}, at most {r.FinalWork[j]} can be free)");
                }
                sb.AppendLine($"P{p} still needs {Banker.Vec(needRow)} but at most {Banker.Vec(r.FinalWork)} can ever become free. It is short on {string.Join(", ", shorts)}.");
            }
            sb.Append("To recover, the OS would have to preempt resources, abort a stuck process, or avoid reaching this state by refusing risky requests.");
        }
        ExplainText.Text = sb.ToString();
    }

    private void AddChips(StackPanel panel, List<int> pids, bool arrows, bool danger)
    {
        var red = new SolidColorBrush(Theme.Red);
        for (int k = 0; k < pids.Count; k++)
        {
            if (k > 0 && arrows)
                panel.Children.Add(new FontIcon { Glyph = "", FontSize = 14, VerticalAlignment = VerticalAlignment.Center });

            panel.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(16, 6, 16, 6),
                Background = danger ? red : PidBrush(pids[k]),
                Child = new TextBlock
                {
                    Text = $"P{pids[k]}",
                    Foreground = new SolidColorBrush(Colors.White),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                },
            });
        }
    }

    // ---------- resource request ----------
    private void TestRequest_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            int pid = ReqProcessBox.SelectedIndex;
            if (pid < 0 || pid >= _n || _m == 0) return;

            if (ShowProblems(Validate())) return;

            var req = new int[_m];
            for (int j = 0; j < _m; j++) req[j] = ToInt(_requestBoxes[j].Value);

            _pendingReq = null;
            ApplyGrantButton.Visibility = Visibility.Collapsed;

            if (req.All(x => x == 0))
            {
                RequestBar.Severity = InfoBarSeverity.Informational;
                RequestBar.Title = "Enter a request";
                RequestBar.Message = "Type how many instances of each resource the process is asking for.";
                RequestBar.IsOpen = true;
                return;
            }

            var res = Banker.Request(pid, req, _alloc, _max, _avail, _n, _m);

            string message = res.Message;
            if (res.Outcome == RequestOutcome.Unsafe && res.Safety != null && res.Safety.Stuck.Count > 0)
                message += " With this allocation these processes could never finish: " +
                           string.Join(", ", res.Safety.Stuck.Select(p => "P" + p)) + ".";

            switch (res.Outcome)
            {
                case RequestOutcome.Granted:
                    RequestBar.Severity = InfoBarSeverity.Success;
                    RequestBar.Title = $"P{pid} {Banker.Vec(req)}: granted";
                    _pendingPid = pid;
                    _pendingReq = req;
                    ApplyGrantButton.Visibility = Visibility.Visible;
                    break;
                case RequestOutcome.MustWait:
                    RequestBar.Severity = InfoBarSeverity.Warning;
                    RequestBar.Title = $"P{pid} {Banker.Vec(req)}: must wait";
                    break;
                case RequestOutcome.ExceedsMax:
                    RequestBar.Severity = InfoBarSeverity.Error;
                    RequestBar.Title = $"P{pid} {Banker.Vec(req)}: error";
                    break;
                default:
                    RequestBar.Severity = InfoBarSeverity.Error;
                    RequestBar.Title = $"P{pid} {Banker.Vec(req)}: denied (unsafe)";
                    break;
            }
            RequestBar.Message = message;
            RequestBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            RequestBar.Severity = InfoBarSeverity.Error;
            RequestBar.Title = "Error";
            RequestBar.Message = ex.GetType().Name + " - " + ex.Message;
            RequestBar.IsOpen = true;
        }
    }

    private void ApplyGrant_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingReq == null || _pendingPid < 0) return;

        for (int j = 0; j < _m; j++)
        {
            _alloc[_pendingPid, j] += _pendingReq[j];
            _avail[j] -= _pendingReq[j];
        }

        int pid = _pendingPid;
        _pendingReq = null;
        ApplyGrantButton.Visibility = Visibility.Collapsed;

        RebuildAll();
        RunCheck();

        RequestBar.Severity = InfoBarSeverity.Success;
        RequestBar.Title = "Allocation updated";
        RequestBar.Message = $"P{pid} now holds the requested resources. The matrices above show the new state.";
        RequestBar.IsOpen = true;
    }
}
