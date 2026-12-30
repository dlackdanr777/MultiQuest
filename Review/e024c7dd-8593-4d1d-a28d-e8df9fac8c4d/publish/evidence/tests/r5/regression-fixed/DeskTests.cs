enum WindowState {Normal,Minimized}
class DeviceWindow {
 public Device CurrentDevice; public bool IdentityUnchanged=true,HasActiveCommand,IsPresenting=false,ShowInTaskbar;
 public int PlacementSlot31V=-1;public WindowState WindowState;
 public double Width,Height,Left,Top,MinWidth=620,MinHeight=380; public int WindowStartupLocation;
 public DeviceWindow(MainWindow w,Device d){CurrentDevice=d;}
 public event EventHandler? Closed;
 public void Show(){}
 public void Activate(){}
 public void Close()=>Closed?.Invoke(this,EventArgs.Empty);
}
public partial class MainWindow {
 static int views;
 void EnsureRtspVideoViewAttachment(Device device)=>views++;
 (double Width,double Height,double Left,double Top) CurrentMonitorWorkArea()=>(1920,1080,0,0);
 readonly HashSet<ClassroomPicker> _livePicks=new();
 MainWindow Tiles=>this; bool IsVisible=>true;
 //AGREES
 static string BoardNormal31U="normal",BoardSelected31U="selected";
 readonly BoardSelection31U _board31U=new();
 UI.Button? _marked31U;
 bool _boardSending31U;
 UI.Button BoardChoices31U=new(),ClassroomLaunch=new(),BoardHint31U=new();
 static bool LessonAllowed(ClassroomChoice choice)=>true;
 int sent;
 static string GetBrainStageLabelStub(int n)=>n.ToString();
 internal static string GetBrainStageLabel(int n)=>GetBrainStageLabelStub(n);
 internal static string GetMindStepSceneLabel(int n)=>n.ToString();
 ClassroomTarget[] ClassroomTargets()=>_displayedScope;
 void BuildBoard31U(LessonGroup g,ClassroomChoice? c=null)=>ClearBoard31U();
 Task SendBoard31U(ClassroomTarget[] targets,ClassroomChoice choice){sent+=targets.Length;return Task.CompletedTask;}
 //CLEAR
 //CLICK

