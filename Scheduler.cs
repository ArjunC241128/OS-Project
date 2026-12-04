namespace SchedSim;

/// <summary>Pure scheduling logic (no UI). Times are integer time units.</summary>
public static class Scheduler
{
    // A process "starves" when it waits at least this many times its own burst, and at least this long.
    public const int StarvationFactor = 3;
    public const int StarvationMinWait = 6;

    private static string Name(ProcessInput p) =>
        string.IsNullOrWhiteSpace(p.Name) ? $"P{p.Pid}" : $"P{p.Pid} ({p.Name})";

    // ---------------- First Come, First Served ----------------
    public static SimResult Fcfs(IReadOnlyList<ProcessInput> input) => NonPreemptive(input, shortest: false);

    // ---------------- Shortest Job First (non-preemptive) ----------------
    public static SimResult Sjf(IReadOnlyList<ProcessInput> input) => NonPreemptive(input, shortest: true);

    private static SimResult NonPreemptive(IReadOnlyList<ProcessInput> input, bool shortest)
    {
        var procs = input.OrderBy(x => x.Arrival).ThenBy(x => x.Pid).ToList();
        var done = new HashSet<int>();
        var firstRun = new Dictionary<int, int>();
        var finished = new Dictionary<int, int>();
        var segments = new List<Segment>();
        int time = 0, last = 0, switches = 0;

        while (done.Count < procs.Count)
        {
            var ready = procs.Where(p => !done.Contains(p.Pid) && p.Arrival <= time).ToList();
            if (ready.Count == 0)
            {
                int wakeUp = procs.Where(p => !done.Contains(p.Pid)).Min(p => p.Arrival);
                Add(segments, 0, time, wakeUp, true, $"CPU is idle until time {wakeUp}: no process has arrived yet.");
                time = wakeUp;
                last = 0;
                continue;
            }

            var cur = shortest
                ? ready.OrderBy(p => p.Burst).ThenBy(p => p.Arrival).ThenBy(p => p.Pid).First()
                : ready.OrderBy(p => p.Arrival).ThenBy(p => p.Pid).First();
            var others = ready.Where(p => p.Pid != cur.Pid).Select(p => shortest ? $"P{p.Pid} ({p.Burst})" : "P" + p.Pid).ToList();

            string note = shortest
                ? (others.Count == 0
                    ? $"{Name(cur)} is the only process waiting, so it runs for {cur.Burst} unit(s) without being interrupted."
                    : $"{Name(cur)} has the shortest burst ({cur.Burst}) among the waiting processes; passed over: {string.Join(", ", others)}. It runs to completion.")
                : (others.Count == 0
                    ? $"{Name(cur)} is next in line and runs for {cur.Burst} unit(s) without being interrupted."
                    : $"{Name(cur)} arrived first (t = {cur.Arrival}), so it goes first; still waiting: {string.Join(", ", others)}. It runs to completion.");

            if (last != 0 && last != cur.Pid) switches++;
            firstRun[cur.Pid] = time;
            Add(segments, cur.Pid, time, time + cur.Burst, false, note);
            time += cur.Burst;
            finished[cur.Pid] = time;
            done.Add(cur.Pid);
            last = cur.Pid;
        }

        return Build(procs, segments, firstRun, finished, switches);
    }

