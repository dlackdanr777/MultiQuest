using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using CardButton = System.Windows.Controls.Button;
using CardMenuItem = System.Windows.Controls.MenuItem;

namespace MultiQuest_Management;

// Narrow tiles retain readable type and move secondary actions to the same menu.
public sealed class WallWidthVisibility : System.Windows.Data.IValueConverter
{
    public object Convert(object value, Type targetType, object parameter,
        System.Globalization.CultureInfo culture) =>
        value is double width && int.TryParse(parameter as string, out int min) && width >= min
            ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter,
        System.Globalization.CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
}

// Selection captures a particular registration and transport. Never resolve a queued
// action by name, position, IP alone, or a replacement object with the same ID.
public sealed class ClassroomTarget
{
    public Device Row { get; }
    public string Id { get; }
    public string Host { get; }
    public string Name { get; }
    public int Port { get; }
    private readonly long revision;

    private ClassroomTarget(Device d)
    {
        Row=d;
        Id=d.AgentDeviceId;
        Host=d.AgentHost;
        Name=d.Name;
        Port=d.AgentStatusPort>0?d.AgentStatusPort:18080;
        revision=d.ClassroomRevision;
    }

    public static bool Connected(Device d) =>
        d.IsConnected && !string.IsNullOrWhiteSpace(d.AgentHost) &&
        !string.Equals(d.Status,"Checking",StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(d.Status,"Unstable",StringComparison.OrdinalIgnoreCase);

    public static bool Eligible(Device d,IEnumerable<Device> known) =>
        Connected(d) && !d.HasIdentityNotice && AgentIdentity.IsValidDeviceId(d.AgentDeviceId) &&
        d.AgentStatusPort is >=0 and <=65535 && known.Any(x=>ReferenceEquals(x,d)) &&
        known.Count(x=>string.Equals(x.AgentDeviceId,d.AgentDeviceId,StringComparison.OrdinalIgnoreCase))==1;

    public static ClassroomTarget? Capture(Device d,IEnumerable<Device> known) =>
        Eligible(d,known)?new ClassroomTarget(d):null;

    public bool IsCurrent(IEnumerable<Device> known) => Eligible(Row,known) && MatchesRow();

    internal bool MatchesRow() =>
        revision==Row.ClassroomRevision && Connected(Row) && !Row.HasIdentityNotice &&
        string.Equals(Id,Row.AgentDeviceId,StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Host,Row.AgentHost,StringComparison.OrdinalIgnoreCase) &&
        Port==(Row.AgentStatusPort>0?Row.AgentStatusPort:18080);
}

// Render only the already captured scope. Zoom never adds or removes command targets.
public static class ClassroomScopeText
{
    public static string Describe(bool valid,bool all,int count,bool zoomed,bool includesZoom)
    {
        if(!valid)return "앱 대상 다시 선택";
        string scope=all?$"앱 대상 전체 {count}대":$"앱 대상 선택 {count}대";
        if(!zoomed)return scope;
        if(!includesZoom)return scope+" · 확대 기기 제외";
        return scope+(all?" · 화면만 확대":" · 확대 기기 포함");
    }

    public static string RowLabel(Device row)
    {
        // The visible registration number disambiguates equal names. It is never a delivery key.
        string label=string.IsNullOrWhiteSpace(row.WallLabel)?"이름 미설정":row.WallLabel;
        return $"#{row.DisplayNumber:D2} {label.Replace('\r',' ').Replace('\n',' ')}";
    }
}

public partial class MainWindow
{
    private readonly Dictionary<Device,ClassroomTarget> _classTargets = new(ReferenceEqualityComparer.Instance);
    private bool _targetInvalid;
    private ClassroomTarget[] _displayedScope=Array.Empty<ClassroomTarget>();
    private bool _wallPending;

    private void WatchClassroom(Device d,bool add)
    {
        if(add)d.PropertyChanged+=ClassroomChanged;
        else
        {
            d.PropertyChanged-=ClassroomChanged;
            d.InvalidateClassroomRegistration();
            if(_classTargets.Remove(d))_targetInvalid=true;
            d.WallFocus=false;
            d.ClassSelected=false;
        }
        QueueWall();
    }

