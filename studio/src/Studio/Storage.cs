using Microsoft.Data.Sqlite;

namespace Studio;

// Each mutation that affects multiple photos is committed in one transaction.
// Paths on disk contain only server-issued GUIDs, integer ids and known extensions.
internal sealed class Storage : IDisposable
{
    private readonly Lock sync = new();
    private readonly FileStream lease;
    private readonly SqliteConnection db;
    public string Root { get; }
    public Storage(string root)
    {
        Root = Directory.CreateDirectory(Path.GetFullPath(root)).FullName;
        lease = new FileStream(Path.Combine(Root, "studio.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        db = new(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(Root, "studio.db"), Pooling = false
        }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=NORMAL;
            PRAGMA foreign_keys=ON;
            CREATE TABLE IF NOT EXISTS batches(id TEXT PRIMARY KEY, info TEXT NOT NULL, monitor TEXT);
            CREATE TABLE IF NOT EXISTS photos(batch TEXT NOT NULL REFERENCES batches(id) ON DELETE CASCADE,
                id INTEGER NOT NULL, photo TEXT NOT NULL, PRIMARY KEY(batch,id));
            CREATE TABLE IF NOT EXISTS experiments(id TEXT PRIMARY KEY, report TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS forecasts(batch TEXT PRIMARY KEY REFERENCES batches(id) ON DELETE CASCADE,
                model TEXT NOT NULL);
            """;
        command.ExecuteNonQuery();
    }

    public string Folder(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new ArgumentException("Неверный номер партии.");
        return Path.Combine(Root, id);
    }
    public string Folder(string id, int file) => Path.Combine(Folder(id), file.ToString());
    public long Available => new DriveInfo(Path.GetPathRoot(Root)!).AvailableFreeSpace;

    public void Save(BatchInfo info, IEnumerable<Photo> changed, ResourcePoint[]? monitor = null, Forecast? forecast = null)
    {
        lock (sync)
        {
            using var tx = db.BeginTransaction();
            using var header = db.CreateCommand();
            header.Transaction = tx;
            header.CommandText = """
                INSERT INTO batches(id,info,monitor) VALUES ($id,$json,$monitor)
                ON CONFLICT(id) DO UPDATE SET info=excluded.info,monitor=COALESCE(excluded.monitor,batches.monitor)
                """;
            header.Parameters.AddWithValue("$id", info.Id);
            header.Parameters.AddWithValue("$json", Json.Write(info));
            header.Parameters.AddWithValue("$monitor", monitor is null ? DBNull.Value : Json.Write(monitor));
            header.ExecuteNonQuery();
            if (forecast != null)
            {
                using var persist = db.CreateCommand();
                persist.Transaction = tx;
                persist.CommandText = "INSERT INTO forecasts(batch,model) VALUES ($id,$model)";
                persist.Parameters.AddWithValue("$id", info.Id);
                persist.Parameters.AddWithValue("$model", Json.Write(forecast));
                persist.ExecuteNonQuery();
            }
            using var row = db.CreateCommand();
            row.Transaction = tx;
            row.CommandText = "INSERT OR REPLACE INTO photos(batch,id,photo) VALUES ($batch, $id, $json)";
            row.Parameters.AddWithValue("$batch", info.Id);
            var id = row.Parameters.Add("$id", SqliteType.Integer);
            var json = row.Parameters.Add("$json", SqliteType.Text);
            foreach (var photo in changed)
            {
                id.Value = photo.Id;
                json.Value = Json.Write(photo);
                row.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public List<(BatchInfo Info, Photo[] Files, ResourcePoint[] Monitor, Forecast? Forecast)> Load()
    {
        lock (sync)
        {
            List<(BatchInfo, Photo[], ResourcePoint[], Forecast?)> result = [];
            using var query = db.CreateCommand();
            query.CommandText = "SELECT info,monitor,model FROM batches LEFT JOIN forecasts ON batches.id=forecasts.batch ORDER BY batches.rowid";
            using var reader = query.ExecuteReader();
            while (reader.Read())
            {
                var info = Json.Read<BatchInfo>(reader.GetString(0));
                using var files = db.CreateCommand();
                files.CommandText = "SELECT photo FROM photos WHERE batch=$id ORDER BY id";
                files.Parameters.AddWithValue("$id", info.Id);
                using var rows = files.ExecuteReader();
                List<Photo> photos = [];
                while (rows.Read()) photos.Add(Json.Read<Photo>(rows.GetString(0)));
                result.Add((info, photos.ToArray(), reader.IsDBNull(1) ? [] : Json.Read<ResourcePoint[]>(reader.GetString(1)),
                    reader.IsDBNull(2) ? null : Json.Read<Forecast>(reader.GetString(2))));
            }
            return result;
        }
    }

    public void SaveReport(string id, string report)
    {
        lock (sync)
        {
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO experiments(id,report) VALUES ($id,$report)";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$report", report);
            command.ExecuteNonQuery();
        }
    }
    public string[] Reports()
    {
        lock (sync)
        {
            using var command = db.CreateCommand();
            command.CommandText = "SELECT report FROM experiments ORDER BY rowid DESC";
            using var reader = command.ExecuteReader();
            var results = new List<string>();
            while (reader.Read()) results.Add(reader.GetString(0));
            return results.ToArray();
        }
    }
    public void Delete(string id, bool experiment)
    {
        lock (sync)
        {
            using var command = db.CreateCommand();
            command.CommandText = experiment ? "DELETE FROM experiments WHERE id=$id" : "DELETE FROM batches WHERE id=$id";
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
    }
    public void Dispose()
    {
        db.Dispose();
        lease.Dispose();
    }
}
