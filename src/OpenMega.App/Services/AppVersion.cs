using System.Reflection;

namespace OpenMega.App.Services;

/// <summary>The build's version, from the project's Version: "1.1.9.3".</summary>
public static class AppVersion
{
    public static string Full { get; } =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? "1.1.9.3";

    /// <summary>For people: "Open-Mega V1.1.9.3".</summary>
    public static string Display => "Open-Mega V" + Full;
}
