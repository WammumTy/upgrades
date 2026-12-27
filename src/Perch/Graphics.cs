using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Perch;

/// <summary>What the graphics card is doing, from the same Windows counters Task Manager uses. Works with any brand.</summary>
static class GpuInfo
{
    public sealed record Sample(double Usage, double Memory, double MemoryTotal, string Name, double Temperature);

    static volatile Sample last = new(0, 0, 0, "", 0);
    static int busy;
    static long next;
    /// <summary>Made-up numbers, for pictures and tests.</summary>
    internal static Sample? Fake = null;

    public static Sample Read()
    {
        if (Fake != null) return Fake;
        long now = Environment.TickCount64;
        if (now >= Interlocked.Read(ref next) && Interlocked.Exchange(ref busy, 1) == 0)
        {
            Interlocked.Exchange(ref next, now + 900);
            Task.Run(() =>
            {
                try { Collect(); }
                catch (Exception ex) { Log.Error("graphics card: " + ex.Message); Interlocked.Exchange(ref next, now + 30_000); }
                finally { Interlocked.Exchange(ref busy, 0); }
            });
        }
        return last;
    }

    [StructLayout(LayoutKind.Sequential)] struct Item { public IntPtr Name; public uint Status; public double Value; }
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref int size, out int count, IntPtr buffer);

    static IntPtr query, engines, memory;
    static readonly List<(string luid, string name, double total, uint handle)> cards = new();

    static List<(string name, double value)> Values(IntPtr counter)
    {
        var list = new List<(string, double)>();
        int size = 0;
        if (PdhGetFormattedCounterArrayW(counter, 0x200, ref size, out _, IntPtr.Zero) != 0x800007D2 || size == 0) return list;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, 0x200, ref size, out int n, buffer) != 0) return list;
            int step = Marshal.SizeOf<Item>();
            for (int i = 0; i < n; i++)
            {
                var it = Marshal.PtrToStructure<Item>(buffer + i * step);
                if (it.Status is 0 or 1) list.Add((Marshal.PtrToStringUni(it.Name) ?? "", it.Value));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return list;
    }

    /// <summary>"pid_4_luid_0x00000000_0x0000D1A2_phys_0_eng_3_engtype_3D" → the card, and which part of it.</summary>
    static (string luid, string engine) Split(string s)
    {
        int a = s.IndexOf("luid_", StringComparison.Ordinal), b = s.IndexOf("_phys", StringComparison.Ordinal);
        int e = s.IndexOf("_eng_", StringComparison.Ordinal);
        return a < 0 || b < a ? ("", "") : (s[(a + 5)..b].ToLowerInvariant(), e < 0 ? "" : s[(e + 5)..]);
    }

    static void Collect()
    {
        if (query == IntPtr.Zero)
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out var q) != 0) throw new InvalidOperationException("Windows' counters aren't available");
            if (PdhAddEnglishCounterW(q, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out engines) != 0) throw new InvalidOperationException("this graphics driver reports no usage");
            PdhAddEnglishCounterW(q, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out memory);
            query = q;
            PdhCollectQueryData(q);
            Thread.Sleep(300); // usage is measured between two moments
        }
        PdhCollectQueryData(query);
        var used = Values(memory).Select(v => (Split(v.name).luid, v.value)).Where(v => v.luid.Length > 0).GroupBy(v => v.luid).ToDictionary(g => g.Key, g => g.Sum(v => v.value));
        var busyBy = Values(engines).Select(v => (id: Split(v.name), v.value)).Where(v => v.id.luid.Length > 0)
            .GroupBy(v => v.id.luid).ToDictionary(g => g.Key, g => g.GroupBy(v => v.id.engine).Max(e => e.Sum(v => v.value))); // the busiest part, like Task Manager
        foreach (var luid in used.Keys.Concat(busyBy.Keys).Distinct())
            if (!cards.Any(c => c.luid == luid)) cards.Add(Describe(luid));
        if (cards.Count == 0) return;
        var card = cards.OrderByDescending(c => c.total).ThenByDescending(c => used.GetValueOrDefault(c.luid)).First(); // the real card, not the one inside the processor
        last = new Sample(Math.Clamp(busyBy.GetValueOrDefault(card.luid), 0, 100), used.GetValueOrDefault(card.luid), card.total, card.name, Temperature(card.handle));
    }

    // ---------------------------------------------------------------- name, memory and temperature

    [StructLayout(LayoutKind.Sequential)] struct OpenAdapter { public uint Low; public int High; public uint Handle; }
    [StructLayout(LayoutKind.Sequential)] struct Query { public uint Handle; public int Type; public IntPtr Data; public int Size; }
    [StructLayout(LayoutKind.Sequential)] struct Perf { public uint Index; public ulong Clock, MaxClock, MaxClockOc, Bandwidth, Pcie; public uint Fan, Power, Temperature; public byte State; }
    [StructLayout(LayoutKind.Sequential)] struct Segments { public ulong Dedicated, DedicatedSystem, Shared; }
    [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromLuid(ref OpenAdapter a);
    [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Query q);

    static bool Ask(uint handle, int type, IntPtr data, int size)
    {
        var q = new Query { Handle = handle, Type = type, Data = data, Size = size };
        return D3DKMTQueryAdapterInfo(ref q) == 0;
    }

    static T? Ask<T>(uint handle, int type) where T : struct
    {
        int size = Marshal.SizeOf<T>();
        var p = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(default(T), p, false);
            return Ask(handle, type, p, size) ? Marshal.PtrToStructure<T>(p) : null;
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    static (string, string, double, uint) Describe(string luid)
    {
        try
        {
            var parts = luid.Split('_');
            var a = new OpenAdapter { High = Convert.ToInt32(parts[0], 16), Low = Convert.ToUInt32(parts[1], 16) };
            if (D3DKMTOpenAdapterFromLuid(ref a) != 0) return (luid, "", 0, 0);
            double total = Ask<Segments>(a.Handle, 3)?.Dedicated ?? 0; // KMTQAITYPE_GETSEGMENTSIZE
            var name = "";
            const int Bytes = 4 * 260 * 2;
            var p = Marshal.AllocHGlobal(Bytes);
            try { if (Ask(a.Handle, 8, p, Bytes)) name = Marshal.PtrToStringUni(p) ?? ""; } // KMTQAITYPE_ADAPTERREGISTRYINFO
            finally { Marshal.FreeHGlobal(p); }
            foreach (var junk in new[] { "NVIDIA ", "AMD ", "Intel(R) ", "GeForce ", "(TM)", "(R)" }) name = name.Replace(junk, "");
            return (luid, name.Trim(), total, a.Handle);
        }
        catch (Exception) { return (luid, "", 0, 0); }
    }

    static double Temperature(uint handle) => handle != 0 && Ask<Perf>(handle, 62) is { } p && p.Temperature is > 0 and < 2000 ? p.Temperature / 10.0 : 0; // KMTQAITYPE_ADAPTERPERFDATA
}

/// <summary>"what": "usage" (default) or "memory".</summary>
sealed class GpuMeasure : Measure
{
    bool memory;

    protected override void Init()
    {
        memory = (P.Str("what") ?? "").StartsWith("mem", StringComparison.OrdinalIgnoreCase);
        Update();
    }

    protected override void Update()
    {
        var g = GpuInfo.Read();
        Value = memory ? (g.MemoryTotal > 0 ? g.Memory / g.MemoryTotal * 100 : 0) : g.Usage;
        Fields["used"] = g.Memory;
        Fields["total"] = g.MemoryTotal;
        Fields["free"] = Math.Max(0, g.MemoryTotal - g.Memory);
        Fields["name"] = g.Name.Length > 0 ? g.Name : "Graphics";
        Fields["temp"] = g.Temperature > 0 ? $"{g.Temperature:0}\u00B0C" : "";
    }
}
