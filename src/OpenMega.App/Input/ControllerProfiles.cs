using OpenMega.Core.Services;

namespace OpenMega.App.Input;

/// <summary>Who each plugged-in controller belongs to, and the player order, kept in the settings.</summary>
public sealed class ControllerProfiles(ISettingsStore settings)
{
    public const string OrderKey = "controllers.remixfirst";
    private static string PlayerKey(string id) => "controllers.player." + id;
    private bool? _remixFirst;

    /// <summary>A PC controller's id: its XInput slot (0–3), the position Windows gave it.</summary>
    public static string PcId(int slot) => $"pc{slot}";
    /// <summary>A Remix controller's id: the module port it's plugged into.</summary>
    public static string RemixId(int port) => $"remix{port}";

    /// <summary>The O-Mega player (profile) this controller belongs to, or null for nobody in particular.</summary>
    public long? PlayerFor(string id) =>
        long.TryParse(settings.Get(ISettingsStore.GlobalScope, PlayerKey(id)), out var p) ? p : null;

    public void SetPlayer(string id, long? player) =>
        settings.Set(ISettingsStore.GlobalScope, PlayerKey(id), player?.ToString() ?? "");

    // Button maps, read every frame by the game thread: kept in memory after the first look.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<int, int>> _maps = new();
    private static string MapKey(string id, string kind) => $"controllers.map.{id}.{kind}";

    /// <summary>What this controller's buttons do in games (button bit → acts as; empty = as they are).</summary>
    public Dictionary<int, int> MapFor(string id, string kind) =>
        _maps.GetOrAdd(MapKey(id, kind), k => ButtonMaps.Load(settings.Get(ISettingsStore.GlobalScope, k)));

    public void SetMap(string id, string kind, Dictionary<int, int> map)
    {
        // Buttons left as themselves aren't saved.
        var changed = map.Where(kv => kv.Key != kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);
        settings.Set(ISettingsStore.GlobalScope, MapKey(id, kind), ButtonMaps.Save(changed));
        _maps[MapKey(id, kind)] = changed;
    }

    /// <summary>The Remix's controllers are players 1, 2… and the PC's come after them (the default). Read every frame.</summary>
    public bool RemixFirst
    {
        get => _remixFirst ??= settings.Get(ISettingsStore.GlobalScope, OrderKey) != "false";
        set { settings.Set(ISettingsStore.GlobalScope, OrderKey, value ? "true" : "false"); _remixFirst = value; }
    }
}
