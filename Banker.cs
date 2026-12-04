namespace SchedSim;

/// <summary>One step of the safety algorithm: a process that can finish and hands its resources back.</summary>
public record StepInfo(int Pid, int[] Need, int[] WorkBefore, int[] Alloc, int[] WorkAfter);

public class BankerResult
{
    public bool Safe { get; init; }
    public List<int> Sequence { get; init; } = new();
    public List<StepInfo> Steps { get; init; } = new();
    public List<int> Stuck { get; init; } = new();
    public int[] FinalWork { get; init; } = Array.Empty<int>();
}

public enum RequestOutcome { Granted, ExceedsMax, MustWait, Unsafe }

public record RequestResult(RequestOutcome Outcome, string Message, BankerResult? Safety);

/// <summary>Banker's algorithm (deadlock avoidance). Pure logic, no UI.</summary>
public static class Banker
{
    public static string Res(int j) => ((char)('A' + j)).ToString();

    public static string Vec(IEnumerable<int> v) => "[" + string.Join(", ", v) + "]";

    /// <summary>Need = Max - Allocation.</summary>
    public static int[,] ComputeNeed(int[,] alloc, int[,] max, int n, int m)
    {
        var need = new int[n, m];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < m; j++)
                need[i, j] = max[i, j] - alloc[i, j];
        return need;
    }

    private static int[] RowOf(int[,] a, int i, int m)
    {
        var r = new int[m];
        for (int j = 0; j < m; j++) r[j] = a[i, j];
        return r;
    }

    /// <summary>
    /// Safety algorithm. Same logic as the C program: sweep the processes in order, and every process whose
    /// Need fits in Work finishes and returns its Allocation; repeat until nobody more can finish.
    /// </summary>
    public static BankerResult CheckSafety(int[,] alloc, int[,] need, int[] avail, int n, int m)
    {
        var work = new int[m];
        for (int j = 0; j < m; j++) work[j] = avail[j];

        var finish = new bool[n];
        var seq = new List<int>();
        var steps = new List<StepInfo>();
        int count = 0;

        while (count < n)
        {
            bool found = false;

            for (int i = 0; i < n; i++)
            {
                if (finish[i]) continue;

                bool canAllocate = true;
                for (int j = 0; j < m; j++)
                {
                    if (need[i, j] > work[j]) { canAllocate = false; break; }
                }
                if (!canAllocate) continue;

                var before = (int[])work.Clone();
                for (int j = 0; j < m; j++) work[j] += alloc[i, j];

                steps.Add(new StepInfo(i, RowOf(need, i, m), before, RowOf(alloc, i, m), (int[])work.Clone()));
                seq.Add(i);
                count++;
                finish[i] = true;
                found = true;
            }

            if (!found) break;
        }

        var stuck = new List<int>();
        for (int i = 0; i < n; i++)
            if (!finish[i]) stuck.Add(i);

        return new BankerResult
        {
            Safe = count == n,
            Sequence = seq,
            Steps = steps,
            Stuck = stuck,
            FinalWork = work,
        };
    }

    /// <summary>
    /// Resource-request algorithm: may process 'pid' have 'req' right now without leaving the system unsafe?
    /// </summary>
    public static RequestResult Request(int pid, int[] req, int[,] alloc, int[,] max, int[] avail, int n, int m)
    {
        var need = ComputeNeed(alloc, max, n, m);

        // 1) a process may not ask for more than it declared as its maximum
        for (int j = 0; j < m; j++)
        {
            if (req[j] > need[pid, j])
                return new RequestResult(RequestOutcome.ExceedsMax,
                    $"P{pid} asked for {req[j]} of resource {Res(j)}, but its remaining need is only {need[pid, j]}. " +
                    "A process may not exceed the maximum it declared, so this request is an error.", null);
        }

        // 2) the resources must actually be free
        var shortOn = new List<string>();
        for (int j = 0; j < m; j++)
            if (req[j] > avail[j]) shortOn.Add($"{Res(j)} (wants {req[j]}, free {avail[j]})");
        if (shortOn.Count > 0)
            return new RequestResult(RequestOutcome.MustWait,
                $"Not enough free resources: short on {string.Join(", ", shortOn)}. P{pid} must wait.", null);

        // 3) pretend to grant it, then test whether the new state is still safe
        var alloc2 = (int[,])alloc.Clone();
        var need2 = (int[,])need.Clone();
        var avail2 = (int[])avail.Clone();
        for (int j = 0; j < m; j++)
        {
            avail2[j] -= req[j];
            alloc2[pid, j] += req[j];
            need2[pid, j] -= req[j];
        }

        var safety = CheckSafety(alloc2, need2, avail2, n, m);
        if (safety.Safe)
            return new RequestResult(RequestOutcome.Granted,
                $"Request granted. The system stays SAFE. One safe sequence after granting: " +
                string.Join(" -> ", safety.Sequence.Select(p => "P" + p)) + ".", safety);

        return new RequestResult(RequestOutcome.Unsafe,
            $"Request denied. Granting it would leave the system in an UNSAFE state, so P{pid} must wait. " +
            "This is how the Banker's algorithm avoids deadlock.", safety);
    }
}
