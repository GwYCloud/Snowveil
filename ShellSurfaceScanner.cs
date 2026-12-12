using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using static ZenSnow.Native;

namespace ZenSnow;

internal enum ShellRole : byte { Taskbar, Application }

internal readonly record struct ShellRoot(IntPtr Handle, Rectangle Bounds, ShellRole Role);
internal sealed record ShellScanRequest(int Generation, bool Icons, bool Taskbar,
    bool StatusBars, ShellRoot[] Roots);
internal readonly record struct ShellEdge(long Id, IntPtr Owner, Rectangle Bounds,
    Rectangle OwnerBounds, SurfaceKind Kind, bool Interior, long[]? Members = null);
internal sealed record ShellSnapshot(int Generation, long Timestamp, ShellEdge[] Edges, double WorkMs);

/// <summary>
/// Explorer messages and accessibility providers can stall. None run on the
/// animation thread. One background worker publishes immutable geometry only;
/// icon text is used for an in-memory identity and never persisted or logged.
/// </summary>
internal sealed class ShellSurfaceScanner : IDisposable
{
    private readonly AutoResetEvent _wake = new(false);
    private ShellScanRequest? _request;
    private ShellSnapshot? _snapshot;
    private Thread? _thread;
    private volatile bool _stop;
    private readonly bool _desktopOnly;
    private readonly Func<ShellScanRequest, ShellEdge[]?>? _collectOverride;
    public ShellSnapshot? Snapshot => Volatile.Read(ref _snapshot);

    internal ShellSurfaceScanner(bool desktopOnly = false,
        Func<ShellScanRequest, ShellEdge[]?>? collectOverride = null)
    {
        _desktopOnly = desktopOnly;
        _collectOverride = collectOverride;
    }

    public void Request(ShellScanRequest request)
    {
        if (_stop) return;
        Volatile.Write(ref _request, request);
        if (_thread == null)
        {
            _thread = new Thread(Run) { IsBackground = true,
                Name = _desktopOnly ? "ZenSnow desktop labels" : "ZenSnow shell geometry" };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }
        _wake.Set();
    }

    private void Run()
    {
        while (!_stop)
        {
            _wake.WaitOne();
            if (_stop) break;
            var request = Volatile.Read(ref _request);
            if (request is not { } scan) continue;
            var clock = Stopwatch.StartNew();
            var edges = new List<ShellEdge>();
            try
            {
                if (_collectOverride != null)
                {
                    var supplied = _collectOverride(scan);
                    if (supplied == null) continue;
                    edges.AddRange(supplied);
                }
                else if (_desktopOnly)
                {
                    // Publish only a complete pass. A failed read is not a
                    // successful empty desktop and must not tear down banks.
                    if (scan.Icons && !ReadDesktopLabels(edges)) continue;
                }
                else foreach (var root in scan.Roots)
                {
                    if (_stop) break;
                    if (root.Role == ShellRole.Taskbar && scan.Taskbar)
                        ReadShellControls(root, edges);
                    if (root.Role == ShellRole.Application && scan.StatusBars)
                        ReadStatusBars(root, edges);
                }
            }
            catch { continue; /* Retain the last complete snapshot until expiry. */ }
            if (!_stop)
                Volatile.Write(ref _snapshot, new ShellSnapshot(scan.Generation,
                    Stopwatch.GetTimestamp(), edges.ToArray(), clock.Elapsed.TotalMilliseconds));
            // Coalesce requests received during a slow provider call. No extra
            // worker threads are created and no COM objects cross threads.
        }
        _wake.Dispose();
    }

    private static long Identity(IntPtr owner, string text)
    {
        ulong hash = 14695981039346656037UL ^ (ulong)owner.ToInt64();
        foreach (char c in text) hash = (hash ^ c) * 1099511628211UL;
        return unchecked((long)(0x8000000000000000UL | (hash & 0x3fffffffffffffffUL)));
    }

    private static string ClassOf(IntPtr handle)
    {
        var chars = new char[256];
        int count = GetClassNameW(handle, chars, chars.Length);
        return count > 0 ? new string(chars, 0, count) : "";
    }

