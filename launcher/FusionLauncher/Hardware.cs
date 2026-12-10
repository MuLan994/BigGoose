using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FusionLauncher;

internal sealed record Gpu(string Name, ulong VramBytes, uint VendorId)
{
    public double VramGiB => VramBytes / 1073741824.0;
    public bool IsNvidia => VendorId == 0x10DE;
    public bool IsAmd => VendorId == 0x1002 || VendorId == 0x1022;
}

internal sealed record Hardware(string Cpu, int LogicalProcessors, double RamGiB, string Os,
    int ScreenWidth, int ScreenHeight, IReadOnlyList<Gpu> Gpus)
{
    public string Display => ScreenWidth > 0 ? $"{ScreenWidth} × {ScreenHeight}" : "未知";
    public Gpu? BestGpu => Gpus.OrderByDescending(g => g.VramBytes).FirstOrDefault();
}

internal static class HardwareProbe
{
    private const uint DxgiAdapterFlagSoftware = 2;
    private const uint DxgiErrorNotFound = 0x887A0002;
    private static readonly Guid Factory1Id = new("770aae78-f26f-4dba-a829-253c83d1b387");

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(in Guid riid, out IntPtr factory);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Delegate(IntPtr self, uint index, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Delegate(IntPtr self, out AdapterDesc1 description);

    private static T Method<T>(IntPtr comObject, int slot) where T : Delegate
    {
        var vtable = Marshal.ReadIntPtr(comObject);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, slot * IntPtr.Size));
    }

    private static IReadOnlyList<Gpu> Gpus()
    {
        // IDXGIFactory1 adds EnumAdapters1 after IDXGIFactory's five methods
        // (IUnknown 3 + IDXGIObject 4 + IDXGIFactory 5 = vtable slot 12).
        var hr = CreateDXGIFactory1(in Factory1Id, out var factory);
        if (hr < 0 || factory == IntPtr.Zero)
            throw new COMException("无法创建 DXGI 工厂", hr);
        try
        {
            var enumerate = Method<EnumAdapters1Delegate>(factory, 12);
            var result = new List<Gpu>();
            var seen = new HashSet<(string, uint, uint, ulong)>();
            for (uint index = 0; index < 32; index++)
            {
                hr = enumerate(factory, index, out var adapter);
                if (unchecked((uint)hr) == DxgiErrorNotFound) break;
                if (hr < 0) throw new COMException("无法枚举显卡", hr);
                try
                {
                    // IDXGIAdapter1::GetDesc1 follows the three adapter methods.
                    var getDescription = Method<GetDesc1Delegate>(adapter, 10);
                    hr = getDescription(adapter, out var description);
                    if (hr < 0) throw new COMException("无法读取显卡信息", hr);
                    var identity = (description.Description.TrimEnd('\0'), description.VendorId,
                        description.DeviceId, (ulong)description.DedicatedVideoMemory);
                    if ((description.Flags & DxgiAdapterFlagSoftware) == 0 && seen.Add(identity))
                        result.Add(new Gpu(description.Description.TrimEnd('\0'),
                            description.DedicatedVideoMemory, description.VendorId));
                }
                finally { Marshal.Release(adapter); }
            }
            return result;
        }
        finally { Marshal.Release(factory); }
    }

    internal static Hardware Read()
    {
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref memory))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        var cpu = Registry.LocalMachine
            .OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")?
            .GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "未知处理器";
        var primary = Screen.PrimaryScreen?.Bounds;
        var width = primary?.Width ?? 0;
        var height = primary?.Height ?? 0;
        var version = Environment.OSVersion.Version;
        var os = version.Build >= 22000 ? "Windows 11" : "Windows 10";
        return new Hardware(cpu, Environment.ProcessorCount,
            memory.TotalPhysical / 1073741824.0,
            $"{os} (build {version.Build})", width, height, Gpus());
    }
}
