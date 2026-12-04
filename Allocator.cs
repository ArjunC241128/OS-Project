namespace SchedSim;

/// <summary>One placement decision. Block = -1 means no hole was large enough.</summary>
public record AllocEvent(int Pid, int Size, int Block, int HoleBefore, int HoleAfter, string Note);

public class AllocResult
{
    public string Algo { get; init; } = "";
    public int[] BlockSizes { get; init; } = Array.Empty<int>();
    public int[] Free { get; set; } = Array.Empty<int>();
    /// <summary>Processes placed in each block, in the order they were placed.</summary>
    public List<List<(int Pid, int Size)>> Placed { get; init; } = new();
    public List<AllocEvent> Events { get; } = new();

    public int TotalMemory => BlockSizes.Sum();
    public int FreeTotal => Free.Sum();
    public int LargestHole => Free.Length == 0 ? 0 : Free.Max();
    public int AllocatedCount => Events.Count(e => e.Block >= 0);
    public int FailedCount => Events.Count(e => e.Block < 0);
    public double UsedPercent => TotalMemory == 0 ? 0 : 100.0 * (TotalMemory - FreeTotal) / TotalMemory;
}

/// <summary>Contiguous memory allocation: First Fit, Best Fit and Worst Fit with hole splitting.</summary>
public static class Allocator
{
    public static readonly string[] Names = { "First Fit", "Best Fit", "Worst Fit" };

    public static readonly string[] Rules =
    {
        "takes the first hole (lowest address) that is big enough",
        "takes the smallest hole that is big enough",
        "takes the largest hole",
    };

    public static AllocResult Run(int algo, int[] blocks, int[] requests)
    {
        var free = (int[])blocks.Clone();
        var res = new AllocResult
        {
            Algo = Names[algo],
            BlockSizes = (int[])blocks.Clone(),
            Placed = blocks.Select(_ => new List<(int Pid, int Size)>()).ToList(),
        };

        for (int i = 0; i < requests.Length; i++)
        {
            int pid = i + 1, size = requests[i];
            var fits = Enumerable.Range(0, free.Length).Where(k => free[k] >= size).ToList();

            if (fits.Count == 0)
            {
                int largest = free.Length == 0 ? 0 : free.Max();
                string why = free.Sum() >= size
                    ? $"No single hole fits {size} KB (largest is {largest} KB), although {free.Sum()} KB is free in total: external fragmentation."
                    : $"Only {free.Sum()} KB is free in total, less than the {size} KB needed.";
                res.Events.Add(new AllocEvent(pid, size, -1, 0, 0, why));
                continue;
            }

            int pick = algo switch
            {
                0 => fits[0],
                1 => fits.OrderBy(k => free[k]).ThenBy(k => k).First(),
                _ => fits.OrderByDescending(k => free[k]).ThenBy(k => k).First(),
            };

            string list = string.Join(", ", fits.Select(k => $"{k + 1} ({free[k]} KB)"));
            int before = free[pick];
            free[pick] -= size;
            res.Placed[pick].Add((pid, size));
            res.Events.Add(new AllocEvent(pid, size, pick, before, free[pick],
                $"Holes that fit: {list}. {Names[algo]} {Rules[algo]}: block {pick + 1}."));
        }

        res.Free = free;
        return res;
    }
}
