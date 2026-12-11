using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace OpenMega.Hardware;

/// <summary>Read-only access to the Windows device tree (parent links between devices).</summary>
[SupportedOSPlatform("windows")]
internal static class DeviceTree
{
    public static string? GetParent(string instanceId)
    {
        if (CM_Locate_DevNodeW(out var node, instanceId, 0) != 0) return null;
        if (CM_Get_Parent(out var parent, node, 0) != 0) return null;
        var sb = new StringBuilder(512);
        return CM_Get_Device_IDW(parent, sb, sb.Capacity, 0) == 0 ? sb.ToString() : null;
    }

    /// <summary>The device's ancestors, nearest first.</summary>
    public static List<string> GetAncestors(string instanceId, int max = 8)
    {
        var list = new List<string>();
        var cur = instanceId;
        for (var i = 0; i < max && GetParent(cur) is { } p; i++)
        {
            list.Add(p);
            cur = p;
        }
        return list;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, int flags);
    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint devInst, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int len, int flags);
}
