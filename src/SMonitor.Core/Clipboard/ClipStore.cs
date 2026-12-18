using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace SMonitor.Core.Clipboard;

/// <summary>SQLite backed clipboard history with substring search over text, OCR text and source app.</summary>
public sealed class ClipStore : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _gate = new();
    public string ImagesDir { get; }

    /// <summary>Optional: extra spellings of a query word (e.g. same keys typed in another keyboard layout).</summary>
    public Func<string, IEnumerable<string>>? QueryVariants { get; set; }

    public event Action? Changed;

    public ClipStore(string dataDir, bool inMemory = false)
    {
        Directory.CreateDirectory(dataDir);
        ImagesDir = Path.Combine(dataDir, "images");
        Directory.CreateDirectory(ImagesDir);
        _db = new SqliteConnection(inMemory ? "Data Source=:memory:" : $"Data Source={Path.Combine(dataDir, "history.db")}");
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
        Exec(@"CREATE TABLE IF NOT EXISTS clips(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                kind INTEGER NOT NULL,
                text TEXT, ocr TEXT, image_path TEXT,
                width INTEGER, height INTEGER,
                source TEXT, search TEXT NOT NULL,
                created INTEGER NOT NULL,
                pinned INTEGER NOT NULL DEFAULT 0,
                use_count INTEGER NOT NULL DEFAULT 0,
                hash TEXT NOT NULL UNIQUE);
              CREATE INDEX IF NOT EXISTS ix_clips_created ON clips(created DESC);");
    }

    private void Exec(string sql)
    {
        using var c = _db.CreateCommand();
        c.CommandText = sql;
        c.ExecuteNonQuery();
    }

    // ------------------------------------------------------------------ helpers

    public static string Normalize(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        bool space = false;
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch)) { space = true; continue; }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            var c = char.ToLowerInvariant(ch);
            sb.Append(c == 'ё' ? 'е' : c);
        }
        return sb.ToString();
    }

    public static string HashOf(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    public static string HashOf(string text) => "t:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static long ToMs(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static DateTime FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;

    private static string BuildSearch(ClipItem i) => Normalize($"{i.Text} {i.Ocr} {i.Source}");

    private const string Cols = "id,kind,text,ocr,image_path,width,height,source,created,pinned,use_count,hash";

    private static ClipItem Read(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Kind = (ClipKind)r.GetInt32(1),
        Text = r.IsDBNull(2) ? null : r.GetString(2),
        Ocr = r.IsDBNull(3) ? null : r.GetString(3),
        ImagePath = r.IsDBNull(4) ? null : r.GetString(4),
        Width = r.IsDBNull(5) ? 0 : r.GetInt32(5),
        Height = r.IsDBNull(6) ? 0 : r.GetInt32(6),
        Source = r.IsDBNull(7) ? "" : r.GetString(7),
        Created = FromMs(r.GetInt64(8)),
        Pinned = r.GetInt32(9) != 0,
        UseCount = r.GetInt32(10),
        Hash = r.GetString(11),
    };

    // ------------------------------------------------------------------ write

    /// <summary>Adds an item or, if identical content exists, moves it to the top. Returns the stored item.</summary>
    public (ClipItem item, bool isNew) Add(ClipItem item)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            long now = ToMs(DateTime.UtcNow);

            using (var find = _db.CreateCommand())
            {
                find.Transaction = tx;
                find.CommandText = $"SELECT {Cols} FROM clips WHERE hash=$h";
                find.Parameters.AddWithValue("$h", item.Hash);
                using var r = find.ExecuteReader();
                if (r.Read())
                {
                    var existing = Read(r);
                    r.Close();
                    using var up = _db.CreateCommand();
                    up.Transaction = tx;
                    up.CommandText = "UPDATE clips SET created=$c WHERE id=$id";
                    up.Parameters.AddWithValue("$c", now);
                    up.Parameters.AddWithValue("$id", existing.Id);
                    up.ExecuteNonQuery();
                    tx.Commit();
                    existing.Created = FromMs(now);
                    Raise();
                    return (existing, false);
                }
            }

            using var ins = _db.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = @"INSERT INTO clips(kind,text,ocr,image_path,width,height,source,search,created,pinned,use_count,hash)
                                VALUES($k,$t,$o,$p,$w,$h,$s,$q,$c,0,0,$hash); SELECT last_insert_rowid();";
            ins.Parameters.AddWithValue("$k", (int)item.Kind);
            ins.Parameters.AddWithValue("$t", (object?)item.Text ?? DBNull.Value);
            ins.Parameters.AddWithValue("$o", (object?)item.Ocr ?? DBNull.Value);
            ins.Parameters.AddWithValue("$p", (object?)item.ImagePath ?? DBNull.Value);
            ins.Parameters.AddWithValue("$w", item.Width);
            ins.Parameters.AddWithValue("$h", item.Height);
            ins.Parameters.AddWithValue("$s", item.Source ?? "");
            ins.Parameters.AddWithValue("$q", BuildSearch(item));
            ins.Parameters.AddWithValue("$c", now);
            ins.Parameters.AddWithValue("$hash", item.Hash);
            item.Id = (long)ins.ExecuteScalar()!;
            item.Created = FromMs(now);
            tx.Commit();
            Raise();
            return (item, true);
        }
    }

    public void SetOcr(long id, string ocr)
    {
        lock (_gate)
        {
            var item = Get(id);
            if (item == null) return;
            item.Ocr = ocr;
            using var c = _db.CreateCommand();
            c.CommandText = "UPDATE clips SET ocr=$o, search=$q WHERE id=$id";
            c.Parameters.AddWithValue("$o", ocr);
            c.Parameters.AddWithValue("$q", BuildSearch(item));
            c.Parameters.AddWithValue("$id", id);
            c.ExecuteNonQuery();
        }
        Raise();
    }

    public void SetPinned(long id, bool pinned)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "UPDATE clips SET pinned=$p WHERE id=$id";
            c.Parameters.AddWithValue("$p", pinned ? 1 : 0);
            c.Parameters.AddWithValue("$id", id);
            c.ExecuteNonQuery();
        }
        Raise();
    }

    /// <summary>Moves the item to the top and counts the usage.</summary>
    public void Touch(long id)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "UPDATE clips SET created=$c, use_count=use_count+1 WHERE id=$id";
            c.Parameters.AddWithValue("$c", ToMs(DateTime.UtcNow));
            c.Parameters.AddWithValue("$id", id);
            c.ExecuteNonQuery();
        }
        Raise();
    }

    public void Delete(long id)
    {
        string? path;
        lock (_gate)
        {
            path = Get(id)?.ImagePath;
            using var c = _db.CreateCommand();
            c.CommandText = "DELETE FROM clips WHERE id=$id";
            c.Parameters.AddWithValue("$id", id);
            c.ExecuteNonQuery();
        }
        TryDeleteFile(path);
        Raise();
    }

    public void Clear(bool keepPinned = true)
    {
        List<string> files = new();
        lock (_gate)
        {
            using (var q = _db.CreateCommand())
            {
                q.CommandText = $"SELECT image_path FROM clips WHERE image_path IS NOT NULL {(keepPinned ? "AND pinned=0" : "")}";
                using var r = q.ExecuteReader();
                while (r.Read()) files.Add(r.GetString(0));
            }
            Exec($"DELETE FROM clips {(keepPinned ? "WHERE pinned=0" : "")}");
        }
        files.ForEach(TryDeleteFile);
        Raise();
    }

    /// <summary>Applies the retention policy (unpinned items only).</summary>
    public int Prune(int maxItems, int retentionDays)
    {
        var files = new List<string>();
        int removed = 0;
        lock (_gate)
        {
            if (retentionDays > 0)
            {
                long cutoff = ToMs(DateTime.UtcNow.AddDays(-retentionDays));
                removed += DeleteWhere("pinned=0 AND created<$p", cutoff, files);
            }
            if (maxItems > 0)
            {
                using var q = _db.CreateCommand();
                q.CommandText = "SELECT created FROM clips WHERE pinned=0 ORDER BY created DESC LIMIT 1 OFFSET $o";
                q.Parameters.AddWithValue("$o", maxItems - 1);
                var edge = q.ExecuteScalar();
                if (edge is long e) removed += DeleteWhere("pinned=0 AND created<$p", e, files);
            }
        }
        files.ForEach(TryDeleteFile);
        if (removed > 0) Raise();
        return removed;
    }

    private int DeleteWhere(string where, long p, List<string> files)
    {
        using (var q = _db.CreateCommand())
        {
            q.CommandText = $"SELECT image_path FROM clips WHERE {where} AND image_path IS NOT NULL";
            q.Parameters.AddWithValue("$p", p);
            using var r = q.ExecuteReader();
            while (r.Read()) files.Add(r.GetString(0));
        }
        using var d = _db.CreateCommand();
        d.CommandText = $"DELETE FROM clips WHERE {where}";
        d.Parameters.AddWithValue("$p", p);
        return d.ExecuteNonQuery();
    }

    private static void TryDeleteFile(string? p)
    {
        try { if (!string.IsNullOrEmpty(p) && File.Exists(p)) File.Delete(p); } catch { }
    }

    // ------------------------------------------------------------------ read

    public ClipItem? Get(long id)
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = $"SELECT {Cols} FROM clips WHERE id=$id";
            c.Parameters.AddWithValue("$id", id);
            using var r = c.ExecuteReader();
            return r.Read() ? Read(r) : null;
        }
    }

    public int Count()
    {
        lock (_gate)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "SELECT COUNT(*) FROM clips";
            return Convert.ToInt32(c.ExecuteScalar());
        }
    }

    public List<ClipItem> Recent(int n) => Search("", null, false, n);

    private static string Like(string token) =>
        "%" + token.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    /// <param name="kinds">null = all kinds</param>
    public List<ClipItem> Search(string query, ICollection<ClipKind>? kinds, bool pinnedOnly, int limit, int offset = 0, bool pinnedFirst = false)
    {
        var where = new List<string>();
        using var cmd = _db.CreateCommand();
        int pi = 0;
        foreach (var token in Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var variants = new List<string> { token };
            if (QueryVariants != null)
                foreach (var v in QueryVariants(token)) { var n = Normalize(v); if (n.Length > 0 && !variants.Contains(n)) variants.Add(n); }
            var ors = new List<string>();
            foreach (var v in variants)
            {
                var name = "$p" + pi++;
                ors.Add($"search LIKE {name} ESCAPE '\\'");
                cmd.Parameters.AddWithValue(name, Like(v));
            }
            where.Add("(" + string.Join(" OR ", ors) + ")");
        }
        if (kinds != null && kinds.Count > 0) where.Add($"kind IN ({string.Join(",", kinds.Select(k => (int)k))})");
        if (pinnedOnly) where.Add("pinned=1");

        cmd.CommandText = $"SELECT {Cols} FROM clips {(where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "")} " +
                          $"ORDER BY {(pinnedFirst ? "pinned DESC," : "")} created DESC LIMIT $lim OFFSET $off";
        cmd.Parameters.AddWithValue("$lim", limit);
        cmd.Parameters.AddWithValue("$off", offset);

        var list = new List<ClipItem>();
        lock (_gate)
        {
            cmd.Connection = _db;
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(Read(r));
        }
        return list;
    }

    private void Raise() => Changed?.Invoke();

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }
}
