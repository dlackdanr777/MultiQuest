using Microsoft.Data.Sqlite;
using System.IO;

namespace MultiQuest_Management;
internal sealed record VersionRow(string App,string Version,string Tag,string Source,long Valid,long Excluded,long Total,
    string Reasons,double Minutes,double? Rate,double? Temp,double? Fps,double? PeakPss,double? MiB,string Last);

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
            c.CommandText="""
                CREATE TABLE IF NOT EXISTS v2(
                trial TEXT NOT NULL,device TEXT NOT NULL,package TEXT NOT NULL,version TEXT NOT NULL,
                tag TEXT,mode TEXT,stamp INTEGER,seconds REAL,dropPct REAL,hot REAL,fpsSum REAL,
                fpsN INTEGER,pss REAL,apk INTEGER,valid INTEGER,reasons TEXT,PRIMARY KEY(trial,device));
                CREATE INDEX IF NOT EXISTS ix_v2_group ON v2(package,version,tag,mode,stamp);
                CREATE TABLE IF NOT EXISTS perf_meta(key TEXT PRIMARY KEY,value TEXT NOT NULL);
                """;
            c.ExecuteNonQuery();
            using(var transaction=db.BeginTransaction())
            {
                try
                {
                    using var gate=db.CreateCommand();
                    gate.Transaction=transaction;
                    gate.CommandText="INSERT OR IGNORE INTO perf_meta(key,value) VALUES('__v2_migration_gate','1')";
                    gate.ExecuteNonQuery();
                    using var marker=db.CreateCommand();
                    marker.Transaction=transaction;
                    marker.CommandText="SELECT value FROM perf_meta WHERE key='v2_legacy_migrated'";
                    if(marker.ExecuteScalar()==null)
                    {
                        using var migrate=db.CreateCommand();
                        migrate.Transaction=transaction;
                        migrate.CommandText="""
                            INSERT OR IGNORE INTO v2
                            SELECT trial,device,package,version,tag,mode,stamp,seconds,dropPct,hot,fpsSum,
                                fpsN,pss,apk,valid,CASE WHEN valid=1 THEN '' ELSE 'legacy_unknown' END
                            FROM v1;
                            INSERT INTO perf_meta(key,value) VALUES('v2_legacy_migrated','1');
                            DELETE FROM v2 WHERE rowid IN
                                (SELECT rowid FROM v2 ORDER BY stamp DESC LIMIT -1 OFFSET 20000);
                            """;
                        migrate.ExecuteNonQuery();
                    }
                    transaction.Commit();
                }
                catch
                {
                    transaction.Rollback();
                    throw;
                }
            }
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
            if(list.Count==0)continue;
            var a=list[0];var b=list[^1];
            var segment=PerfMath.Assess(trial,id);
            var r=segment.Info;
            bool valid=segment.Valid;
            bool consistent=list.All(x=>x.App==a.App && x.Version==a.Version);
            var reasons=segment.Reasons.ToList();
            string reason=valid?"":string.Join(',',reasons.Distinct());
            var fps=list.Select(x=>x.Probe?.Xr?.fps).OfType<double>().ToArray();
            using var cmd=db.CreateCommand();
            cmd.Transaction=tx;
            cmd.CommandText="""
                INSERT OR REPLACE INTO v2 VALUES($trial,$device,$package,$version,$tag,$mode,$stamp,
                    $seconds,$drop,$temp,$fps,$n,$pss,$apk,$valid,$reasons)
                """;
            void Add(string name,object? v)=>cmd.Parameters.AddWithValue("$"+name,v??DBNull.Value);
            Add("trial",trial.Id);Add("device",id);Add("package",consistent?a.App:"여러 앱·버전");
            Add("version",consistent?a.Version??"버전 미확인":"변경됨");Add("tag",trial.Build);
            Add("mode",trial.Interval==30?"자동":trial.Adb?"정밀 + ADB":"정밀");
            Add("stamp",b.Utc.ToUnixTimeSeconds());Add("seconds",r.Seconds);
            Add("drop",a.Battery-b.Battery);Add("temp",list.Max(x=>x.Temp));
            Add("fps",fps.Sum());Add("n",fps.Length);Add("pss",list.Max(x=>x.Probe?.Pss));
            Add("apk",trial.ApkBytes);Add("valid",valid?1:0);Add("reasons",reason);cmd.ExecuteNonQuery();
        }
        using var trim=db.CreateCommand();trim.Transaction=tx;
        trim.CommandText="DELETE FROM v2 WHERE rowid IN (SELECT rowid FROM v2 ORDER BY stamp DESC LIMIT -1 OFFSET 20000)";
        trim.ExecuteNonQuery();tx.Commit();
    }
    internal static VersionRow[] Read()
    {
        using var db=Open();
        using var c=db.CreateCommand();
        c.CommandText="""
            SELECT package,version,tag,mode,SUM(valid),SUM(CASE WHEN valid=0 THEN 1 ELSE 0 END),COUNT(*),
            GROUP_CONCAT(CASE WHEN valid=0 AND reasons<>'' THEN reasons END,'|'),
            ROUND(SUM(valid*seconds)/60,1),
            ROUND(3600.0*SUM(valid*dropPct)/NULLIF(SUM(valid*seconds),0),2),
            MAX(CASE WHEN valid THEN hot END),
            ROUND(SUM(valid*fpsSum)/NULLIF(SUM(valid*fpsN),0),2),
            ROUND(MAX(CASE WHEN valid THEN pss END),1),ROUND(MAX(apk)/1048576.0,2),MAX(stamp)
            FROM v2 GROUP BY package,version,tag,mode ORDER BY package,MAX(stamp) DESC
            """;
        var rows=new List<VersionRow>();
        using var r=c.ExecuteReader();
        double? Val(int i)=>r.IsDBNull(i)?null:r.GetDouble(i);
        static string Reasons(string value)
        {
            if(string.IsNullOrWhiteSpace(value)) return "없음";
            var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
            {
                ["legacy_unknown"]="구버전 사유 미확인",["shorter_than_20min"]="20분 미만",
                ["sample_gap"]="표본 공백",["charging_or_unknown"]="충전·외부 전원·전원 미확인",
                ["unreliable_level"]="잔량 신뢰도",["insufficient_change"]="변화 없음",
                ["inactive_or_unknown"]="앱 비활성·전경 미확인",["app_change"]="앱·세션 변경",
                ["app_or_version_change"]="앱·버전 변경",["stream_change"]="미러링·스트림 변경",
                ["missing_level"]="잔량 누락",["version_unknown"]="버전 미확인",
                ["session_incomplete"]="부분 기록"
            };
            return string.Join(" · ",value.Split('|',StringSplitOptions.RemoveEmptyEntries)
                .SelectMany(x=>x.Split(',',StringSplitOptions.RemoveEmptyEntries))
                .GroupBy(x=>x.Trim(),StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(x=>x.Count()).ThenBy(x=>x.Key,StringComparer.Ordinal)
                .Select(g=>$"{names.GetValueOrDefault(g.Key,g.Key)} {g.Count()}"));
        }
        while(r.Read())rows.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),
            r.GetInt64(4),r.GetInt64(5),r.GetInt64(6),Reasons(r.IsDBNull(7)?"":r.GetString(7)),
            r.GetDouble(8),Val(9),Val(10),Val(11),Val(12),Val(13),
            DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(14)).ToLocalTime().ToString("yy-MM-dd HH:mm")));
        return rows.ToArray();
    }
}
