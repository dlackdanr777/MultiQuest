using Microsoft.Data.Sqlite;
using System.IO;

namespace MultiQuest_Management;
internal sealed record VersionRow(string App,string Version,string Tag,string Source,long Valid,long Total,
    double Minutes,double? Rate,double? Temp,double? Fps,double? PeakPss,double? MiB,string Last);

internal static class PerfVersions
{
    private static SqliteConnection Open()
    {
        Directory.CreateDirectory(PerfHub.Root);
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{
            DataSource=Path.Combine(PerfHub.Root,"versions.db"),DefaultTimeout=3}.ToString());
        try
        {
            db.Open();
            using var c=db.CreateCommand();
            c.CommandText="""
                CREATE TABLE IF NOT EXISTS v1(
                trial TEXT NOT NULL,device TEXT NOT NULL,package TEXT NOT NULL,version TEXT NOT NULL,
                tag TEXT,mode TEXT,stamp INTEGER,seconds REAL,dropPct INTEGER,hot REAL,fpsSum REAL,
                fpsN INTEGER,pss REAL,apk INTEGER,valid INTEGER,PRIMARY KEY(trial,device));
                """;
            c.ExecuteNonQuery();
            return db;
        }
        catch {db.Dispose();throw;}
    }
    internal static void Append(Trial trial)
    {
        using var db=Open();
        using var tx=db.BeginTransaction();
        foreach(var (id,list) in trial.Tracks)
        {
            if(list.Count<2)continue;
            var a=list[0];var b=list[^1];
            var r=PerfMath.Analyze(list,trial.Interval);
            bool consistent=list.All(x=>x.App==a.App && x.Version==a.Version);
            bool valid=consistent && trial.State=="완료" && r.Rate.HasValue && !string.IsNullOrEmpty(a.Version);
            var fps=list.Select(x=>x.Probe?.Xr?.fps).OfType<double>().ToArray();
            using var cmd=db.CreateCommand();
            cmd.Transaction=tx;
            cmd.CommandText="""
                INSERT OR REPLACE INTO v1 VALUES($trial,$device,$package,$version,$tag,$mode,$stamp,
                    $seconds,$drop,$temp,$fps,$n,$pss,$apk,$valid)
                """;
            void Add(string name,object? v)=>cmd.Parameters.AddWithValue("$"+name,v??DBNull.Value);
            Add("trial",trial.Id);Add("device",id);Add("package",consistent?a.App:"여러 앱·버전");
            Add("version",consistent?a.Version??"버전 미확인":"변경됨");Add("tag",trial.Build);
            Add("mode",trial.Interval==30?"자동":trial.Adb?"정밀 + ADB":"정밀");
            Add("stamp",b.Utc.ToUnixTimeSeconds());Add("seconds",r.Seconds);
            Add("drop",a.Battery-b.Battery);Add("temp",list.Max(x=>x.Temp));
            Add("fps",fps.Sum());Add("n",fps.Length);Add("pss",list.Max(x=>x.Probe?.Pss));
            Add("apk",trial.ApkBytes);Add("valid",valid?1:0);cmd.ExecuteNonQuery();
        }
        using var trim=db.CreateCommand();trim.Transaction=tx;
        trim.CommandText="DELETE FROM v1 WHERE rowid IN (SELECT rowid FROM v1 ORDER BY stamp DESC LIMIT -1 OFFSET 20000)";
        trim.ExecuteNonQuery();tx.Commit();
    }
    internal static VersionRow[] Read()
    {
        using var db=Open();
        using var c=db.CreateCommand();
        c.CommandText="""
            SELECT package,version,tag,mode,SUM(valid),COUNT(*),ROUND(SUM(valid*seconds)/60,1),
            ROUND(3600.0*SUM(valid*dropPct)/NULLIF(SUM(valid*seconds),0),2),
            MAX(CASE WHEN valid THEN hot END),
            ROUND(SUM(valid*fpsSum)/NULLIF(SUM(valid*fpsN),0),2),
            ROUND(MAX(CASE WHEN valid THEN pss END),1),ROUND(MAX(apk)/1048576.0,2),MAX(stamp)
            FROM v1 GROUP BY package,version,tag,mode ORDER BY package,MAX(stamp) DESC
            """;
        var rows=new List<VersionRow>();
        using var r=c.ExecuteReader();
        double? Val(int i)=>r.IsDBNull(i)?null:r.GetDouble(i);
        while(r.Read())rows.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),
            r.GetInt64(4),r.GetInt64(5),r.GetDouble(6),Val(7),Val(8),Val(9),Val(10),Val(11),
            DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(12)).ToLocalTime().ToString("yy-MM-dd HH:mm")));
        return rows.ToArray();
    }
}
