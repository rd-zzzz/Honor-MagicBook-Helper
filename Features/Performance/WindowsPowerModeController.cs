using System.Runtime.InteropServices;

namespace HonorMagicBookHelper;

internal enum WindowsPowerMode
{
    BestPowerEfficiency,
    Balanced,
    BestPerformance
}

/// <summary>
/// User-mode wrapper over Windows' power scheme and Windows 10/11 power mode overlay
/// (<c>powrprof.dll</c>). Needs no administrator rights and touches no firmware registers.
///
/// The overlay slider (Best power efficiency / Balanced / Best performance) only applies
/// while Windows is on the Balanced scheme: if PC Manager was disabled while left on its
/// custom "Honor Performance" scheme, this controller lets the panel detect that and offer
/// a one-click return to Balanced.
/// </summary>
internal static class WindowsPowerModeController
{
    internal static readonly Guid BalancedSchemeGuid = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    private static readonly Guid BestPowerEfficiencyOverlay = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    private static readonly Guid BalancedOverlay = Guid.Empty;
    private static readonly Guid BestPerformanceOverlay = new("ded574b5-45a0-4f42-8737-46345c09c238");

    private static readonly Lazy<bool> OverlaySupported = new(ProbeOverlayExports);

    internal static bool IsOverlaySupported => OverlaySupported.Value;

    internal static Guid? GetActiveScheme()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var pointer) != 0 || pointer == IntPtr.Zero)
            return null;

        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            LocalFree(pointer);
        }
    }

    internal static string? GetActiveSchemeName(Guid scheme)
    {
        uint size = 0;
        var probe = PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
        if ((probe != 0 && probe != 234) || size == 0) // 234 = ERROR_MORE_DATA
            return null;

        var buffer = Marshal.AllocHGlobal(checked((int)size));
        try
        {
            if (PowerReadFriendlyName(IntPtr.Zero, ref scheme, IntPtr.Zero, IntPtr.Zero, buffer, ref size) != 0)
                return null;
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    internal static bool IsBalancedSchemeActive()
        => GetActiveScheme() == BalancedSchemeGuid;

    internal static bool TrySwitchToBalancedScheme()
    {
        var balanced = BalancedSchemeGuid;
        var result = PowerSetActiveScheme(IntPtr.Zero, ref balanced);
        if (result != 0)
        {
            AppLog.Error($"PowerSetActiveScheme(Balanced) failed with error {result}");
            return false;
        }

        AppLog.Info("Switched Windows power plan to Balanced");
        return true;
    }

    internal static WindowsPowerMode? GetCurrentMode()
    {
        if (!IsOverlaySupported)
            return null;

        try
        {
            if (PowerGetEffectiveOverlayScheme(out var active) != 0)
                return null;

            if (active == BestPowerEfficiencyOverlay)
                return WindowsPowerMode.BestPowerEfficiency;
            if (active == BestPerformanceOverlay)
                return WindowsPowerMode.BestPerformance;
            return WindowsPowerMode.Balanced;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    internal static bool TrySetMode(WindowsPowerMode mode)
    {
        if (!IsOverlaySupported)
            return false;

        var overlay = mode switch
        {
            WindowsPowerMode.BestPowerEfficiency => BestPowerEfficiencyOverlay,
            WindowsPowerMode.BestPerformance => BestPerformanceOverlay,
            _ => BalancedOverlay
        };

        try
        {
            var result = PowerSetActiveOverlayScheme(ref overlay);
            if (result != 0)
            {
                AppLog.Error($"PowerSetActiveOverlayScheme({mode}) failed with error {result}");
                return false;
            }
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static string ModeName(WindowsPowerMode mode) => mode switch
    {
        WindowsPowerMode.BestPowerEfficiency => L.T("Экономия", "Best efficiency", "最佳能效"),
        WindowsPowerMode.BestPerformance => L.T("Производительность", "Best performance", "最佳性能"),
        _ => L.T("Сбалансированный", "Balanced", "平衡")
    };

    private static bool ProbeOverlayExports()
    {
        if (!NativeLibrary.TryLoad("powrprof.dll", out var library))
            return false;

        try
        {
            return NativeLibrary.TryGetExport(library, "PowerGetEffectiveOverlayScheme", out _)
                && NativeLibrary.TryGetExport(library, "PowerSetActiveOverlayScheme", out _);
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadFriendlyName(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        IntPtr subGroupOfPowerSettingsGuid,
        IntPtr powerSettingGuid,
        IntPtr buffer,
        ref uint bufferSize);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetEffectiveOverlayScheme(out Guid effectiveOverlayGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveOverlayScheme(ref Guid overlaySchemeGuid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);
}