    private void ClassroomChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is nameof(Device.IsConnected) or nameof(Device.HasDiagnostic) or
            nameof(Device.ShowDarkWarning) or nameof(Device.HasBatteryWarning) or
            nameof(Device.HasIdentityNotice) or nameof(Device.HasIdentityConflict) or nameof(Device.AgentDeviceId) or
            nameof(Device.Rtsp) or nameof(Device.BatteryText) or nameof(Device.DiagnosticIsRecovering) or
            nameof(Device.AgentHost) or nameof(Device.AgentStatusPort) or nameof(Device.Name) or nameof(Device.Status) or nameof(Device.StreamState))
            QueueWall();
    }

    private void QueueWall()
    {
        if(!Dispatcher.CheckAccess())
        {
            if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke((Action)QueueWall);
            return;
        }
        if(_wallPending || _isShuttingDown)return;
        _wallPending=true;
        Dispatcher.BeginInvoke(DispatcherPriority.DataBind,new Action(()=>{
            _wallPending=false;
            if(!_isShuttingDown)UpdateWall();
        }));
    }

    private bool SelectionValid()
    {
        if(_classTargets.Values.Any(t=>!t.IsCurrent(Devices)))_targetInvalid=true;
        return !_targetInvalid;
    }

    private bool ScopeBlocked => _isShuttingDown || _isScanning || SearchOverlay.Visibility==Visibility.Visible;

    // Devices is UI-owned. A queued worker must check the original snapshot on the
    // dispatcher after waiting for a gate, then send only its frozen endpoint.
    private System.Threading.Tasks.Task<bool> CurrentTargetAsync(
        ClassroomTarget target,System.Threading.CancellationToken token)
    {
        bool Check()=>!ScopeBlocked && target.IsCurrent(Devices);
        token.ThrowIfCancellationRequested();
        if(Dispatcher.HasShutdownStarted)return System.Threading.Tasks.Task.FromResult(false);
        if(Dispatcher.CheckAccess())return System.Threading.Tasks.Task.FromResult(Check());
        return Dispatcher.InvokeAsync(new Func<bool>(Check),DispatcherPriority.Normal,token).Task;
    }

    private static AgentCommandReply TargetChangedReply()=>new AgentCommandReply
    {
        Ok=false, Accepted=false, Completed=false, Retryable=false, Error="device_identity_mismatch",
        Message="대상 기기나 연결 정보가 바뀌어 명령을 보내지 않았습니다."
    };

    private void UpdateWall()
    {
        foreach(var device in Devices)device.ReadClassroomState();
        var issues=Devices.Where(d=>d.Wall.Attention)
            .OrderBy(d=>PerfMath.Sort(d.WallLabel),StringComparer.Ordinal)
            .ThenBy(d=>d.AgentDeviceId,StringComparer.Ordinal).ToArray();
        int attention=issues.Length;
        if(!IssueList.Items.Cast<Device>().SequenceEqual(issues,ReferenceEqualityComparer.Instance))
            IssueList.ItemsSource=issues;
        NoIssues.Visibility=attention==0?Visibility.Visible:Visibility.Collapsed;
        SupportButton.Content=attention==0?"기기 도움":$"도움 {attention}대";
        var zoomed=Devices.FirstOrDefault(d=>d.WallFocus);
        ClearFocus.Visibility=zoomed!=null?Visibility.Visible:Visibility.Collapsed;
        WallSummary.Text=$"등록 {Devices.Count}  ·  연결 {Devices.Count(d=>d.Wall.Connected)}  ·  영상 {Devices.Count(d=>d.Wall.Video)}";
        NoDevices.Visibility=Devices.Count==0?Visibility.Visible:Visibility.Collapsed;
        bool valid=SelectionValid();
        bool all=_classTargets.Count==0 && valid;
        _displayedScope=!valid?Array.Empty<ClassroomTarget>():all
            ?Devices.Select(d=>ClassroomTarget.Capture(d,Devices)).OfType<ClassroomTarget>().ToArray()
            :_classTargets.Values.ToArray();
        int count=_displayedScope.Length;
        ClassroomStop.IsEnabled=valid && !ScopeBlocked && count is >0 and <=16;
        bool includesZoom=zoomed!=null && _displayedScope.Any(t=>ReferenceEquals(t.Row,zoomed));
        ScopeText.Text=ClassroomScopeText.Describe(valid,all,count,zoomed!=null,includesZoom);
        ScopeText.ToolTip=!valid?"대상이 바뀌었습니다. 미러링에서 원하는 기기를 다시 체크하세요.":
            all?"확대는 화면 크기만 바꿉니다. 한 대에만 보내려면 해당 기기를 체크하세요.":
            string.Join("\n",_classTargets.Keys.Select(ClassroomScopeText.RowLabel));
        ResetScope.Visibility=all?Visibility.Collapsed:Visibility.Visible;
        RetryScope.Visibility=!valid && _classTargets.Count>0?Visibility.Visible:Visibility.Collapsed;
        ClassroomStop.Content=valid?$"앱 종료 · {count}대":"앱 종료";
    }

    private void ClearChosenRows()
    {
        foreach(var d in _classTargets.Keys)d.ClassSelected=false;
        _classTargets.Clear();
    }

    private void PickDevice(object sender,RoutedEventArgs args)
    {
        if(sender is not System.Windows.Controls.CheckBox {DataContext:Device d} box)return;
        bool valid=SelectionValid();
        var target=ClassroomTarget.Capture(d,Devices);
        if(ScopeBlocked || target==null)
        {
            box.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,d.ClassSelected);
            UpdateWall();
            ShowMsg("연결과 기기 ID를 먼저 확인하세요. 기기의 도움말을 눌러 확인 방법을 볼 수 있습니다.");
            return;
        }
        // After a stale selection, start again from the explicitly checked row only.
        if(!valid)
        {
            ClearChosenRows();
            _targetInvalid=false;
            if(box.IsChecked!=true)
            {
                _targetInvalid=true;
                UpdateWall();
                return;
            }
        }
        if(box.IsChecked!=true)
        {
            _classTargets.Remove(d);
            if(_classTargets.Count==0)_targetInvalid=true;
        }
        else _classTargets[d]=target;
        d.ClassSelected=_classTargets.ContainsKey(d);
        UpdateWall();
    }

    private void ResetTargets(object sender,RoutedEventArgs args)
    {
        if(ScopeBlocked)return;
        // Clearing stale checks must never opt a teacher into an all-device command.
        ClearChosenRows();
        _targetInvalid=true;
        if(SearchOverlay.Visibility!=Visibility.Visible)BtnMetaDevice_Click(sender,args);
        UpdateWall();
    }

    private void ChooseAllDevices(object sender,RoutedEventArgs args)
    {
        if(ScopeBlocked)return;
        ClearChosenRows();
        _targetInvalid=false;
        UpdateWall();
    }

    private ClassroomTarget[]? ClassroomTargets()
    {
        if(ScopeBlocked)return null;
        if(!SelectionValid())
        {
            UpdateWall();
            ShowMsg("기기를 다시 선택하세요. 미러링에서 대상 기기를 체크하거나 ‘전체로 변경’을 누르세요.");
            return null;
        }
        // No newly discovered device may enter a command before the toolbar reflects it.
        var shown=_displayedScope;
        int expected=_classTargets.Count>0?_classTargets.Count:Devices.Count(d=>ClassroomTarget.Eligible(d,Devices));
        if(shown.Length!=expected || shown.Any(t=>!t.IsCurrent(Devices) ||
           (_classTargets.Count!=0 && !_classTargets.ContainsKey(t.Row))))
        {
            UpdateWall();
            ShowMsg("기기 목록이 바뀌었습니다. 대상을 확인하고 다시 시도하세요.");
            return null;
        }
        if(shown.Length is 0 or >16)
        {
            ShowMsg(shown.Length==0?"연결과 기기 ID가 확인된 기기가 없습니다. 기기 도움에서 상태를 확인하세요.":
                "최대 16대까지 선택할 수 있습니다. 미러링에서 대상 기기를 체크하세요.");
            return null;
        }
        return shown;
    }

    private bool ConfirmStop(ClassroomTarget[] scope)
    {
        if(IntegrationTestRuntime.IsEnabled)return true;
        var names=scope.Select(t=>t.Row.Name).ToArray();
        var ids=scope.Select(t=>ClassroomScopeText.RowLabel(t.Row)).ToArray();
        if(ids.Length==0){ShowMsg("종료할 수 있는 수업 앱이 없습니다.");return false;}
        if(System.Windows.MessageBox.Show(this,$"{ids.Length}대에서 수업 앱을 종료할까요?\n"+string.Join(", ",ids)+
            "\n헤드셋 전원은 켜져 있습니다.",
            "수업 앱 종료",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
        if(!ScopeBlocked && SelectionValid() && scope.All(t=>t.IsCurrent(Devices)) &&
            names.SequenceEqual(scope.Select(t=>t.Row.Name)) &&
            ids.SequenceEqual(scope.Select(t=>ClassroomScopeText.RowLabel(t.Row))))return true;
        ShowMsg("기기 정보가 바뀌어 앱 종료를 취소했습니다.");
        return false;
    }

    private Device? CardDevice(object sender)
    {
        if(ScopeBlocked)return null;
        var candidate=sender switch
        {
            CardButton b=>b.CommandParameter as Device,
            CardMenuItem m=>m.CommandParameter as Device,
            _=>null
        };
        return candidate!=null && Devices.Any(d=>ReferenceEquals(d,candidate))?candidate:null;
    }

    private void OpenCardMenu(object sender,RoutedEventArgs args)
    {
        if(ScopeBlocked)return;
        if(sender is not CardButton button || button.ContextMenu is not { } menu)return;
        menu.PlacementTarget=button;
        menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen=true;
    }

    private void FocusCard(object sender,RoutedEventArgs args)
    {
        if(CardDevice(sender) is not Device target)return;
        bool enable=!target.WallFocus;
        foreach(var d in Devices)d.WallFocus=enable && ReferenceEquals(d,target);
        UpdateWall();
    }

    private void ClearSpotlight(object sender,RoutedEventArgs args)
    {
        foreach(var d in Devices)d.WallFocus=false;
        UpdateWall();
    }

    private void OpenReceiveOptions(object sender,RoutedEventArgs args)
    {
        if(SupportPane!=null)SupportPane.Visibility=Visibility.Collapsed;
    }

    private void ShowCardHelp(object sender,RoutedEventArgs args)
    {
        if(CardDevice(sender) is not Device device || SearchOverlay.Visibility==Visibility.Visible)return;
        ProfileToggle.IsChecked=false;
        SupportPane.Visibility=Visibility.Visible;
        UpdateWall();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(!_isShuttingDown && SupportPane.IsVisible &&
                IssueList.ItemContainerGenerator.ContainerFromItem(device) is FrameworkElement row)
                row.BringIntoView();
        }));
    }

    private void ToggleSupport(object sender,RoutedEventArgs args)
    {
        if(ScopeBlocked)return;
        bool opening=SupportPane.Visibility!=Visibility.Visible;
        if(opening)ProfileToggle.IsChecked=false;
        SupportPane.Visibility=opening?Visibility.Visible:Visibility.Collapsed;
        if(opening)BtnMetaDevice_Click(sender,args);
        UpdateWall();
    }

    private void ToggleCinema(object sender,RoutedEventArgs args)
    {
        bool compact=ClassToolbar.Visibility==Visibility.Visible;
        ClassToolbar.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        if(compact)
        {
            ProfileToggle.IsChecked=false;
            SupportPane.Visibility=Visibility.Collapsed;
        }
        CinemaButton.Content=compact?"도구 표시":"영상 확대";
    }
}
