using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace SchedSim;

// ---------- Scheduling data (used only in code, never in XAML bindings) ----------
public record ProcessInput(int Pid, int Arrival, int Burst, int Priority, string Name = "");

/// <summary>One slice on the Gantt chart. Pid 0 = CPU idle, Pid -1 = context switch overhead.</summary>
public record Segment(int Pid, int Start, int End, string Note = "");

public record ProcessResult(int Pid, int Arrival, int Burst, int Priority,
                            int Completion, int Turnaround, int Waiting, int Response);

public record SimResult(List<Segment> Segments, List<ProcessResult> Results, int ContextSwitches)
{
    public int TotalTime => Segments.Count == 0 ? 0 : Segments[^1].End;

    public int SwitchOverhead => Segments.Where(s => s.Pid < 0).Sum(s => s.End - s.Start);

    /// <summary>Share of time the CPU spent on real process work (idle and switching both count as lost).</summary>
    public double CpuUtilization
    {
        get
        {
            int busy = Segments.Where(s => s.Pid > 0).Sum(s => s.End - s.Start);
            return TotalTime == 0 ? 0 : 100.0 * busy / TotalTime;
        }
    }

    public double AvgWaiting => Results.Average(r => r.Waiting);
    public double AvgTurnaround => Results.Average(r => r.Turnaround);
    public double AvgResponse => Results.Average(r => r.Response);

    /// <summary>Processes that waited far longer than their own run time.</summary>
    public List<ProcessResult> Starved => Results
        .Where(r => r.Waiting >= Scheduler.StarvationMinWait && r.Waiting >= Scheduler.StarvationFactor * r.Burst)
        .ToList();
}

public record SweepPoint(int Quantum, double AvgWaiting, double AvgResponse, int Switches, double CpuUtil);

public record ChartSeries(string Name, double[] Values, Windows.UI.Color Color);

// ---------- UI row models (plain get/set properties: the XAML compiler can't use 'required'/'init') ----------
public class ProcessRow : INotifyPropertyChanged
{
    private Visibility _priorityVisibility = Visibility.Collapsed;

    public ProcessRow(int pid, double arrival, double burst, double priority, string name = "")
    {
        Pid = pid;
        Arrival = arrival;
        Burst = burst;
        Priority = priority;
        Name = name;
    }

    public int Pid { get; }
    public string Label => $"P{Pid}";
    public string Name { get; set; }
    public double Arrival { get; set; }
    public double Burst { get; set; }
    public double Priority { get; set; }

    public Visibility PriorityVisibility
    {
        get => _priorityVisibility;
        set
        {
            _priorityVisibility = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PriorityVisibility)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>A formatted row in the results table.</summary>
public class ResultRow
{
    public string Label { get; set; } = "";
    public SolidColorBrush Brush { get; set; } = null!;
    public int Arrival { get; set; }
    public int Burst { get; set; }
    public string PriorityText { get; set; } = "";
    public int Completion { get; set; }
    public int Turnaround { get; set; }
    public int Waiting { get; set; }
    public int Response { get; set; }
}

/// <summary>A row in the "compare algorithms" table.</summary>
public class CompareRow
{
    public string Name { get; set; } = "";
    public string AvgWait { get; set; } = "";
    public string AvgTat { get; set; } = "";
    public string AvgResp { get; set; } = "";
    public string Switches { get; set; } = "";
    public string Util { get; set; } = "";
}

/// <summary>A row in the Task-Manager-style resource table.</summary>
public class ResourceRow
{
    public string Label { get; set; } = "";
    public SolidColorBrush Brush { get; set; } = null!;
    public string StateText { get; set; } = "";
    public SolidColorBrush StateBrush { get; set; } = null!;
    public string CpuNowText { get; set; } = "";
    public string CpuShareText { get; set; } = "";
    public double CpuShareValue { get; set; }
    public string MemText { get; set; } = "";
    public double MemValue { get; set; }
    public string DiskText { get; set; } = "";
    public double DiskValue { get; set; }
}

/// <summary>A row in the Banker's algorithm step table.</summary>
public class StepRow
{
    public string Step { get; set; } = "";
    public string Process { get; set; } = "";
    public string Check { get; set; } = "";
    public string WorkAfter { get; set; } = "";
}

/// <summary>A topic card on the home page.</summary>
public class HomeCard
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Icon { get; set; } = "";
    public string StatusText { get; set; } = "";
    public bool Available { get; set; }
    public double CardOpacity { get; set; } = 1.0;
    public Brush Gradient { get; set; } = null!;
}