    // ---------------- Shortest Remaining Time First (preemptive SJF) ----------------
    public static SimResult Srtf(IReadOnlyList<ProcessInput> input)
    {
        var procs = input.OrderBy(x => x.Arrival).ThenBy(x => x.Pid).ToList();
        var remaining = procs.ToDictionary(x => x.Pid, x => x.Burst);
        var firstRun = new Dictionary<int, int>();
        var finished = new Dictionary<int, int>();
        var segments = new List<Segment>();
        int time = 0, last = 0, switches = 0;

        while (finished.Count < procs.Count)
        {
            var ready = procs.Where(p => remaining[p.Pid] > 0 && p.Arrival <= time).ToList();
            if (ready.Count == 0)
            {
                int wakeUp = procs.Where(p => remaining[p.Pid] > 0).Min(p => p.Arrival);
                Add(segments, 0, time, wakeUp, true, $"CPU is idle until time {wakeUp}: no process has arrived yet.");
                time = wakeUp;
                last = 0;
                continue;
            }

            // shortest remaining time wins; on a tie keep the process that is already running
            var cur = ready.OrderBy(p => remaining[p.Pid])
                           .ThenBy(p => p.Pid == last ? 0 : 1)
                           .ThenBy(p => p.Arrival).ThenBy(p => p.Pid).First();

            int nextArrival = procs.Where(p => p.Arrival > time).Select(p => p.Arrival).DefaultIfEmpty(int.MaxValue).Min();
            int run = Math.Min(remaining[cur.Pid], nextArrival - time);

            string note = "";
            if (last != cur.Pid)
            {
                var others = ready.Where(p => p.Pid != cur.Pid).Select(p => $"P{p.Pid} ({remaining[p.Pid]} left)").ToList();
                bool preempted = last != 0 && remaining[last] > 0;
                note = others.Count == 0
                    ? $"{Name(cur)} runs: it is the only process ready ({remaining[cur.Pid]} unit(s) left)."
                    : $"{Name(cur)} has the least time remaining ({remaining[cur.Pid]}); others: {string.Join(", ", others)}."
                      + (preempted ? $" It takes the CPU from P{last} (preemption)." : "");
            }

            if (!firstRun.ContainsKey(cur.Pid)) firstRun[cur.Pid] = time;
            if (last != 0 && last != cur.Pid) switches++;

            Add(segments, cur.Pid, time, time + run, true, note);
            remaining[cur.Pid] -= run;
            time += run;
            last = cur.Pid;
            if (remaining[cur.Pid] == 0) finished[cur.Pid] = time;
        }

        return Build(procs, segments, firstRun, finished, switches);
    }

    // ---------------- Round Robin ----------------
    public static SimResult RoundRobin(IReadOnlyList<ProcessInput> input, int quantum, int switchCost = 0)
    {
        quantum = Math.Max(1, quantum);
        switchCost = Math.Max(0, switchCost);

        var procs = input.OrderBy(x => x.Arrival).ThenBy(x => x.Pid).ToList();
        var remaining = procs.ToDictionary(x => x.Pid, x => x.Burst);
        var firstRun = new Dictionary<int, int>();
        var finished = new Dictionary<int, int>();
        var segments = new List<Segment>();
        var queue = new Queue<ProcessInput>();
        int time = 0, next = 0, last = 0, switches = 0;

        void Admit()
        {
            while (next < procs.Count && procs[next].Arrival <= time)
                queue.Enqueue(procs[next++]);
        }

        while (finished.Count < procs.Count)
        {
            Admit();
            if (queue.Count == 0)
            {
                int wakeUp = procs[next].Arrival;
                Add(segments, 0, time, wakeUp, true, $"CPU is idle until time {wakeUp}: no process has arrived yet.");
                time = wakeUp;
                last = 0;
                continue;
            }

            var cur = queue.Dequeue();
            string behind = queue.Count == 0
                ? "nobody else is waiting"
                : "waiting behind it: " + string.Join(", ", queue.Select(x => "P" + x.Pid));

            if (last != 0 && last != cur.Pid)
            {
                switches++;
                if (switchCost > 0)
                {
                    Add(segments, -1, time, time + switchCost, false,
                        $"Context switch P{last} to P{cur.Pid}: {switchCost} unit(s) of pure overhead, no useful work done.");
                    time += switchCost;
                    Admit();
                }
            }

            firstRun.TryAdd(cur.Pid, time);
            int run = Math.Min(quantum, remaining[cur.Pid]);
            bool willFinish = remaining[cur.Pid] <= quantum;
            string ending = willFinish
                ? "and finishes."
                : $"(its quantum is {quantum}), then goes to the back of the queue.";

            Add(segments, cur.Pid, time, time + run, false,
                $"{Name(cur)} is at the front of the ready queue ({behind}). It runs for {run} unit(s) {ending}");

            time += run;
            remaining[cur.Pid] -= run;
            last = cur.Pid;

            Admit(); // arrivals during this slice go ahead of the preempted process
            if (remaining[cur.Pid] > 0) queue.Enqueue(cur);
            else finished[cur.Pid] = time;
        }

        return Build(procs, segments, firstRun, finished, switches);
    }

