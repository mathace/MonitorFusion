using System.Runtime.InteropServices;
using System.Text;
using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Reads and sets the positions of the desktop icons through the desktop's own shell view
/// (IFolderView), the documented way Explorer exposes them, so the arrangement is saved by
/// Explorer like one made by hand. Must be called on an STA thread (the WPF UI thread).
/// </summary>
public static class DesktopIconService
{
    /// <summary>Why the desktop view could not be reached the last time (for the log).</summary>
    public static string LastError { get; private set; } = string.Empty;

    /// <summary>The current arrangement, or null when the desktop view cannot be reached.</summary>
    public static DesktopIconLayout? Capture(string name = "")
    {
        var view = GetDesktopView();
        if (view == null) return null;
        try
        {
            var layout = new DesktopIconLayout { Name = name, SavedAt = DateTime.Now };
            foreach (var (pidl, itemName) in EnumerateItems(view))
            {
                try
                {
                    if (view.GetItemPosition(pidl, out var pt) == 0)
                        layout.Icons.Add(new DesktopIconPosition { Name = itemName, X = pt.X, Y = pt.Y });
                }
                finally { Marshal.FreeCoTaskMem(pidl); }
            }
            return layout;
        }
        finally { Marshal.ReleaseComObject(view); }
    }

    /// <summary>Result of putting an arrangement back.</summary>
    public readonly record struct RestoreResult(bool Done, int Moved, int Missing, bool AutoArrange);

    /// <summary>
    /// Moves every icon that is in <paramref name="layout"/> back to its saved place. Icons that
    /// are new since then stay where they are. Nothing moves while "Auto arrange icons" is on.
    /// </summary>
    public static RestoreResult Restore(DesktopIconLayout layout)
    {
        var view = GetDesktopView();
        if (view == null) return new RestoreResult(false, 0, layout.Icons.Count, false);
        var pidls = new List<IntPtr>();
        try
        {
            if (view.GetAutoArrange() == 0)
                return new RestoreResult(false, 0, 0, true);

            var saved = new Dictionary<string, DesktopIconPosition>(StringComparer.OrdinalIgnoreCase);
            foreach (var icon in layout.Icons) saved[icon.Name] = icon;

            var points = new List<POINT>();
            int found = 0;
            foreach (var (pidl, itemName) in EnumerateItems(view))
            {
                if (!saved.TryGetValue(itemName, out var target)) { Marshal.FreeCoTaskMem(pidl); continue; }
                found++;
                if (view.GetItemPosition(pidl, out var now) == 0 && now.X == target.X && now.Y == target.Y)
                {
                    Marshal.FreeCoTaskMem(pidl);
                    continue;
                }
                pidls.Add(pidl);
                points.Add(new POINT { X = target.X, Y = target.Y });
            }

            if (pidls.Count > 0)
                view.SelectAndPositionItems((uint)pidls.Count, pidls.ToArray(), points.ToArray(), SVSI_POSITIONITEM);
            return new RestoreResult(true, pidls.Count, layout.Icons.Count - found, false);
        }
        catch (COMException ex)
        {
            System.Diagnostics.Debug.WriteLine($"[DesktopIcons] restore failed: {ex.Message}");
            return new RestoreResult(false, 0, layout.Icons.Count, false);
        }
        finally
        {
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
            Marshal.ReleaseComObject(view);
        }
    }

    /// <summary>True when both arrangements put every common icon in the same place.</summary>
    public static bool SameArrangement(DesktopIconLayout a, DesktopIconLayout b)
    {
        if (a.Icons.Count != b.Icons.Count) return false;
        var map = a.Icons.ToDictionary(i => i.Name, StringComparer.OrdinalIgnoreCase);
        return b.Icons.All(i => map.TryGetValue(i.Name, out var o) && o.X == i.X && o.Y == i.Y);
    }

    // ── Shell plumbing ──────────────────────────────────────────────────────

