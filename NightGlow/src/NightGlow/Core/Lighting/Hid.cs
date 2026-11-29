using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NightGlow.Core.Lighting;

/// <summary>
/// Minimal Windows HID access (SetupAPI + hid.dll). Managed only, so it runs natively on
/// x64 and ARM64. Used by backends that talk to a lighting controller over plain HID reports.
/// </summary>
internal static unsafe partial class Hid
{
    public sealed record Info(string Path, ushort Vid, ushort Pid, ushort Version, string Product,
        ushort UsagePage, ushort Usage, int InputLength, int OutputLength, int FeatureLength);

    /// <summary>Every present HID collection with the given vendor id. Opens nothing for writing.</summary>
    public static List<Info> Find(ushort vid)
    {
        var list = new List<Info>();
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevsW(&guid, IntPtr.Zero, IntPtr.Zero, 0x2 | 0x10); // PRESENT | DEVICEINTERFACE
        if (set == IntPtr.Zero || set == -1) return list;
        try
        {
            for (uint i = 0; ; i++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)sizeof(SP_DEVICE_INTERFACE_DATA) };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, &guid, i, &data)) break;
                SetupDiGetDeviceInterfaceDetailW(set, &data, IntPtr.Zero, 0, out uint need, IntPtr.Zero);
                if (need == 0) continue;
                var buf = Marshal.AllocHGlobal((int)need);
                try
                {
                    // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: 8 on 64-bit Windows
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, &data, buf, need, out _, IntPtr.Zero)) continue;
                    var path = Marshal.PtrToStringUni(buf + 4);
                    if (path is not null && TryDescribe(path, vid) is { } info) list.Add(info);
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return list;
    }

    /// <summary>Attributes and capabilities, read with a zero-access handle (no I/O to the device).</summary>
    private static Info? TryDescribe(string path, ushort vid)
    {
        using var h = CreateFileW(path, 0, 3, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
        if (h.IsInvalid) return null;
        var attr = new HIDD_ATTRIBUTES { Size = (uint)sizeof(HIDD_ATTRIBUTES) };
        if (!HidD_GetAttributes(h, &attr) || attr.VendorID != vid) return null;
        string product = "";
        var name = new char[128];
        fixed (char* p = name)
            if (HidD_GetProductString(h, p, (uint)(name.Length * 2))) product = new string(p).TrimEnd('\0');
        HIDP_CAPS caps = default;
        if (HidD_GetPreparsedData(h, out var pp))
        {
            HidP_GetCaps(pp, &caps);
            HidD_FreePreparsedData(pp);
        }
        return new Info(path, attr.VendorID, attr.ProductID, attr.VersionNumber, product,
            caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength, caps.FeatureReportByteLength);
    }

    /// <summary>
    /// "--diag-hid": writes the HID collections of the known lighting vendors to
    /// %LOCALAPPDATA%\NightGlow\hid-diag.txt. Read-only: nothing is sent to any device.
    /// </summary>
    public static string WriteDiagnostics()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"NightGlow HID diagnostics {DateTime.Now:yyyy-MM-dd HH:mm:ss} | {RuntimeInformation.OSDescription} | process {RuntimeInformation.ProcessArchitecture}");
        foreach (ushort vid in new ushort[] { 0x1462, 0x0DB0, 0x0D62, 0x187C, 0x0461 })
        {
            try
            {
                foreach (var i in Find(vid))
                    sb.AppendLine($"{i.Vid:X4}:{i.Pid:X4} v{i.Version:X4} '{i.Product}' usage {i.UsagePage:X4}/{i.Usage:X2} in/out/feature {i.InputLength}/{i.OutputLength}/{i.FeatureLength} | {i.Path}");
            }
            catch (Exception ex) { sb.AppendLine($"{vid:X4}: {ex.GetType().Name}: {ex.Message}"); }
        }
        sb.AppendLine($"MSI keyboard backend would be used: {MsiLightingBackend.IsPresent}");
        sb.AppendLine($"MSI GK30 keyboard found: {MsiGk30Backend.IsPresent}");
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NightGlow");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "hid-diag.txt");
        File.WriteAllText(file, sb.ToString());
        return file;
    }

    /// <summary>Opens a collection for reading and writing reports (shared with other apps).</summary>
    public static SafeFileHandle OpenReadWrite(string path) =>
        CreateFileW(path, 0xC0000000 /* GENERIC_READ | GENERIC_WRITE */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);

    /// <summary>Sends a feature report; <paramref name="report"/>[0] is the report id.</summary>
    public static bool SetFeature(SafeFileHandle h, byte[] report)
    {
        fixed (byte* p = report) return HidD_SetFeature(h, p, (uint)report.Length);
    }

    /// <summary>Reads a feature report; set <paramref name="report"/>[0] to the report id first.</summary>
    public static bool GetFeature(SafeFileHandle h, byte[] report)
    {
        fixed (byte* p = report) return HidD_GetFeature(h, p, (uint)report.Length);
    }

    // ---- Win32 ----

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA { public uint cbSize; public Guid InterfaceClassGuid; public uint Flags; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES { public uint Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        public fixed ushort Reserved[17];
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [LibraryImport("hid.dll")] private static partial void HidD_GetHidGuid(out Guid guid);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool HidD_GetAttributes(SafeFileHandle h, HIDD_ATTRIBUTES* attr);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool HidD_GetProductString(SafeFileHandle h, char* buffer, uint length);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool HidD_FreePreparsedData(IntPtr data);
    [LibraryImport("hid.dll")] private static partial int HidP_GetCaps(IntPtr data, HIDP_CAPS* caps);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool HidD_SetFeature(SafeFileHandle h, byte* report, uint length);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool HidD_GetFeature(SafeFileHandle h, byte* report, uint length);

    [LibraryImport("setupapi.dll")] private static partial IntPtr SetupDiGetClassDevsW(Guid* classGuid, IntPtr enumerator, IntPtr parent, uint flags);
    [LibraryImport("setupapi.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, Guid* guid, uint index, SP_DEVICE_INTERFACE_DATA* data);
    [LibraryImport("setupapi.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, SP_DEVICE_INTERFACE_DATA* data, IntPtr detail, uint size, out uint required, IntPtr devInfo);
    [LibraryImport("setupapi.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
}