 //VIEWERS
 //SCOPE
 const int MinimumCellWidth=196,MinimumCellHeight=108;
 //GRID
 static async Task Exercise(){
 int startCount=checks;
 long tick=System.Diagnostics.Stopwatch.Frequency;
 var missing=ClassroomPower.Read(false,false,-1,null,null,null,null,0);
 for(int n=0;n<20;n++){
  var cache=new BatteryDisplay31X();
  Test(cache.Read(missing,true,0,null,0).Percent=="—","no initial");
  foreach(int pct in new[]{0,1,48,99,100}){
   var live=ClassroomPower.Read(true,true,pct,true,"Charging",true,5000,0);
   Test(cache.Read(live,true,10*tick,5000,10*tick).Percent==pct+"%","fresh");
   foreach(int sec in new[]{11,25,36,40,65,94}){
    var last=cache.Read(missing,true,sec*tick,null,sec*tick);
    Test(last.Percent==pct+"%" && last.Code=="Previous" && last.IsPlugged==null,"hold without charging");
   }
   Test(cache.Read(missing,true,95*tick,null,95*tick).Percent=="—","expire at 90s");
   cache.Read(live,true,100*tick,0,100*tick);
   Test(cache.Read(missing,false,101*tick,null,101*tick).Percent=="—","untrusted");
   Test(cache.Read(missing,true,102*tick,null,102*tick).Percent=="—","cleared");
   cache.Read(live,true,103*tick,0,103*tick);
   var newer=ClassroomPower.Read(true,true,47,false,"Discharging",true,0,0);
   Test(cache.Read(newer,true,104*tick,0,104*tick).Percent=="47%","update immediately");
   cache.Clear();
   Test(cache.Read(missing,true,105*tick,null,105*tick).Percent=="—","reset");
  }
 }
 Test(ClassroomPower.Read(true,true,48,true,"Charging",true,10,30000).Percent=="—","live still expires");
 Console.WriteLine("Battery "+(checks-startCount));
 int before=checks;
 var path="ui/prefs.json";
 var profile=DeskProfile31V.Load(path);
 Test(!profile.Board && profile.Active.Width==264 && profile.Touch.Icon==68,"defaults");
 Task<bool> writes=Task.FromResult(true);
 for(int i=0;i<80;i++){
  profile.Board=i%2==1;
  var m=profile.Active;m.Width=280+i;m.Icon=32+i%60;m.Fold=profile.Board;m.Group=i%6;m.Columns=profile.Board?4:2;
  profile.Fill=i%2==0;profile.X=i;profile.Monitor="lab";
  writes=profile.QueueSave(path,writes);
 }
 Test(await writes,"atomic");
 var p=DeskProfile31V.Load(path);
 Test(p.Board && !p.Fill && p.X==79 && p.Monitor=="lab","restart");
 Test(p.Active.Fold && p.Active.Width==359 && p.Active.Group==1 && p.Active.Icon==51 && p.Active.Columns==4,"touch");
 p.Board=false;
 Test(!p.Active.Fold && p.Active.Width==358 && p.Active.Group==0 && p.Active.Icon==50 && p.Active.Columns==2,"laptop");
 Test(!File.ReadAllText(path).Contains("Target") && !File.ReadAllText(path).Contains("Choice"),"no intents");
 foreach(var board in new[]{false,true})
 foreach(var width in new[]{232,264,317,392,480}){
  var save=new DeskProfile31V{Board=board};
  save.Active.Width=width;save.Active.Fold=true;
  Test(await save.QueueSave(path,Task.CompletedTask),"fold write");
  var read=DeskProfile31V.Load(path);
  Test(read.Board==board && read.Active.Panel(1920)==94,"fold restart");
  read.Active.Fold=false;
  Test(read.Active.Panel(1920)==width,"unfold restore");
  Test(read.Active.Panel(620)==Math.Min(width,260),"narrow");
  Test(await read.QueueSave(path,Task.CompletedTask),"narrow write");
  Test(DeskProfile31V.Load(path).Active.Panel(1920)==width,"expand restart");
 }
 foreach(string bad in new[]{"null","{","{\"Touch\":null}",new string('a',40000)}){
  File.WriteAllText(path,bad);Test(DeskProfile31V.Load(path).Touch.Width==344,"corrupt");
 }
 File.WriteAllText(path,"{\"Touch\":{\"Width\":9999,\"Group\":9,\"Icon\":-20,\"Columns\":8}}");
 var safe=DeskProfile31V.Load(path).Touch;
 Test(safe.Width==480 && safe.Icon==32 && safe.Columns==0 && safe.Group==0,"invalid");
 Console.WriteLine($"Settings {checks-before} + 80 queued writes");before=checks;
 foreach(int n in Enumerable.Range(1,20)){
 var w=new MainWindow();var devices=Enumerable.Range(0,n).Select(w.Add).ToArray();w.UpdateWall();
 foreach(var d in devices)w._livePicks.Add(new ClassroomPicker{DataContext=d});
 var a1=new UI.Button();var a2=new UI.Button();
 w.BoardChoices31U.Children.AddRange(new[]{a1,a2});
 var x=ClassroomChoice.Experience(3);var y=ClassroomChoice.Experience(4);
 await w.PickBoard31U(a1,x);Test(w.sent==0 && w._marked31U==a1,"arm");
 await w.PickBoard31U(a2,y);Test(w.sent==0 && w._marked31U==a2,"replace");
 await w.PickBoard31U(a2,y);Test(w.sent==n && w._marked31U==null,"once");
 await w.PickBoard31U(a1,x);w.ClearBoard31U();await w.PickBoard31U(a1,x);Test(w.sent==n,"clear");
 w._boardSending31U=true;await w.PickBoard31U(a1,x);w._boardSending31U=false;Test(w.sent==n,"busy");
 await w.PickBoard31U(a1,x);devices[0].Name="changed";await w.PickBoard31U(a1,x);Test(w.sent==n && w._marked31U==null,"rename");devices[0].Name="";
 await w.PickBoard31U(a1,x);w._livePicks.First().IsChecked=true;await w.PickBoard31U(a1,x);Test(w.sent==n,"desync");w._livePicks.First().IsChecked=false;
 await w.PickBoard31U(a1,x);IntegrationTestRuntime.ReceiveIsolation=true;await w.PickBoard31U(a1,x);IntegrationTestRuntime.ReceiveIsolation=false;Test(w.sent==n,"isolated");
 await w.PickBoard31U(a1,new ClassroomChoice(LessonGroup.Coding,0));Test(w.sent==n && w._marked31U==null,"nested");
 var b=new BoardSelection31U();object a=new(),other=new();
 var scope=w._displayedScope;
 Test(b.Press(a,scope,true)==null,"first");Test(b.Press(other,scope,true)==null,"switch");
 Test(b.Press(other,scope,true)?.Length==n && !b.Selected,"repeat");
 Test(b.Press(other,scope,true)==null,"third");
 Test(!b.Matches(scope,false),"scope type");
 devices[0].Name="new";Test(!b.Matches(scope,true),"name");devices[0].Name="";
 devices[0].AgentHost="host";Test(!b.Matches(scope,true),"host");devices[0].AgentHost="192.168.0.31";
 devices[0].ClassroomRevision++;Test(!b.Matches(scope,true),"revision");b.Clear();
 w.UpdateWall();w.OpenPicked31V(null!,new());Test(w._viewers31V.Count==0,"no selection");
 foreach(var d in devices)w.Click(d);
 foreach(var box in w._livePicks)box.IsChecked=true;int count=views;w.OpenPicked31V(null!,new());w.OpenPicked31V(null!,new());
 Test(w._viewers31V.Count==n && views-count==n,"one per row");
 var list=w._viewers31V.Values.ToArray();
 Test(list.Select(x=>(x.Left,x.Top)).Distinct().Count()==n,"distinct placement");
 list[^1].HasActiveCommand=true;Test(w.ViewerBusy31V && !w.ScopeUnchanged(w._displayedScope,false),"viewer busy");list[^1].HasActiveCommand=false;
 var rng=new Random(n);
 foreach(var old in list.OrderBy(_=>rng.Next())){
 old.Close();w.OpenDeviceWindow(old.CurrentDevice);old.Close();
 Test(w._viewers31V.Count==n && w._viewers31V[old.CurrentDevice]!=old,"late close");
 }
 foreach(var d in devices)w._viewers31V[d].Close();
 Test(w._viewers31V.Count==0 && w._classTargets.Count==n,"return");
 }
 Console.WriteLine($"Selection and viewer {checks-before}");before=checks;
 foreach(var board in new[]{true,false})foreach(var folded in new[]{true,false})
 foreach(int viewport in new[]{820,1024,1280,1366,1536,1920,2560,3840})
 foreach(int limit in new[]{0,2,3,4,5})
 foreach(int count in Enumerable.Range(1,20)){
 p.Board=board;var m=p.Active;m.Fold=folded;m.Columns=limit;
 var w=new MainWindow{ColumnLimit=limit};
 var width=viewport-m.Panel(viewport)-104;
 var available=Math.Max(200,viewport*9/16-205);
 var h=RequiredHeight(Math.Min(width,196.0*m.Limit(width)),available,count);
 int rows=w.GridRows(width,h,count);
 int cols=(count+rows-1)/rows;
 int expectedColumns=Math.Min(m.Limit(width),new int[]{1,2,2,2,3,3,3,3,3,4,4,4,4,4,4,4,5,5,5,5}[count-1]);
 int actualColumns=GridColumns(width,count,limit);
 if(actualColumns!=expectedColumns || rows!=(count+expectedColumns-1)/expectedColumns)throw new Exception("shape");
 var firstCell=CellBounds(0,actualColumns,rows,width,h);
 for(int slot=0;slot<count;slot++){
  var cell=CellBounds(slot,actualColumns,rows,width,h);
  if(cell.Width!=firstCell.Width || cell.Height!=firstCell.Height ||
     Math.Abs(cell.Left-slot%expectedColumns*firstCell.Width)>0.00001 ||
     Math.Abs(cell.Top-slot/expectedColumns*firstCell.Height)>0.00001 ||
     cell.Left+cell.Width>width+0.0001 || cell.Top+cell.Height>h+0.0001 ||
     cell.Width<196-0.0001 || cell.Height<108-0.0001)throw new Exception("cell");
 }
 if(count==8 && m.Limit(width)>=3 && (rows!=3 || CellBounds(7,3,3,width,h).Left!=width/3))
     throw new Exception("8 devices");
 Test(cols<=m.Limit(width) && h/rows>=108-1e-6 && width/cols>=196-1e-6,"layout");
 }
 Console.WriteLine($"Grid {checks-before} + 33600 equal-cell geometry checks");
 }
}

static class UI{public class Button{
 public bool IsVisible=true,IsEnabled=true; public string Text="",Background="";
 public List<Button> Children=new();
}}
static class AutomationProperties {public static void SetHelpText(UI.Button b,string help){}}
