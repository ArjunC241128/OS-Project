using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SchedSim;

public sealed partial class MemoryPage : Page
{
    private const int MaxRefs = 60;
    private const int MaxPages = 8;

    private bool _ready;
    private bool _hasRun;
    private bool _building;
    private readonly Random _rng = new();
    private NumberBox[] _pageFrameBoxes = Array.Empty<NumberBox>();

    private static readonly Windows.UI.Color Red = Theme.Red;
    private static readonly Windows.UI.Color Green = Theme.Green;
    private static readonly Windows.UI.Color Blue = Theme.Blue;

    private static readonly string[] Explain =
    {
        "FIFO evicts the page that has been in memory the longest, like a queue. It is simple, but it can throw out a page that is still heavily used.",
        "LRU evicts the page that has not been used for the longest time, assuming recent use predicts future use. It usually performs well but needs usage tracking.",
        "Optimal evicts the page that will not be needed for the longest time in the future. It gives the fewest possible faults, but it needs knowledge of the future, so real systems cannot use it. It is the benchmark to compare others against.",
        "Clock keeps a reference bit per frame and a rotating hand. A page with its bit set gets a second chance (the bit is cleared); the first page found with a clear bit is evicted. It approximates LRU cheaply.",
    };

    public MemoryPage()
    {
        InitializeComponent();
        _ready = true;
    }

    // ---------- helpers ----------
    private static SolidColorBrush Tint(Windows.UI.Color c, byte alpha = 52) =>
        new(Windows.UI.Color.FromArgb(alpha, c.R, c.G, c.B));

    private static SolidColorBrush Muted() => new(Windows.UI.Color.FromArgb(255, 0x3F, 0x46, 0x50));

    private static Border Cell(string text, SolidColorBrush? bg = null, bool bold = false, double w = 48, double fontSize = 14) => new()
    {
        Width = w,
        Height = 34,
        CornerRadius = new CornerRadius(6),
        Background = bg ?? new SolidColorBrush(Colors.Transparent),
        Child = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    private static void Put(Grid g, FrameworkElement el, int row, int col)
    {
        Grid.SetRow(el, row);
        Grid.SetColumn(el, col);
        g.Children.Add(el);
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        Opacity = 0.9,
    };

    private int Algo => Math.Max(0, AlgoBox.SelectedIndex);

    // ---------- inputs ----------
    private void Example1_Click(object sender, RoutedEventArgs e)
    {
        RefBox.Text = "7 0 1 2 0 3 0 4 2 3 0 3 2 1 2 0 1 7 0 1";
        FramesBox.Value = 3;
        RunSimulation();
    }

    private void Example2_Click(object sender, RoutedEventArgs e)
    {
        RefBox.Text = "1 2 3 4 1 2 5 1 2 3 4 5";
        FramesBox.Value = 3;
        AlgoBox.SelectedIndex = 0; // FIFO
        RunSimulation();
    }

    private void Random_Click(object sender, RoutedEventArgs e)
    {
        int len = _rng.Next(12, 21);
        var sb = new StringBuilder();
        for (int i = 0; i < len; i++) sb.Append(_rng.Next(0, 8)).Append(' ');
        RefBox.Text = sb.ToString().Trim();
        if (double.IsNaN(FramesBox.Value) || FramesBox.Value < 1) FramesBox.Value = 3;
        RunSimulation();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        RefBox.Text = "";
        FramesBox.Value = 0;
        AlgoBox.SelectedIndex = 0;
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

    private bool TryRead(out int[] refs, out int frames)
    {
        refs = Array.Empty<int>();
        frames = double.IsNaN(FramesBox.Value) ? 0 : (int)Math.Round(FramesBox.Value);

        var list = new List<int>();
        foreach (Match m in Regex.Matches(RefBox.Text ?? "", @"\d+"))
        {
            if (!int.TryParse(m.Value, out int v) || v > 99)
            {
                ShowProblem("Page numbers must be between 0 and 99.");
                return false;
            }
            list.Add(v);
        }

        if (list.Count == 0)
        {
            ShowProblem("Enter a page reference string first, for example: 7 0 1 2 0 3 0 4.");
            return false;
        }
        if (list.Count > MaxRefs)
        {
            ShowProblem($"Use at most {MaxRefs} page references.");
            return false;
        }
        if (frames < 1)
        {
            ShowProblem("Set the number of memory frames to at least 1.");
            return false;
        }

        refs = list.ToArray();
        ProblemBar.IsOpen = false;
        return true;
    }

    private void ShowProblem(string text)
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
            if (!TryRead(out var refs, out int nf)) return;

            int algo = Algo;
            var res = Pager.Run(algo, refs, nf);
            _hasRun = true;
            ResultCard.Visibility = Visibility.Visible;

            // metrics
            int total = refs.Length;
            FaultsText.Text = res.Faults.ToString();
            HitsText.Text = res.Hits.ToString();
            HitRatioText.Text = $"{100.0 * res.Hits / total:0.#}%";
            int used = res.Steps[^1].Frames.Count(x => x >= 0);
            FrameUseText.Text = $"{100.0 * used / nf:0}%";

            TraceTitle.Text = $"Step-by-step trace: {Pager.Names[algo]}, {nf} frame{(nf == 1 ? "" : "s")}";
            DrawTrace(res, nf);
            DrawCompare(refs, nf, algo);
            DrawSweep(refs, algo, nf);
            ExplainText.Text = BuildExplanation(res, refs, nf, algo);
        }
        catch (Exception ex)
        {
            ProblemBar.Message = "Error: " + ex.GetType().Name + " - " + ex.Message;
            ProblemBar.IsOpen = true;
        }
    }

