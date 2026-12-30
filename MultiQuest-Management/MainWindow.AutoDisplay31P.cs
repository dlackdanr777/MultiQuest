using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private static readonly HttpClient DisplayHttp31P=new(new HttpClientHandler
        { UseProxy=false,AllowAutoRedirect=false,UseCookies=false })
        { Timeout=TimeSpan.FromSeconds(3),MaxResponseContentBufferSize=16384 };
    private readonly SemaphoreSlim _send31P=new(4,4);
    private readonly Dictionary<Device,Hold31P> _holds31P=new();
    private string _session31P=Guid.NewGuid().ToString("N");
    private bool _paused31P, _ending31P;
    private int _requested31P,_supported31P;
    private sealed class Hold31P
    {
        internal required string Host,Id,Boot,Session;
        internal int Port;
        internal long At,Next;
        internal string EndReason="removed";
        internal bool Gap;
        internal bool Busy,Cancelled;
        internal string Reply="요청 준비";
    }
    private sealed record Dispatch31P(string Device,string Host,int Port,string Boot,string Session,long At);

    private bool Eligible31P(Device d,out string boot,out long at,out string phase,bool inspectPause=false,bool inspectGap=false)
    {
        boot=phase=""; at=0;
        var s=d.LastAgentStatus;
        var stamp=d.ConnectionDiagnostic.Snapshot.LastStatusResponseUtc;
        if(ScopeBlocked || IntegrationTestRuntime.ReceiveIsolation){phase="검색 또는 격리 중";return false;}
        if(s==null || !ClassroomTarget.Connected(d)){phase="기기 응답 대기";return false;}
        double sampleAge=stamp.HasValue ? (DateTimeOffset.UtcNow-stamp.Value).TotalMilliseconds : -1;
        if(!stamp.HasValue || sampleAge<0 || sampleAge >= (inspectGap ? 11000 : 7000)){
            phase="최신 상태 대기";return false;}
        if(d.HasIdentityConflict || d.HasIdentityNotice || !AgentIdentity.IsValidDeviceId(d.AgentDeviceId) ||
            !string.Equals(d.AgentDeviceId,s.DeviceId,StringComparison.OrdinalIgnoreCase) ||
            Devices.Count(x=>string.Equals(x.AgentDeviceId,d.AgentDeviceId,StringComparison.OrdinalIgnoreCase))!=1){
            phase="기기 등록 확인";return false;}
        if(!IPAddress.TryParse(d.AgentHost,out var ip) || ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork ||
           IPAddress.IsLoopback(ip) || d.AgentStatusPort is <0 or >65535 || s.ManagementNetworkAvailable==false){
            phase="주소 또는 네트워크 확인";return false;}
        if(!s.CommandTargetValidationSupported){phase="Agent 업데이트 확인";return false;}
        if(d.ConnectionDiagnostic.Snapshot.ConsecutiveFailures==0 &&
           d.Heat31Y.Observe(s,stamp.Value,Environment.TickCount64)){phase=d.Heat31Y.Caption;return false;}
        if(d.Heat31Y.Holding || s.ThermalStatus>=3){phase="발열 보호 중";return false;}
        if(s.BatterySampleValid!=true || s.BatterySampleAgeMs is not (>=0 and <30000) ||
           s.Battery is <0 or >100 || !s.ReportedFields.Contains("battery",StringComparer.OrdinalIgnoreCase)){phase="잔량 갱신 대기";return false;}
        if(!inspectPause && ConnectionDiagnosticPolicy.IsManualStop(s)){phase="기기에서 화면 공유 중지됨";return false;}
        phase="Agent 자동 유지 지원 확인";
        if(
            s.ClassroomDisplay is not JsonElement cd || cd.ValueKind!=JsonValueKind.Object ||
            !cd.TryGetProperty("auto31q",out var info) || info.ValueKind!=JsonValueKind.Object ||
            !info.TryGetProperty("configured",out var config) || config.ValueKind!=JsonValueKind.True ||
            !info.TryGetProperty("boot",out var b) || b.ValueKind!=JsonValueKind.String ||
            !Guid.TryParseExact(b.GetString(),"D",out _) ||
            !info.TryGetProperty("at",out var ts) || ts.ValueKind!=JsonValueKind.Number || !ts.TryGetInt64(out at) || at<0 ||
            !info.TryGetProperty("phase",out var st) || st.ValueKind!=JsonValueKind.String)return false;
        if(info.TryGetProperty("blocked",out var flag) && flag.ValueKind==JsonValueKind.True){
            phase="Agent에서 화면 유지 중지됨";return false;}
        if(s.Battery<15 && (!info.TryGetProperty("lowBatteryHold",out var low) || low.ValueKind!=JsonValueKind.True)){
            phase="저전력 화면 유지 · Agent 업데이트 필요";return false;}
        boot=b.GetString()!; phase=Phase31P(s) ?? "unknown";
        return true;
    }

    private static int Port31S(Device d)=>d.AgentStatusPort==0?18080:d.AgentStatusPort;
    private readonly Dictionary<Device,string> _reason31S=new();
    // HF33: keep only the local record during a short poll gap. Do not
    // extend the Agent lease or relax dispatch/startup eligibility.
    internal static bool PollGap33(double age,int failed,string? source,bool same)
        => same && age is >=0 and <11000 &&
           ((failed==0 && age>=7000) ||
            (failed is 1 or 2 && source is ("ConnectionTimeout" or "ResponseBodyTimeout" or "ConnectionInterrupted")));

    private void Tick31P()
    {
        _requested31P=_supported31P=0;
        _reason31S.Clear();
        if (_paused31P || _ending31P || _isShuttingDown || IntegrationTestRuntime.IsEnabled) return;
        long now=Environment.TickCount64;
        var live=new HashSet<Device>();
        foreach(var d in Devices.ToArray())
        {
            if(d.LastAgentStatus is { } thermalSample && !d.HasIdentityNotice &&
               d.ConnectionDiagnostic.Snapshot.ConsecutiveFailures==0 &&
               d.ConnectionDiagnostic.Snapshot.LastStatusResponseUtc is DateTimeOffset at31Y &&
               (DateTimeOffset.UtcNow-at31Y).TotalMilliseconds is >=0 and <7000 &&
               string.Equals(d.AgentDeviceId,thermalSample.DeviceId,StringComparison.OrdinalIgnoreCase))
                d.Heat31Y.Observe(thermalSample,at31Y,now);
            if(!d.Heat31Y.Holding)ObserveStartup31U(d);
            _holds31P.TryGetValue(d,out var h);
            bool eligible=Eligible31P(d,out var boot,out long at,out var phase);
            var diag=d.ConnectionDiagnostic.Snapshot;
            bool same=eligible && h!=null && h.Boot==boot && h.Host==d.AgentHost &&
                h.Id==d.AgentDeviceId && h.Port==Port31S(d);
            if(!eligible || (h!=null && !same) || diag.ConsecutiveFailures!=0)
            {
                if(h!=null)
                {
                    double age=diag.LastStatusResponseUtc is DateTimeOffset stamp
                        ? (DateTimeOffset.UtcNow-stamp).TotalMilliseconds : -1;
                    // Recheck every non-time guard even if the original check
                    // stopped at a stale timestamp. Never adopt another sample.
                    if((eligible || age>=7000) &&
                       Eligible31P(d,out var gapBoot,out long gapAt,out _,inspectGap:true) &&
                       PollGap33(age,diag.ConsecutiveFailures,diag.StatusSource,
                          h.Boot==gapBoot && h.Host==d.AgentHost && h.Id==d.AgentDeviceId &&
                          h.Port==Port31S(d) && h.At==gapAt))
                    {
                        live.Add(d);
                        h.Gap=true;
                        _reason31S[d]="상태 응답 대기 · 유지 미확인";
                        continue;
                    }
                    h.EndReason=phase switch {
                        "최신 상태 대기"=>"stale","잔량 갱신 대기"=>"battery",
                        "발열 보호 중"=>"thermal","기기에서 화면 공유 중지됨" or "Agent에서 화면 유지 중지됨"=>"stop",
                        "기기 응답 대기"=>"connection","검색 또는 격리 중"=>"scope",
                        "기기 등록 확인"=>"identity","주소 또는 네트워크 확인"=>"network",
                        _=>diag.ConsecutiveFailures!=0?"poll":"eligibility"
                    };
                    System.Diagnostics.Trace.WriteLine($"[HF33] end {h.EndReason} ageMs={age:F0} misses={diag.ConsecutiveFailures}");
                }
                _reason31S[d]=eligible?"상태 응답 대기 · 유지 미확인":phase;
                continue;
            }
            if(h==null)
            {
                h=new Hold31P{Id=d.AgentDeviceId!,Host=d.AgentHost!,Port=Port31S(d),Boot=boot,Session=_session31P};
                _holds31P.Add(d,h);
            }
            live.Add(d);
            _reason31S[d]=phase switch {
                "backoff33"=>"화면 유지 반복 감지 · 재요청 대기",
                "waking"=>"화면 깨우는 중",
                "wake_limit" or "release_requested_wake_limit"=>"기기를 다시 착용해 주세요",
                "local_stop"=>"기기에서 유지 중지",
                "guard" or "release_requested_guard"=>"배터리·온도 확인",
                "release_error" or "storage_error"=>"기기 설정 확인",
                "sharing" or "release_requested_sharing"=>"화면 공유 상태 확인",
                "requested"=>"유지 요청 중",
                "link" or "release_requested_link"=>"교사 PC와 연결 확인",
                "expired" or "release_requested_expired"=>"유지 요청 만료",
                "power" or "release_requested_power"=>"전원 상태 확인",
                "error" or "release_requested_error"=>"기기에서 유지 요청 실패",
                _=>h.Reply
            };
            if(d.LastAgentStatus is { Battery: <15 } batteryInfo)
                _reason31S[d]+=$" · 잔량 {batteryInfo.Battery}% · 충전 권장";
            _supported31P++;
            if(phase=="requested")_requested31P++;
            if(at<h.At || (h.Gap && at==h.At))
            {
                _reason31S[d]="새 상태 응답 대기";
                continue;
            }
            if(h.Gap){h.Gap=false;h.Next=0;}
            h.At=at;
            if(h.Busy || now<h.Next)continue;
            h.Next=now+8000;
            h.Busy=true;
            _=Send31P(h,false);
        }
        foreach(var d in _holds31P.Keys.Where(d=>!live.Contains(d)).ToArray())
        {
            var h=_holds31P[d];
            _holds31P.Remove(d); h.Cancelled=true;
            _=Send31P(h,true);
        }
    }

    private async Task Send31P(Hold31P h,bool end)
    {
        string action=end?"end":"keep";
        await _send31P.WaitAsync();
        string? feedback=null;
        try
        {
            Dispatch31P request31P;
            if(!end)
            {
                if(Dispatcher.HasShutdownStarted)return;
                Dispatch31P? current=await Dispatcher.InvokeAsync(() =>
                {
                    if(h.Cancelled || h.Gap || _paused31P || _isShuttingDown || IntegrationTestRuntime.IsEnabled)return null;
                    var row=_holds31P.FirstOrDefault(pair=>ReferenceEquals(pair.Value,h)).Key;
                    if(row==null || !Devices.Contains(row) || row.ConnectionDiagnostic.Snapshot.ConsecutiveFailures!=0 ||
                       !Eligible31P(row,out var currentBoot,out var currentAt,out _) ||
                       currentBoot!=h.Boot || row.AgentHost!=h.Host || row.AgentDeviceId!=h.Id ||
                       Port31S(row)!=h.Port || currentAt<h.At)return null;
                    h.At=currentAt;
                    return new Dispatch31P(h.Id,h.Host,h.Port,h.Boot,h.Session,currentAt);
                });
                if(current==null)return;
                request31P=current;
            }
            else request31P=new(h.Id,h.Host,h.Port,h.Boot,h.Session,h.At);
            string device=request31P.Device, boot=request31P.Boot, session=request31P.Session;
            long at=request31P.At;
            var uri=new UriBuilder("http",request31P.Host,request31P.Port,"/command/target/"+Uri.EscapeDataString(device)+"/display31q").Uri;
            using var request=new HttpRequestMessage(HttpMethod.Post,uri);
            request.Headers.Add("X-MultiQuest-Expected-DeviceId",device);
            request.Headers.Add("X-MultiQuest-Manager","MultiQuest-1");
            request.Content=new StringContent(JsonSerializer.Serialize(new {device,boot,at,session,action,endReason33=end?h.EndReason:""}),Encoding.UTF8,"application/json");
            using var reply=await DisplayHttp31P.SendAsync(request);
            if(!end)feedback=reply.IsSuccessStatusCode?"Agent 반영 대기":$"요청 거절 HTTP {(int)reply.StatusCode}";
            if(!reply.IsSuccessStatusCode)
                System.Diagnostics.Debug.WriteLine("[31P] "+action+" "+reply.StatusCode);
        }
        catch(Exception e)
        {
            if(!end)feedback="기기 응답 없음";
            System.Diagnostics.Debug.WriteLine("[31P] "+action+" "+e.GetType().Name);
        }
        finally
        {
            if(!end && !Dispatcher.HasShutdownStarted)
            {
                try
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        h.Busy=false;
                        if(feedback!=null)h.Reply=feedback;
                    });
                }
                catch(Exception e)
                {
                    System.Diagnostics.Debug.WriteLine("[31P] state "+e.GetType().Name);
                }
            }
            _send31P.Release();
        }
    }

    private async Task End31P()
    {
        _paused31P=true;
        _startup31U.Cancel();
        _ending31P=true;
        var all=_holds31P.Values.ToArray();
        _holds31P.Clear();
        foreach(var h in all){h.Cancelled=true;h.EndReason="explicit";}
        try { await Task.WhenAll(all.Select(h=>Send31P(h,true))).WaitAsync(TimeSpan.FromSeconds(4)); }
        catch(TimeoutException){System.Diagnostics.Debug.WriteLine("[31P] end timed out");}
        finally { _ending31P=false; }
    }

    private async void Toggle31P()
    {
        if(_ending31P)return;
        if(_paused31P)
        {
#if MQ_FIELD_31K
            StopAuto31N("resume31p");
#endif
            _session31P=Guid.NewGuid().ToString("N");
            _paused31P=false;
            Tick31P();
        }
        else await End31P();
        Paint31P();
    }

    private static string? Phase31P(QuestAgentInfo? s)
    {
        if(s?.ClassroomDisplay is JsonElement cd && cd.ValueKind==JsonValueKind.Object &&
           cd.TryGetProperty("auto31q",out var t) && t.ValueKind==JsonValueKind.Object &&
           t.TryGetProperty("phase",out var v) && v.ValueKind==JsonValueKind.String)
           {
            var phase=v.GetString();
            return phase is "backoff33" or "waiting" or "requested" or "waking" or "wake_limit" or "guard" or
                "release_error" or "storage_error" or "local_stop" or "link" or "expired" or "sharing" or
                "error" or "service" or "teacher" or "power" or "storage" or "reopen" or
                "release_requested_service" or "release_requested_local_stop" or "release_requested_link" or
                "release_requested_guard" or "release_requested_expired" or "release_requested_teacher" or
                "release_requested_wake_limit" or "release_requested_sharing" or "release_requested_error" or
                "release_requested_reopen" or "release_requested_power" ? phase : "unknown";
        }
        return null;
    }

    private static readonly string Build31Y=System.Reflection.CustomAttributeExtensions
        .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(MainWindow).Assembly)
        ?.InformationalVersion ?? typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "버전 미확인";

    private void Paint31P()
    {
        if(HoldMenu31S!=null){
            HoldMenu31S.Header=_paused31P?"자동 화면 유지 재개":"자동 화면 유지 중지";
            HoldMenu31S.IsEnabled=!_ending31P;
        }
        string hint=_reason31S.Count==1?_reason31S.Values.First():$"화면 유지 요청 {_requested31P}/{Devices.Count}대";
        if(_reason31S.Count>1){
            int lowCount=_reason31S.Values.Count(v=>v.Contains("충전 권장",StringComparison.Ordinal));
            int upgrade=_reason31S.Values.Count(v=>v=="저전력 화면 유지 · Agent 업데이트 필요");
            if(lowCount>0)hint+=$" · 충전 권장 {lowCount}대";
            if(upgrade>0)hint+=$" · Agent 업데이트 {upgrade}대";
        }
        int held=Devices.Count(d=>d.Heat31Y.Holding && !d.HasIdentityNotice);
        if(held>0 && Devices.Count>1)hint=$"발열 보호 {held}대 · "+hint;
        ClassSessionStatus31M.Visibility=held>0 || _paused31P || _reason31S.Count>0
            ?System.Windows.Visibility.Visible:System.Windows.Visibility.Collapsed;
        ClassSessionStatus31M.Text=(_paused31P?"화면 유지 중지":hint);
        ClassSessionStatus31M.ToolTip=$"MultiQuest {Build31Y} · 연결 시 자동 요청 · 우클릭으로 중지 또는 재개 · 실제 영상은 직접 확인하세요.\n"+
            string.Join("\n",_reason31S.Select(x=>$"{x.Key.TileName436}  {x.Value}"));
    }
}
