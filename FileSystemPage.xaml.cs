using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SchedSim;

public sealed partial class FileSystemPage : Page
{
    private const int MaxFiles = 12;
    private static readonly Regex Pair = new(@"([A-Za-z][A-Za-z0-9_.\-]*)\s*[:= ]\s*(\d+)");
    private static readonly Regex NameOnly = new(@"[A-Za-z][A-Za-z0-9_.\-]*");

    private bool _ready, _hasRun;
    private readonly Random _rng = new();

    public FileSystemPage()
    {
        InitializeComponent();
        _ready = true;
    }

    // ---------- helpers ----------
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

    private int Total => double.IsNaN(DiskBox.Value) ? 0 : (int)Math.Round(DiskBox.Value);
    private int Method => Math.Max(0, MethodBox.SelectedIndex);

    // ---------- inputs ----------
    private void Random_Click(object sender, RoutedEventArgs e)
    {
        int total = Total >= 8 ? Total : 32;
        DiskBox.Value = total;

        var files = new List<(string, int)>();
        int used = 0;
        for (int i = 0; i < 5; i++)
        {
            int size = _rng.Next(2, 7);
            if (used + size > total - 6) break;
            files.Add(((char)('A' + i) + "", size));
            used += size;
        }
        if (files.Count < 3) { files.Clear(); files.Add(("A", 3)); files.Add(("B", 2)); files.Add(("C", 3)); }

        FilesBox.Text = string.Join(", ", files.Select(f => $"{f.Item1} {f.Item2}"));
        var del = new List<(string, int)> { files[1] };
        if (files.Count >= 4) del.Add(files[3]);
        DeleteBox.Text = string.Join(", ", del.Select(d => d.Item1));
        LaterBox.Text = $"{(char)('A' + files.Count)} {del.Sum(d => d.Item2)}";
        RunSimulation();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        FilesBox.Text = "";
        DeleteBox.Text = "";
        LaterBox.Text = "";
        DiskBox.Value = 32;
        MethodBox.SelectedIndex = 0;
        _hasRun = false;
        ResultCard.Visibility = Visibility.Collapsed;
        ProblemBar.IsOpen = false;
    }

    private void Run_Click(object sender, RoutedEventArgs e) => RunSimulation();

