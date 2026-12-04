namespace SchedSim;

public class FsEntry
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public int Size { get; init; }
    public int IndexBlock { get; set; } = -1;
    public List<int> Blocks { get; } = new();   // data blocks in file order
}

public record FsEvent(string Op, string Name, int Size, bool Ok, string Note);

public class FsResult
{
    public string Method { get; init; } = "";
    public int Total { get; init; }
    public int[] Owner { get; init; } = Array.Empty<int>();       // -1 = free, otherwise FsEntry.Id
    public List<FsEntry> Files { get; } = new();                   // files that are on the disk at the end
    public List<FsEvent> Events { get; } = new();

    public int FreeBlocks => Owner.Count(o => o < 0);
    public double UsedPercent => Total == 0 ? 0 : 100.0 * (Total - FreeBlocks) / Total;
    public int Failed => Events.Count(e => !e.Ok);

    public int LargestRun
    {
        get
        {
            int best = 0, run = 0;
            foreach (var o in Owner) { run = o < 0 ? run + 1 : 0; best = Math.Max(best, run); }
            return best;
        }
    }

    /// <summary>Disk reads needed to reach the last block of a file.</summary>
    public int ReadsToLast(FsEntry f) => Method switch
    {
        "Contiguous" => 1,          // start + offset is a direct address
        "Linked" => f.Size,         // follow the chain block by block
        _ => 2,                     // read the index block, then the data block
    };

    public double AvgReadsToLast => Files.Count == 0 ? 0 : Files.Average(f => ReadsToLast(f));
}

/// <summary>File allocation methods on a simple block disk: contiguous, linked and indexed.</summary>
public static class FsSim
{
    public static readonly string[] Names = { "Contiguous", "Linked", "Indexed" };

    public static readonly string[] Rules =
    {
        "stores each file in one unbroken run of blocks, so it needs a free run at least as long as the file",
        "stores a file in any free blocks; every block holds a pointer to the next block of the file",
        "stores a file in any free blocks and keeps a separate index block that lists all of the file's data blocks",
    };

    public static FsResult Run(int method, int total, List<(string Name, int Size)> creates,
                               List<string> deletes, List<(string Name, int Size)> later)
    {
        var res = new FsResult { Method = Names[method], Total = total, Owner = Enumerable.Repeat(-1, total).ToArray() };
        var live = new List<FsEntry>();
        int nextId = 0;

        void Create((string Name, int Size) req)
        {
            var f = new FsEntry { Id = nextId++, Name = req.Name, Size = req.Size };
            string? why = Allocate(method, res, f);
            if (why == null)
            {
                live.Add(f);
                res.Events.Add(new FsEvent("Create", f.Name, f.Size, true, Describe(method, f)));
            }
            else res.Events.Add(new FsEvent("Create", req.Name, req.Size, false, why));
        }

        foreach (var c in creates) Create(c);

        foreach (var name in deletes)
        {
            var f = live.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (f == null) { res.Events.Add(new FsEvent("Delete", name, 0, false, "No such file on the disk.")); continue; }
            for (int b = 0; b < total; b++) if (res.Owner[b] == f.Id) res.Owner[b] = -1;
            live.Remove(f);
            res.Events.Add(new FsEvent("Delete", f.Name, f.Size, true,
                $"Frees {f.Size + (f.IndexBlock >= 0 ? 1 : 0)} block(s). Free blocks are now {res.FreeBlocks}, largest free run {res.LargestRun}."));
        }

        foreach (var c in later) Create(c);

        res.Files.AddRange(live);
        return res;
    }

    // returns null on success, otherwise the reason it failed
    private static string? Allocate(int method, FsResult res, FsEntry f)
    {
        var owner = res.Owner;
        int free = res.FreeBlocks;

        switch (method)
        {
            case 0:
            {
                int start = -1, run = 0;
                for (int b = 0; b < owner.Length; b++)
                {
                    run = owner[b] < 0 ? run + 1 : 0;
                    if (run == f.Size) { start = b - f.Size + 1; break; }
                }
                if (start < 0)
                    return free >= f.Size
                        ? $"External fragmentation: {free} blocks are free but the longest free run is only {res.LargestRun}, and a contiguous file needs {f.Size} in a row."
                        : $"Only {free} blocks are free, fewer than the {f.Size} needed.";
                for (int b = start; b < start + f.Size; b++) { owner[b] = f.Id; f.Blocks.Add(b); }
                return null;
            }
            case 1:
            {
                if (free < f.Size) return $"Only {free} blocks are free, fewer than the {f.Size} needed.";
                for (int b = 0; b < owner.Length && f.Blocks.Count < f.Size; b++)
                    if (owner[b] < 0) { owner[b] = f.Id; f.Blocks.Add(b); }
                return null;
            }
            default:
            {
                if (free < f.Size + 1)
                    return $"Needs {f.Size + 1} blocks ({f.Size} data + 1 index) but only {free} are free.";
                for (int b = 0; b < owner.Length; b++)
                {
                    if (owner[b] >= 0) continue;
                    if (f.IndexBlock < 0) { f.IndexBlock = b; owner[b] = f.Id; }
                    else if (f.Blocks.Count < f.Size) { owner[b] = f.Id; f.Blocks.Add(b); }
                    if (f.IndexBlock >= 0 && f.Blocks.Count == f.Size) break;
                }
                return null;
            }
        }
    }

    public static string Chain(FsEntry f) => string.Join(" → ", f.Blocks);

    public static string Describe(int method, FsEntry f) => method switch
    {
        0 => $"Placed in blocks {f.Blocks[0]} to {f.Blocks[^1]} (start {f.Blocks[0]}, length {f.Size}).",
        1 => $"Chain: {Chain(f)}. Each block stores the number of the next one.",
        _ => $"Index block {f.IndexBlock} lists data blocks {string.Join(", ", f.Blocks)}.",
    };
}
