using System.Reflection;

namespace OpenMega.App.Services;

/// <summary>The build's version, set when publishing (-p:BetaNumber=N): "0.1.0-beta69".</summary>
public static class AppVersion
{
    public static string Full { get; } =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? "0.1.0";

    /// <summary>For people: "O-Mega 0.1.0 beta 69".</summary>
    public static string Display => "O-Mega " + Full.Replace("-beta", " beta ");
}
