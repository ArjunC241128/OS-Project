# Scheduler Lab (WinUI 3, .NET 10)

Desktop simulator for **Round Robin**, **Priority** and a **Hybrid (Priority + Round Robin)** CPU scheduler, built to explain *why* each algorithm exists.

## Run
```
cd SchedSim
dotnet run -p:Platform=x64
```
Requires Windows 10 (1809+) or 11 and the .NET 10 SDK.

## What you can do
| Feature | Where | What it teaches |
|---|---|---|
| Hybrid algorithm | algorithm selector | Most urgent priority runs first; equal priorities share the CPU in Round Robin turns. |
| Resource usage per process | right panel | Task-Manager-style table with state, CPU %, memory % and disk % at any moment, with a time slider and Play button. Memory and disk are simulated values. |
| Time quantum slider + adjustable range | Round Robin card | Results update live while you drag it. |
| Aging toggle + interval | Priority card | Waiting processes gain priority, which fixes starvation. |
| Starvation detector | banner above the Gantt chart | Warns when a process waits 3x its own burst (and at least 6 units). |
| "Why the CPU chose each process" | below the Gantt chart | A plain-language reason for every scheduling decision. |
| Compare algorithms | right panel | Round Robin vs. preemptive vs. non-preemptive priority on the same input, plus a verdict. |
| Animated Gantt chart | right panel | Speed slider, Replay button, zoom, tooltips on every block. |
| Copy as CSV | results table | Paste results into Excel or a report. |

## Files
| File | Purpose |
|---|---|
| `Scheduler.cs` | FCFS, SJF, SRTF, Round Robin, Priority and Hybrid scheduling (no UI code) |
| `Models.cs` | Data records and UI row models |
| `MainWindow.xaml` / `.xaml.cs` | The interface, charts and event handling |
| `App.xaml` / `App.xaml.cs` | App startup |

## Home page, navigation and Deadlock Handling (new)

- **Home** ("Core Concepts of Operating Systems"): five topic cards. *Process Scheduling* and *Deadlock Handling* open their labs; *Memory Management*, *Disk Management* and *File System* are placeholders that show a "coming soon" notice.
- **Back / Home bar** appears on every lab page.
- **Deadlock Handling** (Banker's algorithm, ported from the C program): edit Allocation, Max and Available (1-8 processes, 1-6 resources), see Need = Max - Allocation, run the safety check (safe sequence or stuck processes, with each step), and test a resource request (granted / must wait / exceeds max / unsafe) and apply it.
- Files: `Banker.cs` (algorithm), `HomePage*`, `DeadlockPage*`, `SchedulingPage*`, `MainWindow*` (shell).

## Memory Management (new)

- **Page replacement:** enter a reference string and number of frames (both start empty), pick FIFO, LRU, Optimal or Clock (second chance). Shows the frame-by-frame trace, faults/hits/hit ratio, frame utilization %, a comparison of all four algorithms, and a frames-vs-faults chart that detects Belady's anomaly (use the example in the Examples menu).
- **Address translation:** set the page size and a page table (frame per page, -1 = not in memory), enter a logical address and see page number, offset, page fault or the physical address.
- Files: `Pager.cs` (algorithms), `MemoryPage*`.

## Added: FCFS / SJF / SRTF and First / Best / Worst Fit

- **Process Scheduling** now has six algorithms in one drop-down: FCFS, SJF (non-preemptive), SRTF (preemptive), Round Robin, Priority and Hybrid. Each shows a one-line rule, an insight bar (convoy effect, starvation of long jobs) and appears in the comparison table.
- **Memory Management** has three sections (switch with the radio buttons): Page replacement, Contiguous allocation (First Fit, Best Fit, Worst Fit with hole splitting, a to-scale memory map, placement log and a three-way comparison) and Address translation.
- Look and feel: one shared, muted palette (`Theme.cs`, every process color has at least 4.5:1 contrast with white text), flat cards, theme-aware text colors and Segoe icons instead of emoji.
- New files: `Allocator.cs`, `Theme.cs`, `MemoryPage.Alloc.cs`.

## Lab-exam look
- The app always uses the light theme on a solid off-white background (no Mica/dark mode), with white cards, dark text and larger small-print (13 px labels, 12 px chart/axis text).

## Disk Management (new)
- Six disk scheduling algorithms: FCFS, SSTF, SCAN, C-SCAN, LOOK, C-LOOK (`DiskSched.cs`, `DiskPage*`).
- Enter the request queue, head start and disk size; choose the first direction and whether the return jump counts. Shows the head-movement chart, seek sequence with reasons, total and average seek, and a comparison of all six.

## Task Manager (new, live)
- Real processes from this PC, refreshed every second: Name, Process ID, Type (Apps / Background / Windows), CPU, Memory, Disk and Threads, with heat-map shading, search, type filter, group by name, sorting and End task (with confirmation; core Windows processes are blocked).
- Performance tab: 60-second graphs for CPU, Memory, Disk and Network with details like the Windows Task Manager.
- Files: `TaskManager.cs` (Windows API sampling), `TaskManagerPage*`. Needs the `System.Diagnostics.PerformanceCounter` package (already in the .csproj).
- Limits: no GPU or per-process network; memory is the working set; per-process disk is file I/O. Some system processes show zeros unless the app is run as administrator.

## File System (new) and title change
- **File System lab:** contiguous, linked and indexed allocation on a block disk. Create files, delete some, create another, and see the block map, a step-by-step log, per-file blocks, disk reads to reach the last block and a three-way comparison (`FsSim.cs`, `FileSystemPage*`).
- The app is now titled **Operating Systems Simulation**.
- The quantum slider range and the quantum sweep charts were removed from the CPU scheduling lab.
