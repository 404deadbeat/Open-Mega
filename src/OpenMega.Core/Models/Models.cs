namespace OpenMega.Core.Models;

/// <summary>A console/platform OpenMega knows about.</summary>
public sealed record GameSystem(
    string Id,
    string Name,
    string ShortName,
    string Manufacturer,
    int Year,
    string AccentColor,
    IReadOnlyList<string> Extensions);

/// <summary>A game in the shared library (shared by every local profile).</summary>
public sealed class Game
{
    public long Id { get; set; }
    public required string Title { get; set; }
    public required string SystemId { get; set; }
    public string? FilePath { get; set; }
    public string? CoverPath { get; set; }
    public string? Description { get; set; }
    public int? Year { get; set; }
    public string? Publisher { get; set; }
    public string? Genre { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    public bool IsDemo { get; set; }
}

/// <summary>Per-profile data about one game (favorites, play history).</summary>
public sealed class ProfileGameStats
{
    public bool IsFavorite { get; set; }
    public DateTime? LastPlayed { get; set; }
    public int PlayCount { get; set; }
    public TimeSpan PlayTime { get; set; }
    /// <summary>The player's own rating, 1–5 stars, or null when not rated.</summary>
    public int? Rating { get; set; }
}

/// <summary>A local, offline OpenMega account.</summary>
public sealed class UserProfile
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public string AvatarColor { get; set; } = "#22D3C5";
    /// <summary>The player's photo (a PNG in their profile folder), or null for the coloured initial.</summary>
    public string? AvatarPath { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }
}

public sealed record LibraryEntry(Game Game, ProfileGameStats Stats);

/// <summary>Device-independent input actions. Keyboard, controllers and the
/// Remix hardware all translate into these, so screens never care about devices.</summary>
public enum InputAction
{
    Up, Down, Left, Right,
    Confirm, Back, Favorite, Menu, AddGames,
    PreviousSection, NextSection,
    /// <summary>D-pad Right + Start together: the in-game menu.</summary>
    GameMenu,
    /// <summary>X: save the cartridge or disc to this PC (favourite in the game grid).</summary>
    Save,
}