    // ---------------- Priority (lower number = higher priority) ----------------
    public static SimResult Priority(IReadOnlyList<ProcessInput> input, bool preemptive,
                                     int switchCost = 0, bool aging = false, int agingStep = 4)
    {
        switchCost = Math.Max(0, switchCost);
        agingStep = Math.Max(1, agingStep);

        var procs = input.OrderBy(x => x.Arrival).ThenBy(x => x.Pid).ToList();
        var remaining = procs.ToDictionary(x => x.Pid, x => x.Burst);
        var readySince = procs.ToDictionary(x => x.Pid, x => x.Arrival);
        var firstRun = new Dictionary<int, int>();
        var finished = new Dictionary<int, int>();
        var segments = new List<Segment>();
        int time = 0, last = 0, switches = 0;

        // With aging, every 'agingStep' units of waiting makes a process one step more urgent.
        int Eff(ProcessInput x) =>
            aging ? Math.Max(0, x.Priority - (time - readySince[x.Pid]) / agingStep) : x.Priority;

        while (finished.Count < procs.Count)
        {
            var ready = procs.Where(x => x.Arrival <= time && remaining[x.Pid] > 0).ToList();
            if (ready.Count == 0)
            {
                int wakeUp = procs.Where(x => remaining[x.Pid] > 0).Min(x => x.Arrival);
                Add(segments, 0, time, wakeUp, true, $"CPU is idle until time {wakeUp}: no process has arrived yet.");
                time = wakeUp;
                last = 0;
                continue;
            }

            var ordered = ready.OrderBy(x => Eff(x)).ThenBy(x => x.Arrival).ThenBy(x => x.Pid).ToList();
            var best = ordered[0];
            bool newRun = best.Pid != last;

            // Explain the decision (built before time moves on, so the numbers match the choice)
            string note = "";
            if (newRun)
            {
                bool boosted = aging && ordered.Any(x => Eff(x) != x.Priority);
                string list = string.Join(", ", ordered.Select(x =>
                    $"P{x.Pid}:{Eff(x)}" + (aging && Eff(x) != x.Priority ? "*" : "")));
                string prefix = last != 0 && remaining[last] > 0 ? $"P{last} is preempted. " : "";
                string why = ready.Count == 1
                    ? $"{Name(best)} is the only ready process."
                    : $"{Name(best)} is chosen: priority number {Eff(best)} is the lowest (most urgent) among ready processes [{list}].";
                string boost = boosted ? " (* = boosted by aging)" : "";
                string rule = preemptive
                    ? " It keeps the CPU until it finishes or a more urgent process arrives."
                    : " It runs to completion (non-preemptive).";
                note = prefix + why + boost + rule;
            }

            if (newRun && last != 0)
            {
                switches++;
                if (switchCost > 0)
                {
                    Add(segments, -1, time, time + switchCost, false,
                        $"Context switch P{last} to P{best.Pid}: {switchCost} unit(s) of pure overhead, no useful work done.");
                    time += switchCost;
                }
            }

            firstRun.TryAdd(best.Pid, time);

            int run = preemptive ? 1 : remaining[best.Pid];
            Add(segments, best.Pid, time, time + run, true, note);
            time += run;
            remaining[best.Pid] -= run;
            readySince[best.Pid] = time;
            last = best.Pid;
            if (remaining[best.Pid] == 0) finished[best.Pid] = time;
        }

        return Build(procs, segments, firstRun, finished, switches);
    }

