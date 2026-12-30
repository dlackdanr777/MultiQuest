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
    internal const int CommandLimit = Hf31T.MaxDevices;
    internal static bool CanDispatch(int count) => Hf31T.ValidCount(count);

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
            d.ClassSelected=false;
        }
        QueueWall();
    }

    private void ClassroomChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is nameof(Device.LastAgentStatus) or nameof(Device.IsConnected) or nameof(Device.HasDiagnostic) or
            nameof(Device.ShowDarkWarning) or nameof(Device.HasBatteryWarning) or
            nameof(Device.HasIdentityNotice) or nameof(Device.HasIdentityConflict) or nameof(Device.AgentDeviceId) or
            nameof(Device.WallLabel) or nameof(Device.DisplayNumber) or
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

    private bool _fleetStopBusy;
    internal bool ClassroomCommandsBlocked => ScopeBlocked || _isFleetLaunchRunning || _fleetStopBusy ||
        _reviewOpen || IntegrationTestRuntime.ReceiveIsolation;
    private bool ScopeBlocked => _isShuttingDown || _isScanning || SearchOverlay.Visibility==Visibility.Visible;

    // Devices is UI-owned. A queued worker must check the original snapshot on the
    // dispatcher after waiting for a gate, then send only its frozen endpoint.
    private System.Threading.Tasks.Task<bool> CurrentTargetAsync(
        ClassroomTarget target,System.Threading.CancellationToken token)
    {
        bool Check()=>!ScopeBlocked && AllowsDetail(target.Row) && target.IsCurrent(Devices);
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
        UpdateClassSessionButton31M();
        var issues=Devices.Where(d=>d.Wall.Attention)
            .OrderBy(d=>PerfMath.Sort(d.WallLabel),StringComparer.Ordinal)
            .ThenBy(d=>d.AgentDeviceId,StringComparer.Ordinal).ToArray();
        int attention=issues.Length;
        if(!IssueList.Items.Cast<Device>().SequenceEqual(issues,ReferenceEqualityComparer.Instance))
            IssueList.ItemsSource=issues;
        NoIssues.Visibility=attention==0?Visibility.Visible:Visibility.Collapsed;
        SupportButton.Content=attention==0
            ?ButtonLabels31X.Help
            :ButtonLabels31X.Format("HelpCount",attention);
        UpdateViewport();
        int eligible=Devices.Count(d=>ClassroomTarget.Eligible(d,Devices));
        int excluded=Devices.Count-eligible;
        WallSummary.Text=$"등록 {Devices.Count}   연결 {Devices.Count(d=>d.Wall.Connected)}   표시 확인 {Devices.Count(d=>d.Wall.Video)}   명령 가능 {eligible}   제외 {excluded}";
        NoDevices.Visibility=Devices.Count==0 && !_catalogVisible?Visibility.Visible:Visibility.Collapsed;
        bool valid=SelectionValid();
        bool all=_classTargets.Count==0 && valid;
        _displayedScope=!valid?Array.Empty<ClassroomTarget>():all
            ?Devices.Select(d=>ClassroomTarget.Capture(d,Devices)).OfType<ClassroomTarget>().ToArray()
            :_classTargets.Values.ToArray();
        int count=_displayedScope.Length;
        ClassroomStop.IsEnabled=valid && !ClassroomCommandsBlocked && ClassroomScopeText.CanDispatch(count);
        ClassroomStop.Content=all?ButtonLabels31X.StopAll:ButtonLabels31X.StopSelected;
        ClassroomLaunch.Content=all?ButtonLabels31X.LaunchAll:ButtonLabels31X.LaunchSelected;
        SyncBoard31U(all,count);
        ScopeText.Text=ClassroomScopeText.Describe(valid,all,count,false,false);
        ScopeText.ToolTip=!valid?"대상이 바뀌었습니다. 미러링에서 원하는 기기를 다시 체크하세요.":
            all?"한 대만 조작하려면 그 기기의 전체보기를 여세요.":
            string.Join("\n",_classTargets.Keys.Select(ClassroomScopeText.RowLabel));
        ResetScope.Visibility=all?Visibility.Collapsed:Visibility.Visible;
        RetryScope.Visibility=!valid && _classTargets.Count>0?Visibility.Visible:Visibility.Collapsed;
        ScopeDetail.Text=!valid?"다시 선택하거나 전체로 변경하세요":
            count>ClassroomScopeText.CommandLimit?$"한 번에 최대 {ClassroomScopeText.CommandLimit}대입니다. 기기를 체크하세요":
            all?(excluded>0?$"{excluded}대 제외 · 이유 보기":"선택을 모두 풀면 전체에 적용"):
            string.Join("  ",_displayedScope.Take(3).Select(t=>t.Row.TileName436))+
            (count>3?$" 외 {count-3}대":"")+(excluded>0?$"   ·   제외 {excluded}대":"");
        ScopeDetail.Visibility=!valid || excluded>0 || count>ClassroomScopeText.CommandLimit
            ?Visibility.Visible:Visibility.Collapsed;
        ScopeRoster.ToolTip=ScopeText.ToolTip+"\n"+ClassSessionStatus31M.Text+" · 우클릭으로 화면 유지 설정";
        QueueClipCheck();
    }

    private static string CommandCaption(string action,bool valid,bool all,int count) =>
        !valid ? $"선택 {action} · 0대" : $"{(all?"일괄":"선택")} {action} · {count}대";

    private readonly HashSet<ClassroomPicker> _livePicks=new();
    private void PickLoaded(object sender,RoutedEventArgs e)
    {
        if (sender is ClassroomPicker box) _livePicks.Add(box);
    }
    private void PickUnloaded(object sender,RoutedEventArgs e)
    {
        if (sender is ClassroomPicker box) _livePicks.Remove(box);
    }

    private bool SelectionAgrees()
    {
        // Compare object identity as well as the count. An excluded or recycled row
        // must never turn a visibly limited selection into an all-device action.
        if(!SelectionValid() || Devices.Any(d=>d.ClassSelected != _classTargets.ContainsKey(d)))return false;
        var seen=new HashSet<Device>(ReferenceEqualityComparer.Instance);
        foreach(var box in _livePicks)
        {
            if(!box.IsLoaded)continue;
            if(box.DataContext is not Device d || !seen.Add(d) ||
               box.IsChecked!=d.ClassSelected || !Devices.Any(x=>ReferenceEquals(x,d)))return false;
        }
        return (!Tiles.IsVisible && !_catalogVisible) || seen.Count==Devices.Count;
    }

    private void RejectSelection()
    {
        _targetInvalid=true;
        UpdateWall();
        ShowMsg("기기 선택이나 연결 정보가 달라 명령을 보내지 않았습니다. 목록에서 대상을 다시 확인하세요.");
    }

    private void ClearChosenRows()
    {
        foreach(var d in _classTargets.Keys)d.ClassSelected=false;
        _classTargets.Clear();
    }

    private void PickDevice(object sender,RoutedEventArgs args)
    {
        if(sender is not ClassroomPicker { DataContext: Device d } box ||
           !box.IsLoaded || ClassroomCommandsBlocked)return;
        if(!Devices.Any(row=>ReferenceEquals(row,d)) || box.IsChecked!=d.ClassSelected)
        {
            RejectSelection();
            return;
        }

        bool check=!d.ClassSelected;
        if(!SelectionValid())
        {
            ClearChosenRows();
            _targetInvalid=true;
            if(!check){UpdateWall();return;}
        }
        if(check)
        {
            var target=ClassroomTarget.Capture(d,Devices);
            if(target==null)
            {
                if(_classTargets.Count==0)_targetInvalid=true;
                UpdateWall();
                ShowMsg("연결과 기기 ID를 먼저 확인하세요. 기기 도움에서 이유를 볼 수 있습니다.");
                return;
            }
            _targetInvalid=false;
            _classTargets[d]=target;
        }
        else
        {
            // Only a valid teacher click may widen the scope. Loss/recycling remains blocked.
            if(!_classTargets.Remove(d)){RejectSelection();return;}
            _targetInvalid=false;
        }
        d.ClassSelected=check;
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
        if(ScopeBlocked || _fleetStopBusy || _isFleetLaunchRunning || _reviewOpen || IntegrationTestRuntime.ReceiveIsolation)return null;
        if(ViewerBusy31V)
        {
            ShowMsg("개별 기기 명령이 처리 중입니다. 잠시 뒤 다시 시도하세요.");
            return null;
        }
        if(!SelectionAgrees())
        {
            RejectSelection();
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
        if(!ClassroomScopeText.CanDispatch(shown.Length))
        {
            ShowMsg(shown.Length==0?"연결과 기기 ID가 확인된 기기가 없습니다. 기기 도움에서 상태를 확인하세요.":
                $"최대 {ClassroomScopeText.CommandLimit}대까지 선택할 수 있습니다. 미러링에서 대상 기기를 체크하세요.");
            return null;
        }
        return shown;
    }

    private bool ConfirmStop(ClassroomTarget[] scope)
    {
        if(IntegrationTestRuntime.IsEnabled)return true;
        if(_reviewOpen)return false;
        bool all=_classTargets.Count==0;
        var names=scope.Select(t=>t.Row.Name).ToArray();
        var ids=scope.Select(t=>ClassroomScopeText.RowLabel(t.Row)).ToArray();
        if(ids.Length==0){ShowMsg("종료할 수 있는 수업 앱이 없습니다.");return false;}
        var ask=new ClassroomDialog(this,all?"일괄 종료":"선택 종료",ids,ExcludedRows(),stop:true);
        if(!OpenReview(ask))return false;
        if(ScopeUnchanged(scope,all) &&
            names.SequenceEqual(scope.Select(t=>t.Row.Name)) &&
            ids.SequenceEqual(scope.Select(t=>ClassroomScopeText.RowLabel(t.Row))))return true;
        ShowMsg("기기 정보가 바뀌어 앱 종료를 취소했습니다.");
        return false;
    }

    internal bool AllowsDetail(Device row) => !ScopeBlocked &&
        Devices.Any(current=>ReferenceEquals(current,row));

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

    private void ToggleContent436(object sender, RoutedEventArgs args)
    {
        bool open=ContentRoutes436.Visibility!=Visibility.Visible;
        if(!open && PanelMetaDevice.Visibility!=Visibility.Visible)
        {
            BtnMetaDevice_Click(BtnMetaDevice,new RoutedEventArgs());
            if(PanelMetaDevice.Visibility!=Visibility.Visible) return;
        }
        ContentRoutes436.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        ContentSwitch436.Content=open?ButtonLabels31X.Get("CatalogReturn"):ButtonLabels31X.Catalog;
        System.Windows.Automation.AutomationProperties.SetName(
            ContentSwitch436,
            (string)ContentSwitch436.Content);
    }

    private void ShowCardHelp(object sender,RoutedEventArgs args)
    {
        if(CardDevice(sender) is not Device device || SearchOverlay.Visibility==Visibility.Visible)return;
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
        SupportPane.Visibility=opening?Visibility.Visible:Visibility.Collapsed;
        if(opening)BtnMetaDevice_Click(sender,args);
        UpdateWall();
    }

    private void ToggleCinema(object sender,RoutedEventArgs args)
    {
        bool compact=SecondaryTools.Visibility==Visibility.Visible;
        SecondaryTools.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
        if(_ready31V)
        {
            if(compact)ShowAdventure(false);
            BoardPane31U.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            Grip31V.Visibility=compact || _desk.Active.Fold?Visibility.Collapsed:Visibility.Visible;
        }
        if(compact)
        {
            SupportPane.Visibility=Visibility.Collapsed;
        }
        CinemaButton.Content=compact?ButtonLabels31X.ShowWindow:ButtonLabels31X.Simple;
        System.Windows.Automation.AutomationProperties.SetName(
            CinemaButton,
            (string)CinemaButton.Content);
    }
}
