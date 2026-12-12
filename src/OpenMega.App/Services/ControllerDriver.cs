using System.ComponentModel;
using System.Diagnostics;
using OpenMega.App.Input;

namespace OpenMega.App.Services;

/// <summary>
/// The ViGEmBus controller driver that ships with O-Mega (ThirdParty\ViGEmBus): whether it's installed,
/// and installing it. Windows asks the user for permission (one admin prompt); O-Mega never gets around that.
/// </summary>
public static class ControllerDriver
{
    /// <summary>Global setting: "never" once the user said don't ask again.</summary>
    public const string OfferKey = "input.driverOffer";

    public static string BundledInstaller =>
        Path.Combine(AppContext.BaseDirectory, "ThirdParty", "ViGEmBus", "ViGEmBus_1.22.0_x64_x86_arm64.exe");

    public static bool Installed() => OperatingSystem.IsWindows() && VirtualPads.DriverInstalled();

    public static bool CanInstall => OperatingSystem.IsWindows() && File.Exists(BundledInstaller);

    /// <summary>Runs the bundled installer quietly (after Windows' permission prompt). Null when it's installed, otherwise why not.</summary>
    public static async Task<string?> Install()
    {
        if (!CanInstall) return "The controller driver's installer isn't in O-Mega's folder.";
        Process? p;
        try
        {
            p = Process.Start(new ProcessStartInfo(BundledInstaller, "/qn /norestart")
            {
                UseShellExecute = true,
                Verb = "runas", // Windows' permission prompt
                WorkingDirectory = Path.GetDirectoryName(BundledInstaller)!,
            });
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return "Not installed: Windows' permission prompt was declined."; }
        catch (Win32Exception e) { return $"The installer didn't start: {e.Message}"; }
        if (p is null) return "The installer didn't start.";
        using (p)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await p.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { return "The installer is taking a long time. Check for a window waiting for you."; }
            // 0 = done, 3010 = done, restart wanted, 1638 = this version is already installed
            if (p.ExitCode is not (0 or 3010 or 1638)) return $"The installer stopped with code {p.ExitCode}.";
        }
        // The driver can take a moment to start.
        for (var i = 0; i < 20; i++)
        {
            if (Installed()) return null;
            await Task.Delay(250);
        }
        return "The installer finished, but the driver isn't answering yet. Restart the PC, then O-Mega.";
    }
}
