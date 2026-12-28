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
        internal bool Busy,Cancelled;
    }

    private bool Eligible31P(Device d,out string boot,out long at,out string phase)
    {
        boot=phase=""; at=0;
        var s=d.LastAgentStatus;
        var stamp=d.ConnectionDiagnostic.Snapshot.LastStatusResponseUtc;
        if(ClassroomCommandsBlocked || s==null || !d.IsConnected || !ClassroomTarget.Connected(d) || d.HasIdentityConflict || d.HasIdentityNotice ||
            !stamp.HasValue || (DateTimeOffset.UtcNow-stamp.Value).TotalMilliseconds is <0 or >=7000 ||
            !AgentIdentity.IsValidDeviceId(d.AgentDeviceId) ||
            !string.Equals(d.AgentDeviceId,s.DeviceId,StringComparison.OrdinalIgnoreCase) ||
            Devices.Count(x=>string.Equals(x.AgentDeviceId,d.AgentDeviceId,StringComparison.OrdinalIgnoreCase))!=1 ||
            !IPAddress.TryParse(d.AgentHost,out var ip) || ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork ||
            IPAddress.IsLoopback(ip) || d.AgentStatusPort is <1 or >65535 ||
            !s.CommandTargetValidationSupported || s.ManagementNetworkAvailable==false ||
            s.ThermalStatus is >=3 || s.BatterySampleValid!=true || s.BatterySampleAgeMs is not (>=0 and <30000) ||
            s.Battery is <15 or >100 || ConnectionDiagnosticPolicy.IsManualStop(s) ||
            s.ClassroomDisplay is not JsonElement cd || cd.ValueKind!=JsonValueKind.Object ||
            !cd.TryGetProperty("auto31q",out var info) || info.ValueKind!=JsonValueKind.Object ||
            !info.TryGetProperty("configured",out var config) || config.ValueKind!=JsonValueKind.True ||
            !info.TryGetProperty("boot",out var b) || b.ValueKind!=JsonValueKind.String ||
            !Guid.TryParseExact(b.GetString(),"D",out _) ||
            !info.TryGetProperty("at",out var ts) || ts.ValueKind!=JsonValueKind.Number || !ts.TryGetInt64(out at) || at<0 ||
            !info.TryGetProperty("phase",out var st) || st.ValueKind!=JsonValueKind.String)return false;
        boot=b.GetString()!; phase=st.GetString()!;
        return true;
    }

    private void Tick31P()
    {
        _requested31P=_supported31P=0;
        if (_paused31P || _ending31P || _isShuttingDown || IntegrationTestRuntime.IsEnabled) return;
        long now=Environment.TickCount64;
        var live=new HashSet<Device>();
        foreach(var d in Devices.ToArray())
        {
            if(!Eligible31P(d,out var boot,out long at,out var phase))continue;
            if(_holds31P.TryGetValue(d,out var h) &&
                (h.Boot!=boot || h.Host!=d.AgentHost || h.Id!=d.AgentDeviceId || h.Port!=d.AgentStatusPort))continue;
            if(h==null)
            {
                h=new Hold31P{Id=d.AgentDeviceId!,Host=d.AgentHost!,Port=d.AgentStatusPort,Boot=boot,Session=_session31P};
                _holds31P.Add(d,h);
            }
            live.Add(d);
            _supported31P++;
            if(phase=="requested")_requested31P++;
            if(at<h.At)continue;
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
        try
        {
            if(!end && (h.Cancelled || _paused31P || _isShuttingDown))return;
            string device=h.Id, boot=h.Boot, session=h.Session;
            long at=h.At;
            var uri=new UriBuilder("http",h.Host,h.Port,"/command/target/"+Uri.EscapeDataString(device)+"/display31q").Uri;
            using var request=new HttpRequestMessage(HttpMethod.Post,uri);
            request.Headers.Add("X-MultiQuest-Expected-DeviceId",device);
            request.Headers.Add("X-MultiQuest-Manager","MultiQuest-1");
            request.Content=new StringContent(JsonSerializer.Serialize(new {device,boot,at,session,action}),Encoding.UTF8,"application/json");
            using var reply=await DisplayHttp31P.SendAsync(request);
            if(!reply.IsSuccessStatusCode)
                System.Diagnostics.Debug.WriteLine("[31P] "+action+" "+reply.StatusCode);
        }
        catch(Exception e){System.Diagnostics.Debug.WriteLine("[31P] "+action+" "+e.GetType().Name);}
        finally { if(!end)h.Busy=false; _send31P.Release(); }
    }

    private async Task End31P()
    {
        _paused31P=true;
        _ending31P=true;
        var all=_holds31P.Values.ToArray();
        _holds31P.Clear();
        foreach(var h in all)h.Cancelled=true;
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
           return v.GetString();
        return null;
    }

    private void Paint31P()
    {
        ClassSessionButton31M.Content=_paused31P?"화면 유지 재개":"화면 유지 중지";
        ClassSessionButton31M.ToolTip="등록 기기가 연결되면 벗어 둔 기기에도 주변 영상이 보일 수 있어요. 중지하면 유지 해제를 요청합니다.";
        ClassSessionButton31M.IsEnabled=!_ending31P;
        ClassSessionStatus31M.Text=
            _paused31P?"유지 중지 · 기기 절전 확인":$"화면 유지 요청 {_requested31P}/{Devices.Count}대 · 영상 {Devices.Count(IsClassSessionReady31M)}대";
        ClassSessionStatus31M.ToolTip=$"자동 유지 지원 및 준비 {_supported31P}대. 요청 수는 센서 확인 결과가 아닙니다. 수업 후 화면 유지를 중지하세요.";
    }
}
