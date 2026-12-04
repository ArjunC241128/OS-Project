using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SchedSim;

/// <summary>Contiguous memory allocation section: First Fit, Best Fit, Worst Fit.</summary>
public sealed partial class MemoryPage
{
    private bool _allocHasRun;

    private void Section_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        int i = SectionBox.SelectedIndex;
        ReplacementSection.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
        AllocSection.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
        AddressSection.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- inputs ----------
    private void AllocRandom_Click(object sender, RoutedEventArgs e)
    {
        int nb = _rng.Next(4, 7), nr = _rng.Next(4, 7);
        BlocksBox.Text = string.Join(" ", Enumerable.Range(0, nb).Select(_ => _rng.Next(2, 13) * 50));
        RequestsBox.Text = string.Join(" ", Enumerable.Range(0, nr).Select(_ => _rng.Next(4, 46) * 10));
        RunAlloc();
    }

    private void AllocReset_Click(object sender, RoutedEventArgs e)
    {
        BlocksBox.Text = "";
        RequestsBox.Text = "";
        AllocAlgoBox.SelectedIndex = 0;
        _allocHasRun = false;
        AllocResultCard.Visibility = Visibility.Collapsed;
        AllocProblemBar.IsOpen = false;
    }

    private void AllocRun_Click(object sender, RoutedEventArgs e) => RunAlloc();

