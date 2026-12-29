using System;
using System.Linq;
using System.Text.Json;

namespace MultiQuest_Management;

internal sealed class Thermal31Y
{
    private long _cool=-1, _last=-1;
    private DateTimeOffset? _stamp;
    public string State { get; private set; } = "";
    public bool Holding => State.Length!=0;
    public string Caption => State switch {
        "hot"=>"발열로 화면 유지 중단",
        "cooling"=>"온도 안정 확인 중",
        "unknown"=>"발열 보호 · 온도 확인 중",
        _=>""
    };
    public string Guide => State=="hot"
        ? "발열로 인해 화면 유지가 중단되었습니다. 헤드셋을 벗고 식혀 주세요."
        : "온도가 30초 이상 안정되면 연결과 공유 상태를 확인해 화면 유지를 다시 요청합니다.";

    internal bool Observe(QuestAgentInfo s,DateTimeOffset stamp,long now)
    {
        if(_stamp.HasValue && stamp<=_stamp.Value)return Holding;
        _stamp=stamp;
        var previous=State;
        if(now<_last || now-_last>15000)_cool=-1;
        _last=now;
        string? remote=null;
        if(s.ClassroomDisplay is JsonElement cd && cd.ValueKind==JsonValueKind.Object &&
           cd.TryGetProperty("auto31q",out var auto) && auto.ValueKind==JsonValueKind.Object &&
           auto.TryGetProperty("thermalHold",out var h) && h.ValueKind==JsonValueKind.String)
            remote=h.GetString();
        bool known=s.ReportedFields.Contains("thermalStatus",StringComparer.OrdinalIgnoreCase) && s.ThermalStatus>=0;
        if(s.ThermalStatus>=3 || remote=="hot"){State="hot";_cool=-1;}
        else if(remote=="unknown" || (Holding && !known)){
            State="unknown";_cool=-1;
        }
        else if(Holding || remote=="cooling"){
            if(_cool<0)_cool=now;
            State=now-_cool>=30000 && remote!="cooling" ? "" : "cooling";
        }
        if(previous!=State)System.Diagnostics.Trace.WriteLine($"[31Y] thermal {previous} -> {State} at {stamp:O}");
        return Holding;
    }
}
