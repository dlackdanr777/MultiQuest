using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private ClassroomDialog? _classroomReview;
    private bool _reviewOpen => _classroomReview != null;
    private ClassroomChoice? _recentRequest;
    internal Rect DialogWorkArea => CurrentMonitorWorkArea();

    private bool OpenReview(ClassroomDialog dialog)
    {
        if(ClassroomCommandsBlocked) return false;
        var previous=Keyboard.FocusedElement;
        _classroomReview=dialog;
        try { return dialog.ShowDialog()==true; }
        finally
        {
            _classroomReview=null;
            if(!_isShuttingDown)UpdateWall();
            if(!_isShuttingDown && previous is FrameworkElement {IsVisible:true,IsEnabled:true} element)
                element.Focus();
        }
    }

    private bool ScopeUnchanged(ClassroomTarget[] snapshot,bool all)
    {
        // All means precisely the rows reviewed, not the set found after closing the dialog.
        if(ClassroomCommandsBlocked || ViewerBusy31V || !SelectionAgrees() || all!=(_classTargets.Count==0))return false;
        int expected=all?Devices.Count(d=>ClassroomTarget.Eligible(d,Devices)):_classTargets.Count;
        return snapshot.Length==expected && ClassroomScopeText.CanDispatch(snapshot.Length) &&
            snapshot.Select(t=>t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()==snapshot.Length &&
            snapshot.All(t=>t.IsCurrent(Devices) && (all || _classTargets.ContainsKey(t.Row)));
    }

    private string[] ExcludedRows() =>
        Devices.Where(d=>!ClassroomTarget.Eligible(d,Devices)).Select(d=>
            ClassroomScopeText.RowLabel(d)+" ("+
            (!ClassroomTarget.Connected(d)?"연결 확인":
            d.HasIdentityConflict?"ID 충돌":!AgentIdentity.IsValidDeviceId(d.AgentDeviceId)?"ID 확인 중":
            Devices.Count(row=>string.Equals(row.AgentDeviceId,d.AgentDeviceId,StringComparison.OrdinalIgnoreCase))>1
                ?"중복 ID":"등록 정보 확인")+")").ToArray();

    private void ShowClassroomRoster(object sender,RoutedEventArgs e)
    {
        if(ClassroomCommandsBlocked)return;
        UpdateWall();
        var names=_displayedScope.Select(t=>ClassroomScopeText.RowLabel(t.Row)).ToArray();
        OpenReview(new ClassroomDialog(this,!SelectionValid()?"다시 선택":_classTargets.Count==0?"명령 가능 전체":"선택 기기",
            names,ExcludedRows(),listOnly:true));
    }

    private async void LaunchClassroom(object sender,RoutedEventArgs e)
    {
        if(_marked31U?.Tag is ClassroomChoice choice && _marked31U.IsVisible)
            await PickBoard31U(_marked31U,choice);
    }

    private bool LessonAllowed(ClassroomChoice choice) => choice.Group switch
    {
        LessonGroup.Coding => BtnXrCoding.Visibility==Visibility.Visible,
        LessonGroup.English => BtnXrEnglish.Visibility==Visibility.Visible,
        LessonGroup.Activity => BtnMindStep.Visibility==Visibility.Visible && UpdateService.IsActivityEnabled(),
        _ => true
    };

    private async Task ReviewLaunchAsync(ClassroomTarget[] scope,ClassroomChoice? seed)
    {
        if(ClassroomCommandsBlocked || IntegrationTestRuntime.ReceiveIsolation)return;
        bool all=_classTargets.Count==0;
        if(!ScopeUnchanged(scope,all)){RejectSelection();return;}
        var labels=scope.Select(t=>ClassroomScopeText.RowLabel(t.Row)).ToArray();
        var names=scope.Select(t=>t.Row.Name).ToArray();
        try
        {
            var dlg=new ClassroomDialog(this,all?"일괄 실행":"선택 실행",labels,ExcludedRows(),
                coding:BtnXrCoding.Visibility==Visibility.Visible,english:BtnXrEnglish.Visibility==Visibility.Visible,
                activity:BtnMindStep.Visibility==Visibility.Visible,initial:seed);
            if(!OpenReview(dlg) || dlg.Chosen is not { Complete:true } choice)return;
            if(!LessonAllowed(choice) || IntegrationTestRuntime.ReceiveIsolation ||
               !ScopeUnchanged(scope,all) || !labels.SequenceEqual(scope.Select(t=>ClassroomScopeText.RowLabel(t.Row))) ||
               !names.SequenceEqual(scope.Select(t=>t.Row.Name)))
            {
                RejectSelection();
                return;
            }
            // A recent choice is only a suggestion, never a saved target or an auto-run.
            _recentRequest=choice;
            await SendBoard31U(scope,choice);
        }
        catch(OperationCanceledException) when (_isShuttingDown) { }
        catch(Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if(!_isShuttingDown)ShowMsg("프로그램 목록을 다시 열어 주세요.");
        }
    }

    private async Task SendBoard31U(ClassroomTarget[] scope,ClassroomChoice choice)
    {
        try
        {
            IntegrationTestRuntime.RecordDeskDispatch("dispatch",choice,scope.Select(t=>t.Id).ToArray());
            ClearBoard31U();
            BtnMetaDevice_Click(BtnMetaDevice,new RoutedEventArgs());
            switch(choice.Group)
            {
                case LessonGroup.XR: await RunXrExperienceAsync(choice.Index,scope); break;
                case LessonGroup.Coding: await StartCodingAppAsync(choice.Index,choice.Unit!.Value,scope); break;
                case LessonGroup.English: await StartEnglishLessonAsync(choice.Index,scope); break;
                case LessonGroup.Farm: await StartGardenAppAsync(choice.Index,scope); break;
                case LessonGroup.Brain: await StartBrainAppAsync(choice.Index,scope); break;
                case LessonGroup.Activity: await DispatchActivitySceneToFleetAsync(choice.Index,choice.Unit,scope); break;
            }
        }
        catch(OperationCanceledException) when (_isShuttingDown) { }
        catch(Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Classroom] {ex}");
            if(!_isShuttingDown)ShowMsg("앱 실행 결과를 확인할 수 없습니다. 기기 화면을 확인한 뒤 다시 시도하세요.");
        }
    }

    private void WallEscape(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Escape || ScopeBlocked || _reviewOpen || !PanelMetaDevice.IsVisible)return;
        if(_catalogVisible){ShowAdventure(false);e.Handled=true;return;}
        if(_board31U.Selected)ClearBoard31U();
        else if(ContentRoutes436.IsVisible) ToggleContent436(sender,e);
        else if(SupportPane.IsVisible) SupportPane.Visibility=Visibility.Collapsed;
        else return;
        e.Handled=true;
    }

    private void UpdateViewport()
    {
        if(TileViewport==null || Tiles==null || TileViewport.ActualHeight<=0 || Tiles.Items.Count==0)return;
        int count=Tiles.Items.Count;
        double width=Math.Max(1,TileViewport.ActualWidth-30);
        width=Math.Min(width,196.0*_desk.Active.Limit(width));
        double height=ClassroomWall.RequiredHeight(width,Math.Max(1,TileViewport.ActualHeight-8),count);
        if(double.IsNaN(Tiles.Height) || Math.Abs(Tiles.Height-height)>.1)Tiles.Height=height;
    }

    private void TileViewportSizeChanged(object sender,SizeChangedEventArgs e)=>UpdateViewport();
}
