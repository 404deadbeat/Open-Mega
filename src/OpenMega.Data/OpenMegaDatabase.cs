using Microsoft.Data.Sqlite;

namespace OpenMega.Data;

/// <summary>Opens the local SQLite database and applies schema migrations (PRAGMA user_version).</summary>
public sealed class OpenMegaDatabase
{
    private readonly string _connectionString;

    public OpenMegaDatabase(string databaseFile)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        }.ToString();
        Migrate();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    private static readonly string[] Migrations =
    [
        // v1 — foundation
        """
        CREATE TABLE settings(
            scope TEXT NOT NULL, key TEXT NOT NULL, value TEXT NOT NULL,
            PRIMARY KEY(scope, key));

        CREATE TABLE profiles(
            id INTEGER PRIMARY KEY,
            name TEXT NOT NULL UNIQUE COLLATE NOCASE,
            avatar_color TEXT NOT NULL,
            created_at TEXT NOT NULL,
            last_used_at TEXT);

        CREATE TABLE games(
            id INTEGER PRIMARY KEY,
            title TEXT NOT NULL,
            system_id TEXT NOT NULL,
            file_path TEXT UNIQUE,
            cover_path TEXT,
            description TEXT,
            year INTEGER,
            publisher TEXT,
            genre TEXT,
            added_at TEXT NOT NULL,
            is_demo INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX ix_games_system ON games(system_id);

        CREATE TABLE profile_games(
            profile_id INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,
            game_id INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE,
            is_favorite INTEGER NOT NULL DEFAULT 0,
            last_played TEXT,
            play_count INTEGER NOT NULL DEFAULT 0,
            play_seconds INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY(profile_id, game_id));

        CREATE TABLE collections(
            id INTEGER PRIMARY KEY,
            profile_id INTEGER NOT NULL REFERENCES profiles(id) ON DELETE CASCADE,
            name TEXT NOT NULL);

        CREATE TABLE collection_games(
            collection_id INTEGER NOT NULL REFERENCES collections(id) ON DELETE CASCADE,
            game_id INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE,
            PRIMARY KEY(collection_id, game_id));

        CREATE TABLE library_folders(
            id INTEGER PRIMARY KEY,
            path TEXT NOT NULL UNIQUE,
            system_id TEXT);
        """,
        // v2 — profile photos
        """
        ALTER TABLE profiles ADD COLUMN avatar_path TEXT;
        """,
        // v3 — games the player removed: a folder rescan doesn't add them back
        """
        CREATE TABLE removed_games(file_path TEXT PRIMARY KEY COLLATE NOCASE);
        """,
        // v4 — subfolders the player took out of a game folder: scans skip them
        """
        CREATE TABLE excluded_folders(path TEXT PRIMARY KEY COLLATE NOCASE);
        """,
        // v5 — each player's 1–5 star rating of a game
        """
        ALTER TABLE profile_games ADD COLUMN rating INTEGER;
        """,
    ];

    private void Migrate()
    {
        using var c = Open();
        using (var wal = c.CreateCommand()) { wal.CommandText = "PRAGMA journal_mode=WAL;"; wal.ExecuteNonQuery(); }

        long version;
        using (var cmd = c.CreateCommand()) { cmd.CommandText = "PRAGMA user_version;"; version = (long)cmd.ExecuteScalar()!; }

        for (var v = (int)version; v < Migrations.Length; v++)
        {
            using var tx = c.BeginTransaction();
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = Migrations[v] + $"\nPRAGMA user_version = {v + 1};";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public static string ToDb(DateTime d) => d.ToUniversalTime().ToString("o");
    public static DateTime FromDb(string s) => DateTime.Parse(s, null, System.Globalization.DateTimeStyles.RoundtripKind);
}
