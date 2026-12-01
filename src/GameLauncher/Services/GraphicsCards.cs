using System.Management;

namespace GameLauncher.Services;

/// <summary>How many real graphics cards this PC has, told by how they are attached to it and not by what they are called: a physical card (a discrete one or the one
/// in the processor) sits on the PCI bus, while virtual displays, remote-desktop and screen-sharing adapters do not. Reads only.</summary>
public static class GraphicsCards
{
    /// <summary>The number of physical graphics adapters; null when Windows would not say.</summary>
    public static int? PhysicalCount()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_VideoController");
            return searcher.Get().Cast<ManagementBaseObject>()
                .Select(o => o["PNPDeviceID"] as string)
                .Count(id => IsPhysical(id));
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>True for an adapter on the PCI bus (its device id starts with "PCI\"): where a physical graphics card is.</summary>
    internal static bool IsPhysical(string? pnpDeviceId) =>
        pnpDeviceId is not null && pnpDeviceId.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase);
}
