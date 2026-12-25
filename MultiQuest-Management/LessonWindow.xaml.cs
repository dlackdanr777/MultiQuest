using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MultiQuest_Management;

public partial class LessonWindow : Window
{
    private readonly LessonLedger _ledger;
    private readonly IReadOnlyDictionary<string,string> _names;
    private readonly DispatcherTimer _timer = new() { Interval=TimeSpan.FromSeconds(5) };
    private BatteryView? _shown;
    private bool _changing;

    internal LessonWindow(LessonLedger ledger, IReadOnlyDictionary<string,string> names)
    {
        InitializeComponent();
        _ledger = ledger;
        _names = names;
        _timer.Tick += Tick;
        Closed += OnClosedWindow;
        Tick(null,EventArgs.Empty);
        _timer.Start();
    }

    private void OnClosedWindow(object? sender,EventArgs e)
    {
        _timer.Stop();
        _timer.Tick -= Tick;
        Closed -= OnClosedWindow;
    }

    private sealed record Row(string Key,string Name,string Serial,string Rate,string Duration,
        string Time,string Loss,string Count,string Last);

    private Row Format(LessonTotal item,bool app)
    {
        var time = TimeSpan.FromSeconds(item.Seconds);
        var label = _names.GetValueOrDefault(item.App, "기타");
        string variant = item.App.Split('.').Last();
        return new(item.App,app ? $"{label} · {variant}" : (item.Label.Length==0?"미지정":item.Label),
            item.Serial.Length==0?"미확인":item.Serial,
            item.Rate is double rate ? $"{rate:0.00}%p" : item.Seconds<600?"집계 중":"변화 미감지",
            item.Rate is double r ? $"약 {100/r:0.#}분" : "—",
            $"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}",
            $"{item.Drop}%p",app ? $"{_shown!.Rows.Count(x=>x.App==item.App)}대" : $"{item.Sessions}회",
            DateTimeOffset.FromUnixTimeSeconds(item.LastUtc).ToLocalTime().ToString("MM.dd HH:mm"));
    }

    private void Tick(object? sender,EventArgs e)
    {
        _ledger.Refresh();
        var v = _ledger.View;
        if (ReferenceEquals(v,_shown)) return;
        Summary.Text = $"{v.Message}    ·    현재 기록 중 {v.Active}대    ·    2분 미만 {v.ShortCount}구간 제외    ·    30초마다 저장";
        if (_shown != null && ReferenceEquals(_shown.Rows,v.Rows)) return;
        _shown = v;
        var key = (Apps.SelectedItem as Row)?.Key;
        var rows = LessonStore.ByApp(v.Rows).Select(x=>Format(x,true)).ToArray();
        _changing = true;
        try
        {
            Apps.ItemsSource = rows;
            Apps.SelectedItem = rows.FirstOrDefault(x=>x.Key==key) ?? rows.FirstOrDefault();
        }
        finally { _changing = false; }
        Empty.Text = rows.Length>0 ? "" :
            "아직 기록이 없습니다. 앱 활성 신호를 지원하는 Agent로 수업 앱을 실행하고 충전 없이 2분 이상 미러링하세요.";
        UpdateDetail();
    }

    private void AppChanged(object sender,SelectionChangedEventArgs e)
    {
        if (!_changing && IsInitialized) UpdateDetail();
    }

    private void UpdateDetail()
    {
        var selected = Apps.SelectedItem as Row;
        Detail.Text = selected == null?"기기별 상세":selected.Name+"   /   기기별 상세";
        Units.ItemsSource = _shown?.Rows.Where(r=>r.App==selected?.Key)
            .OrderByDescending(r=>r.Rate).Select(r=>Format(r,false)).ToArray();
    }
}
