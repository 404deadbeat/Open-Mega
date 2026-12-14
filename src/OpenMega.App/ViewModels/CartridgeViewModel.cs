using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.Versioning;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.App.Services;
using OpenMega.Core.Emulation;
using OpenMega.Core.Models;
using OpenMega.Core.Services;
using OpenMega.Core.Systems;
using OpenMega.Hardware;

namespace OpenMega.App.ViewModels;

/// <summary>
/// The cartridge in the Remix's module: play it straight from the cartridge, save a copy to this PC,
/// or play the copy saved earlier. Both ways use the same file name, so emulator save files are shared.
/// </summary>
[SupportedOSPlatform("windows")]
public partial class CartridgeViewModel : ViewModelBase, IInputHandler
{
    public const string FolderKey = "cartridge.folder";

    private readonly RemixLink _link;
    private readonly GameLauncher _launcher;
    private readonly ILibraryRepository _library;
    private readonly ISettingsStore _settings;
    private readonly string _dataRoot;
    private readonly Func<long> _profileId;
    private readonly SettingRowViewModel _playCart, _save, _playSaved;
    private CancellationTokenSource? _cts;
    private N64Rom? _header;
    /// <summary>"SummerCart64" when a flash cart is in the slot: its games are on its SD card, so there is nothing to read.</summary>
    private string? _flashCart;
    private SnesHeader? _snes;

    public ObservableCollection<SettingRowViewModel> Rows { get; } = [];
    [ObservableProperty] public partial int FocusIndex { get; set; }
    [ObservableProperty] public partial string Title { get; set; } = "Cartridge";
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string ProgressText { get; set; } = "";

    public event Action? BackRequested;
    public event Action? LibraryChanged;

    public CartridgeViewModel(RemixLink link, GameLauncher launcher, ILibraryRepository library, ISettingsStore settings,
        string dataRoot, Func<long> profileId)
    {
        _link = link;
        _launcher = launcher;
        _library = library;
        _settings = settings;
        _dataRoot = dataRoot;
        _profileId = profileId;
        _playCart = new("", "Play from the cartridge", "Reads the cartridge (about 10 seconds), then starts it. Your save files stay on this PC.", () => _ = PlayFromCartridge());
        _save = new("", "Save to this PC", "Copies the game to this PC and adds it to your library, so you can play without the cartridge.", () => _ = SaveToPc());
        _playSaved = new("", "Play the saved copy", "Plays the copy on this PC. The cartridge doesn't need to be in.", PlaySaved);
        foreach (var r in new[] { _playCart, _save, _playSaved }) Rows.Add(r);
        UpdateFocus();
    }

    public string BackupFolder =>
        _settings.Get(ISettingsStore.GlobalScope, FolderKey) is { Length: > 0 } f ? f : Path.Combine(_dataRoot, "Cartridge Backups");

    // Which system the cartridge is: from the label read last (the module can be swapped meanwhile).
    private bool HasLabel => _header != null || _snes != null;
    private string SystemId => _snes != null ? "snes" : "n64";
    private string SystemName => KnownSystems.Get(SystemId).Name;
    private string SystemFolder => Path.Combine(BackupFolder, SystemName);
    /// <summary>What follows the system name: the N64 game code, or the SNES cartridge's region.</summary>
    private string? LabelCode => _snes != null ? _snes.RegionName : _header?.GameCode;

    /// <summary>What Play and Save say for a flash cart: Open-Mega reads cartridges, not the SD card inside one.</summary>
    private string FlashCartMessage =>
        $"{_flashCart} is a flash cart: its games are on its SD card. Copy them from the SD card into one of your game folders to play them in Open-Mega.";

    /// <summary>Called each time the screen opens: reads the cartridge's label.</summary>
    public async Task Open()
    {
        Message = null;
        _header = null;
        _flashCart = null;
        _snes = null;
        var module = RemixLink.DescribeModule(_link.ModuleType).Module;
        Title = _link.IsSnesModule ? "SNES cartridge" : "N64 cartridge";
        Subtitle = $"In the {(module != null ? module + " " : "")}{_link.ModuleType} module · reading its label…";
        UpdateRows();
        await RunBusy("Reading the label…", async ct =>
        {
            // Just after start-up the Remix may still be waking up.
            for (var i = 0; i < 100 && !(_link.IsOpen && _link.ModuleType != null && _link.CartridgeInserted); i++)
                await Task.Delay(100, ct);
            if (!await ReadLabel(ct)) throw new InvalidDataException("The cartridge didn't read cleanly. Reseat it in the module and try again.");
        });
        if (HasLabel)
            Subtitle = $"{SystemName} · {(LabelCode is { } code ? code + " · " : "")}{(File.Exists(SavedPath) ? "saved on this PC" : "not saved on this PC yet")}";
        else Subtitle = _flashCart != null ? FlashCartMessage : "Couldn't read the label.";
        UpdateRows();
    }

