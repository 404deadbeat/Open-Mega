using OpenMega.Core.Models;

namespace OpenMega.Core.Services;

public interface ILibraryRepository
{
    IReadOnlyList<LibraryEntry> GetLibrary(long profileId);
    long AddGame(Game game);
    int CountGames();
    void SetFavorite(long profileId, long gameId, bool isFavorite);
    void RecordPlay(long profileId, long gameId, TimeSpan duration);
}

public interface IProfileRepository
{
    IReadOnlyList<UserProfile> GetAll();
    UserProfile Create(string name, string avatarColor);
    void MarkUsed(long profileId);
}

/// <summary>Key/value settings. Scope is "global" or "profile:{id}".</summary>
public interface ISettingsStore
{
    string? Get(string scope, string key);
    void Set(string scope, string key, string value);

    static string ProfileScope(long profileId) => $"profile:{profileId}";
    const string GlobalScope = "global";
}