    private void AllocAlgo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && _allocHasRun) RunAlloc();
    }

    private static List<int>? ParseSizes(string? text)
    {
        var list = new List<int>();
        foreach (Match m in Regex.Matches(text ?? "", @"\d+"))
        {
            if (!int.TryParse(m.Value, out int v) || v < 1 || v > 9999) return null;
            list.Add(v);
        }
        return list;
    }

    private void AllocProblem(string text)
    {
        AllocProblemBar.Message = text;
        AllocProblemBar.IsOpen = true;
        AllocResultCard.Visibility = Visibility.Collapsed;
        _allocHasRun = false;
    }

    // ---------- run ----------
    private void RunAlloc()
    {
        try
        {
            var blocks = ParseSizes(BlocksBox.Text);
            var reqs = ParseSizes(RequestsBox.Text);
            if (blocks == null || reqs == null) { AllocProblem("Sizes must be whole numbers from 1 to 9999 (in KB), separated by spaces or commas."); return; }
            if (blocks.Count == 0) { AllocProblem("Enter the free memory blocks first, for example: 100 500 200 300 600."); return; }
            if (blocks.Count > 10) { AllocProblem("Use at most 10 memory blocks."); return; }
            if (reqs.Count == 0) { AllocProblem("Enter at least one process request, for example: 212 417 112 426."); return; }
            if (reqs.Count > 12) { AllocProblem("Use at most 12 process requests."); return; }

            AllocProblemBar.IsOpen = false;
            _allocHasRun = true;
            AllocResultCard.Visibility = Visibility.Visible;

            int algo = Math.Max(0, AllocAlgoBox.SelectedIndex);
            var res = Allocator.Run(algo, blocks.ToArray(), reqs.ToArray());

            PlacedText.Text = $"{res.AllocatedCount} of {reqs.Count}";
            UsedText.Text = $"{res.UsedPercent:0.#}%";
            FreeText.Text = $"{100 - res.UsedPercent:0.#}%  ({res.FreeTotal} KB)";
            LargestText.Text = $"{res.LargestHole} KB";

            MapTitle.Text = $"Memory map after {Allocator.Names[algo]}";
            DrawMap(res);
            DrawLog(res);
            DrawAllocCompare(blocks.ToArray(), reqs.ToArray(), algo);
            AllocExplainText.Text = ExplainAlloc(res, algo);
        }
        catch (Exception ex)
        {
            AllocProblemBar.Message = "Error: " + ex.GetType().Name + " - " + ex.Message;
            AllocProblemBar.IsOpen = true;
        }
    }

    private void DrawMap(AllocResult res)
    {
        double scale = 880.0 / Math.Max(1, res.TotalMemory);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

        for (int i = 0; i < res.BlockSizes.Length; i++)
        {
            int size = res.BlockSizes[i];
            double w = Math.Max(70, size * scale);

            var bar = new Grid { Height = 46 };
            foreach (var (pid, psize) in res.Placed[i])
            {
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(psize, GridUnitType.Star) });
                var seg = new Border
                {
                    Background = Theme.Pid(pid),
                    BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.White),
                    BorderThickness = new Thickness(0, 0, 1, 0),
                    Child = new TextBlock
                    {
                        Text = $"P{pid}",
                        FontSize = 12,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.Clip,
                    },
                };
                Grid.SetColumn(seg, bar.ColumnDefinitions.Count - 1);
                bar.Children.Add(seg);
            }
            if (res.Free[i] > 0)
            {
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(res.Free[i], GridUnitType.Star) });
                var free = new Border
                {
                    Background = Theme.Tint(Theme.Gray, 70),
                    Child = new TextBlock
                    {
                        Text = res.Free[i].ToString(),
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.Clip,
                    },
                };
                Grid.SetColumn(free, bar.ColumnDefinitions.Count - 1);
                bar.Children.Add(free);
            }

            var outline = new Border
            {
                BorderBrush = Theme.Solid(Theme.Gray),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(6),
                Child = bar,
            };

            int used = size - res.Free[i];
            var col = new StackPanel { Spacing = 4, Width = w };
            col.Children.Add(new TextBlock { Text = $"Block {i + 1}: {size} KB", FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            col.Children.Add(outline);
            col.Children.Add(new TextBlock { Text = $"{100.0 * used / size:0}% used, {res.Free[i]} KB free", FontSize = 12, Opacity = 0.9, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(col);
        }
        MapHost.Child = row;
    }

    private void DrawLog(AllocResult res)
    {
        var g = new Grid { ColumnSpacing = 14, RowSpacing = 6 };
        double[] widths = { 70, 80, 120, 150, 560 };
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        for (int r = 0; r <= res.Events.Count; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        string[] heads = { "Process", "Request", "Placed in", "Hole before to after", "Why" };
        for (int c = 0; c < heads.Length; c++) Put(g, Label(heads[c]), 0, c);

        for (int i = 0; i < res.Events.Count; i++)
        {
            var ev = res.Events[i];
            bool failed = ev.Block < 0;
            Put(g, new TextBlock { Text = $"P{ev.Pid}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top }, i + 1, 0);
            Put(g, new TextBlock { Text = $"{ev.Size} KB", VerticalAlignment = VerticalAlignment.Top }, i + 1, 1);

            var placed = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 2, 8, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Background = Theme.Tint(failed ? Theme.Red : Theme.Green, 60),
                Child = new TextBlock { Text = failed ? "Not placed" : $"Block {ev.Block + 1}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
            };
            Put(g, placed, i + 1, 2);
            Put(g, new TextBlock { Text = failed ? "-" : $"{ev.HoleBefore} to {ev.HoleAfter} KB", VerticalAlignment = VerticalAlignment.Top }, i + 1, 3);
            Put(g, new TextBlock { Text = ev.Note, TextWrapping = TextWrapping.Wrap, Opacity = 0.95 }, i + 1, 4);
        }
        LogHost.Child = g;
    }

    private void DrawAllocCompare(int[] blocks, int[] reqs, int selected)
    {
        var all = Enumerable.Range(0, Allocator.Names.Length).Select(a => Allocator.Run(a, blocks, reqs)).ToList();
        int best = all.Max(r => r.AllocatedCount);
        bool allEqual = all.All(r => r.AllocatedCount == best);

        var g = new Grid { ColumnSpacing = 18, RowSpacing = 8 };
        double[] widths = { 190, 100, 100, 110, 130 };
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        for (int r = 0; r <= all.Count; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        string[] heads = { "Algorithm", "Placed", "Not placed", "Memory in use", "Largest hole left" };
        for (int c = 0; c < heads.Length; c++) Put(g, Label(heads[c]), 0, c);

        for (int i = 0; i < all.Count; i++)
        {
            var r = all[i];
            string name = Allocator.Names[i] + (i == selected ? "  (selected)" : "") + (!allEqual && r.AllocatedCount == best ? "  ★" : "");
            var weight = i == selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            Put(g, new TextBlock { Text = name, FontWeight = weight }, i + 1, 0);
            Put(g, new TextBlock { Text = $"{r.AllocatedCount} of {reqs.Length}" }, i + 1, 1);
            Put(g, new TextBlock { Text = r.FailedCount.ToString() }, i + 1, 2);
            Put(g, new TextBlock { Text = $"{r.UsedPercent:0.#}%" }, i + 1, 3);
            Put(g, new TextBlock { Text = $"{r.LargestHole} KB" }, i + 1, 4);
        }
        AllocCompareHost.Child = g;
    }

    private static string ExplainAlloc(AllocResult res, int algo)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{Allocator.Names[algo]} {Allocator.Rules[algo]}.");
        sb.AppendLine();
        sb.AppendLine($"{res.AllocatedCount} of {res.Events.Count} processes were placed. {res.UsedPercent:0.#}% of memory is in use; {res.FreeTotal} KB is free, and the largest single hole is {res.LargestHole} KB.");

        var failed = res.Events.Where(e => e.Block < 0).ToList();
        foreach (var f in failed)
        {
            if (res.FreeTotal >= f.Size)
                sb.AppendLine($"P{f.Pid} ({f.Size} KB) could not be placed even though {res.FreeTotal} KB is free: the free space is split into holes, and none is large enough. This is external fragmentation.");
            else
                sb.AppendLine($"P{f.Pid} ({f.Size} KB) could not be placed because there is not enough free memory at all.");
        }

        sb.Append(algo switch
        {
            0 => "First Fit is fast because it stops at the first match, but it tends to chop up the low addresses.",
            1 => "Best Fit wastes the least space on each placement, but it leaves many tiny holes that are hard to reuse.",
            _ => "Worst Fit leaves the biggest possible leftover hole, hoping it stays useful, but it breaks up the large blocks that big processes would need.",
        });
        return sb.ToString();
    }
}