    /// <summary>Reads the label of the cartridge in whichever module is in. False if it didn't read cleanly.</summary>
    private async Task<bool> ReadLabel(CancellationToken ct)
    {
        _header = null;
        _flashCart = null;
        _snes = null;
        if (_link.IsSnesModule)
        {
            var block = await Task.Run(() => _link.ReadSnesHeader(ct), ct);
            if (SnesHeader.TryParse(block) is not { } s) return false;
            _snes = s;
            Title = NiceTitle(s.Title);
            var rdb = _launcher.RetroArchDatabase("Nintendo - Super Nintendo Entertainment System.rdb") ?? "";
            if (await Task.Run(() => OpenMega.Core.Artwork.GameDatabase.Find(rdb, FileName, Title), ct) is { } known)
                Title = OpenMega.Core.Artwork.GameDatabase.ReadableTitle(known.Name);
        }
        else
        {
            var bytes = await Task.Run(() => _link.ReadCartridgeHeader(ct), ct);
            // What the cart's header says, for carts O-Mega doesn't know yet (flash carts like the SummerCart64).
            if (OperatingSystem.IsWindows())
                OpenMega.Hardware.RemixLink.Log("N64 cart header: " + Convert.ToHexString(bytes, 0, Math.Min(0x40, bytes.Length))
                    + " \"" + new string(bytes.Skip(0x20).Take(0x14).Select(b => b is >= 0x20 and < 0x7F ? (char)b : '.').ToArray()) + "\"");
            if (N64Rom.TryParse(bytes) is not { } h)
            {
                if (N64Rom.FlashCartName(bytes) is not { } flash) return false;
                // A flash cart: show its name; there's no game on it to read (its games are on its SD card).
                _flashCart = flash;
                Title = flash;
                return true;
            }
            _header = h;
            Title = NiceTitle(h.Title);
            // The label can be vague ("THE LEGEND OF ZELDA"); Open-Mega's game list knows the game by its code,
            // and by the label's words when the code isn't listed.
            var rdb = _launcher.RetroArchDatabase("Nintendo - Nintendo 64.rdb") ?? "";
            var label = Title;
            if (await Task.Run(() => OpenMega.Core.Artwork.GameDatabase.NameForCode(rdb, h.GameCode)
                                     ?? OpenMega.Core.Artwork.GameDatabase.Find(rdb, label, label)?.Name, ct) is { } known)
                Title = OpenMega.Core.Artwork.GameDatabase.ReadableTitle(known);
        }
        return true;
    }

    /// <summary>Reads the cartridge's label for the dashboard: its name and game code (N64) or region (SNES).</summary>
    public async Task<(string Title, string? Code)?> Identify(CancellationToken ct)
    {
        for (var i = 0; i < 150 && !(_link.IsOpen && _link.ModuleType != null && _link.CartridgeInserted); i++)
            await Task.Delay(100, ct);
        if (!await ReadLabel(ct)) return null;
        return (Title, LabelCode);
    }

