using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenMega.Core.Models;
using OpenMega.Core.Services;

namespace OpenMega.App.ViewModels;

/// <summary>A card on the Players screen: one player, or "Add player".</summary>
public partial class ProfileCardViewModel : ObservableObject
{
    public UserProfile? Profile { get; init; }
    public bool IsAdd => Profile is null;
    public string Name => Profile?.Name ?? "Add player";
    public string Initial => Profile is { } p ? p.Name[..1].ToUpperInvariant() : "+";
    public IBrush Brush => new SolidColorBrush(Color.Parse(Profile?.AvatarColor ?? "#2A2E38"));
    public Bitmap? Photo { get; init; }
    public bool HasPhoto => Photo != null;
    public bool IsCurrent { get; init; }
    public bool IsFavorite { get; init; }
    [ObservableProperty] public partial bool IsFocused { get; set; }
}

/// <summary>A row in the edit panel: Name, Photo, Colour, Delete, Done.</summary>
public partial class ProfileEditRowViewModel(string id, string title) : ObservableObject
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    [ObservableProperty] public partial string Value { get; set; } = "";
    [ObservableProperty] public partial bool IsFocused { get; set; }
}

/// <summary>
/// Players: switch player with A, add players, and edit one (Y): name, photo, colour, delete.
/// Each player has their own favourites, play history and settings; the games are shared.
/// </summary>
public partial class ProfilesViewModel : ViewModelBase, IInputHandler
{
    public static readonly string[] Colors = ["#22D3C5", "#E5484D", "#8E6BFF", "#2FA84F", "#F5A524", "#3E63DD", "#F76B15", "#D6409F"];

    private readonly IProfileRepository _profiles;
    private readonly Func<long, string> _profileFolder;
    private readonly ISettingsStore? _settings;
    public const string FavoriteKey = "profiles.favorite";
    private long _currentId;
    private UserProfile? _editing;
    private bool _confirmDelete;

    public ObservableCollection<ProfileCardViewModel> Cards { get; } = [];
    public ObservableCollection<ProfileEditRowViewModel> EditRows { get; } = [];
    [ObservableProperty] public partial int FocusIndex { get; set; }
    [ObservableProperty] public partial bool IsEditing { get; set; }
    /// <summary>Shown when the app opens: pick who's playing, then on to the dashboard.</summary>
    [ObservableProperty] public partial bool IsStartup { get; set; }
    [ObservableProperty] public partial string EditName { get; set; } = "";
    [ObservableProperty] public partial string EditTitle { get; set; } = "";
    [ObservableProperty] public partial Bitmap? EditPhoto { get; set; }
    [ObservableProperty] public partial IBrush EditBrush { get; set; } = Brushes.Gray;
    [ObservableProperty] public partial string EditInitial { get; set; } = "";
    [ObservableProperty] public partial string? Message { get; set; }
    public bool HasEditPhoto => EditPhoto != null;
    partial void OnEditPhotoChanged(Bitmap? value) => OnPropertyChanged(nameof(HasEditPhoto));

    public event Action? BackRequested;
    /// <summary>A player was picked on the startup screen: go on into the app.</summary>
    public event Action? StartupFinished;
    /// <summary>The player to switch to (also after their name or photo changed).</summary>
    public event Action<UserProfile>? ProfileChosen;
    /// <summary>Set by the view: lets the user pick a picture file.</summary>
    public Func<Task<string?>>? PickPhoto { get; set; }
    /// <summary>Set by the view: puts the keyboard in the name box.</summary>
    public Action? FocusNameBox { get; set; }

    public ProfilesViewModel(IProfileRepository profiles, Func<long, string> profileFolder, ISettingsStore? settings = null)
    {
        _settings = settings;
        _profiles = profiles;
        _profileFolder = profileFolder;
    }

    /// <summary>The favourite player, if one is set and still exists.</summary>
    public long? FavoriteId =>
        long.TryParse(_settings?.Get(ISettingsStore.GlobalScope, FavoriteKey), out var id) && _profiles.GetAll().Any(p => p.Id == id) ? id : null;

    /// <summary>The "who's playing?" screen when the app opens, with the favourite picked.</summary>
    public void StartUp(long currentId)
    {
        IsStartup = true;
        Refresh(currentId);
        if (FavoriteId is { } fav) Rebuild(fav);
    }

    public void Refresh(long currentId)
    {
        _currentId = currentId;
        IsEditing = false;
        Message = null;
        Rebuild(currentId);
    }

