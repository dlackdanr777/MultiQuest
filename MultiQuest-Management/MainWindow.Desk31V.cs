using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using UI=System.Windows.Controls;
using Screen31V=System.Windows.Forms.Screen;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private DeskProfile31V _desk=new();
    private readonly DispatcherTimer _save31V=new(){Interval=TimeSpan.FromMilliseconds(300)};
    private Task<bool> _written31V=Task.FromResult(true);
    private bool _ready31V;
    private ClassroomWall? _wall31V;
    private static string Settings31V=>System.IO.Path.Combine(
        IntegrationTestRuntime.DeskUiEnabled
            ? IntegrationTestRuntime.DataRoot
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        IntegrationTestRuntime.DeskUiEnabled
            ? "UserSettings/desk-v1.json"
            : "MultiQuest/desk-v1.json");

    private void StartDesk31V()
    {
        if(_ready31V)return;
        if(IntegrationTestRuntime.IsEnabled && !IntegrationTestRuntime.DeskUiEnabled)
        {
            BoardPane31U.Visibility=Grip31V.Visibility=Visibility.Collapsed;
            MaximizeToWorkArea();
            return;
        }
        _desk=DeskProfile31V.Load(Settings31V);
        var saved=Screen31V.AllScreens.FirstOrDefault(s=>s.DeviceName==_desk.Monitor);
        if(saved!=null)
        {
            var transform=PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice;
            if(transform.HasValue)
            {
                var area=saved.WorkingArea;
                var pos=transform.Value.Transform(new System.Windows.Point(area.Left+area.Width/2,area.Top+area.Height/2));
                Left=pos.X-ActualWidth/2;
                Top=pos.Y-ActualHeight/2;
            }
        }
        _normalClientBounds=new Rect(_desk.X,_desk.Y,_desk.W,_desk.H);
        FitToMonitor(CurrentMonitorWorkArea(),_desk.Fill);
        _ready31V=true;
        _save31V.Tick+=SaveTick31V;
        SizeChanged+=ResizeDesk31V;
        LocationChanged+=QueueDesk31V;
        StateChanged+=QueueDesk31V;
        PanelMetaDevice.IsVisibleChanged+=PanelChanged31V;
        ApplyDesk31V();
    }
    private void PanelChanged31V(object sender,DependencyPropertyChangedEventArgs e)
    {
        if(!PanelMetaDevice.IsVisible)ClearBoard31U();
    }
    private void ResizeDesk31V(object sender,SizeChangedEventArgs e)
    {
        if(!_applyingWorkArea && WindowState==WindowState.Normal && _sizedToWorkArea)
        {
            var limit=CurrentMonitorWorkArea();
            if(Math.Abs(limit.Width-e.NewSize.Width)>2 || Math.Abs(limit.Height-e.NewSize.Height)>2)
            {
                _sizedToWorkArea=false;
                MaximizeRestoreButton.Content="□";
            }
        }
        BoardPane31U.Width=_desk.Active.Panel(ActualWidth);
        QueueDesk31V();
    }
    private void QueueDesk31V(object? sender=null,EventArgs? args=null)
    {
        if(!_ready31V || _isShuttingDown)return;
        _save31V.Stop();
        _save31V.Start();
    }
    private void SaveTick31V(object? sender,EventArgs e)
    {
        _save31V.Stop();
        if(!_ready31V)return;
        if(WindowState!=WindowState.Minimized && !_applyingWorkArea)
        {
            var work=CurrentMonitorWorkArea();
            var normal=_sizedToWorkArea?_normalClientBounds:new Rect(Left-work.X,Top-work.Y,ActualWidth,ActualHeight);
            if(normal is Rect r && !r.IsEmpty && double.IsFinite(r.X+r.Y+r.Width+r.Height)){
                _desk.X=r.X;_desk.Y=r.Y;_desk.W=r.Width;_desk.H=r.Height;
            }
            _desk.Fill=_sizedToWorkArea;
            _desk.Monitor=Screen31V.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).DeviceName;
        }
        _written31V=_desk.QueueSave(Settings31V,_written31V);
        _=ReportSave31V(_written31V);
    }
    private async Task ReportSave31V(Task<bool> save)
    {
        if(!await save && !_isShuttingDown && ReferenceEquals(save,_written31V))
            DeskModeButton.Content="설정 저장 실패";
    }
    private Task FinishDesk31V()
    {
        if(!_ready31V)return Task.CompletedTask;
        SaveTick31V(null,EventArgs.Empty);
        _ready31V=false;
        _save31V.Tick-=SaveTick31V;
        SizeChanged-=ResizeDesk31V;
        LocationChanged-=QueueDesk31V;
        StateChanged-=QueueDesk31V;
        PanelMetaDevice.IsVisibleChanged-=PanelChanged31V;
        return _written31V;
    }
    private void AttachWall31V(object sender,RoutedEventArgs e)
    {
        _wall31V=(ClassroomWall)sender;
        SetWall31V();
    }
    private void SetWall31V()
    {
        if(_wall31V!=null){
            _wall31V.ColumnLimit=_desk.Active.Columns;
            _wall31V.InvalidateMeasure();
        }
        UpdateViewport();
    }
    private void ApplyDesk31V()
    {
        if(!_ready31V)return;
        var m=_desk.Active;
        var wide=m.Fold?Visibility.Collapsed:Visibility.Visible;
        DeskModeButton.Content=_desk.Board?"전자칠판 ⇄":"노트북 ⇄";
        BoardPane31U.Width=m.Panel(ActualWidth);
        Grip31V.Visibility=DeskTitle31V.Visibility=BoardGroups31U.Visibility=BoardHint31U.Visibility=wide;
        Fold31V.Content=m.Fold?"열기 ›":"접기 ‹";
        Actions31V.Columns=m.Fold?1:2;
        BoardChoices31U.Columns=_desk.Board&&!m.Fold?2:1;
        ClassroomLaunch.MinHeight=ClassroomStop.MinHeight=_desk.Board?56:42;
        ClassroomLaunch.FontSize=ClassroomStop.FontSize=m.Fold?12:_desk.Board?16:14;
        foreach(var b in new[]{DeskModeButton,ViewPicked31V,Fold31V,Options31V})b.MinHeight=_desk.Board?48:36;
        Resources["PickerHeight31V"]=_desk.Board?42d:30d;
        SetWall31V();
        BuildBoard31U((LessonGroup)m.Group);
        UpdateWall();
    }
    private void ChangeMode31V(object sender,RoutedEventArgs e)
    {
        _desk.Board=!_desk.Board;
        ApplyDesk31V();
    }
    private void TogglePane31V(object sender,RoutedEventArgs e)
    {
        _desk.Active.Fold=!_desk.Active.Fold;
        ApplyDesk31V();
    }
    private void ResizePane31V(object sender,UI.Primitives.DragDeltaEventArgs e)
    {
        var m=_desk.Active;
        m.Width=(int)Math.Round(BoardPane31U.Width+e.HorizontalChange);
        m.Normalize();
        BoardPane31U.Width=m.Panel(ActualWidth);
        QueueDesk31V();
    }
    private void DeskOptions31V(object sender,RoutedEventArgs args)
    {
        var menu=new UI.ContextMenu{PlacementTarget=(UI.Button)sender,Placement=UI.Primitives.PlacementMode.Bottom,
            Background=BoardNormal31U,Foreground=System.Windows.Media.Brushes.White};
        var m=_desk.Active;
        void Add(string title,bool current,Action apply)
        {
            var item=new UI.MenuItem{Header=(current?"✓  ":"     ")+title,FontSize=15,MinHeight=_desk.Board?48:36};
            item.Click+=(_,_)=>{apply();ApplyDesk31V();};
            menu.Items.Add(item);
        }
        foreach(int size in new[]{32,44,56,68,80,92})
            Add($"아이콘 크기 {size}",m.Icon==size,()=>m.Icon=size);
        menu.Items.Add(new UI.Separator());
        foreach(int n in new[]{0,2,3,4,5})
            Add(n==0?"화면 자동 배치":$"한 줄에 최대 {n}대",m.Columns==n,()=>m.Columns=n);
        menu.Items.Add(new UI.Separator());
        Add("현재 모드 초기화",false,()=>{
            if(_desk.Board)_desk.Touch=new DeskProfile31V().Touch;else _desk.Laptop=new();
        });
        menu.IsOpen=true;
    }
}
