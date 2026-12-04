using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;

namespace SchedSim;

// ------------------------------------------------------------------
// One row of the process list (plain properties so x:Bind can use it)
// ------------------------------------------------------------------
public class ProcRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public string Key { get; set; } = "";
    public List<int> Pids { get; set; } = new();
    public string BaseName { get; set; } = "";

    // numbers used for sorting
    public double Cpu { get; set; }
    public double MemBytes { get; set; }
    public double Disk { get; set; }
    public int Threads { get; set; }
    public int FirstPid { get; set; }

    private string _name = "", _pid = "", _type = "", _cpuT = "", _memT = "", _diskT = "", _thrT = "";
    private Brush? _cpuB, _memB, _diskB;
    public int CpuAlpha, MemAlpha, DiskAlpha;

    public string Name { get => _name; set => Set(ref _name, value); }
    public string PidText { get => _pid; set => Set(ref _pid, value); }
    public string TypeText { get => _type; set => Set(ref _type, value); }
    public string CpuText { get => _cpuT; set => Set(ref _cpuT, value); }
    public string MemText { get => _memT; set => Set(ref _memT, value); }
    public string DiskText { get => _diskT; set => Set(ref _diskT, value); }
    public string ThreadsText { get => _thrT; set => Set(ref _thrT, value); }
    public Brush? CpuBrush { get => _cpuB; set => Set(ref _cpuB, value); }
    public Brush? MemBrush { get => _memB; set => Set(ref _memB, value); }
    public Brush? DiskBrush { get => _diskB; set => Set(ref _diskB, value); }
}

public record ProcSnapshot(int Pid, string Name, double Cpu, long Mem, double DiskMBps, int Threads, string Type);

public record SysSnapshot(
    double Cpu, double MemPercent, ulong MemTotal, ulong MemAvail,
    double DiskActive, double DiskReadMBps, double DiskWriteMBps, double DiskIoMBps,
    double NetMbps, double NetSendMbps, double NetRecvMbps,
    int Processes, int Threads, TimeSpan Uptime);

public record TaskSample(List<ProcSnapshot> Procs, SysSnapshot Sys);

// ------------------------------------------------------------------
// Windows API calls (no extra packages needed)
// ------------------------------------------------------------------
internal static class Native
{
    [DllImport("kernel32.dll")]
    public static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    [StructLayout(LayoutKind.Sequential)]
    public struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll")]
    public static extern bool GetProcessIoCounters(IntPtr process, out IO_COUNTERS counters);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll")]
    public static extern bool CloseHandle(IntPtr handle);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    public static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}

// ------------------------------------------------------------------
// Reads real numbers from Windows once per call. Call it from a background thread, one call at a time.
// ------------------------------------------------------------------
public sealed class TaskSampler
{
    private readonly Dictionary<int, (TimeSpan Cpu, long Io)> _last = new();
    private long _lastStamp;
    private ulong _prevIdle, _prevKernel, _prevUser;
    private long _prevRx, _prevTx;
    private bool _haveNet;

    private PerformanceCounter? _diskIdle, _diskRead, _diskWrite;

    public static string CpuName { get; } = ReadCpuName();
    public static int CpuMhz { get; } = ReadCpuMhz();

    public TaskSampler()
    {
        try
        {
            _diskIdle = new PerformanceCounter("PhysicalDisk", "% Idle Time", "_Total", true);
            _diskRead = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total", true);
            _diskWrite = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total", true);
            _diskIdle.NextValue();
            _diskRead.NextValue();
            _diskWrite.NextValue();
        }
        catch
        {
            _diskIdle = _diskRead = _diskWrite = null;   // counters turned off: fall back to I/O speed only
        }
    }

