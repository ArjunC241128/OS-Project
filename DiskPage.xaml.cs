using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace SchedSim;

public sealed partial class DiskPage : Page
{
    private const int MaxRequests = 30;
    private bool _ready;
    private bool _hasRun;
    private readonly Random _rng = new();

    public DiskPage()
    {
        InitializeComponent();
        _ready = true;
    }

    // ---------- small helpers ----------
    private static void Put(Grid g, FrameworkElement el, int row, int col)
    {
        Grid.SetRow(el, row);
        Grid.SetColumn(el, col);
        g.Children.Add(el);
    }

    private static TextBlock Head(string text) => new()
    {
        Text = text,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        Opacity = 0.9,
    };

    private static Grid MakeTable(double[] widths, int rows)
    {
        var g = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        for (int r = 0; r < rows; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        return g;
    }

    // ---------- inputs ----------
    private int Size => double.IsNaN(SizeBox.Value) ? 0 : (int)Math.Round(SizeBox.Value);
    private int HeadPos => double.IsNaN(HeadBox.Value) ? 0 : (int)Math.Round(HeadBox.Value);
    private int Algo => Math.Max(0, AlgoBox.SelectedIndex);
    private bool Up => DirBox.SelectedIndex != 1;
    private bool CountJump => JumpCheck.IsChecked == true;

    private void Random_Click(object sender, RoutedEventArgs e)
    {
        int size = Size >= 2 ? Size : 200;
        SizeBox.Value = size;
        var set = new HashSet<int>();
        int n = Math.Min(8, size);
        while (set.Count < n) set.Add(_rng.Next(0, size));
        RequestsBox.Text = string.Join(" ", set.OrderBy(_ => _rng.Next()));
        HeadBox.Value = _rng.Next(0, size);
        RunSimulation();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        RequestsBox.Text = "";
        HeadBox.Value = 0;
        SizeBox.Value = 200;
        AlgoBox.SelectedIndex = 0;
        DirBox.SelectedIndex = 0;
        JumpCheck.IsChecked = true;
        _hasRun = false;
        ResultCard.Visibility = Visibility.Collapsed;
        ProblemBar.IsOpen = false;
    }

    private void Run_Click(object sender, RoutedEventArgs e) => RunSimulation();

    private void Param_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_ready && _hasRun) RunSimulation();
    }

    private void Algo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && _hasRun) RunSimulation();
    }

    private void Jump_Click(object sender, RoutedEventArgs e)
    {
        if (_ready && _hasRun) RunSimulation();
    }

    private void Problem(string text)
    {
        ProblemBar.Message = text;
        ProblemBar.IsOpen = true;
        ResultCard.Visibility = Visibility.Collapsed;
        _hasRun = false;
    }

    // ---------- run ----------
    private void RunSimulation()
    {
        try
        {
            int size = Size, head = HeadPos;
            if (size < 2) { Problem("Disk size must be at least 2 cylinders."); return; }

            var reqs = new List<int>();
            foreach (Match m in Regex.Matches(RequestsBox.Text ?? "", @"\d+"))
            {
                if (!int.TryParse(m.Value, out int v) || v >= size)
                {
                    Problem($"Every cylinder number must be between 0 and {size - 1} (the disk has {size} cylinders).");
                    return;
                }
                reqs.Add(v);
            }
            if (reqs.Count == 0) { Problem("Enter the request queue first, for example: 98 183 37 122 14 124 65 67."); return; }
            if (reqs.Count > MaxRequests) { Problem($"Use at most {MaxRequests} requests."); return; }
            if (head < 0 || head >= size) { Problem($"The head position must be between 0 and {size - 1}."); return; }

            ProblemBar.IsOpen = false;
            _hasRun = true;
            ResultCard.Visibility = Visibility.Visible;

            int algo = Algo;
            var arr = reqs.ToArray();
            var res = DiskSched.Run(algo, arr, head, size, Up, CountJump);

            TotalText.Text = $"{res.Total} cylinders";
            AvgText.Text = res.AvgSeek.ToString("0.##");
            ServedText.Text = $"{res.Served} of {arr.Length}";
            MaxText.Text = $"{res.MaxSeek}";

            string dirText = (algo >= 2) ? (Up ? ", moving toward higher cylinders first" : ", moving toward lower cylinders first") : "";
            ChartTitle.Text = $"Head movement: {DiskSched.Names[algo]}{dirText}";
            DrawPath(res, size);
            DrawMoves(res);
            DrawCompare(arr, head, size, algo);
            ExplainText.Text = Explain(res, algo, size);
        }
        catch (Exception ex)
        {
            ProblemBar.Message = "Error: " + ex.GetType().Name + " - " + ex.Message;
            ProblemBar.IsOpen = true;
        }
    }

    // ---------- path chart ----------
    private void DrawPath(DiskResult res, int size)
    {
        PathCanvas.Children.Clear();
        int n = res.Moves.Count;
        const double left = 30, plotW = 860, top = 36, rowH = 30;
        double X(int c) => left + c * plotW / (size - 1);
        double Y(int i) => top + i * rowH;

        PathCanvas.Width = left + plotW + 70;
        PathCanvas.Height = top + n * rowH + 24;

        var gridBrush = Theme.Tint(Theme.Gray, 70);
        for (int t = 0; t <= 5; t++)
        {
            int c = (int)Math.Round((size - 1) * t / 5.0);
            double x = X(c);
            PathCanvas.Children.Add(new Line { X1 = x, X2 = x, Y1 = top - 8, Y2 = PathCanvas.Height - 8, Stroke = gridBrush, StrokeThickness = 1 });
            var lbl = new TextBlock { Text = c.ToString(), FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            Canvas.SetLeft(lbl, x - 10);
            Canvas.SetTop(lbl, 6);
            PathCanvas.Children.Add(lbl);
        }

        var blue = Theme.Solid(Theme.Blue);
        var ochre = Theme.Solid(Theme.Ochre);
        var white = new SolidColorBrush(Microsoft.UI.Colors.White);

        for (int i = 0; i < n; i++)
        {
            var m = res.Moves[i];
            var line = new Line
            {
                X1 = X(m.From), Y1 = Y(i), X2 = X(m.To), Y2 = Y(i + 1),
                Stroke = m.Jump ? ochre : blue,
                StrokeThickness = 2,
            };
            if (m.Jump) line.StrokeDashArray = new DoubleCollection { 4, 3 };
            PathCanvas.Children.Add(line);
        }

        void Dot(int cyl, int row, Brush fill, Brush stroke, string text)
        {
            var d = new Ellipse { Width = 12, Height = 12, Fill = fill, Stroke = stroke, StrokeThickness = 2 };
            Canvas.SetLeft(d, X(cyl) - 6);
            Canvas.SetTop(d, Y(row) - 6);
            PathCanvas.Children.Add(d);
            var tb = new TextBlock { Text = text, FontSize = 12 };
            Canvas.SetLeft(tb, X(cyl) + 9);
            Canvas.SetTop(tb, Y(row) - 10);
            PathCanvas.Children.Add(tb);
        }

        Dot(res.Start, 0, Theme.Solid(Theme.Green), white, $"start {res.Start}");
        for (int i = 0; i < n; i++)
        {
            var m = res.Moves[i];
            if (m.Serves) Dot(m.To, i + 1, blue, white, m.To.ToString());
            else Dot(m.To, i + 1, white, ochre, m.To.ToString());
        }
    }

    // ---------- tables ----------
    private void DrawMoves(DiskResult res)
    {
        var g = MakeTable(new double[] { 50, 150, 130, 100, 480 }, res.Moves.Count + 2);
        string[] heads = { "Step", "Move", "Distance", "Result", "Why" };
        for (int c = 0; c < heads.Length; c++) Put(g, Head(heads[c]), 0, c);

        for (int i = 0; i < res.Moves.Count; i++)
        {
            var m = res.Moves[i];
            string dist = m.Jump && m.Dist == 0 && m.From != m.To ? "0 (jump not counted)" : m.Dist.ToString();
            string kind = m.Jump ? (m.Serves ? "Jump + serve" : "Jump") : m.Serves ? "Served" : "Disk edge";
            Put(g, new TextBlock { Text = (i + 1).ToString(), VerticalAlignment = VerticalAlignment.Top }, i + 1, 0);
            Put(g, new TextBlock { Text = $"{m.From}  to  {m.To}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top }, i + 1, 1);
            Put(g, new TextBlock { Text = dist, VerticalAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap }, i + 1, 2);
            Put(g, new TextBlock { Text = kind, VerticalAlignment = VerticalAlignment.Top }, i + 1, 3);
            Put(g, new TextBlock { Text = m.Note, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top }, i + 1, 4);
        }

        var total = new TextBlock { Text = $"Total head movement = {res.Total} cylinders", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
        Put(g, total, res.Moves.Count + 1, 0);
        Grid.SetColumnSpan(total, 5);
        MovesHost.Child = g;
    }

    private void DrawCompare(int[] reqs, int head, int size, int selected)
    {
        var all = Enumerable.Range(0, DiskSched.Names.Length)
                            .Select(a => DiskSched.Run(a, reqs, head, size, Up, CountJump)).ToList();
        int best = all.Min(r => r.Total);
        int worst = Math.Max(1, all.Max(r => r.Total));

        var g = MakeTable(new double[] { 200, 130, 130, 300 }, all.Count + 1);
        string[] heads = { "Algorithm", "Total movement", "Average seek", "" };
        for (int c = 0; c < heads.Length; c++) Put(g, Head(heads[c]), 0, c);

        for (int i = 0; i < all.Count; i++)
        {
            var r = all[i];
            string name = DiskSched.Names[i] + (i == selected ? "  (selected)" : "") + (r.Total == best ? "  ★" : "");
            var weight = i == selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            Put(g, new TextBlock { Text = name, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center }, i + 1, 0);
            Put(g, new TextBlock { Text = r.Total.ToString(), VerticalAlignment = VerticalAlignment.Center }, i + 1, 1);
            Put(g, new TextBlock { Text = r.AvgSeek.ToString("0.##"), VerticalAlignment = VerticalAlignment.Center }, i + 1, 2);
            Put(g, new Border
            {
                Height = 14,
                Width = Math.Max(4, 280.0 * r.Total / worst),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(7),
                Background = Theme.Solid(r.Total == best ? Theme.Green : Theme.Blue),
            }, i + 1, 3);
        }
        CompareHost.Child = g;
    }

    // ---------- explanation ----------
    private string Explain(DiskResult res, int algo, int size)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{DiskSched.Names[algo]} {DiskSched.Rules[algo]}.");
        sb.AppendLine();

        var terms = res.Moves.Where(m => m.Dist > 0 || !m.Jump).Select(m => $"|{m.To} - {m.From}|").ToList();
        string expr = terms.Count > 10 ? string.Join(" + ", terms.Take(10)) + " + ..." : string.Join(" + ", terms);
        sb.AppendLine($"Total head movement = {expr} = {res.Total} cylinders, an average of {res.AvgSeek:0.##} per request.");

        if (res.Moves.Any(m => m.Jump && m.Dist == 0 && m.From != m.To))
            sb.AppendLine("The return jump is not counted because 'Count return jump' is switched off. Many textbooks do count it; tick the box to see that total.");

        sb.Append(algo switch
        {
            0 => "FCFS is fair and simple, but the arm may swing back and forth across the disk, so its total movement is usually the largest.",
            1 => "SSTF usually moves much less than FCFS, but requests far from the head can wait a long time (starvation) if new close requests keep arriving.",
            2 => "SCAN avoids starvation because every request is reached within one sweep in each direction. Requests just behind the head wait for the whole return trip.",
            3 => "C-SCAN treats the disk like a circle, so waiting times are more uniform than SCAN. The price is the long return jump.",
            4 => "LOOK is SCAN without the useless trip to the empty end of the disk, so it is never worse than SCAN on the same queue.",
            _ => "C-LOOK is C-SCAN without travelling to the disk edges: it only goes as far as the last request, then jumps to the first one.",
        });
        return sb.ToString();
    }
}
