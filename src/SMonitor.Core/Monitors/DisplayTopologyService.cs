using System.Diagnostics;
using System.Runtime.InteropServices;
using SMonitor.Core.Native;

namespace SMonitor.Core.Monitors;

public enum DisplayTopology
{
    Unknown = 0,
    Internal = 1, // Только 1-й (основной) экран
    Clone = 2,    // Дублировать
    Extend = 4,   // Расширить
    External = 8, // Только 2-й экран
}

public sealed record PhysicalDisplay(
    int Index,
    uint TargetId,
    uint AdapterLow,
    int AdapterHigh,
    string FriendlyName,
    string Connector,
    bool IsActive,
    bool IsPrimary,
    RECT Bounds,
    uint Dpi,
    string GdiDeviceName = "")
{
    public string Title => string.IsNullOrWhiteSpace(FriendlyName) ? $"Дисплей {Index}" : FriendlyName;
}

/// <summary>
/// Queries all physically connected monitors (even inactive ones in "Only 1 / Only 2" modes)
/// and switches Windows display topologies via CCD (SetDisplayConfig) with DisplaySwitch fallback.
/// </summary>
public sealed class DisplayTopologyService
{
    private const uint QDC_ALL_PATHS = 1;
    private const uint QDC_ONLY_ACTIVE_PATHS = 2;
    private const uint QDC_DATABASE_CURRENT = 4;

    private const uint SDC_TOPOLOGY_INTERNAL = 0x00000001;
    private const uint SDC_TOPOLOGY_CLONE = 0x00000002;
    private const uint SDC_TOPOLOGY_EXTEND = 0x00000004;
    private const uint SDC_TOPOLOGY_EXTERNAL = 0x00000008;
    private const uint SDC_APPLY = 0x00000080;
    private const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x00000020;
    private const uint SDC_SAVE_TO_DATABASE = 0x00000200;
    private const uint SDC_ALLOW_CHANGES = 0x00000400;

    private const uint DISPLAYCONFIG_PATH_ACTIVE = 0x00000001;
    private const uint DISPLAYCONFIG_MODE_INFO_IDX_INVALID = 0xFFFFFFFF;
    private const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
    private const uint DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_RATIONAL { public uint Numerator, Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_SOURCE_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public DISPLAYCONFIG_RATIONAL refreshRate;
        public uint scanLineOrdering;
        [MarshalAs(UnmanagedType.Bool)] public bool targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_INFO
    {
        public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
        public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_MODE_INFO
    {
        public uint infoType;
        public uint id;
        public LUID adapterId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 48)] public byte[] data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
    {
        public uint type;
        public uint size;
        public LUID adapterId;
        public uint id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint flags;
        public uint outputTechnology;
        public ushort edidManufactureId;
        public ushort edidProductCodeId;
        public uint connectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount,
        [Out] DISPLAYCONFIG_PATH_INFO[] paths, ref uint modeCount,
        [Out] DISPLAYCONFIG_MODE_INFO[] modes, IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount,
        [Out] DISPLAYCONFIG_PATH_INFO[] paths, ref uint modeCount,
        [Out] DISPLAYCONFIG_MODE_INFO[] modes, out uint currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint numPathArrayElements,
        [In] DISPLAYCONFIG_PATH_INFO[]? pathArray, uint numModeInfoArrayElements,
        [In] DISPLAYCONFIG_MODE_INFO[]? modeInfoArray, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME info);

    public IReadOnlyList<PhysicalDisplay> GetPhysicalDisplays(MonitorLayout? activeLayout = null)
    {
        var result = new List<PhysicalDisplay>();
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_ALL_PATHS, out uint pc, out uint mc) != 0 || pc == 0)
                return result;

            var paths = new DISPLAYCONFIG_PATH_INFO[pc];
            var modes = new DISPLAYCONFIG_MODE_INFO[mc];
            if (QueryDisplayConfig(QDC_ALL_PATHS, ref pc, paths, ref mc, modes, IntPtr.Zero) != 0)
                return result;