    /// <summary>Each item's child PIDL (caller frees it) and parsing name.</summary>
    private static IEnumerable<(IntPtr Pidl, string Name)> EnumerateItems(IFolderView view)
    {
        var iidFolder = typeof(IShellFolder).GUID;
        view.GetFolder(ref iidFolder, out var folderObj);
        var folder = (IShellFolder)folderObj;
        var result = new List<(IntPtr, string)>();
        try
        {
            view.ItemCount(SVGIO_ALLVIEW, out int count);
            IntPtr strret = Marshal.AllocCoTaskMem(1024);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (view.Item(i, out var pidl) != 0 || pidl == IntPtr.Zero) continue;
                    string? itemName = null;
                    if (folder.GetDisplayNameOf(pidl, SHGDN_FORPARSING, strret) == 0)
                    {
                        var sb = new StringBuilder(1024);
                        if (StrRetToBuf(strret, pidl, sb, sb.Capacity) == 0) itemName = sb.ToString();
                    }
                    if (string.IsNullOrEmpty(itemName)) { Marshal.FreeCoTaskMem(pidl); continue; }
                    result.Add((pidl, itemName));
                }
            }
            finally { Marshal.FreeCoTaskMem(strret); }
        }
        finally { Marshal.ReleaseComObject(folder); }
        return result;
    }

    private static IFolderView? GetDesktopView()
    {
        object? windows = null, dispatch = null, browserObj = null;
        try
        {
            windows = Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_ShellWindows)!);
            object loc = CSIDL_DESKTOP;
            object? root = null;   // VT_EMPTY
            dispatch = ((IShellWindows)windows!).FindWindowSW(ref loc, ref root!, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH);
            if (dispatch == null) { LastError = "no desktop window"; return null; }

            var sid = SID_STopLevelBrowser;
            var iid = typeof(IShellBrowser).GUID;
            ((IServiceProvider)dispatch).QueryService(ref sid, ref iid, out browserObj);
            ((IShellBrowser)browserObj).QueryActiveShellView(out var shellView);
            LastError = shellView is IFolderView ? string.Empty : "desktop view has no IFolderView";
            return shellView as IFolderView;
        }
        catch (Exception ex)
        {
            LastError = $"{ex.GetType().Name}: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"[DesktopIcons] desktop view not available: {ex.Message}");
            return null;
        }
        finally
        {
            if (browserObj != null) Marshal.ReleaseComObject(browserObj);
            if (dispatch != null) Marshal.ReleaseComObject(dispatch);
            if (windows != null) Marshal.ReleaseComObject(windows);
        }
    }

    private static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private const int CSIDL_DESKTOP = 0;
    private const int SWC_DESKTOP = 8;
    private const int SWFO_NEEDDISPATCH = 1;
    private const uint SVGIO_ALLVIEW = 2;
    private const uint SVSI_POSITIONITEM = 0x80;
    private const uint SHGDN_FORPARSING = 0x8000;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrRetToBuf(IntPtr pstr, IntPtr pidl, StringBuilder buf, int cch);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object Item([MarshalAs(UnmanagedType.Struct)] object index);
        [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
        int Register([MarshalAs(UnmanagedType.IDispatch)] object pid, int hwnd, int swClass);
        int RegisterPending(int threadId, [MarshalAs(UnmanagedType.Struct)] ref object loc, [MarshalAs(UnmanagedType.Struct)] ref object locRoot, int swClass);
        void Revoke(int cookie);
        void OnNavigate(int cookie, [MarshalAs(UnmanagedType.Struct)] ref object loc);
        void OnActivated(int cookie, [MarshalAs(UnmanagedType.VariantBool)] bool active);
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object loc, [MarshalAs(UnmanagedType.Struct)] ref object locRoot,
            int swClass, out int hwnd, int swfwOptions);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        void QueryService(ref Guid service, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    }

    // Only the slots up to QueryActiveShellView are called; the earlier ones keep the vtable order.
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow(out IntPtr hwnd);
        void ContextSensitiveHelp(int enter);
        void InsertMenusSB(IntPtr hmenuShared, IntPtr lpMenuWidths);
        void SetMenuSB(IntPtr hmenuShared, IntPtr holemenuRes, IntPtr hwndActiveObject);
        void RemoveMenusSB(IntPtr hmenuShared);
        void SetStatusTextSB(IntPtr text);
        void EnableModelessSB(int enable);
        void TranslateAcceleratorSB(IntPtr msg, ushort id);
        void BrowseObject(IntPtr pidl, uint flags);
        void GetViewStateStream(uint mode, out IntPtr stream);
        void GetControlWindow(uint id, out IntPtr hwnd);
        void SendControlMsg(uint id, uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
        void QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object shellView);
    }

    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        [PreserveSig] int GetCurrentViewMode(out uint mode);
        [PreserveSig] int SetCurrentViewMode(uint mode);
        void GetFolder(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] int Item(int index, out IntPtr pidl);
        void ItemCount(uint flags, out int count);
        [PreserveSig] int Items(uint flags, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetSelectionMarkedItem(out int item);
        [PreserveSig] int GetFocusedItem(out int item);
        [PreserveSig] int GetItemPosition(IntPtr pidl, out POINT pt);
        [PreserveSig] int GetSpacing(ref POINT pt);
        [PreserveSig] int GetDefaultSpacing(out POINT pt);
        /// <summary>S_OK (0) when auto arrange is on, S_FALSE (1) when it is off.</summary>
        [PreserveSig] int GetAutoArrange();
        [PreserveSig] int SelectItem(int item, uint flags);
        void SelectAndPositionItems(uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls,
            [MarshalAs(UnmanagedType.LPArray)] POINT[] points, uint flags);
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eaten, out IntPtr pidl, IntPtr attributes);
        [PreserveSig] int EnumObjects(IntPtr hwnd, int flags, out IntPtr enumIdList);
        [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetAttributesOf(uint count, IntPtr pidls, ref uint attributes);
        [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint count, IntPtr pidls, ref Guid riid, IntPtr reserved, out IntPtr ppv);
        [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr strret);
        [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr pidlOut);
    }
}