    private void Rebuild(long focusId)
    {
        foreach (var c in Cards) c.Photo?.Dispose();
        Cards.Clear();
        foreach (var p in _profiles.GetAll().OrderBy(p => p.CreatedAt))
            Cards.Add(new ProfileCardViewModel { Profile = p, Photo = LoadPhoto(p.AvatarPath, 240), IsCurrent = !IsStartup && p.Id == _currentId, IsFavorite = p.Id == FavoriteId });
        Cards.Add(new ProfileCardViewModel());
        var i = Cards.ToList().FindIndex(c => c.Profile?.Id == focusId);
        SetFocus(i < 0 ? 0 : i);
    }

    public static Bitmap? LoadPhoto(string? path, int width)
    {
        if (path is null || !File.Exists(path)) return null;
        try { using var s = File.OpenRead(path); return Bitmap.DecodeToWidth(s, width); }
        catch (Exception) { return null; }
    }

    /// <summary>The on-screen keyboard for typing a name with only a controller.</summary>
    public OnScreenKeyboardViewModel Keyboard { get; } = new();

    public void HandleInput(InputAction action)
    {
        if (Keyboard.IsOpen) { Keyboard.HandleInput(action); return; }
        if (IsEditing) { EditInput(action); return; }
        switch (action)
        {
            case InputAction.Left when FocusIndex > 0: SetFocus(FocusIndex - 1); break;
            case InputAction.Right when FocusIndex < Cards.Count - 1: SetFocus(FocusIndex + 1); break;
            case InputAction.Confirm: Choose(Cards[FocusIndex]); break;
            case InputAction.Favorite or InputAction.Save or InputAction.Menu when Cards[FocusIndex].Profile is { } p: StartEdit(p); break;
            case InputAction.Back when !IsStartup: BackRequested?.Invoke(); break;
        }
    }

    [RelayCommand]
    private void Choose(ProfileCardViewModel card)
    {
        SetFocus(Cards.IndexOf(card));
        if (card.Profile is { } p)
        {
            _profiles.MarkUsed(p.Id);
            ProfileChosen?.Invoke(p);
            if (IsStartup) { IsStartup = false; _currentId = p.Id; StartupFinished?.Invoke(); }
            return;
        }
        // Add player: "Player 2", "Player 3"… then straight into editing it.
        var all = _profiles.GetAll();
        var n = 2;
        while (all.Any(x => x.Name.Equals($"Player {n}", StringComparison.OrdinalIgnoreCase))) n++;
        var created = _profiles.Create($"Player {n}", Colors[all.Count % Colors.Length]);
        Rebuild(created.Id);
        StartEdit(created);
        // Straight to the keyboard with an empty name; cancelling keeps "Player N".
        OpenNameKeyboard("Name the new player", "");
    }

    [RelayCommand]
    private void Edit(ProfileCardViewModel card)
    {
        if (card.Profile is { } p) StartEdit(p);
    }

    private void StartEdit(UserProfile p)
    {
        _editing = p;
        _confirmDelete = false;
        EditName = p.Name;
        EditTitle = $"Edit {p.Name}";
        EditRows.Clear();
        EditRows.Add(new ProfileEditRowViewModel("name", "Name") { Value = p.Name });
        EditRows.Add(new ProfileEditRowViewModel("favorite", FavoriteId == p.Id ? "Favorite player" : "Set as favorite")
            { Value = FavoriteId == p.Id ? "★ Picked first when the app opens. A to unset" : "Picked first when the app opens" });
        EditRows.Add(new ProfileEditRowViewModel("photo", "Photo") { Value = p.AvatarPath != null ? "Change…" : "Add a photo…" });
        if (p.AvatarPath != null) EditRows.Add(new ProfileEditRowViewModel("nophoto", "Remove photo"));
        EditRows.Add(new ProfileEditRowViewModel("color", "Colour") { Value = "Next colour" });
        EditRows.Add(new ProfileEditRowViewModel("delete", "Delete player")
            { Value = _profiles.GetAll().Count > 1 ? "" : "Can't delete the only player" });
        EditRows.Add(new ProfileEditRowViewModel("done", "Done"));
        UpdatePreview(p);
        IsEditing = true;
        SetEditFocus(0);
    }

    private void UpdatePreview(UserProfile p)
    {
        EditPhoto?.Dispose();
        EditPhoto = LoadPhoto(p.AvatarPath, 240);
        EditBrush = new SolidColorBrush(Color.Parse(p.AvatarColor));
        EditInitial = p.Name[..1].ToUpperInvariant();
    }

    private int _editFocus;

