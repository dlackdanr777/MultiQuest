using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Data;
using System.Windows.Shapes;
using static MultiQuest_Management.PerfMath;
using Media=System.Windows.Media;
using Point=System.Windows.Point;
using Brush=System.Windows.Media.Brush;
using Brushes=System.Windows.Media.Brushes;
using Path=System.IO.Path;
namespace MultiQuest_Management;

public partial class PerfPanel : System.Windows.Controls.UserControl
{
    private readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromSeconds(2)};
    private readonly TextBlock[] cards=new TextBlock[6];
    private readonly Dictionary<string,string> aliases=new();
    private IReadOnlyDictionary<string,string> names=new Dictionary<string,string>();
    private PerfHub? hub;
    private Trial? history,baseline,last;
    private long revision=-1;
    private bool updating;
    private string adb="";
    private string saved="";
    private long? size;
    private sealed record Line(string Key,string Id,string State,string App,string Version,string Battery,
        string Power,string Temp,string Rate,string Remaining,string Cpu,string Gpu,string Fps,string Pss,
        string Thermal,string Hz,string Time,string Warning,bool Alert);
    private Line[] lines=[];
    private void FitCards31H(object sender, System.Windows.SizeChangedEventArgs e)
    {
        if(sender is System.Windows.Controls.Primitives.UniformGrid cardsPanel)
        {
            int columns=e.NewSize.Width>=880?6:3;
            if(cardsPanel.Columns!=columns) cardsPanel.Columns=columns;
        }
    }

    public PerfPanel()
    {
        InitializeComponent();
        string[] labels=["연결 기기","평균 잔량","최고 배터리 온도","평균 감소율","최단 잔여 추정","확인 필요"];
        for(int i=0;i<6;i++)
        {
            var stack=new StackPanel();
            stack.Children.Add(new TextBlock{Text=labels[i],Foreground=Brushes.LightSteelBlue,FontSize=12});
            cards[i]=new TextBlock{FontSize=19,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,6,0,0),
                Foreground=i==5?Brushes.Orange:Brushes.Aquamarine,TextWrapping=TextWrapping.Wrap};
            stack.Children.Add(cards[i]);
            Cards.Children.Add(new Border{Background=new Media.SolidColorBrush(Media.Color.FromRgb(26,31,55)),
                CornerRadius=new CornerRadius(10),Padding=new Thickness(10),Margin=new Thickness(3),Child=stack});
        }
        string[] headers=["ID","상태","확인 필요","실행 앱","잔량","전원","배터리 °C","%p/h","잔여","CPU %","GPU %","앱 루프 FPS","PSS MiB","열 상태","XR Hz","앱 버전","측정 시각"];
        string[] paths=["Id","State","Warning","App","Battery","Power","Temp","Rate","Remaining","Cpu","Gpu","Fps","Pss","Thermal","Hz","Version","Time"];
        for(int i=0;i<paths.Length;i++)
            Rows.Columns.Add(new DataGridTextColumn{Header=headers[i],Binding=new System.Windows.Data.Binding(paths[i]),MinWidth=62,MaxWidth=220});
        Rows.FrozenColumnCount=2;
        Metric.ItemsSource=new[]{"배터리 잔량 %","배터리 온도 °C","앱 CPU %","GPU 사용률 %","앱 루프 FPS","앱 PSS MiB","주기 초과 표본 수","CPU 프레임 ms","GPU 프레임 ms",
            "메인 스레드 ms","렌더 스레드 ms","GC 할당 B","배치 수","드로 콜","뷰포트 비율",
            "루프 간격 P50 ms","루프 간격 P95 ms","루프 간격 P99 ms"};
        Metric.SelectedIndex=0;
        BuildFilter.ItemsSource=new[]{"전체 기록"};BuildFilter.SelectedIndex=0;
        foreach(var filter in new[]{VersionFilter,SceneFilter,EventFilter})
        {filter.ItemsSource=new[]{"전체"};filter.SelectedIndex=0;}
        clock.Tick+=(_,_)=>Refresh();
        Plot.SizeChanged+=(_,_)=>Draw();
        IsVisibleChanged+=(_,_)=>{
            if(IsVisible && hub!=null){clock.Start();Refresh(true);}
            else clock.Stop();
        };
    }
    internal void Attach(PerfHub data,IReadOnlyDictionary<string,string> map)
    {
        hub=data;names=map;
        Minutes.Text=data.ClassMinutes.ToString();Low.Text=data.Low.ToString();Lost.Text=data.LostSeconds.ToString();
        Heat.Text=data.Heat?.ToString()??"";Keep.IsChecked=data.Keep;Off.IsChecked=!data.Enabled;
        if(IsVisible){clock.Start();Refresh(true);}
    }
    internal void Detach()
    {
        clock.Stop();
        if(hub!=null){hub.Keep=Keep.IsChecked==true;if(!hub.Keep)hub.End();}
        hub=null;
    }
    private static string Min(double? n)=>N(n,"분");
    private void Refresh(bool force=false)
    {
        if(hub==null || !IsVisible)return;
        var h=hub;
        long now=Environment.TickCount64;
        if(history==null && h.Active==null && h.Latest!=null && last?.Id==h.Latest.Id){history=h.Latest;force=true;}
        var session=history??h.Active;
        Status.Text=history!=null?$"{history.Build} · {history.State}":h.Active!=null?
            $"측정 {TimeSpan.FromMilliseconds(now-h.Active.StartMs):hh\\:mm\\:ss}":!h.Enabled?"측정 꺼짐":h.Notice;
        Start.IsEnabled=h.Enabled && h.Active==null;Stop.IsEnabled=h.Active!=null;
        if(history!=null && !force)return;
        if(!force && h.Revision==revision && !h.Fleet.Values.Any(m=>m.Lost && now-m.Seen<=h.LostSeconds*1000L+3000))return;
        revision=h.Revision;
        last=session??new Trial("live",DateTimeOffset.Now,0,"일반","","","",null,false,30)
            {State="일반",Tracks=h.Fleet.Where(x=>x.Value.Recent.Count>0).ToDictionary(x=>x.Key,x=>x.Value.Recent)};
        RefreshFilters();
        var keys=history==null?h.Fleet.Keys.AsEnumerable():history.Tracks.Keys.AsEnumerable();
        var view=new List<Line>();
        var rates=new List<double>();var left=new List<double>();var temps=new List<double>();var levels=new List<double>();
        int online=0;
        foreach(string key in keys)
        {
            h.Fleet.TryGetValue(key,out var m);
            if(!aliases.ContainsKey(key))aliases[key]="기기 "+(aliases.Count+1).ToString("00");
            var id=string.IsNullOrWhiteSpace(m?.Label)?"미설정 "+aliases[key]:m.Label;
            var samples=last.Tracks.GetValueOrDefault(key);
            var s=history!=null?samples?.LastOrDefault():m?.Last;
            if(s==null)continue;
            bool lost=history==null && (m==null || m.Lost || now-m.Seen>h.LostSeconds*1000L);
            if(!lost)online++;
            var info=Analyze(samples??[],last.Interval);
            var warn=new List<string>();
            var xr=s.Probe?.Xr;
            if(lost)warn.Add(m!=null && now-m.Seen>h.LostSeconds*1000L?"장기 미응답":"연결 확인");
            else
            {
                if(s.Battery is int b){levels.Add(b);if(b<=h.Low && s.Power!="충전")warn.Add("충전 필요");}
                if(s.Temp is double c){temps.Add(c);if(c>=h.Heat)warn.Add("온도 확인");}
                if(s.Thermal>=2)warn.Add("열 상태 확인");
                if(info.Preview is double rate && s.Discharge==true)rates.Add(rate);
                if(info.Remaining is double rem && s.Discharge==true){left.Add(rem);if(rem<h.ClassMinutes)warn.Add("수업 전 방전 가능");}
            }
            string Show(string x)=>lost?"—":x;
            view.Add(new(key,id,lost?"미응답":history!=null?"기록":s.Active?"활성":"대기·미확인",
                names.TryGetValue(s.App,out var title)?title:s.App==""?"미확인":s.App,s.Version??"N/A",
                Show(N(s.Battery,"%")),Show(s.Power),Show(N(s.Temp)),Show(N(info.Preview)+(info.Rate==null && info.Preview!=null?"*":"")),
                Show(Min(info.Remaining)),Show(N(s.Probe?.Cpu)),Show(N(xr?.gpuPct)),Show(N(xr?.fps)),Show(N(s.Probe?.Pss)),
                Show(s.Thermal is int th?new[]{"없음","경미","보통","심각","위험","긴급","종료"}[th]:"N/A"),
                Show(N(xr?.hz)),s.Utc.ToLocalTime().ToString("HH:mm:ss"),string.Join(" · ",warn),warn.Count>0));
        }
        cards[0].Text=history==null?$"{online} / {view.Count}대":$"기록 {view.Count}대";
        cards[1].Text=N(levels.Count>0?levels.Average():null,"%");
        cards[2].Text=N(temps.Count>0?temps.Max():null," °C");
        cards[3].Text=N(rates.Count>0?rates.Average():null," %p/h")+(view.Any(x=>x.Rate.EndsWith("*"))?"*":"");
        cards[4].Text=Min(left.Count>0?left.Min():null);
        cards[5].Text=view.Count(v=>v.Alert)+"대";
        var sorted=view.OrderBy(x=>x.Id.StartsWith("미설정 ")).ThenBy(x=>Sort(x.Id),StringComparer.Ordinal)
            .ThenBy(x=>x.Key,StringComparer.Ordinal).ToArray();
        if(!lines.SequenceEqual(sorted))
        {
            var selected=Rows.SelectedItems.Cast<Line>().Select(x=>x.Key).ToHashSet();
            updating=true;
            lines=sorted;Rows.ItemsSource=lines;
            foreach(var l in lines.Where(l=>selected.Contains(l.Key)))Rows.SelectedItems.Add(l);
            if(Rows.SelectedItems.Count==0 && lines.Length>0)Rows.SelectedIndex=0;
            updating=false;
        }
        Draw();
    }
    private void SelectRows(object sender,SelectionChangedEventArgs e){if(!updating)Draw();}
    private static void SetFilter(System.Windows.Controls.ComboBox box,string all,IEnumerable<string> values,bool sort=true)
    {
        string? selected=box.SelectedItem as string;
        var distinct=values.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal);
        var items=new[]{all}.Concat(sort?distinct.Order(StringComparer.Ordinal):distinct).ToArray();
        box.ItemsSource=items;
        box.SelectedIndex=selected!=null && Array.IndexOf(items,selected) is var index && index>=0?index:0;
    }
    private void RefreshFilters()
    {
        var trials=new List<(Trial Trial,bool Current)>{(last! ,true)};
        if(baseline!=null)trials.Add((baseline,false));
        var rows=trials.SelectMany(x=>x.Trial.Tracks.Values.SelectMany(y=>y)).ToArray();
        SetFilter(BuildFilter,"전체 기록",trials.Select(x=>$"{(x.Current?"현재":"기준")} · {(string.IsNullOrWhiteSpace(x.Trial.Build)?"N/A":x.Trial.Build)}"),false);
        SetFilter(VersionFilter,"전체",rows.Select(x=>$"{x.App} · {x.Version??"N/A"}"));
        SetFilter(SceneFilter,"전체",rows.Select(x=>x.Probe?.Xr?.scene?.ToString()??"N/A"));
        SetFilter(EventFilter,"전체",rows.Select(x=>x.Probe?.Xr?.marker??"N/A"));
    }
    private void Draw()
    {
        if(last==null || !IsVisible || Plot.ActualWidth<90 || Metric.SelectedIndex<0)return;
        Plot.Children.Clear();Stats.Text="표본 대기";Detail.Text="";
        int metric=Metric.SelectedIndex;
        var chosen=Rows.SelectedItems.Cast<Line>().Where(x=>last.Tracks.ContainsKey(x.Key)).ToArray();
        if(chosen.Length==0)return;
        bool overlay=chosen.Length==1 && baseline!=null && baseline.Tracks.ContainsKey(chosen[0].Key);
        List<Reading> Filter(List<Reading> source)
        {
            IEnumerable<Reading> rows=source;
            string version=VersionFilter.SelectedItem as string??"전체";
            if(version!="전체")rows=rows.Where(x=>$"{x.App} · {x.Version??"N/A"}"==version);
            string scene=SceneFilter.SelectedItem as string??"전체";
            if(scene!="전체")rows=rows.Where(x=>(x.Probe?.Xr?.scene?.ToString()??"N/A")==scene);
            string marker=EventFilter.SelectedItem as string??"전체";
            if(marker!="전체")rows=rows.Where(x=>(x.Probe?.Xr?.marker??"N/A")==marker);
            return rows.ToList();
        }

        var series=new List<(string Label,Trial Trial,List<Reading> Rows,bool Current)>();
        int buildChoice=BuildFilter.SelectedIndex<0?0:BuildFilter.SelectedIndex;
        if(buildChoice!=2)
            for(int i=0;i<chosen.Length;i++)
                series.Add((chosen.Length==1?"현재":"현재 #"+(i+1),last,Filter(last.Tracks[chosen[i].Key]),true));
        if(buildChoice!=1 && overlay)
            series.Add(("기준",baseline!,Filter(baseline!.Tracks[chosen[0].Key]),false));
        series.RemoveAll(x=>x.Rows.Count==0);
        if(series.Count==0)
        {
            Stats.Text="N/A · 선택한 기록·버전·씬·이벤트에 표본이 없습니다.";
            return;
        }
        var primary=series.FirstOrDefault(x=>x.Current);
        if(primary.Rows==null)primary=series[0];
        var comparison=series.FirstOrDefault(x=>!x.Current);
        if(!primary.Current && comparison.Rows!=null && !ReferenceEquals(primary.Rows,comparison.Rows))
        {
            var temp=primary;primary=comparison;comparison=temp;
        }
        if(comparison.Rows!=null)
        {
            long shift=primary.Rows[0].Ms-comparison.Rows[0].Ms;
            int index=series.FindIndex(x=>!x.Current);
            var aligned=comparison.Rows.Select(r=>r with {Ms=r.Ms+shift}).ToList();
            series[index]=(comparison.Label,comparison.Trial,aligned,comparison.Current);
            comparison=series[index];
        }
        var all=series.SelectMany(x=>x.Rows).ToArray();
        if(all.Length==0)return;
        var vals=all.Select(x=>PerfMath.Metric(x,metric)).OfType<double>().ToArray();
        var current=primary.Rows.Select(x=>PerfMath.Metric(x,metric)).OfType<double>().ToArray();
        var one=primary.Rows;var first=one[0];var end=one[^1];var rate=Analyze(one,primary.Trial.Interval);
        Detail.Text=$"{chosen[0].Id}  ·  {rate.Seconds/60:0.0}분  ·  {N(first.Battery)} → {N(end.Battery,"%")}  ·  연속 {Min(rate.Full)}  ·  "+
            $"온도 {N(first.Temp)} / 평균 {N(one.Average(s=>s.Temp))} / 최고 {N(one.Max(s=>s.Temp))} / 종료 {N(end.Temp)} °C  ·  "+
            $"미러링 {(end.Mirror?"켜짐":"꺼짐")}  ·  {end.Probe?.Error}  "+string.Join(", ",rate.Reasons);
        if(end.Probe?.Xr is {schema:3} packet)
            Detail.Text+=$"  ·  씬 {N(packet.scene)} / 이벤트 {packet.marker} / 표본 {N(packet.seq)}";
        var windows=XrWindows(one);
        if(windows.Length>0)
        {
            Detail.Text+=$"  ·  XR 관측 {windows.Length}구간 / {windows.Sum(x=>x.Probe!.Xr!.windowMs)/1000:0.0}초 / seq 공백 {windows.Sum(x=>x.Probe!.Xr!.seqGap??0)}";
            int groups=windows.Select(r=>(r.App,r.Version,r.Probe!.Xr!.scene,r.Probe.Xr.marker,
                r.Probe.Xr.hz,r.Probe.Xr.width,r.Probe.Xr.height,r.Probe.Xr.scale)).Distinct().Count();
            if(groups>1)Detail.Text+="  ·  XR 혼합 구간이므로 필터 후 비교";
        }
        else if(RequiresXr(metric))Detail.Text+="  ·  XR 관측 N/A";
        if(saved.Length>0)Detail.Text+="\n"+saved;
        if(overlay && baseline!=null && buildChoice==0 && series.Count>1)
        {
            var k=chosen[0].Key;
            if(!baseline.Tracks.TryGetValue(k,out var old))Detail.Text+="  |  동일 기기 없음";
            else
            {
                var reasons=Differences(baseline,k,last,k);
                Detail.Text+=$"\n{old[0].Version} {baseline.Build} → {first.Version} {last.Build}  ·  {N(Analyze(comparison.Rows??old,baseline.Interval).Rate)} → {N(rate.Rate)} %p/h  ·  "+
                    (reasons.Length==0?"조건 일치":"직접 비교 주의  "+string.Join(", ",reasons));
                if(RequiresXr(metric) && comparison.Rows!=null && series.Count>1)
                {
                    var xrReasons=XrDifferences(primary.Rows,comparison.Rows);
                    Detail.Text+="  |  XR "+(xrReasons.Length==0?"조건 일치":"직접 비교 보류 · "+string.Join(", ",xrReasons));
                }
            }
        }
        else if(overlay && baseline!=null && buildChoice==0)
            Detail.Text+="\n기준 기록에 선택한 버전·씬·이벤트 표본이 없어 직접 비교를 보류합니다.";
        if(current.Length==0)
        {Stats.Text="N/A · 지원하지 않거나 선택한 구간의 유효 표본이 없습니다.";return;}
        if(RequiresXr(metric) && current.Length<2)
        {Stats.Text="N/A · XR 비교에는 서로 다른 유효 관측 구간이 2개 이상 필요합니다.";return;}
        double min=vals.Min(),max=vals.Max(),span=Math.Max(1,max-min);
        long begin=all.Min(x=>x.Ms),duration=Math.Max(1,all.Max(x=>x.Ms)-begin);
        double w=Plot.ActualWidth-60,h=Plot.ActualHeight-52;
        if(h<=0)return;
        string stats=$"n={current.Length}   최소 {N(current.Min())}   평균 {N(current.Average())}   최대 {N(current.Max())}";
        if(metric>=15)stats+="  ·  관측 구간별 통계";
        else foreach(int p in new[]{50,95,99})stats+=$"   P{p} {N(ReuseKit.DischargeSeries.NearestRank(current,p))}";
        Stats.Text=stats+"   ·   "+string.Join(" / ",series.Select(v=>v.Label));
        void Label(string value,double x,double y,Brush color)
        {
            var label=new TextBlock{Text=value,Foreground=color,FontSize=11};Canvas.SetLeft(label,x);Canvas.SetTop(label,y);Plot.Children.Add(label);
        }
        for(int j=0;j<=3;j++)
        {
            double y=22+h*j/3;
            Plot.Children.Add(new System.Windows.Shapes.Line{X1=45,X2=w+45,Y1=y,Y2=y,Stroke=Brushes.SlateGray,Opacity=.25});
            Label(N(min+span*(3-j)/3),3,y-6,Brushes.LightSteelBlue);
            Label($"{duration*j/180000d:0.#}m",36+(w-18)*j/3,h+28,Brushes.LightSteelBlue);
        }
        for(int i=0;i<series.Count;i++)
        {
            Brush color=new Brush[]{Brushes.Turquoise,Brushes.Orange,Brushes.CornflowerBlue,Brushes.Plum,
                Brushes.YellowGreen,Brushes.Salmon,Brushes.SkyBlue,Brushes.Khaki}[i%8];
            Label(series[i].Label,46+i*58,0,color);
            Polyline? curve=null;long previous=-1;
            foreach(var s in series[i].Rows)
            {
                var value=PerfMath.Metric(s,metric);
                if(!value.HasValue || s.Gap!=null){curve=null;continue;}
                if(curve==null || s.Ms-previous>last.Interval*1500)
                {curve=new Polyline{Stroke=color,StrokeThickness=2};Plot.Children.Add(curve);}
                var pt=new Point(45+w*(s.Ms-begin)/duration,22+h*(1-(value.Value-min)/span));
                curve.Points.Add(pt);previous=s.Ms;
                if(metric==6 && value>0)
                {
                    var marker=new Ellipse{Fill=Brushes.OrangeRed,Width=5,Height=5};
                    Canvas.SetLeft(marker,pt.X-2);Canvas.SetTop(marker,pt.Y-2);Plot.Children.Add(marker);
                }
            }
        }
    }
    private void StartClick(object sender,RoutedEventArgs e)
    {
        if(hub==null || hub.Active!=null || !hub.Enabled)return;
        int minutes=new[]{5,10,20,30,60,-1,0}[Duration.SelectedIndex];
        if(minutes<0 && (!int.TryParse(Custom.Text,out minutes)||minutes<1||minutes>720))
        {Status.Text="1~720분 입력";return;}
        if(UseAdb.IsChecked==true && !File.Exists(adb)){Status.Text="adb.exe를 먼저 선택하세요";return;}
        history=null;saved="";
        hub.Begin(minutes,BuildTag.Text.Trim(),Route.Text.Trim(),Brightness.Text.Trim(),RenderMode.Text.Trim(),
            size,UseAdb.IsChecked==true?adb:"");
        Refresh(true);
    }
    private void StopClick(object sender,RoutedEventArgs e){hub?.End();history=hub?.Latest;Refresh(true);}
    private void LiveClick(object sender,RoutedEventArgs e){history=baseline=null;Refresh(true);}
    private void OffClick(object sender,RoutedEventArgs e)
    {
        if(hub==null)return;
        if(hub.Active!=null){Off.IsChecked=false;Status.Text="진행 중인 측정을 먼저 종료하세요";return;}
        hub.Enabled=Off.IsChecked!=true;
        if(!hub.Enabled){hub.Disable();history=null;last=null;}
        Refresh(true);
    }
    private void ApplyClick(object sender,RoutedEventArgs e)
    {
        if(hub==null)return;
        if(!int.TryParse(Low.Text,out var low)||low<1||low>99||
           !int.TryParse(Minutes.Text,out var minutes)||minutes<1||minutes>720||
           !int.TryParse(Lost.Text,out var lost)||lost<10||lost>300||
           (Heat.Text.Length>0 && (!double.TryParse(Heat.Text,out var temp)||!double.IsFinite(temp)||temp<0||temp>100)))
        {Status.Text="잔량 1~99 · 분 1~720 · 초 10~300 · 온도 0~100";return;}
        hub.Low=low;hub.ClassMinutes=minutes;hub.LostSeconds=lost;
        hub.Heat=Heat.Text.Length==0?null:double.Parse(Heat.Text);
        Refresh(true);
    }
    private void ApkClick(object sender,RoutedEventArgs e)
    {
        var d=new Microsoft.Win32.OpenFileDialog{Filter="APK|*.apk"};
        if(d.ShowDialog()!=true)return;
        try{size=new FileInfo(d.FileName).Length;SizeText.Text=N(size/1048576d," MiB");}
        catch(IOException){size=null;SizeText.Text="N/A";}
    }
    private void AdbClick(object sender,RoutedEventArgs e)
    {
        var d=new Microsoft.Win32.OpenFileDialog{Filter="Android Platform Tools|adb.exe"};
        if(d.ShowDialog()==true && string.Equals(Path.GetFileName(d.FileName),"adb.exe",StringComparison.OrdinalIgnoreCase))
        {adb=d.FileName;UseAdb.IsChecked=true;}
    }
    private async void LoadClick(object sender,RoutedEventArgs e)=>await Open(false);
    private async void CompareClick(object sender,RoutedEventArgs e)=>await Open(true);
    private async Task Open(bool compare)
    {
        if(!Directory.Exists(PerfHub.Root)){Status.Text="아직 저장된 기록이 없습니다";return;}
        var dlg=new Microsoft.Win32.OpenFileDialog{InitialDirectory=PerfHub.Root,Filter="측정 기록|*.json"};
        if(dlg.ShowDialog()!=true)return;
        try
        {
            var selected=dlg.FileName;
            var t=await Task.Run(()=>{
                var file=new FileInfo(selected);
                if(file.Length>134217728 || !string.Equals(file.DirectoryName,PerfHub.Root,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
                using var f=file.OpenRead();
                var t=JsonSerializer.Deserialize<Trial>(f)??throw new InvalidDataException();
                if(t.Interval!=15 || t.Tracks.Count is <1 or >16 || file.Name!=t.Id+".json" ||
                    t.Tracks.Values.Any(l=>l.Count is <1 or >4800 || l.Any(p=>p==null ||
                        p.Thermal is <0 or >6 || p.Battery is <0 or >100 || p.App==null || p.Ms<0)))
                    throw new InvalidDataException();
                if(t.State=="진행")t.State="부분 기록";
                return t;
            });
            if(compare)baseline=t;else history=t;
            Refresh(true);
        } catch(Exception ex){Status.Text="기록 읽기 실패 · "+ex.GetType().Name;}
    }
    private async void ExportClick(object sender,RoutedEventArgs e)
    {
        if(last==null || last.Tracks.Count==0 || Plot.ActualWidth<1 || Plot.ActualHeight<1)
        {Status.Text="저장할 표본 없음";return;}
        Export.IsEnabled=false;
        try
        {
            var data=last.Copy();var prior=baseline;
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(Plot.ActualWidth),
                (int)Math.Ceiling(Plot.ActualHeight),96,96,Media.PixelFormats.Pbgra32);
            bitmap.Render(Plot);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using var mem=new MemoryStream();png.Save(mem);
            string folder=Path.Combine(PerfHub.Root,"Exports");
            string path=Path.Combine(folder,$"XR-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip");
            var bytes=mem.ToArray();
            var chartKeys=Rows.SelectedItems.Cast<Line>().Where(x=>data.Tracks.ContainsKey(x.Key)).Select(x=>x.Key).ToArray();
            string metric=PerfReport.Metrics[Metric.SelectedIndex];
            await Task.Run(()=>{
                Directory.CreateDirectory(folder);
                string tmp=path+".tmp";
                try
                {
                    PerfReport.Write(tmp,data,prior,bytes,chartKeys,metric);
                    PerfReport.Validate(tmp,data,prior);
                    File.Move(tmp,path);
                }
                finally{if(File.Exists(tmp))File.Delete(tmp);}
            });
            saved="저장 완료 · "+path;Draw();
        }
        catch(Exception ex){Status.Text="저장 실패 · "+ex.GetType().Name;}
        finally{Export.IsEnabled=true;}
    }
}