    private static Rectangle RectOf(RECT r) => Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);

    private static IntPtr DesktopList()
    {
        IntPtr result = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (ClassOf(h) is not ("Progman" or "WorkerW")) return true;
            var view = FindWindowExW(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view == IntPtr.Zero) return true;
            result = FindWindowExW(view, IntPtr.Zero, "SysListView32", null);
            return result == IntPtr.Zero;
        }, IntPtr.Zero);
        return result;
    }

    private static bool ReadDesktopLabels(List<ShellEdge> edges)
    {
        var list = DesktopList();
        if (list == IntPtr.Zero || !IsWindowVisible(list)) return true;
        GetWindowThreadProcessId(list, out int pid);
        var process = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, pid);
        if (process == IntPtr.Zero) return false;
        const int textBytes = 2048;
        int itemBytes = Marshal.SizeOf<LVITEMW>();
        int bytes = itemBytes + textBytes + Marshal.SizeOf<RECT>();
        IntPtr remote = IntPtr.Zero, local = IntPtr.Zero;
        try
        {
            remote = VirtualAllocEx(process, IntPtr.Zero, (IntPtr)bytes,
                MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
            if (remote == IntPtr.Zero) return false;
            local = Marshal.AllocHGlobal(bytes);
            int count = Math.Clamp((int)SendMessageW(list, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero), 0, 1000);
            var origin = new POINT(0, 0);
            if (!ClientToScreen(list, ref origin)) return false;
            var owner = GetAncestor(list, GA_ROOT);
            if (!GetWindowRect(owner, out var ownerRect)) return false;
            var labelsSeen = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                Marshal.StructureToPtr(new RECT { Left = LVIR_LABEL }, local, false);
                if (!WriteProcessMemory(process, remote, local, (IntPtr)Marshal.SizeOf<RECT>(), out _)) return false;
                if (SendMessageW(list, LVM_GETITEMRECT, (IntPtr)i, remote) == IntPtr.Zero) return false;
                if (!ReadProcessMemory(process, remote, local, (IntPtr)Marshal.SizeOf<RECT>(), out _)) return false;
                var bounds = RectOf(Marshal.PtrToStructure<RECT>(local));
                bounds.Offset(origin.X, origin.Y);
                if (bounds.Width < 4 || bounds.Height < 4) continue;

                // Text determines identity across a desktop sort / insertion.
                var item = new LVITEMW { Item = i, Text = remote + itemBytes, TextMax = textBytes / 2 };
                Marshal.StructureToPtr(item, local, false);
                if (!WriteProcessMemory(process, remote, local, (IntPtr)itemBytes, out _)) return false;
                int length = Math.Clamp((int)SendMessageW(list, LVM_GETITEMTEXTW, (IntPtr)i, remote), 0, textBytes / 2 - 1);
                if (!ReadProcessMemory(process, remote + itemBytes, local, (IntPtr)((length + 1) * 2), out _)) return false;
                string text = Marshal.PtrToStringUni(local, length) ?? "";
                string identity = text.Length > 0 ? text : "#" + i;
                labelsSeen.TryGetValue(identity, out int occurrence);
                labelsSeen[identity] = occurrence + 1;
                var id = Identity(list, "label:" + identity + ":" + occurrence);
                edges.Add(new ShellEdge(id, owner, bounds, RectOf(ownerRect), SurfaceKind.Icon, false));
            }
            // A sort / deletion during the pass invalidates its indexing.
            return count == Math.Clamp((int)SendMessageW(list, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero), 0, 1000);
        }
        finally
        {
            // Synchronous messages complete before remote memory is freed.
            if (local != IntPtr.Zero) Marshal.FreeHGlobal(local);
            if (remote != IntPtr.Zero) VirtualFreeEx(process, remote, IntPtr.Zero, MEM_RELEASE);
            CloseHandle(process);
        }
    }

    private static void ReadShellControls(ShellRoot root, List<ShellEdge> edges)
    {
        if (!IsWindowVisible(root.Handle)) return;
        try
        {
            var element = AutomationElement.FromHandle(root.Handle);
            var condition = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Pane),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Group),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
            // Read live properties instead of a cross-thread cache. Win11's
            // XAML islands can recreate their providers while a flyout is
            // opening; stale Cached values then throw or become empty even
            // though the panel is visibly present.
            var children = element.FindAll(TreeScope.Descendants, condition);
            var controls = new List<(Rectangle Bounds, string Id)>();
            for (int i = 0; i < Math.Min(children.Count, 384); i++)
            {
                var child = children[i];
                if (child.Current.IsOffscreen) continue;
                var value = child.Current.BoundingRectangle;
                if (value.IsEmpty || !double.IsFinite(value.Width) || !double.IsFinite(value.Height)) continue;
                var bounds = Rectangle.FromLTRB((int)Math.Ceiling(value.Left), (int)Math.Ceiling(value.Top),
                    (int)Math.Floor(value.Right), (int)Math.Floor(value.Bottom));
                bounds = Rectangle.Intersect(bounds, root.Bounds);
                if (bounds.Width < 6 || bounds.Height < 6) continue;
                var type = child.Current.ControlType;
                if (type != ControlType.Button && type != ControlType.Text) continue;
                string id;
                try
                {
                    var runtime = child.GetRuntimeId();
                    id = runtime is { Length: > 0 } ? string.Join(".", runtime) : bounds.ToString();
                }
                catch
                {
                    id = bounds.ToString();
                }
                controls.Add((bounds, id));
            }
            if (root.Role == ShellRole.Taskbar)
            {
                // Transparent taskbar mods can expose no useful UIA children.
                // Model the entire taskbar as one ledge so native Win11 and
                // transparent Shell_TrayWnd styles both receive consistent snow.
                var bar = TaskbarBounds(root);
                if (!bar.IsEmpty && bar.Width >= 80 && bar.Height >= 12)
                    edges.Add(new ShellEdge(Identity(root.Handle, "taskbar:fallback"),
                        root.Handle, bar, root.Bounds, SurfaceKind.Taskbar, false));
            }
            foreach (var control in controls)
            {
                // Nested quick-setting buttons / their labels otherwise make
                // several coincident banks. Keep the smallest actual target.
                if (controls.Any(c => c.Bounds != control.Bounds && control.Bounds.Contains(c.Bounds)
                    && c.Bounds.Width >= 8 && c.Bounds.Height >= 8)) continue;
                if (edges.Any(e => e.Owner == root.Handle && e.Bounds == control.Bounds)) continue;
                edges.Add(new ShellEdge(Identity(root.Handle, "control:" + control.Id), root.Handle,
                    control.Bounds, root.Bounds, SurfaceKind.ShellControl, true));
            }
        }
        catch (Exception error)
        {
            if (Environment.GetEnvironmentVariable("ZENSNOW_SHELL_DIAG") == "1")
                Log.Info($"SHELL UIA READ FAILED: class={ClassOf(root.Handle)} role={root.Role} {error.GetType().Name}");
            /* UIA may become unavailable as a flyout closes. */
        }
    }

    internal static Rectangle TaskbarBounds(ShellRoot root)
    {
        var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = root.Handle };
        if (SHAppBarMessage(ABM_GETTASKBARPOS, ref data) != 0)
        {
            var bar = RectOf(data.rc);
            bool overlapsOwner = !Rectangle.Intersect(bar, root.Bounds).IsEmpty;
            if (overlapsOwner && bar.Width >= 80 && bar.Height >= 12) return bar;
        }
        // Secondary/modified taskbars may not answer ABM_GETTASKBARPOS.
        bool horizontal = root.Bounds.Width >= 80 && root.Bounds.Height >= 12
            && root.Bounds.Height <= 220;
        bool vertical = root.Bounds.Height >= 80 && root.Bounds.Width >= 12
            && root.Bounds.Width <= 220;
        return horizontal || vertical ? root.Bounds : Rectangle.Empty;
    }

    private static Rectangle TryVisibleRegion(IntPtr handle, Rectangle host)
    {
        IntPtr region = CreateRectRgn(0, 0, 0, 0);
        if (region == IntPtr.Zero) return Rectangle.Empty;
        try
        {
            if (GetWindowRgn(handle, region) <= 0 || GetRgnBox(region, out var box) == 0)
                return Rectangle.Empty;
            var visible = RectOf(box);
            if (visible.Width < 80 || visible.Height < 60) return Rectangle.Empty;
            visible.Offset(host.Left, host.Top);
            return Rectangle.Intersect(visible, host);
        }
        finally { DeleteObject(region); }
    }

    private static void ReadStatusBars(ShellRoot root, List<ShellEdge> edges)
    {
        int visited = 0;
        EnumChildWindows(root.Handle, (child, _) =>
        {
            if (++visited > 512) return false;
            if (!IsWindowVisible(child) || !ClassOf(child).Contains("msctls_statusbar32", StringComparison.Ordinal)
                || !GetWindowRect(child, out var rect)) return true;
            var bounds = Rectangle.Intersect(root.Bounds, RectOf(rect));
            if (bounds.Width >= 20 && bounds.Height >= 6)
                edges.Add(new ShellEdge(Identity(root.Handle, "status:" + child.ToInt64()), root.Handle,
                    bounds, root.Bounds, SurfaceKind.StatusBar, true));
            return true;
        }, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (_stop) return;
        _stop = true;
        _wake.Set();
        if (_thread == null) _wake.Dispose();
        // Do not join a possibly hung external UIA / Explorer provider.
    }
}
