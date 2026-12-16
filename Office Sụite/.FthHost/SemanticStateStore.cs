using Microsoft.Data.Sqlite;
sealed class SemanticStateStore:IDisposable
{
    readonly SqliteConnection db;
    public string Location {get;}
    public SemanticStateStore(string root,string? directory=null)
    {
        var identity=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)).ToUpperInvariant())));
        Location=Path.Combine(directory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FthHost","workspaces",identity),"semantic.db");
        Directory.CreateDirectory(Path.GetDirectoryName(Location)!);
        db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Location,DefaultTimeout=5}.ToString());db.Open();
        using(var busy=db.CreateCommand()){busy.CommandText="PRAGMA busy_timeout=5000;";busy.ExecuteNonQuery();}
        int version;
        using(var verCmd=db.CreateCommand()){verCmd.CommandText="PRAGMA user_version;";version=Convert.ToInt32(verCmd.ExecuteScalar());}
        if(version>1)throw new IOException("Schema SQLite mới hơn Host.");
        using(var jmRead=db.CreateCommand()){
            jmRead.CommandText="PRAGMA journal_mode;";
            var currentMode=Convert.ToString(jmRead.ExecuteScalar());
            if(!string.Equals(currentMode,"wal",StringComparison.OrdinalIgnoreCase)){
                using var jmSet=db.CreateCommand();jmSet.CommandText="PRAGMA journal_mode=WAL;";
                var actual=Convert.ToString(jmSet.ExecuteScalar());
                if(!string.Equals(actual,"wal",StringComparison.OrdinalIgnoreCase))throw new IOException("Không bật được SQLite WAL.");
            }
        }
        if(version==0){
            using var tx=db.BeginTransaction();
            using var schema=db.CreateCommand();schema.Transaction=tx;
            schema.CommandText="""
                CREATE TABLE IF NOT EXISTS state(kind TEXT NOT NULL,id TEXT NOT NULL,payload TEXT NOT NULL,updated TEXT NOT NULL,PRIMARY KEY(kind,id));
                CREATE TABLE IF NOT EXISTS journal(seq INTEGER PRIMARY KEY,event TEXT NOT NULL,id TEXT NOT NULL,payload TEXT NOT NULL,created TEXT NOT NULL);
                PRAGMA user_version=1;
                """;schema.ExecuteNonQuery();
            tx.Commit();
        }
    }
    public JsonNode? Load(string kind,string id){using var c=db.CreateCommand();c.CommandText="SELECT payload FROM state WHERE kind=$k AND id=$i";c.Parameters.AddWithValue("$k",kind);c.Parameters.AddWithValue("$i",id);return c.ExecuteScalar() is string s?JsonNode.Parse(s):null;}
    public JsonNode[] All(string kind){using var c=db.CreateCommand();c.CommandText="SELECT payload FROM state WHERE kind=$k ORDER BY updated";c.Parameters.AddWithValue("$k",kind);using var r=c.ExecuteReader();var list=new List<JsonNode>();while(r.Read())list.Add(JsonNode.Parse(r.GetString(0))!);return list.ToArray();}
    public JsonNode[] Journal(string? eventFilter=null)
    {
        using var c=db.CreateCommand();
        c.CommandText=eventFilter==null?"SELECT seq,event,id,payload,created FROM journal ORDER BY seq":"SELECT seq,event,id,payload,created FROM journal WHERE event=$e ORDER BY seq";
        if(eventFilter!=null)c.Parameters.AddWithValue("$e",eventFilter);
        using var r=c.ExecuteReader();
        var list=new List<JsonNode>();
        while(r.Read())list.Add(JsonSerializer.SerializeToNode(new {seq=r.GetInt64(0),eventName=r.GetString(1),id=r.GetString(2),payload=JsonNode.Parse(r.GetString(3)),created=r.GetString(4)})!);
        return list.ToArray();
    }
    public void Recover()
    {
        using var tx=db.BeginTransaction();
        var rows=new List<(string Id,string Payload)>();
        using(var select=db.CreateCommand()){
            select.Transaction=tx;
            select.CommandText="SELECT id,payload FROM state WHERE kind='turn' AND json_extract(payload,'$.status') IN ('IN_PROGRESS','ROUTED','PENDING_SUBMISSION')";
            using var r=select.ExecuteReader();
            while(r.Read())rows.Add((r.GetString(0),r.GetString(1)));
        }
        var now=DateTimeOffset.UtcNow.ToString("O");
        foreach(var (id,payload) in rows){
            var node=JsonNode.Parse(payload)!.AsObject();
            node["status"]="INTERRUPTED";
            var updatedPayload=node.ToJsonString();
            using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.CommandText="UPDATE state SET payload=$p,updated=$t WHERE kind='turn' AND id=$i; INSERT INTO journal(event,id,payload,created) VALUES('TURN_INTERRUPTED',$i,$p,$t);";
            cmd.Parameters.AddWithValue("$p",updatedPayload);cmd.Parameters.AddWithValue("$t",now);cmd.Parameters.AddWithValue("$i",id);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }
    public void Save(string kind,string id,object value,string evt)
    {
        SaveMany((kind,id,value,evt));
    }
    public void SaveMany(params (string Kind,string Id,object Value,string Event)[] rows)
    {
        using var tx=db.BeginTransaction();
        foreach(var row in rows){
        var (kind,id,value,evt)=row;var payload=JsonSerializer.Serialize(value);using var c=db.CreateCommand();c.Transaction=tx;
        c.CommandText="INSERT INTO state VALUES($k,$i,$p,$t) ON CONFLICT(kind,id) DO UPDATE SET payload=$p,updated=$t; INSERT INTO journal(event,id,payload,created) VALUES($e,$i,$p,$t)";
        c.Parameters.AddWithValue("$k",kind);c.Parameters.AddWithValue("$i",id);c.Parameters.AddWithValue("$p",payload);c.Parameters.AddWithValue("$t",DateTimeOffset.UtcNow.ToString("O"));c.Parameters.AddWithValue("$e",evt);c.ExecuteNonQuery();}tx.Commit();
    }
    public void Dispose()=>db.Dispose();
}
