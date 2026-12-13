using Microsoft.Data.Sqlite;
using OpenMega.Core.Models;
using OpenMega.Core.Services;
using static OpenMega.Data.OpenMegaDatabase;

namespace OpenMega.Data;

public sealed class SqliteLibraryRepository(OpenMegaDatabase db) : ILibraryRepository
{
    public IReadOnlyList<LibraryEntry> GetLibrary(long profileId)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT g.id, g.title, g.system_id, g.file_path, g.cover_path, g.description, g.year,
                   g.publisher, g.genre, g.added_at, g.is_demo,
                   COALESCE(pg.is_favorite,0), pg.last_played, COALESCE(pg.play_count,0), COALESCE(pg.play_seconds,0), pg.rating
            FROM games g
            LEFT JOIN profile_games pg ON pg.game_id = g.id AND pg.profile_id = $p
            """;
        cmd.Parameters.AddWithValue("$p", profileId);
        using var r = cmd.ExecuteReader();
        var list = new List<LibraryEntry>();
        while (r.Read())
        {
            var game = new Game
            {
                Id = r.GetInt64(0),
                Title = r.GetString(1),
                SystemId = r.GetString(2),
                FilePath = r.IsDBNull(3) ? null : r.GetString(3),
                CoverPath = r.IsDBNull(4) ? null : r.GetString(4),
                Description = r.IsDBNull(5) ? null : r.GetString(5),
                Year = r.IsDBNull(6) ? null : r.GetInt32(6),
                Publisher = r.IsDBNull(7) ? null : r.GetString(7),
                Genre = r.IsDBNull(8) ? null : r.GetString(8),
                AddedAt = FromDb(r.GetString(9)),
                IsDemo = r.GetInt64(10) != 0,
            };
            var stats = new ProfileGameStats
            {
                IsFavorite = r.GetInt64(11) != 0,
                LastPlayed = r.IsDBNull(12) ? null : FromDb(r.GetString(12)),
                PlayCount = r.GetInt32(13),
                PlayTime = TimeSpan.FromSeconds(r.GetInt64(14)),
                Rating = r.IsDBNull(15) ? null : r.GetInt32(15),
            };
            list.Add(new LibraryEntry(game, stats));
        }
        return list;
    }

    public long AddGame(Game g)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO games(title, system_id, file_path, cover_path, description, year, publisher, genre, added_at, is_demo)
            VALUES($t,$s,$f,$c,$d,$y,$p,$g,$a,$demo) RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$t", g.Title);
        cmd.Parameters.AddWithValue("$s", g.SystemId);
        cmd.Parameters.AddWithValue("$f", (object?)g.FilePath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$c", (object?)g.CoverPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$d", (object?)g.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$y", (object?)g.Year ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$p", (object?)g.Publisher ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$g", (object?)g.Genre ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$a", ToDb(g.AddedAt));
        cmd.Parameters.AddWithValue("$demo", g.IsDemo ? 1 : 0);
        g.Id = (long)cmd.ExecuteScalar()!;
        if (g.FilePath != null)
        {
            // Added on purpose: no longer a removed game.
            using var un = c.CreateCommand();
            un.CommandText = "DELETE FROM removed_games WHERE file_path = $f;";
            un.Parameters.AddWithValue("$f", g.FilePath);
            un.ExecuteNonQuery();
        }
        return g.Id;
    }

    public int AddGames(IEnumerable<Game> games)
    {
        using var c = db.Open();
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var q = c.CreateCommand())
        {
            q.CommandText = "SELECT system_id, title, COALESCE(file_path,'') FROM games WHERE is_demo = 0;";
            using var r = q.ExecuteReader();
            while (r.Read())
            {
                existing.Add("t|" + r.GetString(0) + "|" + r.GetString(1));
                if (r.GetString(2).Length > 0) existing.Add("p|" + r.GetString(2));
            }
        }
        using (var q = c.CreateCommand())
        {
            q.CommandText = "SELECT file_path FROM removed_games;";
            using var r = q.ExecuteReader();
            while (r.Read()) existing.Add("p|" + r.GetString(0));
        }
        var excluded = ReadExcluded(c);
        games = games.Where(g => g.FilePath is not { } f || !excluded.Any(x => IsUnder(f, x)));

        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO games(title, system_id, file_path, cover_path, description, year, publisher, genre, added_at, is_demo)
            VALUES($t,$s,$f,NULL,$d,$y,$p,$g,$a,0);
            """;
        var pT = cmd.Parameters.Add("$t", Microsoft.Data.Sqlite.SqliteType.Text);
        var pS = cmd.Parameters.Add("$s", Microsoft.Data.Sqlite.SqliteType.Text);
        var pF = cmd.Parameters.Add("$f", Microsoft.Data.Sqlite.SqliteType.Text);
        var pD = cmd.Parameters.Add("$d", Microsoft.Data.Sqlite.SqliteType.Text);
        var pY = cmd.Parameters.Add("$y", Microsoft.Data.Sqlite.SqliteType.Integer);
        var pP = cmd.Parameters.Add("$p", Microsoft.Data.Sqlite.SqliteType.Text);
        var pG = cmd.Parameters.Add("$g", Microsoft.Data.Sqlite.SqliteType.Text);
        var pA = cmd.Parameters.Add("$a", Microsoft.Data.Sqlite.SqliteType.Text);