    /// <summary>
    /// Plays the cartridge straight from the dashboard.
    /// Reads the cartridge first (a few seconds), every time: the library is where the saved copy plays from.
    /// Returns null when the game started, or what went wrong.
    /// </summary>
    public async Task<string?> PlayNow(Action<string> progress, CancellationToken ct)
    {
        try
        {
            if (!HasLabel || _snes != null != _link.IsSnesModule) { progress("Reading the label…"); await ReadLabel(ct); }
            if (_flashCart != null) return FlashCartMessage;
            if (!HasLabel) return "The cartridge didn't read cleanly. Reseat it in the module and try again.";

            // Always from the cartridge itself; the saved copy is what the library plays. Same file name as the
            // saved copy, so both share one save file.
            var rom = await Task.Run(() => ReadChecked((done, total) =>
                Dispatcher.UIThread.Post(() => progress($"Reading the cartridge… {100 * done / total}%")), ct), ct);
            var folder = Path.Combine(_dataRoot, "Cache", "Cartridge");
            Directory.CreateDirectory(folder);
            foreach (var old in Directory.GetFiles(folder)) TryDelete(old);
            var path = Path.Combine(folder, FileName);
            await File.WriteAllBytesAsync(path, rom, ct);
            return _launcher.Play(path, SystemId, Title, null, _profileId());
        }
        catch (OperationCanceledException) { return "Stopped."; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or TimeoutException or UnauthorizedAccessException or NotSupportedException)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Saves the cartridge to this PC straight from the dashboard and adds it to the library.
    /// Returns a message to show: where it went, or what went wrong.
    /// </summary>
    public async Task<string> SaveNow(Action<string> progress, CancellationToken ct)
    {
        try
        {
            if (!HasLabel || _snes != null != _link.IsSnesModule) { progress("Reading the label…"); await ReadLabel(ct); }
            if (_flashCart != null) return FlashCartMessage;
            if (!HasLabel) return "The cartridge didn't read cleanly. Reseat it in the module and try again.";
            if (SavedCopyMatches()) return $"{Title} is already saved on this PC.";

            var rom = await Task.Run(() => ReadChecked((done, total) =>
                Dispatcher.UIThread.Post(() => progress($"Saving… {100 * done / total}%")), ct), ct);
            Directory.CreateDirectory(SystemFolder);
            await File.WriteAllBytesAsync(SavedPath, rom, ct);
            if (!_library.GetLibrary(_profileId()).Any(e => string.Equals(e.Game.FilePath, SavedPath, StringComparison.OrdinalIgnoreCase)))
                _library.AddGame(new Game { Title = Title, SystemId = SystemId, FilePath = SavedPath });
            LibraryChanged?.Invoke();
            return $"Saved {Title} to this PC. It's in your library under {SystemName}.";
        }
        catch (OperationCanceledException) { return "Stopped."; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or TimeoutException or UnauthorizedAccessException or NotSupportedException)
        {
            return ex.Message;
        }
    }

    /// <summary>Whether the copy saved on this PC is this same cartridge (same header checksums).</summary>
    private bool SavedCopyMatches()
    {
        if (!File.Exists(SavedPath)) return false;
        if (_snes is { } s) return SnesHeader.ChecksumMatches(File.ReadAllBytes(SavedPath), s.Checksum);
        return _header is { } h && N64Rom.TryParse(ReadStart(SavedPath)) is { } saved && saved.Crc1 == h.Crc1 && saved.Crc2 == h.Crc2;
    }

    private static byte[] ReadStart(string path)
    {
        using var f = File.OpenRead(path);
        var b = new byte[4096];
        f.ReadExactly(b, 0, (int)Math.Min(b.Length, f.Length));
        return b;
    }

    private string FileName =>
        _snes is { } s ? $"{Safe(NiceTitle(s.Title))} ({s.Checksum:X4}).sfc"
        : _header is { } h ? $"{Safe(NiceTitle(h.Title))} ({h.GameCode}).z64" : "cartridge.z64";
    private string SavedPath => Path.Combine(SystemFolder, FileName);

    private void UpdateRows()
    {
        var saved = HasLabel && File.Exists(SavedPath);
        _playCart.Value = HasLabel ? "" : "—";
        _save.Value = saved ? "Saved ✓" : "";
        _playSaved.Value = saved ? "" : "Not saved yet";
    }

    private async Task PlayFromCartridge()
    {
        if (!HasLabel) { await Open(); if (!HasLabel) return; }
        byte[]? rom = null;
        await RunBusy("Reading the cartridge…", async ct => rom = await ReadVerified(ct));
        if (rom is null) return;

        // Same file name as the saved copy, so the emulator's save file is shared between the two.
        var folder = Path.Combine(_dataRoot, "Cache", "Cartridge");
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.GetFiles(folder)) TryDelete(old);
        var path = Path.Combine(folder, FileName);
        await File.WriteAllBytesAsync(path, rom);
        Launch(path, null);
    }