    private void EditInput(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up when _editFocus > 0: SetEditFocus(_editFocus - 1); break;
            case InputAction.Down when _editFocus < EditRows.Count - 1: SetEditFocus(_editFocus + 1); break;
            case InputAction.Confirm: _ = ActivateRow(EditRows[_editFocus]); break;
            case InputAction.Back: FinishEdit(); break;
        }
    }

    private void SetEditFocus(int i)
    {
        _editFocus = i;
        for (var k = 0; k < EditRows.Count; k++) EditRows[k].IsFocused = k == i;
        if (EditRows[i].Id != "delete") _confirmDelete = false;
    }

    [RelayCommand]
    private async Task ActivateRow(ProfileEditRowViewModel row)
    {
        if (_editing is not { } p) return;
        SetEditFocus(EditRows.IndexOf(row));
        Message = null;
        switch (row.Id)
        {
            case "favorite":
                _settings?.Set(ISettingsStore.GlobalScope, FavoriteKey, FavoriteId == p.Id ? "" : p.Id.ToString());
                Message = FavoriteId == p.Id ? $"{p.Name} is now the favorite player." : $"{p.Name} is no longer the favorite.";
                Reopen(p);
                break;
            case "name":
                OpenNameKeyboard($"Name for {p.Name}", EditName);
                Message = null;
                break;
            case "photo":
                if (PickPhoto is null || await PickPhoto() is not { } file) break;
                try
                {
                    var target = Path.Combine(_profileFolder(p.Id), "avatar.png");
                    SavePhoto(file, target); // drawing has to happen on the UI thread
                    _profiles.SetAvatar(p.Id, target);
                    p.AvatarPath = target;
                    Reopen(p);
                }
                catch (Exception ex) { Message = $"That picture couldn't be used: {ex.Message}"; }
                break;
            case "nophoto":
                _profiles.SetAvatar(p.Id, null);
                p.AvatarPath = null;
                Reopen(p);
                break;
            case "color":
                var next = Colors[(Array.IndexOf(Colors, p.AvatarColor) + 1) % Colors.Length];
                _profiles.SetColor(p.Id, next);
                p.AvatarColor = next;
                UpdatePreview(p);
                break;
            case "delete":
                if (_profiles.GetAll().Count <= 1) break;
                if (!_confirmDelete)
                {
                    _confirmDelete = true;
                    row.Value = "Press A again to delete";
                    Message = $"Deleting {p.Name} removes their favourites, play history and settings. Games stay in the library.";
                    break;
                }
                _profiles.Delete(p.Id);
                IsEditing = false;
                _editing = null;
                if (p.Id == _currentId && _profiles.GetAll().FirstOrDefault() is { } other)
                {
                    _currentId = other.Id;
                    ProfileChosen?.Invoke(other);
                }
                Rebuild(_currentId);
                Message = $"Deleted {p.Name}.";
                break;
            case "done":
                FinishEdit();
                break;
        }
    }

    /// <summary>The on-screen keyboard (controller players); with a real keyboard, the name box works too.</summary>
    private void OpenNameKeyboard(string title, string start) =>
        Keyboard.Open(title, start, name =>
        {
            if (name.Length == 0) { Message = "A player needs a name."; return; }
            EditName = name;
            CommitName();
        });

    /// <summary>Enter in the name box.</summary>
    public void CommitName()
    {
        if (_editing is not { } p) return;
        try
        {
            _profiles.Rename(p.Id, EditName);
            p.Name = EditName.Trim();
            Message = $"Saved the name {p.Name}.";
            Reopen(p);
        }
        catch (ArgumentException ex) { Message = ex.Message.Split(" (Parameter")[0]; }
    }

    private void Reopen(UserProfile p)
    {
        var row = _editFocus;
        StartEdit(p);
        SetEditFocus(Math.Min(row, EditRows.Count - 1));
        if (p.Id == _currentId) ProfileChosen?.Invoke(p); // the dashboard shows the new name/photo
    }

    private void FinishEdit()
    {
        if (_editing is { } p && EditName.Trim() != p.Name && EditName.Trim().Length > 0)
        {
            CommitName();
            if (Message?.StartsWith("Saved") != true) return; // name not accepted: stay
        }
        var id = _editing?.Id ?? _currentId;
        IsEditing = false;
        _editing = null;
        Rebuild(id);
    }

    /// <summary>Copies a picture into the profile folder as a square 256-pixel PNG.</summary>
    private static void SavePhoto(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var input = File.OpenRead(source);
        using var full = new Bitmap(input);
        var side = Math.Min(full.PixelSize.Width, full.PixelSize.Height);
        var crop = new Avalonia.PixelRect((full.PixelSize.Width - side) / 2, (full.PixelSize.Height - side) / 2, side, side);
        using var square = new RenderTargetBitmap(new Avalonia.PixelSize(256, 256));
        using (var ctx = square.CreateDrawingContext())
            ctx.DrawImage(full, crop.ToRect(1), new Avalonia.Rect(0, 0, 256, 256));
        square.Save(target);
    }

    private void SetFocus(int i)
    {
        FocusIndex = i;
        for (var k = 0; k < Cards.Count; k++) Cards[k].IsFocused = k == i;
    }
}