    private static string ReadCpuName()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "CPU";
        }
        catch { return "CPU"; }
    }

    private static int ReadCpuMhz()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return k?.GetValue("~MHz") is int mhz ? mhz : 0;
        }
        catch { return 0; }
    }

    private static ulong ToU(FILETIME f) => ((ulong)(uint)f.dwHighDateTime << 32) | (uint)f.dwLowDateTime;

    private static HashSet<int> WindowPids()
    {
        var set = new HashSet<int>();
        Native.EnumWindowsProc cb = (h, _) =>
        {
            try
            {
                // visible, titled, top-level windows that are not tool windows = what Task Manager calls "Apps"
                if (Native.IsWindowVisible(h) && Native.GetWindowTextLength(h) > 0 &&
                    Native.GetWindow(h, 4) == IntPtr.Zero &&
                    (Native.GetWindowLong(h, -20) & 0x80) == 0)
                {
                    Native.GetWindowThreadProcessId(h, out uint pid);
                    set.Add((int)pid);
                }
            }
            catch { }
            return true;
        };
        Native.EnumWindows(cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        return set;
    }

    private static long ReadIo(int pid)
    {
        IntPtr h = Native.OpenProcess(0x0400 | 0x1000, false, (uint)pid);
        if (h == IntPtr.Zero) return -1;
        try
        {
            return Native.GetProcessIoCounters(h, out var c) ? (long)(c.ReadTransferCount + c.WriteTransferCount) : -1;
        }
        finally { Native.CloseHandle(h); }
    }

    public TaskSample Sample()
    {
        long stamp = Stopwatch.GetTimestamp();
        double dt = _lastStamp == 0 ? 1.0 : Math.Max(0.2, (double)(stamp - _lastStamp) / Stopwatch.Frequency);
        _lastStamp = stamp;

        // ---- processes ----
        var windowPids = WindowPids();
        var next = new Dictionary<int, (TimeSpan, long)>();
        var list = new List<ProcSnapshot>();
        double ioTotal = 0;
        int threadTotal = 0;
        int cores = Math.Max(1, Environment.ProcessorCount);

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                int pid;
                string name;
                try { pid = p.Id; name = p.ProcessName; }
                catch { continue; }
                if (pid == 0) continue;                       // System Idle Process is not listed

                long mem = 0; int threads = 0, session = 0; TimeSpan cpu = default; bool hasCpu = false;
                try { mem = p.WorkingSet64; } catch { }
                try { threads = p.Threads.Count; } catch { }
                try { session = p.SessionId; } catch { }
                try { cpu = p.TotalProcessorTime; hasCpu = true; } catch { }
                long io = ReadIo(pid);

                double cpuPct = 0, ioMb = 0;
                if (_last.TryGetValue(pid, out var prev))
                {
                    if (hasCpu) cpuPct = (cpu - prev.Cpu).TotalSeconds / dt / cores * 100.0;
                    if (io >= 0 && prev.Io >= 0) ioMb = Math.Max(0, io - prev.Io) / dt / 1048576.0;
                }
                cpuPct = Math.Clamp(cpuPct, 0, 100);
                next[pid] = (cpu, io);
                ioTotal += ioMb;
                threadTotal += threads;

                string type = windowPids.Contains(pid) ? "Apps" : session == 0 ? "Windows processes" : "Background processes";
                list.Add(new ProcSnapshot(pid, name, cpuPct, mem, ioMb, threads, type));
            }
            finally { p.Dispose(); }
        }
        _last.Clear();
        foreach (var kv in next) _last[kv.Key] = kv.Value;

        // ---- whole-system CPU ----
        double sysCpu = 0;
        if (Native.GetSystemTimes(out var i, out var k, out var u))
        {
            ulong idle = ToU(i), kern = ToU(k), user = ToU(u);
            if (_prevKernel != 0)
            {
                ulong di = idle - _prevIdle, tot = (kern - _prevKernel) + (user - _prevUser);
                if (tot > 0) sysCpu = Math.Clamp((1.0 - (double)di / tot) * 100.0, 0, 100);
            }
            _prevIdle = idle; _prevKernel = kern; _prevUser = user;
        }

        // ---- memory ----
        var ms = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        ulong total = 0, avail = 0; double memPct = 0;
        if (Native.GlobalMemoryStatusEx(ref ms))
        {
            total = ms.ullTotalPhys; avail = ms.ullAvailPhys;
            memPct = total == 0 ? 0 : 100.0 * (total - avail) / total;
        }

        // ---- disk ----
        double diskActive = -1, rd = 0, wr = 0;
        try
        {
            if (_diskIdle != null)
            {
                diskActive = Math.Clamp(100.0 - _diskIdle.NextValue(), 0, 100);
                rd = _diskRead!.NextValue() / 1048576.0;
                wr = _diskWrite!.NextValue() / 1048576.0;
            }
        }
        catch { diskActive = -1; }

        // ---- network ----
        long rx = 0, tx = 0;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var s = ni.GetIPv4Statistics();
                rx += s.BytesReceived; tx += s.BytesSent;
            }
        }
        catch { }
        double recv = 0, send = 0;
        if (_haveNet)
        {
            recv = Math.Max(0, rx - _prevRx) * 8.0 / 1e6 / dt;
            send = Math.Max(0, tx - _prevTx) * 8.0 / 1e6 / dt;
        }
        _prevRx = rx; _prevTx = tx; _haveNet = true;

        var sys = new SysSnapshot(sysCpu, memPct, total, avail, diskActive, rd, wr, ioTotal,
                                  recv + send, send, recv, list.Count, threadTotal,
                                  TimeSpan.FromMilliseconds(Environment.TickCount64));
        return new TaskSample(list, sys);
    }
}
