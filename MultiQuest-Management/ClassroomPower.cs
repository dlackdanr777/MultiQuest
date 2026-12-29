using System;
using System.Globalization;

namespace MultiQuest_Management;

/// <summary>Immutable display state from one identity-checked Agent battery sample.</summary>
public sealed record ClassroomPower(
    string Percent, string Caption, string Detail, string Code, bool? IsPlugged)
{
    private const double FreshnessMs = 30_000;
    private const string Missing = "—";

    private static readonly ClassroomPower Offline =
        Unknown(Missing, "기기 연결을 확인한 후 배터리와 전원 상태를 표시합니다.");
    private static readonly ClassroomPower Invalid =
        Unknown(Missing, "배터리 정보를 읽지 못했습니다. 다음 측정값을 기다리고 있습니다.");
    private static readonly ClassroomPower Stale =
        Unknown(Missing, "최신 측정값을 확인할 수 없어 이전 배터리와 전원 상태를 숨겼습니다.");

    private static ClassroomPower Unknown(string percent, string detail) =>
        new(percent, "확인 중", detail, "Unknown", null);

    // elapsedMs is the PC's monotonic time since receiving this particular poll.
    // Never compare elapsedRealtime on Android with the PC's system clock.
    public static ClassroomPower Read(
        bool connected, bool hasBattery, int level, bool? externalPower,
        string? chargingStatus, bool? valid, long? ageMs, double elapsedMs)
    {
        if (!connected) return Offline;
        if (valid == false) return Invalid;

        // Older versions may omit both age and validity. A modern positive validity
        // flag without an age is insufficient to establish freshness.
        if (!double.IsFinite(elapsedMs) || elapsedMs < 0 ||
            ageMs is < 0 || (valid == true && ageMs is null) ||
            elapsedMs + ageMs.GetValueOrDefault() > FreshnessMs)
            return Stale;

        string percent = hasBattery && level is >= 0 and <= 100
            ? level.ToString(CultureInfo.InvariantCulture) + "%"
            : Missing;
        string battery = percent == Missing ? "배터리 잔량 미확인" : $"배터리 {percent}";

        // The legacy isCharging flag also covers a full battery and an attached
        // power source. Only externalPower identifies whether power is connected.
        if (externalPower is null)
        {
            // Status is an independent observation, never evidence of a cable or a charge rate.
            string report = chargingStatus?.Trim().ToUpperInvariant() switch
            {
                "CHARGING" => "기기 보고는 충전 중",
                "FULL" => "기기 보고는 완충",
                "DISCHARGING" => "기기 보고는 방전 중",
                "NOT CHARGING" => "기기 보고는 충전 안 됨",
                _ => "충전 상태도 미확인"
            };
            return Unknown(percent, $"{battery} · 외부 전원 연결 여부를 확인할 수 없습니다. {report}. 다음 측정 시 다시 확인합니다.");
        }
        if (externalPower == false)
            return new(percent, "미연결", $"{battery} · 외부 전원이 연결되어 있지 않습니다.",
                "Battery", false);

        string? status = chargingStatus?.Trim();
        if (string.Equals(status, "Charging", StringComparison.OrdinalIgnoreCase))
            return new(percent, "충전 중", $"{battery} · 외부 전원에 연결되어 충전 중입니다.",
                "Charging", true);
        if (string.Equals(status, "Full", StringComparison.OrdinalIgnoreCase))
            return new(percent, "완충", $"{battery} · 외부 전원에 연결되어 있고 충전이 완료됐습니다.",
                "Full", true);

        if (string.Equals(status, "Not charging", StringComparison.OrdinalIgnoreCase))
            return new(percent, "충전 안 됨", $"{battery} · 외부 전원에 연결됐지만 충전 중이 아닙니다. 케이블과 전원을 확인해 주세요.",
                "Paused", true);
        if (string.Equals(status, "Discharging", StringComparison.OrdinalIgnoreCase))
            return new(percent, "연결 중 방전", $"{battery} · 외부 전원 연결 중에도 기기가 방전을 보고합니다. 전원과 케이블을 확인해 주세요.",
                "Draining", true);
        return new(percent, "충전 확인 중", $"{battery} · 외부 전원은 연결됐습니다. 실제 충전 여부는 아직 확인할 수 없습니다.",
            "Plugged", true);
    }
}

// Visual continuity only. Never feed this cache into alarms or device eligibility.
internal sealed class BatteryDisplay31X
{
    private string? _percent;
    private long _poll;
    private long _ageMs;
    public void Clear() => _percent=null;

    internal ClassroomPower Read(ClassroomPower live, bool trusted, long poll, long? ageMs, long now)
    {
        if(!trusted)
        {
            Clear();
            return ClassroomPower.Read(false,false,0,null,null,null,null,0);
        }
        if(live.Percent!="—")
        {
            _percent=live.Percent;
            _poll=poll;
            _ageMs=ageMs??0;
            return live;
        }
        if(_percent==null)return live;
        // Age from the last actual measurement, never from the latest render or failure.
        if(now<_poll || _ageMs+System.Diagnostics.Stopwatch.GetElapsedTime(_poll,now).TotalMilliseconds>=90_000)
        {
            Clear();
            return live;
        }
        return new ClassroomPower(_percent,"갱신 대기",
            $"최근 배터리 {_percent} · 갱신 대기 중입니다. 현재 전원 상태는 미확인입니다.","Previous",null);
    }
}