    private void DrawTrace(PageResult res, int nf)
    {
        int n = res.Steps.Count;
        var g = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
        for (int i = 0; i < n; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        int rows = nf + 3; // reference, frames..., result, evicted
        for (int r = 0; r < rows; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Put(g, Label("Reference"), 0, 0);
        for (int k = 0; k < nf; k++) Put(g, Label($"Frame {k + 1}"), 1 + k, 0);
        Put(g, Label("Result"), nf + 1, 0);
        Put(g, Label("Evicted"), nf + 2, 0);

        for (int i = 0; i < n; i++)
        {
            var s = res.Steps[i];
            Put(g, Cell(s.Page.ToString(), bold: true), 0, i + 1);

            for (int k = 0; k < nf; k++)
            {
                int v = s.Frames[k];
                var bg = (s.Fault && v == s.Page) ? Tint(Blue, 90) : Tint(Muted().Color, 28);
                Put(g, Cell(v < 0 ? "" : v.ToString(), bg), 1 + k, i + 1);
            }

            Put(g, Cell(s.Fault ? "Fault" : "Hit", Tint(s.Fault ? Red : Green), bold: true, fontSize: 12), nf + 1, i + 1);
            Put(g, Cell(s.Evicted < 0 ? "-" : s.Evicted.ToString(), fontSize: 13), nf + 2, i + 1);
        }
        TraceHost.Child = g;
    }

    private void DrawCompare(int[] refs, int nf, int selected)
    {
        var results = Enumerable.Range(0, Pager.Names.Length).Select(a => Pager.Run(a, refs, nf)).ToList();
        int best = results.Min(r => r.Faults);
        int total = refs.Length;

        var g = new Grid { ColumnSpacing = 16, RowSpacing = 8 };
        double[] widths = { 200, 70, 70, 110, 260 };
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        for (int r = 0; r <= results.Count; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        string[] heads = { "Algorithm", "Faults", "Hits", "Fault rate", "" };
        for (int c = 0; c < heads.Length; c++) Put(g, Label(heads[c]), 0, c);

        for (int i = 0; i < results.Count; i++)
        {
            var r = results[i];
            string name = Pager.Names[i] + (i == selected ? "  (selected)" : "") + (r.Faults == best ? "  ★" : "");
            Put(g, new TextBlock { Text = name, FontWeight = i == selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center }, i + 1, 0);
            Put(g, new TextBlock { Text = r.Faults.ToString(), VerticalAlignment = VerticalAlignment.Center }, i + 1, 1);
            Put(g, new TextBlock { Text = r.Hits.ToString(), VerticalAlignment = VerticalAlignment.Center }, i + 1, 2);
            Put(g, new TextBlock { Text = $"{100.0 * r.Faults / total:0.#}%", VerticalAlignment = VerticalAlignment.Center }, i + 1, 3);
            Put(g, new Border
            {
                Height = 14,
                Width = Math.Max(4, 250.0 * r.Faults / total),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(r.Faults == best ? Green : Blue),
            }, i + 1, 4);
        }
        CompareHost.Child = g;
    }

    private void DrawSweep(int[] refs, int algo, int selectedFrames)
    {
        const int maxFrames = 7;
        var faults = new int[maxFrames + 1];
        for (int f = 1; f <= maxFrames; f++) faults[f] = Pager.Run(algo, refs, f).Faults;
        int maxF = Math.Max(1, faults.Skip(1).Max());

        SweepTitle.Text = $"Frames vs page faults: {Pager.Names[algo]}";

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        for (int f = 1; f <= maxFrames; f++)
        {
            var col = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom, Width = 52 };
            col.Children.Add(new TextBlock { Text = faults[f].ToString(), HorizontalAlignment = HorizontalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            col.Children.Add(new Border
            {
                Width = 34,
                Height = 12 + 108.0 * faults[f] / maxF,
                CornerRadius = new CornerRadius(6, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush(f == selectedFrames ? Green : Blue),
            });
            col.Children.Add(new TextBlock { Text = $"{f} frame{(f == 1 ? "" : "s")}", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.9 });
            row.Children.Add(col);
        }
        SweepHost.Child = row;

        int anomalyAt = -1;
        for (int f = 1; f < maxFrames; f++)
            if (faults[f + 1] > faults[f]) { anomalyAt = f; break; }

        SweepNote.Text = anomalyAt > 0
            ? $"Belady's anomaly: with {Pager.Names[algo]}, going from {anomalyAt} to {anomalyAt + 1} frames INCREASES page faults ({faults[anomalyAt]} to {faults[anomalyAt + 1]}). More memory made things worse. Only some algorithms (like FIFO) can do this; LRU and Optimal never do."
            : "More frames never increased the faults for this string. Belady's anomaly (more frames causing more faults) can happen with FIFO on some strings; try the Belady's anomaly example.";
    }

    private string BuildExplanation(PageResult res, int[] refs, int nf, int algo)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Explain[algo]);
        sb.AppendLine();
        sb.AppendLine($"For {refs.Length} references and {nf} frame{(nf == 1 ? "" : "s")}, {Pager.Names[algo]} had {res.Faults} fault{(res.Faults == 1 ? "" : "s")} and {res.Hits} hit{(res.Hits == 1 ? "" : "s")} (hit ratio {100.0 * res.Hits / refs.Length:0.#}%).");

        int distinct = refs.Distinct().Count();
        sb.AppendLine($"The string uses {distinct} different page{(distinct == 1 ? "" : "s")}, so at least {distinct} fault{(distinct == 1 ? "" : "s")} are unavoidable (the first use of each page).");
        int evictions = res.Steps.Count(s => s.Evicted >= 0);
        sb.Append($"Pages were evicted {evictions} time{(evictions == 1 ? "" : "s")}; every eviction after memory filled up is a replacement decision.");
        return sb.ToString();
    }

    // ---------- address translation ----------
    private int PageSize
    {
        get
        {
            var item = PageSizeBox.SelectedItem as ComboBoxItem;
            return int.TryParse(item?.Content as string, out int v) ? v : 1024;
        }
    }

    private void Translate_Param_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        TranslateBar.IsOpen = false;
        TranslateDetail.Text = "";
    }

    private void PageCount_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_ready || _building) return;
        int pages = double.IsNaN(PageCountBox.Value) ? 0 : (int)Math.Clamp(Math.Round(PageCountBox.Value), 0, MaxPages);
        BuildPageTable(pages);
        TranslateBar.IsOpen = false;
        TranslateDetail.Text = "";
    }