        var added = 0;
        foreach (var g in games)
        {
            if (g.FilePath != null && existing.Contains("p|" + g.FilePath)) continue;
            if (!existing.Add("t|" + g.SystemId + "|" + g.Title)) continue;
            pT.Value = g.Title; pS.Value = g.SystemId; pF.Value = (object?)g.FilePath ?? DBNull.Value;
            pD.Value = (object?)g.Description ?? DBNull.Value; pY.Value = (object?)g.Year ?? DBNull.Value;
            pP.Value = (object?)g.Publisher ?? DBNull.Value; pG.Value = (object?)g.Genre ?? DBNull.Value;
            pA.Value = ToDb(g.AddedAt);
            added += cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return added;
    }

    public void RemoveGame(long gameId)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$id", gameId);
        cmd.CommandText = """
            INSERT OR IGNORE INTO removed_games(file_path) SELECT file_path FROM games WHERE id = $id AND file_path IS NOT NULL;
            DELETE FROM collection_games WHERE game_id = $id;
            DELETE FROM profile_games WHERE game_id = $id;
            DELETE FROM games WHERE id = $id;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public int RemoveDemoGames()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM games WHERE is_demo = 1;";
        return cmd.ExecuteNonQuery();
    }

    public void AddLibraryFolder(string path)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO library_folders(path) VALUES($p);";
        cmd.Parameters.AddWithValue("$p", path);
        cmd.ExecuteNonQuery();
    }

    public int RemoveFolder(string path)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        using var c = db.Open();
        var roots = new List<string>();
        using (var q = c.CreateCommand())
        {
            q.CommandText = "SELECT path FROM library_folders;";
            using var r = q.ExecuteReader();
            while (r.Read()) roots.Add(r.GetString(0));
        }
        var gone = new List<long>();
        using (var q = c.CreateCommand())
        {
            q.CommandText = "SELECT id, file_path FROM games WHERE file_path IS NOT NULL;";
            using var r = q.ExecuteReader();
            while (r.Read()) if (IsUnder(r.GetString(1), path)) gone.Add(r.GetInt64(0));
        }

        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        var id = cmd.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Integer);
        cmd.CommandText = "DELETE FROM collection_games WHERE game_id = $id; DELETE FROM profile_games WHERE game_id = $id; DELETE FROM games WHERE id = $id;";
        foreach (var g in gone) { id.Value = g; cmd.ExecuteNonQuery(); }
        cmd.Parameters.Clear();

        // The folder itself, and any game folders inside it, stop being scanned.
        foreach (var root in roots.Where(r => IsUnder(r, path) || string.Equals(Path.TrimEndingDirectorySeparator(r), path, StringComparison.OrdinalIgnoreCase)))
        {
            cmd.CommandText = "DELETE FROM library_folders WHERE path = $p;";
            cmd.Parameters.AddWithValue("$p", root);
            cmd.ExecuteNonQuery();
            cmd.Parameters.Clear();
        }
        // Exclusions inside it are no longer needed…
        foreach (var x in ReadExcluded(c).Where(x => IsUnder(x, path) || string.Equals(x, path, StringComparison.OrdinalIgnoreCase)))
        {
            cmd.CommandText = "DELETE FROM excluded_folders WHERE path = $p;";
            cmd.Parameters.AddWithValue("$p", x);
            cmd.ExecuteNonQuery();
            cmd.Parameters.Clear();
        }
        // …but a subfolder of a game folder that stays is remembered, so a rescan skips it.
        if (roots.Any(r => IsUnder(path, r)))
        {
            cmd.CommandText = "INSERT OR IGNORE INTO excluded_folders(path) VALUES($p);";
            cmd.Parameters.AddWithValue("$p", path);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return gone.Count;
    }

    public IReadOnlyList<string> GetExcludedFolders()
    {
        using var c = db.Open();
        return ReadExcluded(c);
    }

    public void RestoreFolder(string path)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM excluded_folders WHERE path = $p;";
        cmd.Parameters.AddWithValue("$p", Path.TrimEndingDirectorySeparator(path));
        cmd.ExecuteNonQuery();
    }

    private static List<string> ReadExcluded(Microsoft.Data.Sqlite.SqliteConnection c)
    {
        using var q = c.CreateCommand();
        q.CommandText = "SELECT path FROM excluded_folders ORDER BY path;";
        using var r = q.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>True when <paramref name="path"/> is inside <paramref name="folder"/> (not the folder itself).</summary>
    public static bool IsUnder(string path, string folder)
    {
        var f = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        return path.Length > f.Length && path.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> GetLibraryFolders()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT path FROM library_folders ORDER BY path;";
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    public int CountGames()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM games;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public void SetFavorite(long profileId, long gameId, bool isFavorite)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO profile_games(profile_id, game_id, is_favorite) VALUES($p,$g,$f)
            ON CONFLICT(profile_id, game_id) DO UPDATE SET is_favorite = excluded.is_favorite;
            """;
        cmd.Parameters.AddWithValue("$p", profileId);
        cmd.Parameters.AddWithValue("$g", gameId);
        cmd.Parameters.AddWithValue("$f", isFavorite ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public void SetRating(long profileId, long gameId, int? stars)
    {
        if (stars is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(stars));
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO profile_games(profile_id, game_id, rating) VALUES($p,$g,$r)
            ON CONFLICT(profile_id, game_id) DO UPDATE SET rating = excluded.rating;
            """;
        cmd.Parameters.AddWithValue("$p", profileId);
        cmd.Parameters.AddWithValue("$g", gameId);
        cmd.Parameters.AddWithValue("$r", (object?)stars ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void SetGameInfo(long gameId, string? description, int? year)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE games SET description = $d, year = COALESCE($y, year) WHERE id = $g;";
        cmd.Parameters.AddWithValue("$g", gameId);
        cmd.Parameters.AddWithValue("$d", (object?)description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$y", (object?)year ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void SetTitle(long gameId, string title)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE games SET title = $t WHERE id = $g;";
        cmd.Parameters.AddWithValue("$g", gameId);
        cmd.Parameters.AddWithValue("$t", title);
        cmd.ExecuteNonQuery();
    }

    public void RecordPlay(long profileId, long gameId, TimeSpan duration)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO profile_games(profile_id, game_id, last_played, play_count, play_seconds) VALUES($p,$g,$now,1,$s)
            ON CONFLICT(profile_id, game_id) DO UPDATE SET
                last_played = excluded.last_played,
                play_count = play_count + 1,
                play_seconds = play_seconds + excluded.play_seconds;
            """;
        cmd.Parameters.AddWithValue("$p", profileId);
        cmd.Parameters.AddWithValue("$g", gameId);
        cmd.Parameters.AddWithValue("$now", ToDb(DateTime.UtcNow));
        cmd.Parameters.AddWithValue("$s", (long)duration.TotalSeconds);
        cmd.ExecuteNonQuery();
    }
}

public sealed class SqliteProfileRepository(OpenMegaDatabase db) : IProfileRepository
{
    public IReadOnlyList<UserProfile> GetAll()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, avatar_color, created_at, last_used_at, avatar_path FROM profiles ORDER BY COALESCE(last_used_at, created_at) DESC;";
        using var r = cmd.ExecuteReader();
        var list = new List<UserProfile>();
        while (r.Read())
            list.Add(new UserProfile
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                AvatarColor = r.GetString(2),
                CreatedAt = FromDb(r.GetString(3)),
                LastUsedAt = r.IsDBNull(4) ? null : FromDb(r.GetString(4)),
                AvatarPath = r.IsDBNull(5) ? null : r.GetString(5),
            });
        return list;
    }

    public UserProfile Create(string name, string avatarColor)
    {
        name = name.Trim();
        if (name.Length is 0 or > 32) throw new ArgumentException("Profile name must be 1–32 characters.", nameof(name));
        var p = new UserProfile { Name = name, AvatarColor = avatarColor };
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO profiles(name, avatar_color, created_at) VALUES($n,$c,$t) RETURNING id;";
        cmd.Parameters.AddWithValue("$n", p.Name);
        cmd.Parameters.AddWithValue("$c", p.AvatarColor);
        cmd.Parameters.AddWithValue("$t", ToDb(p.CreatedAt));
        p.Id = (long)cmd.ExecuteScalar()!;
        return p;
    }

    public void MarkUsed(long profileId)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE profiles SET last_used_at = $t WHERE id = $id;";
        cmd.Parameters.AddWithValue("$t", ToDb(DateTime.UtcNow));
        cmd.Parameters.AddWithValue("$id", profileId);
        cmd.ExecuteNonQuery();
    }
    public void Rename(long profileId, string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > 32) throw new ArgumentException("Names are 1–32 characters.", nameof(name));
        if (GetAll().Any(p => p.Id != profileId && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"There's already a player called {name}.", nameof(name));
        Exec("UPDATE profiles SET name = $v WHERE id = $id;", profileId, name);
    }

    public void SetColor(long profileId, string avatarColor) =>
        Exec("UPDATE profiles SET avatar_color = $v WHERE id = $id;", profileId, avatarColor);

    public void SetAvatar(long profileId, string? avatarPath) =>
        Exec("UPDATE profiles SET avatar_path = $v WHERE id = $id;", profileId, avatarPath);

    public void Delete(long profileId)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        foreach (var sql in new[]
        {
            "DELETE FROM collection_games WHERE collection_id IN (SELECT id FROM collections WHERE profile_id = $id);",
            "DELETE FROM collections WHERE profile_id = $id;",
            "DELETE FROM profile_games WHERE profile_id = $id;",
            "DELETE FROM settings WHERE scope = 'profile:' || $id;",
            "DELETE FROM profiles WHERE id = $id;",
        })
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$id", profileId);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private void Exec(string sql, long profileId, string? value)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", profileId);
        cmd.Parameters.AddWithValue("$v", (object?)value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
}

public sealed class SqliteSettingsStore(OpenMegaDatabase db) : ISettingsStore
{
    public string? Get(string scope, string key)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE scope=$s AND key=$k;";
        cmd.Parameters.AddWithValue("$s", scope);
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void Set(string scope, string key, string value)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO settings(scope, key, value) VALUES($s,$k,$v)
            ON CONFLICT(scope, key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$s", scope);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }
}
