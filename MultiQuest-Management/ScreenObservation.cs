using System;

namespace MultiQuest_Management;

internal static class ScreenObservation
{
    internal static bool DeferStall(
        bool recentlyIdle, bool freshSource, bool comparable, bool stopped) =>
        recentlyIdle && comparable && !freshSource && !stopped;

    internal static string Guide(
        bool identityIssue, bool current, bool stopped, bool blocked,
        bool permission, bool idle, bool freshSource, bool comparable,
        bool playing, bool recovering, string? state)
    {
        if (identityIssue)
            return "기기 번호를 먼저 확인하세요. 다른 기기의 기록과 연결하지 않았습니다.";
        if (!current)
            return "최근 응답이 없습니다. 헤드셋을 착용한 뒤 Agent 실행과 수업용 Wi-Fi를 확인하세요.";
        if (stopped)
            return "화면 공유를 직접 중지한 상태입니다. 다시 공유하려면 기기에서 직접 시작하세요.";
        if (blocked)
            return "PC가 영상 수신을 쉬고 있습니다. 수신 설정을 먼저 확인하세요.";
        if (permission)
            return "기기에 화면 공유 요청이 표시되는지 확인하세요.";
        if (idle)
            return freshSource
                ? "절전 신호가 있지만 새 영상은 들어오고 있습니다. 학생에게 헤드셋 화면을 확인해 달라고 하세요."
                : "절전 상태로 보입니다. 헤드셋을 다시 착용하고 화면이 켜지면 영상을 확인하세요.";
        if (recovering)
            return "영상 연결을 복구하고 있습니다. 잠시 기다려 주세요.";
        if (state != "RUNNING")
            return state == "STARTING" ? "화면 공유를 준비하고 있습니다."
                : "공유 상태를 확인하세요. 기기에서 Agent의 화면 공유 상태를 확인할 수 있습니다.";
        if (!comparable)
            return "첫 영상 정보를 확인하고 있습니다. 다음 응답을 기다려 주세요.";
        if (!freshSource)
            return "관리 연결은 유지되지만 새 영상이 확인되지 않습니다. 기기 화면과 공유 상태를 확인하세요.";
        if (!playing)
            return "기기에서 새 영상이 생성되고 있습니다. PC 타일이 계속 검으면 해당 타일의 Refresh를 한 번 누르세요.";
        return "새 영상과 PC 재생 신호가 있습니다. 화면이 검다면 학생에게 실제 화면이 보이는지 확인하세요. PC만 검으면 해당 타일의 Refresh를 한 번 누르세요.";
    }
}
