using System.Text.Json;
using System.Windows;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private PerfHub? _perf;
    private LessonLedger? _lessonLedger;
    private LessonWindow? _batteryWindow;
    private static readonly string[] LessonNames =
    [
        "영어마을", "해양탐험", "한국사", "태양계 / 우주", "소방안전", "쥬라기공원", "브레인팝",
        "스마트팜", "박물관", "세계여행", "해양 관람", "우주 관람", "코딩", "영어"
    ];

    private void OpenBatteryLedger_Click(object sender, RoutedEventArgs e)
    {
        if (_isShuttingDown || _lessonLedger == null) return;
        if (_batteryWindow == null)
        {
            var names = new Dictionary<string,string>(StringComparer.Ordinal);
            for (int i=0;i<Math.Min(LessonNames.Length,_pkgNames.Length);i++)
                foreach (var pkg in _pkgNames[i]) names[pkg]=LessonNames[i];
            _batteryWindow = new LessonWindow(_lessonLedger, names, _perf) { Owner = this };
            _batteryWindow.Closed += LessonWindowClosed;
            _batteryWindow.Show();
        }
        if (_batteryWindow.WindowState == WindowState.Minimized)
            _batteryWindow.WindowState = WindowState.Normal;
        _batteryWindow.Activate();
    }

    private void LessonWindowClosed(object? sender, EventArgs e)
    {
        if (sender is LessonWindow window) window.Closed -= LessonWindowClosed;
        _batteryWindow = null;
    }

    private void ObserveLesson(Device d, QuestAgentInfo status)
    {
        if (_isShuttingDown || _lessonLedger == null) return;
        if (d.HasIdentityConflict || !AgentIdentity.IsValidDeviceId(status.DeviceId) ||
            !string.Equals(d.AgentDeviceId, status.DeviceId, StringComparison.OrdinalIgnoreCase))
        {
            _lessonLedger.Break(d.AgentDeviceId);
            return;
        }
        _perf?.Observe(status, d.Rtsp?.IsPlaying == true && !d.Rtsp.IsFrozen);
        var point = LessonObservation.Read(status,Environment.TickCount64);
        if (point == null || !_pkgNames.Any(group => group.Contains(point.App,StringComparer.Ordinal)))
            _lessonLedger.Break(d.AgentDeviceId);
        else
            _lessonLedger.Record(point);
    }
}
