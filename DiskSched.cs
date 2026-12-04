namespace SchedSim;

/// <summary>One head movement. Serves = a request is completed at To. Jump = return jump (C-SCAN / C-LOOK).</summary>
public record DiskMove(int From, int To, int Dist, bool Serves, bool Jump, string Note);

public class DiskResult
{
    public string Algo { get; init; } = "";
    public int Start { get; init; }
    public List<DiskMove> Moves { get; } = new();
    public int Total => Moves.Sum(m => m.Dist);
    public int Served => Moves.Count(m => m.Serves);
    public int MaxSeek => Moves.Count == 0 ? 0 : Moves.Max(m => m.Dist);
    public double AvgSeek => Served == 0 ? 0 : (double)Total / Served;
}

/// <summary>Disk scheduling: FCFS, SSTF, SCAN, C-SCAN, LOOK and C-LOOK.</summary>
public static class DiskSched
{
    public static readonly string[] Names = { "FCFS", "SSTF", "SCAN (elevator)", "C-SCAN", "LOOK", "C-LOOK" };

    public static readonly string[] Rules =
    {
        "serves requests strictly in the order they arrived",
        "always serves the request closest to the current head position",
        "sweeps in one direction to the end of the disk, then reverses",
        "sweeps in one direction to the end, jumps back to the other end and sweeps the same way again",
        "sweeps like SCAN but reverses at the last request instead of the disk end",
        "sweeps like C-SCAN but only travels as far as the last request, then jumps to the first",
    };

    private record Stop(int Pos, bool Serves, bool Jump, string Note);

    public static DiskResult Run(int algo, int[] reqs, int head, int size, bool up, bool countJump)
    {
        var stops = algo switch
        {
            0 => Fcfs(reqs),
            1 => Sstf(reqs, head, up),
            _ => Sweep(algo, reqs, head, size, up),
        };

        var res = new DiskResult { Algo = Names[algo], Start = head };
        int cur = head;
        foreach (var s in stops)
        {
            int dist = Math.Abs(s.Pos - cur);
            if (s.Jump && !countJump) dist = 0;
            res.Moves.Add(new DiskMove(cur, s.Pos, dist, s.Serves, s.Jump, s.Note));
            cur = s.Pos;
        }
        return res;
    }

    private static List<Stop> Fcfs(int[] reqs) =>
        reqs.Select(r => new Stop(r, true, false, "next request in arrival order")).ToList();

    private static List<Stop> Sstf(int[] reqs, int head, bool up)
    {
        var left = reqs.ToList();
        var stops = new List<Stop>();
        int cur = head;
        while (left.Count > 0)
        {
            int best = left
                .OrderBy(r => Math.Abs(r - cur))
                // on equal distance, prefer the cylinder in the chosen direction
                .ThenBy(r => (up ? r >= cur : r <= cur) ? 0 : 1)
                .ThenBy(r => r)
                .First();
            stops.Add(new Stop(best, true, false, $"closest to {cur} (distance {Math.Abs(best - cur)})"));
            left.Remove(best);
            cur = best;
        }
        return stops;
    }

    private static List<Stop> Sweep(int algo, int[] reqs, int head, int size, bool up)
    {
        // ahead = requests in the sweep direction (served first), behind = the rest
        List<int> ahead, behind;
        if (up)
        {
            ahead = reqs.Where(r => r >= head).OrderBy(r => r).ToList();
            behind = reqs.Where(r => r < head).OrderBy(r => r).ToList();      // ascending
        }
        else
        {
            ahead = reqs.Where(r => r <= head).OrderByDescending(r => r).ToList();
            behind = reqs.Where(r => r > head).OrderBy(r => r).ToList();      // ascending
        }

        int end = up ? size - 1 : 0;       // edge we sweep toward
        int other = up ? 0 : size - 1;     // opposite edge
        string dir = up ? "upward" : "downward";
        var stops = new List<Stop>();

        foreach (var r in ahead) stops.Add(new Stop(r, true, false, $"served while sweeping {dir}"));

        bool wraps = algo == 3 || algo == 5;   // C-SCAN, C-LOOK
        bool toEnd = algo == 2 || algo == 3;   // SCAN, C-SCAN

        if (behind.Count == 0) return stops;

        if (toEnd)
        {
            int last = stops.Count > 0 ? stops[^1].Pos : head;
            if (last != end)
                stops.Add(new Stop(end, false, false, $"reaches the {(up ? "last" : "first")} cylinder ({end}) of the disk"));
        }

        if (!wraps)
        {
            // reverse: serve the remaining requests nearest-first on the way back
            var back = up ? behind.OrderByDescending(r => r) : behind.OrderBy(r => r);
            foreach (var r in back) stops.Add(new Stop(r, true, false, "served on the way back"));
        }
        else
        {
            // return jump, then sweep again in the same direction
            var again = up ? behind.OrderBy(r => r).ToList() : behind.OrderByDescending(r => r).ToList();
            if (algo == 3)
            {
                stops.Add(new Stop(other, false, true, $"return jump to cylinder {other}, no requests served"));
                foreach (var r in again) stops.Add(new Stop(r, true, false, $"served while sweeping {dir} again"));
            }
            else
            {
                stops.Add(new Stop(again[0], true, true, $"return jump to the {(up ? "lowest" : "highest")} pending request"));
                foreach (var r in again.Skip(1)) stops.Add(new Stop(r, true, false, $"served while sweeping {dir} again"));
            }
        }
        return stops;
    }
}