    private void BuildPageTable(int pages)
    {
        var boxes = new NumberBox[pages];
        var g = new Grid { ColumnSpacing = 12, RowSpacing = 6 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Put(g, Label("Page"), 0, 0);
        Put(g, Label("Frame"), 0, 1);

        for (int p = 0; p < pages; p++)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Put(g, new TextBlock { Text = $"Page {p}", VerticalAlignment = VerticalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }, p + 1, 0);
            var b = new NumberBox
            {
                Value = -1,
                Minimum = -1,
                Maximum = 255,
                Width = 110,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
            };
            boxes[p] = b;
            Put(g, b, p + 1, 1);
        }
        _pageFrameBoxes = boxes;
        PageTableHost.Child = pages == 0 ? null : g;
    }

    private void Translate_Click(object sender, RoutedEventArgs e)
    {
        int pages = _pageFrameBoxes.Length;
        if (pages == 0)
        {
            TranslateBar.Severity = InfoBarSeverity.Warning;
            TranslateBar.Title = "No page table";
            TranslateBar.Message = "Set 'Pages in process' to at least 1 and fill in the frame numbers first.";
            TranslateBar.IsOpen = true;
            TranslateDetail.Text = "";
            return;
        }

        int size = PageSize;
        long addr = double.IsNaN(LogicalBox.Value) ? 0 : (long)Math.Max(0, Math.Round(LogicalBox.Value));
        long pageNo = addr / size;
        long offset = addr % size;

        var sb = new StringBuilder();
        sb.AppendLine($"Page number = {addr} / {size} = {pageNo}");
        sb.AppendLine($"Offset = {addr} mod {size} = {offset}");

        if (pageNo >= pages)
        {
            TranslateBar.Severity = InfoBarSeverity.Error;
            TranslateBar.Title = "Invalid address";
            TranslateBar.Message = $"Page {pageNo} does not exist: the process has only {pages} page{(pages == 1 ? "" : "s")} (addresses 0 to {pages * (long)size - 1}). The OS would stop the process with a protection fault.";
            sb.Append("Result: address is outside the process's logical address space.");
        }
        else
        {
            int frame = double.IsNaN(_pageFrameBoxes[pageNo].Value) ? -1 : (int)Math.Round(_pageFrameBoxes[pageNo].Value);
            if (frame < 0)
            {
                TranslateBar.Severity = InfoBarSeverity.Warning;
                TranslateBar.Title = "Page fault";
                TranslateBar.Message = $"Page {pageNo} is not in memory. The OS must load it from disk into a free frame (or replace a page) and then retry the access.";
                sb.Append($"Page table[{pageNo}] = not in memory, so a page fault occurs.");
            }
            else
            {
                long physical = (long)frame * size + offset;
                TranslateBar.Severity = InfoBarSeverity.Success;
                TranslateBar.Title = $"Physical address = {physical}";
                TranslateBar.Message = $"Logical address {addr} is in page {pageNo}, which is stored in frame {frame}.";
                sb.AppendLine($"Page table[{pageNo}] = frame {frame}");
                sb.Append($"Physical address = {frame} x {size} + {offset} = {physical}");
            }
        }
        TranslateBar.IsOpen = true;
        TranslateDetail.Text = sb.ToString();
    }
}
