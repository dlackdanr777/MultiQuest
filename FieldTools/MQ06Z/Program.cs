using MultiQuest_Management;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
int passed = 0;
void Check(bool value,string label)
{
    if (!value) throw new InvalidOperationException(label);
    passed++;
    Console.WriteLine("PASS " + label);
}
byte[] rgb = new byte[96*54*3];
Check(PictureWatch.IsBlack(rgb),"black");
Array.Fill(rgb,(byte)10);
Check(PictureWatch.IsBlack(rgb),"threshold");
rgb[^1]=11;
Check(!PictureWatch.IsBlack(rgb),"one coloured pixel protects dark content");
Check(!PictureWatch.IsBlack(rgb.AsSpan(0,12)),"small input");
Check(!PictureWatch.IsBlack(rgb.AsSpan(1)),"incomplete RGB");
string samplePath=Path.GetTempFileName();
try
{
    byte[] source=new byte[800*448*3];
    var image=BitmapSource.Create(800,448,96,96,PixelFormats.Rgb24,null,source,800*3);
    var encoder=new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(image));
    using(var output=File.Create(samplePath)) encoder.Save(output);
    Check(PictureDecoder.IsBlack(samplePath),"800x448 snapshot is sampled at 96x54");
}
finally { File.Delete(samplePath); }
var retired=new RetiredSnapshots();
retired.Remember("session-own.png");
Check(retired.Take("session-other.png")==null,"foreign callback cannot delete a neighbour");
Check(retired.Take("SESSION-OWN.png")=="session-own.png","exact owned late callback");
Check(retired.Take("session-own.png")==null,"duplicate callback cannot delete twice");
for (int i=0;i<33;i++) retired.Remember(i.ToString());
Check(retired.Take("0")==null && retired.Take("32")=="32","bounded retirement");
var p=new PictureWatch();
void Sample(long t,long n,bool black)
{
    Check(p.Poll(t,"A",1,1,n,n),"due "+t);
    p.Result(t+10,p.Begin(t),black);
}
Sample(1000,10,true);
Sample(7000,11,true);
Check(!p.Suspect,"two dark samples insufficient");
Sample(13000,12,true);
Check(p.Suspect && !p.Stuck(13010),"dark but moving");
p.Poll(24000,"A",1,1,12,12);
p.Poll(31000,"A",1,1,12,12);
Check(p.Stuck(31000),"both previously advancing counters stopped");
p.Poll(32000,"A",1,1,12,13);
Check(!p.Stuck(32000),"one counter progresses");
Sample(34000,14,false);
Check(!p.Suspect && p.LastBright==34010,"visible sample clears");
int old=p.Begin(35000);
p.Poll(36000,"A",1,2,15,15);
p.Result(36010,old,true);
Check(p.Count==0,"old generation ignored");
for (int i=1;i<=6;i++) { long t=40000+i*10000; if (p.Poll(t,"A",1,1,0,0)) p.Result(t+10,p.Begin(t),true); }
Check(p.Suspect && !p.Stuck(100010),"unknown counters do not restart");
p.Poll(101000,"B",1,1,0,0);
Check(!p.Suspect,"device change");
int stale=p.Begin(101000);
p.Clear();
p.Result(101010,stale,true);
Check(p.Count==0,"pause invalidates callback");
var gate=new PictureProbeGate();
var served=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
for (int window=0;window<7;window++)
{
    int issued=0;
    for (int i=0;i<13;i++)
        if(gate.TryReserve(i.ToString(),window*2000L))
        {
            issued++;
            served.Add(i.ToString());
        }
    Check(issued<=2,"probe rate "+window);
}
Check(served.Count==13,"probe queue serves all 13 tiles");
var fleet=Enumerable.Range(1,16).Select(_=>new PictureWatch()).ToArray();
for (int step=1;step<=12000;step++)
{
    long t=step*3000L;
    for (int i=0;i<16;i++)
    {
        var w=fleet[i];
        if (w.Poll(t,i.ToString(),1,1,step,step))
            w.Result(t+1,w.Begin(t),i==12 && step%100<50);
        if (w.Stuck(t+1) || (i!=12 && w.Suspect)) throw new Exception("fleet isolation");
    }
}
Check(true,"16 simulated tiles x 10 virtual hours");
Console.WriteLine("PASS total="+passed);