    private void Param_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_ready && _hasRun) RunSimulation();
    }

    private void Method_Changed(object sender, SelectionChangedEventArgs e)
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

    private static List<(string Name, int Size)> ParsePairs(string? text) =>
        Pair.Matches(text ?? "").Select(m => (m.Groups[1].Value, int.Parse(m.Groups[2].Value))).ToList();

    // ---------- run ----------
    private void RunSimulation()
    {
        try
        {
            int total = Total;
            if (total < 8) { Problem("The disk needs at least 8 blocks."); return; }

            var creates = ParsePairs(FilesBox.Text);
            var later = ParsePairs(LaterBox.Text);
            var deletes = NameOnly.Matches(DeleteBox.Text ?? "").Select(m => m.Value).ToList();

            if (creates.Count == 0) { Problem("Enter at least one file to create, for example: A 5, B 3, C 4, D 2 (a name, then its size in blocks)."); return; }
            if (creates.Count + later.Count > MaxFiles) { Problem($"Use at most {MaxFiles} files."); return; }

            var all = creates.Concat(later).ToList();
            if (all.Any(f => f.Size < 1 || f.Size > total)) { Problem($"Every file size must be between 1 and {total} blocks."); return; }
            var dup = all.GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dup != null) { Problem($"The file name '{dup.Key}' is used twice. Give every file its own name."); return; }

            ProblemBar.IsOpen = false;
            _hasRun = true;
            ResultCard.Visibility = Visibility.Visible;

            int method = Method;
            var res = FsSim.Run(method, total, creates, deletes, later);

            FilesText.Text = res.Files.Count.ToString();
            UsedText.Text = $"{res.UsedPercent:0.#}%";
            RunText.Text = $"{res.LargestRun} of {res.FreeBlocks} free";
            FailedText.Text = res.Failed.ToString();

            MapTitle.Text = $"Disk map after all steps: {FsSim.Names[method]} allocation";
            MapHint.Text = method == 1
                ? "Each colored block belongs to one file. The arrow shows which block the file continues in (the pointer stored inside the block). Grey blocks are free."
                : method == 2
                    ? "Each colored block belongs to one file. The block marked 'index' holds the list of that file's data blocks. Grey blocks are free."
                    : "Each colored block belongs to one file, and a file always occupies one unbroken run. Grey blocks are free.";

            DrawMap(res);
            DrawLog(res);
            DrawFiles(res);
            DrawCompare(total, creates, deletes, later, method);
            ExplainText.Text = Explain(res, method);
        }
        catch (Exception ex)
        {
            ProblemBar.Message = "Error: " + ex.GetType().Name + " - " + ex.Message;
            ProblemBar.IsOpen = true;
        }
    }

    // ---------- disk map ----------
    private void DrawMap(FsResult res)
    {
        int total = res.Total;
        int cols = total <= 40 ? 8 : 10;
        int rows = (total + cols - 1) / cols;
        var byId = res.Files.ToDictionary(f => f.Id);

        var g = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        for (int c = 0; c < cols; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        for (int r = 0; r < rows; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var white = new SolidColorBrush(Microsoft.UI.Colors.White);
        for (int b = 0; b < total; b++)
        {
            int o = res.Owner[b];
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            Border cell;

            if (o < 0)
            {
                stack.Children.Add(new TextBlock { Text = "free", FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center });
                stack.Children.Add(new TextBlock { Text = $"#{b}", FontSize = 12, Opacity = 0.9, HorizontalAlignment = HorizontalAlignment.Center });
                cell = new Border
                {
                    Height = 48, CornerRadius = new CornerRadius(6), Child = stack,
                    Background = Theme.Tint(Theme.Gray, 35),
                    BorderBrush = Theme.Tint(Theme.Gray, 140), BorderThickness = new Thickness(1),
                };
            }
            else
            {
                var f = byId[o];
                bool isIndex = f.IndexBlock == b;
                string name = f.Name.Length > 8 ? f.Name[..8] : f.Name;
                string bottom = $"#{b}";
                if (isIndex) bottom += " index";
                else if (res.Method == "Linked")
                {
                    int pos = f.Blocks.IndexOf(b);
                    bottom += pos >= 0 && pos < f.Blocks.Count - 1 ? $" → {f.Blocks[pos + 1]}" : " → end";
                }
                stack.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = white, HorizontalAlignment = HorizontalAlignment.Center });
                stack.Children.Add(new TextBlock { Text = bottom, FontSize = 12, Foreground = white, HorizontalAlignment = HorizontalAlignment.Center });
                cell = new Border
                {
                    Height = 48, CornerRadius = new CornerRadius(6), Child = stack,
                    Background = Theme.Pid(f.Id),
                    BorderBrush = isIndex ? new SolidColorBrush(Microsoft.UI.Colors.Black) : Theme.Pid(f.Id),
                    BorderThickness = new Thickness(isIndex ? 3 : 1),
                };
            }
            Put(g, cell, b / cols, b % cols);
        }
        MapHost.Child = g;
    }

    // ---------- tables ----------
    private void DrawLog(FsResult res)
    {
        var g = MakeTable(new double[] { 50, 150, 90, 650 }, res.Events.Count + 1);
        string[] heads = { "Step", "Action", "Result", "Details" };
        for (int c = 0; c < heads.Length; c++) Put(g, Head(heads[c]), 0, c);

        for (int i = 0; i < res.Events.Count; i++)
        {
            var ev = res.Events[i];
            string action = ev.Op == "Create" ? $"Create {ev.Name} ({ev.Size} blocks)" : $"Delete {ev.Name}";
            Put(g, new TextBlock { Text = (i + 1).ToString(), VerticalAlignment = VerticalAlignment.Top }, i + 1, 0);
            Put(g, new TextBlock { Text = action, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap }, i + 1, 1);
            Put(g, new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 2, 8, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Background = Theme.Tint(ev.Ok ? Theme.Green : Theme.Red, 60),
                Child = new TextBlock { Text = ev.Ok ? "Done" : "Failed", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
            }, i + 1, 2);
            Put(g, new TextBlock { Text = ev.Note, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top }, i + 1, 3);
        }
        LogHost.Child = g;
    }

    private void DrawFiles(FsResult res)
    {
        if (res.Files.Count == 0)
        {
            FilesHost.Child = new TextBlock { Text = "No files are left on the disk." };
            return;
        }

        var g = MakeTable(new double[] { 100, 80, 520, 190 }, res.Files.Count + 1);
        string[] heads = { "File", "Size", res.Method == "Contiguous" ? "Blocks (start and length)" : res.Method == "Linked" ? "Chain of blocks" : "Index block and data blocks", "Reads to reach the last block" };
        for (int c = 0; c < heads.Length; c++) Put(g, Head(heads[c]), 0, c);

        for (int i = 0; i < res.Files.Count; i++)
        {
            var f = res.Files[i];
            string where = res.Method switch
            {
                "Contiguous" => $"start {f.Blocks[0]}, length {f.Size}  (blocks {f.Blocks[0]} to {f.Blocks[^1]})",
                "Linked" => FsSim.Chain(f),
                _ => $"index {f.IndexBlock}  |  data: {string.Join(", ", f.Blocks)}",
            };
            Put(g, new TextBlock { Text = f.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top }, i + 1, 0);
            Put(g, new TextBlock { Text = f.Size.ToString(), VerticalAlignment = VerticalAlignment.Top }, i + 1, 1);
            Put(g, new TextBlock { Text = where, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top }, i + 1, 2);
            Put(g, new TextBlock { Text = res.ReadsToLast(f).ToString(), VerticalAlignment = VerticalAlignment.Top }, i + 1, 3);
        }
        FilesHost.Child = g;
    }

    private void DrawCompare(int total, List<(string Name, int Size)> creates, List<string> deletes,
                             List<(string Name, int Size)> later, int selected)
    {
        var all = Enumerable.Range(0, FsSim.Names.Length).Select(m => FsSim.Run(m, total, creates, deletes, later)).ToList();

        var g = MakeTable(new double[] { 180, 110, 90, 120, 140, 190 }, all.Count + 1);
        string[] heads = { "Method", "Files stored", "Failed", "Disk in use", "Largest free run", "Avg reads to last block" };
        for (int c = 0; c < heads.Length; c++) Put(g, Head(heads[c]), 0, c);

        for (int i = 0; i < all.Count; i++)
        {
            var r = all[i];
            string name = FsSim.Names[i] + (i == selected ? "  (selected)" : "");
            var weight = i == selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            Put(g, new TextBlock { Text = name, FontWeight = weight }, i + 1, 0);
            Put(g, new TextBlock { Text = r.Files.Count.ToString() }, i + 1, 1);
            Put(g, new TextBlock { Text = r.Failed.ToString() }, i + 1, 2);
            Put(g, new TextBlock { Text = $"{r.UsedPercent:0.#}%" }, i + 1, 3);
            Put(g, new TextBlock { Text = $"{r.LargestRun} of {r.FreeBlocks} free" }, i + 1, 4);
            Put(g, new TextBlock { Text = r.AvgReadsToLast.ToString("0.#") }, i + 1, 5);
        }
        CompareHost.Child = g;
    }

    // ---------- explanation ----------
    private static string Explain(FsResult res, int method)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{FsSim.Names[method]} allocation {FsSim.Rules[method]}.");
        sb.AppendLine();
        sb.AppendLine($"{res.Files.Count} file(s) are on the disk and {res.UsedPercent:0.#}% of the blocks are in use. {res.FreeBlocks} block(s) are free, and the longest free run is {res.LargestRun}.");

        foreach (var ev in res.Events.Where(e => !e.Ok && e.Op == "Create"))
            sb.AppendLine($"Creating {ev.Name} ({ev.Size} blocks) failed: {ev.Note}");

        sb.Append(method switch
        {
            0 => "Contiguous allocation is the fastest to read, because the address of any block is simply start + offset (one disk read). The price is external fragmentation: deleting files leaves holes, and a new file can fail even when enough blocks are free in total.",
            1 => "Linked allocation never suffers external fragmentation, because any free block can be used. The price is speed and space: to reach block k you must follow k pointers (k + 1 reads), and every block gives up some bytes to its pointer. One damaged pointer loses the rest of the file.",
            _ => "Indexed allocation also avoids external fragmentation and gives direct access: read the index block, then the wanted block (2 reads). The price is one extra block per file for the index, and a single index block limits how large a file can be.",
        });
        return sb.ToString();
    }
}
