namespace SchedSim;

/// <summary>One memory reference: the frames after it, whether it faulted and which page was evicted (-1 = none).</summary>
public record PageStep(int Index, int Page, bool Fault, int[] Frames, int Evicted);

public class PageResult
{
    public string Algo { get; init; } = "";
    public List<PageStep> Steps { get; } = new();
    public int Faults { get; set; }
    public int Hits { get; set; }
}

/// <summary>Page replacement algorithms: FIFO, LRU, Optimal and Clock (second chance).</summary>
public static class Pager
{
    public static readonly string[] Names = { "FIFO", "LRU", "Optimal", "Clock (second chance)" };

    public static PageResult Run(int algo, int[] refs, int nf) => algo switch
    {
        0 => Fifo(refs, nf),
        1 => Lru(refs, nf),
        2 => Optimal(refs, nf),
        _ => Clock(refs, nf),
    };

    private static int[] Empty(int nf)
    {
        var f = new int[nf];
        Array.Fill(f, -1);
        return f;
    }

    private static void Record(PageResult r, int i, int page, bool fault, int[] f, int evicted)
    {
        if (fault) r.Faults++; else r.Hits++;
        r.Steps.Add(new PageStep(i, page, fault, (int[])f.Clone(), evicted));
    }

    private static PageResult Fifo(int[] refs, int nf)
    {
        var r = new PageResult { Algo = Names[0] };
        var f = Empty(nf);
        int next = 0; // oldest frame once all frames are full
        for (int i = 0; i < refs.Length; i++)
        {
            int p = refs[i];
            bool fault = Array.IndexOf(f, p) < 0;
            int ev = -1;
            if (fault)
            {
                int slot = Array.IndexOf(f, -1);
                if (slot < 0)
                {
                    slot = next;
                    ev = f[slot];
                    next = (next + 1) % nf;
                }
                f[slot] = p;
            }
            Record(r, i, p, fault, f, ev);
        }
        return r;
    }

    private static PageResult Lru(int[] refs, int nf)
    {
        var r = new PageResult { Algo = Names[1] };
        var f = Empty(nf);
        var last = new int[nf];
        for (int i = 0; i < refs.Length; i++)
        {
            int p = refs[i];
            int idx = Array.IndexOf(f, p);
            bool fault = idx < 0;
            int ev = -1;
            if (fault)
            {
                int slot = Array.IndexOf(f, -1);
                if (slot < 0)
                {
                    slot = 0;
                    for (int k = 1; k < nf; k++) if (last[k] < last[slot]) slot = k;
                    ev = f[slot];
                }
                f[slot] = p;
                last[slot] = i;
            }
            else last[idx] = i;
            Record(r, i, p, fault, f, ev);
        }
        return r;
    }

    private static PageResult Optimal(int[] refs, int nf)
    {
        var r = new PageResult { Algo = Names[2] };
        var f = Empty(nf);
        for (int i = 0; i < refs.Length; i++)
        {
            int p = refs[i];
            bool fault = Array.IndexOf(f, p) < 0;
            int ev = -1;
            if (fault)
            {
                int slot = Array.IndexOf(f, -1);
                if (slot < 0)
                {
                    // evict the page whose next use is farthest in the future (or never)
                    int best = -1, bestDist = -1;
                    for (int k = 0; k < nf; k++)
                    {
                        int dist = int.MaxValue;
                        for (int j = i + 1; j < refs.Length; j++)
                            if (refs[j] == f[k]) { dist = j; break; }
                        if (dist > bestDist) { bestDist = dist; best = k; }
                    }
                    slot = best;
                    ev = f[slot];
                }
                f[slot] = p;
            }
            Record(r, i, p, fault, f, ev);
        }
        return r;
    }

    private static PageResult Clock(int[] refs, int nf)
    {
        var r = new PageResult { Algo = Names[3] };
        var f = Empty(nf);
        var bit = new bool[nf];
        int hand = 0;
        for (int i = 0; i < refs.Length; i++)
        {
            int p = refs[i];
            int idx = Array.IndexOf(f, p);
            bool fault = idx < 0;
            int ev = -1;
            if (fault)
            {
                int slot = Array.IndexOf(f, -1);
                if (slot >= 0)
                {
                    f[slot] = p;
                    bit[slot] = true;
                    hand = (slot + 1) % nf;
                }
                else
                {
                    while (bit[hand])
                    {
                        bit[hand] = false;          // second chance
                        hand = (hand + 1) % nf;
                    }
                    ev = f[hand];
                    f[hand] = p;
                    bit[hand] = true;
                    hand = (hand + 1) % nf;
                }
            }
            else bit[idx] = true;
            Record(r, i, p, fault, f, ev);
        }
        return r;
    }
}