            var bestByTarget = new Dictionary<(int, uint, uint), DISPLAYCONFIG_PATH_INFO>();
            for (int i = 0; i < pc; i++)
            {
                var p = paths[i];
                if (!p.targetInfo.targetAvailable) continue;
                var key = (p.targetInfo.adapterId.HighPart, p.targetInfo.adapterId.LowPart, p.targetInfo.id);
                bool active = (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;
                if (!bestByTarget.TryGetValue(key, out var existing) || (active && (existing.flags & DISPLAYCONFIG_PATH_ACTIVE) == 0))
                    bestByTarget[key] = p;
            }

            var ordered = bestByTarget.Values
                .OrderBy(p => p.targetInfo.adapterId.HighPart)
                .ThenBy(p => p.targetInfo.adapterId.LowPart)
                .ThenBy(p => p.targetInfo.id)
                .ToList();

            int idx = 1;
            foreach (var p in ordered)
            {
                bool active = (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0;

                var tn = new DISPLAYCONFIG_TARGET_DEVICE_NAME
                {
                    header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                    {
                        type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                        size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                        adapterId = p.targetInfo.adapterId,
                        id = p.targetInfo.id,
                    }
                };
                string friendly = DisplayConfigGetDeviceInfo(ref tn) == 0 && !string.IsNullOrWhiteSpace(tn.monitorFriendlyDeviceName)
                    ? tn.monitorFriendlyDeviceName.Trim()
                    : $"Дисплей {idx}";

                string gdiName = "";
                if (active)
                {
                    var sn = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
                    {
                        header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                        {
                            type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                            size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                            adapterId = p.sourceInfo.adapterId,
                            id = p.sourceInfo.id,
                        }
                    };
                    if (DisplayConfigGetDeviceInfo(ref sn) == 0)
                        gdiName = (sn.viewGdiDeviceName ?? "").Trim();
                }

                MonitorInfo? mon = null;
                if (active && activeLayout != null)
                {
                    if (!string.IsNullOrEmpty(gdiName))
                        mon = activeLayout.Monitors.FirstOrDefault(m =>
                            string.Equals(m.DeviceName, gdiName, StringComparison.OrdinalIgnoreCase));
                    mon ??= activeLayout.Monitors.FirstOrDefault();
                }

                result.Add(new PhysicalDisplay(
                    idx,
                    p.targetInfo.id,
                    p.targetInfo.adapterId.LowPart,
                    p.targetInfo.adapterId.HighPart,
                    friendly,
                    ConnectorName(p.targetInfo.outputTechnology),
                    active,
                    mon?.IsPrimary ?? false,
                    mon?.Bounds ?? default,
                    mon?.Dpi ?? 96,
                    gdiName));
                idx++;
            }
        }
        catch { }
        return result;
    }

