using OpenMega.Core.Models;

namespace OpenMega.Core.Services;

public interface ILibraryRepository
{
    IReadOnlyList<LibraryEntry> GetLibrary(long profileId);
    long AddGame(Game game);
    /// <summary>Adds games in one transaction, skipping any whose file path or (system, title) is already in the library. Returns the number added.</summary>
    int AddGames(IEnumerable<Game> games);
    /// <summary>Removes the placeholder demo entries. Returns the number removed.</summary>
    int RemoveDemoGames();
    /// <summary>Takes a game out of the library (and everyone's favourites and history). A folder rescan won't add its file back; adding it on purpose does.</summary>
    void RemoveGame(long gameId);
    void AddLibraryFolder(string path);
    IReadOnlyList<string> GetLibraryFolders();
    /// <summary>
    /// Takes a game folder, or a subfolder of one, out of the library: its games go (files stay on the PC).
    /// A subfolder is remembered so rescans skip it. Returns how many games went.
    /// </summary>
    int RemoveFolder(string path);
    /// <summary>Subfolders taken out with <see cref="RemoveFolder"/>.</summary>
    IReadOnlyList<string> GetExcludedFolders();
    /// <summary>Lets a removed subfolder be scanned again.</summary>
    void RestoreFolder(string path);
    int CountGames();
    void SetFavorite(long profileId, long gameId, bool isFavorite);
    /// <summary>Sets the player's 1–5 star rating; null clears it.</summary>
    void SetRating(long profileId, long gameId, int? stars);
    /// <summary>Stores what was found about a game: its description and release year.</summary>
    void SetGameInfo(long gameId, string? description, int? year);
    /// <summary>Changes the name the library shows for a game.</summary>
    void SetTitle(long gameId, string title) { }
    void RecordPlay(long profileId, long gameId, TimeSpan duration);
}

public interface IProfileRepository
{
    IReadOnlyList<UserProfile> GetAll();
    UserProfile Create(string name, string avatarColor);
    void MarkUsed(long profileId);
    void Rename(long profileId, string name);
    void SetColor(long profileId, string avatarColor);
    void SetAvatar(long profileId, string? avatarPath);
    /// <summary>Removes the player and their favourites, play history and settings (not the games).</summary>
    void Delete(long profileId);
}

/// <summary>Key/value settings. Scope is "global" or "profile:{id}".</summary>
public interface ISettingsStore
{
    string? Get(string scope, string key);
    void Set(string scope, string key, string value);

    static string ProfileScope(long profileId) => $"profile:{profileId}";
    const string GlobalScope = "global";
}
