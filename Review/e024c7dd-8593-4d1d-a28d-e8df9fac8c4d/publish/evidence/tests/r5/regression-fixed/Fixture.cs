global using System.Linq;
using System;
using System.IO;
using System.Net;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
namespace MultiQuest_Management;
//TARGETS
public class Device {
 internal Thermal31Y Heat31Y=new();
 public bool IsConnected=true,HasIdentityNotice,HasIdentityConflict,ClassSelected;
 public string AgentDeviceId="",Name="",Status="Connected",WallLabel="",AgentHost="192.168.0.31",StartupResult31U="";
 public long ClassroomRevision,AppCommandEpoch;
 public int AgentStatusPort,DisplayNumber,ConsecutiveFailures;
 public QuestAgentInfo LastAgentStatus=new();
 public Device ConnectionDiagnostic=>this;
 public Device Snapshot=>this;
 public DateTimeOffset? LastStatusResponseUtc=DateTimeOffset.UtcNow;
}
public class QuestAgentInfo {
 public bool? ExternalPower;
 public string DeviceId="",StreamState="STOPPED",ActiveCaptureOperationId="";
 public bool Interactive=true,DeviceIdle,CommandTargetValidationSupported=true,CaptureServiceAlive,CaptureCleanupInProgress;
 public bool? PowerSampleValid=true,BatterySampleValid=true,ManagementNetworkAvailable=true;
 public int MirrorDisplayState=2,Battery=84,ThermalStatus=0;
 public long? PowerSampleAgeMs=0,BatterySampleAgeMs=0;
 public string[] ReportedFields=new[]{"battery","thermalStatus"};
 public JsonElement? BatteryTrend,AutoCapturePause,ClassroomDisplay=JsonSerializer.SerializeToElement(new {auto31q=new{configured=true,lowBatteryHold=true,boot=Guid.NewGuid(),at=1,phase="test"}});
}
class AgentIdentity {public static bool IsValidDeviceId(string s)=>s.Length>0;}
class IntegrationTestRuntime {public static bool ReceiveIsolation=false,IsEnabled=false;}
class ConnectionDiagnosticPolicy {
 //MANUAL
}
class ClassroomPicker {public bool IsLoaded=true,IsChecked;public Device? DataContext;}
class AdventureBoard {public static void SetArmed(object _,bool __){}}
class RoutedEventArgs{}
class AgentApi {
 public static int calls,wakes;
 public bool IsAcceptedSuccess=true;
 public static Task<AgentApi> RestartCaptureDetailedAsync(string host,int port,CancellationToken ct,string id,bool allowManualStopResume,CaptureIntentCommandContext captureIntentContext){
 if(allowManualStopResume && captureIntentContext.Expectation!=null) calls++;return Task.FromResult(new AgentApi());}
 public static Task WakeScreenDetailedAsync(string host,int port,bool keep,CancellationToken ct,string id){wakes++;return Task.CompletedTask;}
}
public partial class MainWindow {
 bool ScopeBlocked=false,ClassroomCommandsBlocked=false,_targetInvalid,_catalogVisible=false,_paused31P=false,_ending31P=false,_isShuttingDown=false;
 Dictionary<Device,ClassroomTarget> _classTargets=new();
 ClassroomTarget[] _displayedScope=Array.Empty<ClassroomTarget>();
 List<Device> Devices=new();
 MainWindow _agentNameRecoveryStore=>this;
 MainWindow ExportDocument()=>this;
 IEnumerable<QuestAgentInfo> Registrations=>Devices.Select(x=>x.LastAgentStatus);
 string Phase31P(QuestAgentInfo s)=>"test";
 bool IsInteractiveReady(QuestAgentInfo s,bool legacyWakeCompleted)=>s.Interactive;
 void RejectSelection(){_targetInvalid=true;}
 void ClearChosenRows(){_classTargets.Clear();foreach(var d in Devices)d.ClassSelected=false;}
 void ShowMsg(string s){}
 void UpdateWall(){
 //WALL
 }
 //PICK
 //ELIGIBLE
 static int checks;
 static void Test(bool ok,string code){if(!ok)throw new Exception(code);checks++;}
 void Click(Device d)=>PickDevice(new ClassroomPicker{DataContext=d,IsChecked=d.ClassSelected},new());
 static JsonElement Pause(long age=999999,long rev=1,string reason="MANUAL_STOP")=>JsonSerializer.SerializeToElement(new{paused=true,indefinite=true,reason,captureIntentSessionId="abc",captureIntentRevision=rev,pauseAgeMs31U=age});
 Device Add(int i){
 var d=new Device{AgentDeviceId="id"+i};d.LastAgentStatus.DeviceId=d.AgentDeviceId;d.LastAgentStatus.AutoCapturePause=Pause();Devices.Add(d);return d;}
 public static async Task Main(){
 foreach(var n in new[]{0,1,10,20,21,30}){
 var w=new MainWindow();var rows=Enumerable.Range(0,n).Select(w.Add).ToArray();w.UpdateWall();
 Test(ClassroomScopeText.CanDispatch(w._displayedScope.Length)==(n>=1&&n<=20),"limit");
 var r=new Random(n);var chosen=new HashSet<Device>();
 if(n>0){
 for(int i=0;i<1000;i++){
 var d=rows[r.Next(n)];w.Click(d);if(!chosen.Add(d))chosen.Remove(d);
 Test(w._displayedScope.Length==(chosen.Count>0?chosen.Count:n)&&w._displayedScope.All(t=>chosen.Count==0||chosen.Contains(t.Row)),"scope");}
 foreach(var d in chosen)w.Click(d);
 Test(w._displayedScope.Length==n,"all");w.Click(rows[0]);rows[0].IsConnected=false;w.UpdateWall();Test(w._displayedScope.Length==0,"stale");rows[0].IsConnected=true;w.UpdateWall();Test(w._displayedScope.Length==0,"sticky");
 }
 int before=AgentApi.calls;
 foreach(var d in rows.Concat(rows))w.ObserveStartup31U(d);
 Test(AgentApi.calls-before==Math.Min(n,20),"startup");
 }
 foreach(var why in new[]{"APP_STOP_UI_DISABLED","STOP_ALL_UI_DISABLED","MANUAL_STOP","UNKNOWN"}){
 var w=new MainWindow();var d=w.Add(1);d.LastAgentStatus.AutoCapturePause=Pause(reason:why);int b=AgentApi.calls;
 w.ObserveStartup31U(d);Test(AgentApi.calls-b==(why=="UNKNOWN"?0:1),"reason");}
 foreach(var age in new[]{-1,0,15,16,10000})Test(StartupPolicy31U.PredatesLaunch(Pause(age),15)==(age>15),"age");
 foreach(var mode in new[]{"normal","newstop","epoch","host","removed","rev"}){
 var w=new MainWindow();var d=w.Add(1);var s=d.LastAgentStatus;s.Interactive=false;int b=AgentApi.calls,k=AgentApi.wakes;
 w.ObserveStartup31U(d);s.Interactive=true;
 switch(mode){case "newstop":s.AutoCapturePause=Pause(0);break;case "epoch":d.AppCommandEpoch++;break;case "host":d.AgentHost="192.168.0.55";break;case "removed":w.Devices.Clear();break;case "rev":s.AutoCapturePause=Pause(rev:2);break;}
 await Task.Delay(650);Test(AgentApi.wakes==k+1 && AgentApi.calls-b==(mode=="normal"?1:0),mode);}
 var legacy=JsonSerializer.SerializeToElement(new{paused=true});
 Test(StartupPolicy31U.PredatesLaunch(legacy,90000) && !StartupPolicy31U.PredatesLaunch(legacy,90001),"legacy boundary");
 foreach(long ms in new long[]{71000,100000,116000,151000,187000,203000,212000,223000,2028000}){
    Test(StartupPolicy31U.PredatesLaunch(Pause(ms+5000),ms),"older stop");
    Test(!StartupPolicy31U.PredatesLaunch(Pause(ms-1000),ms),"new stop");
 }
 foreach(int failures in new[]{0,1,2,3,6,10})
 foreach(double age in new[]{-1,0,5638,6999,7000,7648,9642,24707})
 foreach(string reason in new[]{"ConnectionTimeout","ResponseBodyTimeout","ConnectionInterrupted","DeviceIdMismatch","RequestCancelled","Unknown"}){
    bool allowed=failures>0 && failures<3 && age>=0 && age<7000 && (reason=="ConnectionTimeout"||reason=="ResponseBodyTimeout"||reason=="ConnectionInterrupted");
    Test(StartupPolicy31U.WaitForPoll(reason,failures,age)==allowed,"hold");
    Test(StartupPolicy31U.FreshTelemetry(true,true,failures,age)==(failures==0 && age>=0 && age<=9000),"stale");
 }
 Test(!StartupPolicy31U.FreshTelemetry(false,true,0,5) && !StartupPolicy31U.FreshTelemetry(true,false,0,5),"identity");
 var trend=JsonSerializer.SerializeToElement(new{sampleCount=25,durationMs=-1,bad="123"});
 Test(StartupPolicy31U.TrendValue(trend,"sampleCount")==25 && StartupPolicy31U.TrendValue(trend,"durationMs")==null && StartupPolicy31U.TrendValue(trend,"bad")==null,"trend");
 var transient=new MainWindow();var delayed=transient.Add(3);int calls=AgentApi.calls;
 delayed.ConsecutiveFailures=2;transient.ObserveStartup31U(delayed);Test(AgentApi.calls==calls,"stale status");
 delayed.ConsecutiveFailures=0;transient.ObserveStartup31U(delayed);Test(AgentApi.calls==calls+1,"recovered");
 var held=new MainWindow();var ok=held.Add(2);ok.LastAgentStatus.StreamState="RUNNING";held.ObserveStartup31U(ok);
 ok.LastAgentStatus.StreamState="STOPPED";held.ObserveStartup31U(ok);Test(AgentApi.calls==calls+1,"current session stop");
 foreach(int n in new[]{1,10,20}){
 var offsets=Enumerable.Range(0,n).Select(StartupPolicy31U.PollOffsetMs).ToArray();
 Test(offsets.Distinct().Count()==n && offsets.Max()<=190,"spread");}
 var wall=new MainWindow();var dev=wall.Add(0);var info=dev.LastAgentStatus;
 foreach(int b in new[]{-1,0,14,15,40,84,100,101}){info.Battery=b;Test(wall.Eligible31P(dev,out _,out _,out _,true)==(b>=0&&b<=100),"battery");}
 int hs=checks;
 foreach(var n in new[]{1,10,20}){
 var many=new MainWindow();
 for(int i=0;i<n;i++){
 var x=many.Add(i);var st=x.LastAgentStatus;st.AutoCapturePause=null;
 var gate=x.Heat31Y;var dt=DateTimeOffset.UtcNow.AddMinutes(-5);
 bool At(int ms,int level){st.ThermalStatus=level;return gate.Observe(st,dt.AddMilliseconds(ms),ms);}
 Test(!At(0,2),"initial");
 Test(At(1000,3),"severe");Test(At(2000,6),"shutdown");
 Test(At(3000,2) && At(15000,1) && At(28000,1),"cooling");
 Test(At(29000,3),"hot-again");Test(At(30000,0),"cool2");
 Test(At(41000,0)&&At(51000,0)&&At(59999,0),"too soon");
 Test(!At(60000,0),"30s release");
 Test(At(61000,4)&&At(62000,1)&&At(94000,1),"gap blocks");
 Test(At(95000,-1)&&At(96000,0)&&At(106000,1),"unknown resets");
 Test(At(116000,1)&&At(125999,2)&&!At(126000,2),"clear2");
 st.ClassroomDisplay=JsonSerializer.SerializeToElement(new{auto31q=new{thermalHold="hot"}});
 Test(At(127000,1),"agent hot");
 st.ClassroomDisplay=JsonSerializer.SerializeToElement(new{auto31q=new{thermalHold="cooling"}});
 for(int k=1;k<=40;k++)Test(At(127000+k*1000,1),"agent veto");
 st.ClassroomDisplay=JsonSerializer.SerializeToElement(new{auto31q=new{thermalHold="clear"}});
 Test(!At(168000,1),"agent clears");
 Test(At(169000,3),"fresh heat");st.ReportedFields=new[]{"battery"};
 Test(At(170000,0)&&gate.State=="unknown","missing level veto");
 st.ReportedFields=new[]{"battery","thermalStatus"};
 Test(At(171000,1)&&At(181000,1)&&At(191000,1)&&At(201000,-1),"unknown at deadline");
 Test(At(202000,1)&&At(212000,1)&&At(222000,1)&&At(222000,1)&&!At(232000,1),"safe after reset");
 st.Battery=9;Test(AgentHealthObservationPolicy.TryGetBatteryWarning(st,out var text)&&text.Contains("충전 필요"),"critical");
 st.Battery=19;Test(AgentHealthObservationPolicy.TryGetBatteryWarning(st,out text)&&text.Contains("배터리 부족"),"low");
 st.ExternalPower=true;Test(!AgentHealthObservationPolicy.TryGetBatteryWarning(st,out text),"plugged");
 }}
 Console.WriteLine("Thermal and warnings "+(checks-hs));
 int lbStart=checks;
 foreach(int size in new[]{1,10,20}){
  var mw=new MainWindow();
  for(int i=0;i<size;i++){
   var row=mw.Add(i);var data=row.LastAgentStatus;data.AutoCapturePause=null;
   foreach(var percent in new[]{100,16,15,14,10,8,2,1,0,1,15,16,-1,101}){
    data.Battery=percent;
    Test(mw.Eligible31P(row,out _,out _,out _)==(percent>=0&&percent<=100),"low transition");
   }
   data.Battery=2; row.LastStatusResponseUtc=DateTimeOffset.UtcNow; data.ThermalStatus=3;Test(!mw.Eligible31P(row,out _,out _,out _),"thermal");data.ThermalStatus=0;row.Heat31Y=new Thermal31Y();
   data.AutoCapturePause=Pause();Test(!mw.Eligible31P(row,out _,out _,out _),"paused");data.AutoCapturePause=null;
   data.BatterySampleAgeMs=30000;Test(!mw.Eligible31P(row,out _,out _,out _),"expired");data.BatterySampleAgeMs=0;
   data.ReportedFields=Array.Empty<string>();Test(!mw.Eligible31P(row,out _,out _,out _),"missing");data.ReportedFields=new[]{"battery","thermalStatus"};
   data.ClassroomDisplay=JsonSerializer.SerializeToElement(new{auto31q=new{configured=true,boot=Guid.NewGuid(),at=1,phase="test"}});
   Test(!mw.Eligible31P(row,out _,out _,out var why)&&why.Contains("업데이트"),"legacy low");
   data.Battery=15;Test(mw.Eligible31P(row,out _,out _,out _),"legacy normal");
  }
 }
 Console.WriteLine("Low charge "+(checks-lbStart));
 info.Battery=84;info.BatteryTrend=JsonSerializer.SerializeToElement(new{state="UNCHARGING",sampleCount=20,durationMs=900000,estimatedTimeToBoundaryMs=5400000});
 Test(AgentHealthObservationPolicy.TryGetBatteryWarning(info,out var warning)&&warning.Contains("84%")&&warning.Contains("90분"),"estimate");
 info.BatterySampleAgeMs=31000;Test(!AgentHealthObservationPolicy.TryGetBatteryWarning(info,out _),"stale battery");
 var g=new PictureStall31O();object tile=new();
 for(int i=1;i<6;i++)Test(g.Observe(3000*i,tile,1,1,1,i,i,0)==(i>=3),"stall");
 Test(!g.Observe(18000,tile,1,1,1,6,6,1),"advance");
 Test(!g.Observe(21000,tile,2,1,1,7,7,1),"generation");
 Directory.CreateDirectory("run");var live=new LiveBackup31U("run",".");
 foreach(var file in new[]{"samples.jsonl","pc.jsonl"})File.WriteAllText("run/"+file,"{}\n");
 Test(live.Sync(1)&&!live.Sync(9000),"backup");
 var path="run/samples.jsonl";File.AppendAllText(path,new string('x',80000));Test(!live.Sync(9100),"partial");File.AppendAllText(path,"\n");
 Test(live.Sync(9200)&&File.ReadAllText(path)==File.ReadAllText("MultiQuest-LIVE-run-local/samples.jsonl"),"resume");
 Console.WriteLine($"PASS {checks} checks, fake transport / headless UI");
 }
}

internal static class ButtonLabels31X {internal static string Get(string key)=>key;}
