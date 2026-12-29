using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace MultiQuest_Management;

// Only presentation preferences. Never persist a target, an armed choice or a session.
internal sealed class DeskMode31V
{
    public bool Fold { get; set; }
    public int Width { get; set; } = 264;
    public int Icon { get; set; } = 44;
    public int Group { get; set; }
    public int Columns { get; set; }
    internal void Normalize()
    {
        Width=Math.Clamp(Width,232,480);
        Icon=Math.Clamp(Icon,32,92);
        if(Group<0 || Group>5)Group=0;
        if(Columns is not (0 or 2 or 3 or 4 or 5))Columns=0;
    }
    internal double Panel(double available) => Fold ? 94 :
        Math.Min(Width, Math.Max(206, Math.Floor(available*.42)));
    internal int Limit(double width) => Math.Min(Columns==0?int.MaxValue:Columns,
        Math.Max(1,(int)(width/196)));
}

internal sealed class DeskProfile31V
{
    public bool Board {get;set;}
    public DeskMode31V Touch {get;set;}=new(){Width=344,Icon=68};
    public DeskMode31V Laptop {get;set;}=new();
    internal DeskMode31V Active=>Board?Touch:Laptop;
    public bool Fill {get;set;}=true;
    public double X {get;set;}
    public double Y {get;set;}
    public double W {get;set;}=1280;
    public double H {get;set;}=750;
    public string Monitor {get;set;}="";
    internal static DeskProfile31V Load(string path)
    {
        try
        {
            if(new FileInfo(path) is {Exists:true,Length:<32768}){
                var p=JsonSerializer.Deserialize<DeskProfile31V>(File.ReadAllText(path));
                if(p?.Touch!=null && p.Laptop!=null && double.IsFinite(p.X+p.Y+p.W+p.H)
                    && p.W>0 && p.H>0){
                    p.Touch.Normalize();p.Laptop.Normalize();return p;
                }
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException)
        {System.Diagnostics.Debug.WriteLine(e.GetType().Name);}
        return new();
    }
    internal Task<bool> QueueSave(string path,Task previous)
    {
        var data=JsonSerializer.SerializeToUtf8Bytes(this);
        return Task.Run(async ()=>
        {
            await previous.ConfigureAwait(false);
            var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(tmp,data);
                File.Move(tmp,path,true);
                return true;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){
                System.Diagnostics.Debug.WriteLine(e.GetType().Name);
                try{File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}
                return false;
            }
        });
    }
}