    private async Task SaveToPc()
    {
        if (!HasLabel) { await Open(); if (!HasLabel) return; }
        byte[]? rom = null;
        await RunBusy("Copying the cartridge to this PC…", async ct => rom = await ReadVerified(ct));
        if (rom is null) return;

        Directory.CreateDirectory(SystemFolder);
        await File.WriteAllBytesAsync(SavedPath, rom);
        if (!_library.GetLibrary(_profileId()).Any(e => string.Equals(e.Game.FilePath, SavedPath, StringComparison.OrdinalIgnoreCase)))
        {
            _library.AddGame(new Game { Title = Title, SystemId = SystemId, FilePath = SavedPath, Year = null });
            LibraryChanged?.Invoke();
        }
        Subtitle = $"{SystemName} · {(LabelCode is { } code ? code + " · " : "")}saved on this PC";
        Message = $"Saved to {SavedPath}. It's in your library under {SystemName}.";
        UpdateRows();
        FocusIndex = Rows.IndexOf(_playSaved);
    }

    private void PlaySaved()
    {
        if (!HasLabel || !File.Exists(SavedPath)) { Message = "Save the game to this PC first."; return; }
        var game = _library.GetLibrary(_profileId()).FirstOrDefault(e => string.Equals(e.Game.FilePath, SavedPath, StringComparison.OrdinalIgnoreCase));
        Launch(SavedPath, game?.Game.Id);
    }

    private void Launch(string path, long? gameId)
    {
        var error = _launcher.Play(path, SystemId, Title, gameId, _profileId());
        Message = error ?? $"Playing {Title}. Close the emulator to come back here.";
    }

    /// <summary>Reads the whole cartridge and checks it against the checksum stored in it.</summary>
    private async Task<byte[]> ReadVerified(CancellationToken ct) =>
        await Task.Run(() => ReadChecked((done, total) => Dispatcher.UIThread.Post(() =>
        {
            Progress = 100.0 * done / total;
            ProgressText = $"{done / (1 << 20)} MB";
        }), ct), ct);

    /// <summary>Reads the whole cartridge for the label read last; throws if it doesn't match its checksum.</summary>
    private byte[] ReadChecked(Action<long, long> progress, CancellationToken ct)
    {
        const string Mismatch = "The copy doesn't match the cartridge's checksum. Clean the contacts, reseat it and try again.";
        if (_snes is { } s)
        {
            if (s.Unsupported is { } why) throw new NotSupportedException(why);
            var rom = _link.ReadSnesCartridge(s.RomBytes, s.ReadsFromC0, progress, ct);
            if (!SnesHeader.ChecksumMatches(rom, s.Checksum)) throw new InvalidDataException(Mismatch);
            return rom;
        }
        var n64 = _link.ReadCartridge(progress, ct);
        if (N64Rom.VerifyChecksum(n64) == false) throw new InvalidDataException(Mismatch);
        return n64;
    }

    private async Task RunBusy(string what, Func<CancellationToken, Task> work)
    {
        if (IsBusy) return;
        _cts = new CancellationTokenSource();
        IsBusy = true;
        Progress = 0;
        ProgressText = what;
        Message = null;
        try { await work(_cts.Token); }
        catch (OperationCanceledException) { Message = "Stopped."; }
        catch (Exception ex) { Message = ex.Message; }
        finally
        {
            IsBusy = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    private static string NiceTitle(string raw) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(raw.Trim().ToLowerInvariant());

    private static string Safe(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    partial void OnFocusIndexChanged(int value) => UpdateFocus();

    private void UpdateFocus()
    {
        for (var i = 0; i < Rows.Count; i++) Rows[i].IsFocused = i == FocusIndex;
    }

    [RelayCommand]
    private void ActivateRow(SettingRowViewModel row)
    {
        FocusIndex = Rows.IndexOf(row);
        if (!IsBusy) row.Activate();
    }

    [RelayCommand]
    private void Back()
    {
        if (IsBusy) { _cts?.Cancel(); return; }
        BackRequested?.Invoke();
    }

    public void HandleInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up when FocusIndex > 0: FocusIndex--; break;
            case InputAction.Down when FocusIndex < Rows.Count - 1: FocusIndex++; break;
            case InputAction.Confirm when !IsBusy: Rows[FocusIndex].Activate(); break;
            case InputAction.Back: Back(); break;
        }
    }
}