    public DisplayTopology GetTopology()
    {
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_DATABASE_CURRENT, out uint pc, out uint mc) != 0)
                return DisplayTopology.Unknown;
            var paths = new DISPLAYCONFIG_PATH_INFO[Math.Max(1, pc)];
            var modes = new DISPLAYCONFIG_MODE_INFO[Math.Max(1, mc)];
            if (QueryDisplayConfig(QDC_DATABASE_CURRENT, ref pc, paths, ref mc, modes, out uint topo) != 0)
                return DisplayTopology.Unknown;
            return topo switch
            {
                SDC_TOPOLOGY_INTERNAL => DisplayTopology.Internal,
                SDC_TOPOLOGY_CLONE => DisplayTopology.Clone,
                SDC_TOPOLOGY_EXTEND => DisplayTopology.Extend,
                SDC_TOPOLOGY_EXTERNAL => DisplayTopology.External,
                _ => DisplayTopology.Unknown,
            };
        }
        catch { return DisplayTopology.Unknown; }
    }

    public bool SetTopology(DisplayTopology mode)
    {
        if (mode == DisplayTopology.Unknown) return false;
        uint topoFlag = mode switch
        {
            DisplayTopology.Internal => SDC_TOPOLOGY_INTERNAL,
            DisplayTopology.Clone => SDC_TOPOLOGY_CLONE,
            DisplayTopology.Extend => SDC_TOPOLOGY_EXTEND,
            DisplayTopology.External => SDC_TOPOLOGY_EXTERNAL,
            _ => 0u,
        };
        if (topoFlag == 0) return false;

        int rc = SetDisplayConfig(0, null, 0, null, SDC_APPLY | topoFlag);
        if (rc == 0) return true;

        // Fallback via DisplaySwitch.exe
        try
        {
            string arg = mode switch
            {
                DisplayTopology.Internal => "/internal",
                DisplayTopology.External => "/external",
                DisplayTopology.Extend => "/extend",
                DisplayTopology.Clone => "/clone",
                _ => "",
            };
            if (arg.Length > 0)
            {
                Process.Start(new ProcessStartInfo("DisplaySwitch.exe", arg) { UseShellExecute = true });
                return true;
            }
        }
        catch { }
        return false;
    }

    public bool ToggleSingleDisplay()
    {
        var cur = GetTopology();
        return SetTopology(cur == DisplayTopology.Internal ? DisplayTopology.External : DisplayTopology.Internal);
    }

    public bool ActivateOnlyDisplay(PhysicalDisplay target, MonitorLayout? activeLayout = null)
    {
        // Fast path: standard Win+P Internal / External preserves saved modes cleanly
        if (target.Index == 1 && SetTopology(DisplayTopology.Internal))
        {
            Thread.Sleep(250);
            if (IsTargetActive(target)) return true;
        }
        else if (target.Index == 2 && SetTopology(DisplayTopology.External))
        {
            Thread.Sleep(250);
            if (IsTargetActive(target)) return true;
        }

        // Fallback: explicit single-path activation via QDC_ALL_PATHS
        try
        {
            if (GetDisplayConfigBufferSizes(QDC_ALL_PATHS, out uint pc, out uint mc) != 0 || pc == 0)
                return false;
            var paths = new DISPLAYCONFIG_PATH_INFO[pc];
            var modes = new DISPLAYCONFIG_MODE_INFO[mc];
            if (QueryDisplayConfig(QDC_ALL_PATHS, ref pc, paths, ref mc, modes, IntPtr.Zero) != 0)
                return false;

            bool picked = false;
            for (int i = 0; i < pc; i++)
            {
                var p = paths[i];
                bool matches = !picked
                    && p.targetInfo.targetAvailable
                    && p.targetInfo.id == target.TargetId
                    && p.targetInfo.adapterId.LowPart == target.AdapterLow
                    && p.targetInfo.adapterId.HighPart == target.AdapterHigh;
                if (matches)
                {
                    p.flags |= DISPLAYCONFIG_PATH_ACTIVE;
                    p.sourceInfo.id = 0;
                    p.sourceInfo.modeInfoIdx = DISPLAYCONFIG_MODE_INFO_IDX_INVALID;
                    p.targetInfo.modeInfoIdx = DISPLAYCONFIG_MODE_INFO_IDX_INVALID;
                    picked = true;
                }
                else
                {
                    p.flags &= ~DISPLAYCONFIG_PATH_ACTIVE;
                }
                paths[i] = p;
            }
            if (!picked) return false;

            int rc = SetDisplayConfig(pc, paths, 0, null,
                SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);
            return rc == 0;
        }
        catch { return false; }
    }

    private bool IsTargetActive(PhysicalDisplay target)
    {
        var cur = GetPhysicalDisplays();
        var match = cur.FirstOrDefault(d =>
            d.TargetId == target.TargetId && d.AdapterLow == target.AdapterLow && d.AdapterHigh == target.AdapterHigh);
        return match?.IsActive == true;
    }

    private static string ConnectorName(uint tech) => tech switch
    {
        0 => "VGA",
        1 => "S-Video",
        2 => "Composite",
        3 => "Component",
        4 => "DVI",
        5 => "HDMI",
        6 => "LVDS",
        8 => "D-JPN",
        9 => "SDI",
        10 => "DisplayPort",
        11 => "eDP",
        12 => "UDI",
        13 => "UDI (встр.)",
        14 => "SDTV",
        15 => "Miracast",
        16 => "USB-C / DP",
        0x80000000 => "Встроенный",
        _ => "Монитор",
    };
}
