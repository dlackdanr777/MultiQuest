using MultiQuest_Management;

int checks = 0;
void Check(bool ok, string label)
{
    if (!ok)
        throw new InvalidOperationException(label);
    Console.WriteLine($"OK {++checks} {label}");
}

string Guide(bool conflict = false, bool current = true, bool stopped = false,
    bool blocked = false, bool permission = false, bool idle = false, bool fresh = false,
    bool comparable = true, bool playing = true, bool busy = false, string state = "RUNNING") =>
    ScreenObservation.Guide(conflict, current, stopped, blocked, permission,
        idle, fresh, comparable, playing, busy, state);

Check(Guide(conflict:true, fresh:true).Contains("기기 번호"), "identity");
Check(Guide(current:false, idle:true).Contains("응답"), "missing");
Check(Guide(stopped:true, idle:true).Contains("직접 중지"), "manual STOP");
Check(Guide(blocked:true, fresh:true).Contains("수신"), "blocked");
Check(Guide(permission:true).Contains("요청"), "permission");
Check(Guide(idle:true).Contains("다시 착용"), "sleep hint");
Check(Guide(idle:true, fresh:true).Contains("새 영상"), "idle while encoding");
Check(Guide(busy:true).Contains("복구"), "recovery busy");
Check(Guide(state:"STARTING").Contains("준비"), "starting");
Check(Guide(comparable:false).Contains("첫 영상"), "first frame");
Check(Guide().Contains("관리 연결"), "source stalled");
Check(Guide(fresh:true, playing:false).Contains("해당 타일"), "PC only");
Check(Guide(fresh:true).Contains("실제 화면"), "no pixel claim");

for (int i = 0; i < 16; i++)
    Check(ScreenObservation.DeferStall((i & 1)!=0, (i & 2)!=0, (i & 4)!=0, (i & 8)!=0)
        == (i == 5), $"defer truth table {i}");

string root = Directory.CreateTempSubdirectory("mq-screen-").FullName;
try
{
    AgentNameRecoveryStore store = AgentNameRecoveryStore.Load(Path.Combine(root, "AgentRegistry"));
    const string key = "123456789ABCDEF0";
    store.ObserveAgentName(key,"A-05",1,false,"QTEST1234",null,"TEST","Agent");
    await store.FlushAsync();
    var files = await Task.WhenAll(Enumerable.Range(0,3)
        .Select(_=>RegistryExport.SaveAsync(store,root,null)));
    Check(files.Distinct().Count()==3 && files.All(File.Exists), "unique files");
    Check(files.All(f=>Path.GetDirectoryName(f)==Path.Combine(root,"Exports")), "isolation");
    var target = AgentNameRecoveryStore.Load(Path.Combine(root,"Other"));
    await target.ImportAsync(files[0]);
    await target.FlushAsync();
    Check(target.Find(key)?.TrustedSerial=="QTEST1234", "serial roundtrip");
    Check(target.Find(key)?.UserId=="A-05", "agent ID roundtrip");
    Check(target.GetHistory(key).Count==1, "history");
    string destination=Path.Combine(root,"chosen.json");
    await RegistryExport.SaveAsync(store,null,destination);
    Check(File.Exists(destination), "explicit destination");
    try { await RegistryExport.SaveAsync(target,root,null); Check(false,"mixed root"); }
    catch (InvalidOperationException) { Check(true,"reject mixed root"); }
    try { await RegistryExport.SaveAsync(store,root,destination); Check(false,"test override"); }
    catch (InvalidOperationException) { Check(true,"reject test override"); }
    try { await RegistryExport.SaveAsync(store,null,store.RegistryFilePath); Check(false,"live file"); }
    catch (IOException) { Check(true,"reject live file"); }
    Check(!Directory.EnumerateFiles(root,"*.tmp",SearchOption.AllDirectories).Any(),"cleanup");
}
finally
{
    Directory.Delete(root,true);
}
Console.WriteLine($"PASS {checks}");

// This isolated console test never uses the application's parameterless registry path.
namespace MultiQuest_Management
{
    internal static class IntegrationTestRuntime
    {
        public static bool IsEnabled => throw new InvalidOperationException();
        public static string DataRoot => throw new InvalidOperationException();
    }
}
