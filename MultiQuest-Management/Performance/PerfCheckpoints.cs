using System.IO;
using System.Text.Json;
namespace MultiQuest_Management;

internal sealed record PendingAutoTrial(Trial Trial,string Path);

internal static class PerfCheckpoints
{
    internal static string DirectoryFor(string root)=>Path.Combine(root,"AutoCheckpoints");
    internal static string PathFor(string root,string id)=>Path.Combine(DirectoryFor(root),id+".json");

    internal static void Write(string root,Trial trial)
    {
        if(!Guid.TryParseExact(trial.Id,"N",out _)) throw new InvalidDataException("Invalid checkpoint id.");
        Directory.CreateDirectory(DirectoryFor(root));
        string target=PathFor(root,trial.Id);
        string temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                JsonSerializer.Serialize(stream,trial);
                stream.Flush(flushToDisk:true);
            }
            File.Move(temp,target,true);
        }
        finally
        {
            if(File.Exists(temp)) File.Delete(temp);
        }
    }

    internal static PendingAutoTrial[] Read(string root)
    {
        string directory=DirectoryFor(root);
        if(!Directory.Exists(directory)) return [];
        var result=new List<PendingAutoTrial>();
        foreach(string file in Directory.EnumerateFiles(directory,"*.json"))
        {
            try
            {
                var trial=JsonSerializer.Deserialize<Trial>(File.ReadAllText(file));
                string id=Path.GetFileNameWithoutExtension(file);
                if(trial==null || trial.Id!=id || !Guid.TryParseExact(id,"N",out _) ||
                    trial.Tracks.Count!=1 || trial.Tracks.Values.Single().Count<1 ||
                    trial.EndMs is not long end || trial.StartMs<0 || end<trial.StartMs)
                    throw new InvalidDataException("Invalid checkpoint content.");
                result.Add(new(trial,file));
            }
            catch(Exception ex)
            {
                if(ex is UnauthorizedAccessException or IOException) throw;
                string damaged=file+".corrupt-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ");
                File.Move(file,damaged);
            }
        }
        return result.OrderBy(x=>x.Trial.StartMs).ToArray();
    }

    internal static void Complete(PendingAutoTrial pending)
    {
        if(File.Exists(pending.Path)) File.Delete(pending.Path);
    }
}