    // ---------------- Hybrid: Priority + Round Robin ----------------
    // The most urgent priority always runs first (a more urgent arrival preempts at once).
    // Processes that share the same priority take Round Robin turns using the quantum.
    public static SimResult Hybrid(IReadOnlyList<ProcessInput> input, int quantum,
                                   int switchCost = 0, bool aging = false, int agingStep = 4)
    {
        quantum = Math.Max(1, quantum);
        switchCost = Math.Max(0, switchCost);
        agingStep = Math.Max(1, agingStep);

        var procs = input.OrderBy(x => x.Arrival).ThenBy(x => x.Pid).ToList();
        var remaining = procs.ToDictionary(x => x.Pid, x => x.Burst);
        var readySince = procs.ToDictionary(x => x.Pid, x => x.Arrival);
        var seqOf = new Dictionary<int, long>();
        var firstRun = new Dictionary<int, int>();
        var finished = new Dictionary<int, int>();
        var segments = new List<Segment>();
        var ready = new List<ProcessInput>();
        ProcessInput? running = null;
        int time = 0, next = 0, last = 0, switches = 0, slice = 0;
        long seq = 0;
        string stopReason = "";

        int Eff(ProcessInput x) =>
            aging ? Math.Max(0, x.Priority - (time - readySince[x.Pid]) / agingStep) : x.Priority;

        void Admit()
        {
            while (next < procs.Count && procs[next].Arrival <= time)
            {
                var a = procs[next++];
                ready.Add(a);
                seqOf[a.Pid] = seq++;
            }
        }

        // most urgent first; among equals, whoever has waited in line longest
        ProcessInput Best() => ready.OrderBy(x => Eff(x)).ThenBy(x => seqOf[x.Pid]).First();

        void Requeue(ProcessInput x)
        {
            ready.Add(x);
            seqOf[x.Pid] = seq++;
            readySince[x.Pid] = time;
        }

        while (finished.Count < procs.Count)
        {
            Admit();

            if (running != null && slice >= quantum)
            {
                stopReason = $"{Name(running)} used its full quantum ({quantum}) and goes to the back of its priority group. ";
                Requeue(running);
                running = null;
            }
            else if (running != null && ready.Count > 0)
            {
                var cand = Best();
                if (Eff(cand) < Eff(running))
                {
                    stopReason = $"{Name(running)} is preempted by the more urgent {Name(cand)}. ";
                    Requeue(running);
                    running = null;
                }
            }

            string note = "";
            if (running == null)
            {
                if (ready.Count == 0)
                {
                    int wakeUp = procs[next].Arrival;
                    Add(segments, 0, time, wakeUp, true, $"CPU is idle until time {wakeUp}: no process has arrived yet.");
                    time = wakeUp;
                    last = 0;
                    slice = 0;
                    stopReason = "";
                    continue;
                }

                var best = Best();
                int peers = ready.Count(x => Eff(x) == Eff(best)) - 1;
                string pick = peers > 0
                    ? $"{Name(best)} is first in line among {peers + 1} processes of priority {Eff(best)}; they take Round Robin turns (quantum {quantum})."
                    : $"{Name(best)} has the most urgent priority ({Eff(best)}) among the ready processes (quantum {quantum}).";
                ready.Remove(best);

                if (best.Pid != last && last != 0)
                {
                    switches++;
                    if (switchCost > 0)
                    {
                        Add(segments, -1, time, time + switchCost, false,
                            $"Context switch P{last} to P{best.Pid}: {switchCost} unit(s) of pure overhead, no useful work done.");
                        time += switchCost;
                        Admit();
                    }
                }

                running = best;
                slice = 0;
                firstRun.TryAdd(best.Pid, time);
                if (best.Pid != last) note = stopReason + pick;
                stopReason = "";
            }

            var cur = running!;
            Add(segments, cur.Pid, time, time + 1, true, note);
            time++;
            remaining[cur.Pid]--;
            slice++;
            readySince[cur.Pid] = time;
            last = cur.Pid;

            if (remaining[cur.Pid] == 0)
            {
                finished[cur.Pid] = time;
                running = null;
                slice = 0;
            }
        }

        return Build(procs, segments, firstRun, finished, switches);
    }

    // ---------------- Quantum sweep (same processes, every quantum) ----------------
    public static List<SweepPoint> SweepQuantum(Func<int, SimResult> run, int maxQuantum)
    {
        var points = new List<SweepPoint>();
        for (int q = 1; q <= Math.Max(1, maxQuantum); q++)
        {
            var r = run(q);
            points.Add(new SweepPoint(q, r.AvgWaiting, r.AvgResponse, r.ContextSwitches, r.CpuUtilization));
        }
        return points;
    }

    // ---------------- helpers ----------------
    private static void Add(List<Segment> segs, int pid, int start, int end, bool merge, string note = "")
    {
        if (end <= start) return;
        if (merge && segs.Count > 0 && segs[^1].Pid == pid && segs[^1].End == start)
            segs[^1] = segs[^1] with { End = end };
        else
            segs.Add(new Segment(pid, start, end, note));
    }

    private static SimResult Build(List<ProcessInput> procs, List<Segment> segs,
                                   Dictionary<int, int> firstRun, Dictionary<int, int> finished, int switches)
    {
        var results = procs.OrderBy(x => x.Pid).Select(x =>
        {
            int ct = finished[x.Pid];
            int tat = ct - x.Arrival;
            return new ProcessResult(x.Pid, x.Arrival, x.Burst, x.Priority,
                                     ct, tat, tat - x.Burst, firstRun[x.Pid] - x.Arrival);
        }).ToList();

        return new SimResult(segs, results, switches);
    }
}
