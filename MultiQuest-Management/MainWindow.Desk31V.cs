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
        BoardPane31U.Width=RailWidth();
        SizeActions34();
        QueueDesk31V();
    }
    private void SizeActions34()
    {
        if(Actions31V==null || ClassroomLaunch==null || ClassroomStop==null)return;
        var dims=SoftActions34.Measure(ActualWidth,ActualHeight);
        Actions31V.Width=dims.Width;
        ClassroomLaunch.MinHeight=ClassroomStop.MinHeight=dims.Height;
        ClassroomLaunch.FontSize=ClassroomStop.FontSize=dims.Font;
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
        var ok=await save;
        if(_isShuttingDown || !ReferenceEquals(save,_written31V))return;
        Fold31V.ToolTip=ok ? Fold31V.Content : ButtonLabels31X.Get("SaveError");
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
        ApplyButtonLabels31X();
        BoardPane31U.Width=RailWidth();
        Grip31V.Visibility=BoardPane31U.Visibility==Visibility.Visible?wide:Visibility.Collapsed;
        Fold31V.Content=m.Fold?ButtonLabels31X.Expand:ButtonLabels31X.Fold;
        Fold31V.ContentTemplate=(DataTemplate)FindResource(m.Fold?"Icon31XExpand":"Icon31XFold");
        const string suffix="";
        ClassroomLaunch.ContentTemplate=(DataTemplate)FindResource("Icon31XLaunchClassroom"+suffix);
        ClassroomStop.ContentTemplate=(DataTemplate)FindResource("Icon31XAllDeviceStopAppBtn_Click"+suffix);
        Actions31V.Columns=2;
        UI.DockPanel.SetDock(Fold31V,UI.Dock.Bottom);
        Fold31V.HorizontalAlignment=System.Windows.HorizontalAlignment.Stretch;
        Fold31V.Padding=new Thickness(m.Fold?2:10,4,m.Fold?2:10,4);

        SizeActions34();
        foreach(var b in new[]{DeskModeButton,ViewPicked31V,Fold31V,Options31V})b.MinHeight=_desk.Board?48:40;
        if(m.Fold)Fold31V.MinHeight=56;
        Resources["PickerHeight31V"]=_desk.Board?44d:32d;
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
        QueueDesk31V();
    }
    private void CommitPaneWidth31X(object sender,UI.Primitives.DragCompletedEventArgs e)
    {
        if(!_ready31V || _isShuttingDown || _desk.Active.Fold)return;
        SaveTick31V(null,EventArgs.Empty);
    }
    private void ResizePane31V(object sender,UI.Primitives.DragDeltaEventArgs e)
    {
        var m=_desk.Active;
        if(!_ready31V || _isShuttingDown || m.Fold || e.HorizontalChange==0)return;
        m.Width=(int)Math.Round(m.Width+e.HorizontalChange/.54);
        m.Normalize();
        BoardPane31U.Width=RailWidth();
        QueueDesk31V();
    }
    private void DeskOptions31V(object sender,RoutedEventArgs args)
    {
        var menu=new UI.ContextMenu{PlacementTarget=(UI.Button)sender,Placement=UI.Primitives.PlacementMode.Bottom,
            Background=BoardNormal31U,Foreground=System.Windows.Media.Brushes.White};
        var m=_desk.Active;
        void Add(string title,bool current,Action apply)
        {
            var item=new UI.MenuItem{Header=(current?"✓  ":"     ")+title,FontSize=15,MinHeight=_desk.Board?48:40};
            item.Click+=(_,_)=>{apply();ApplyDesk31V();};
            menu.Items.Add(item);
        }
        foreach(int size in new[]{32,44,56,68,80,92})
            Add(ButtonLabels31X.Format("IconSize",size),m.Icon==size,()=>m.Icon=size);
        menu.Items.Add(new UI.Separator());
        foreach(int n in new[]{0,2,3,4,5})
            Add(n==0?ButtonLabels31X.Get("AutoLayout"):ButtonLabels31X.Format("MaxColumns",n),
                m.Columns==n,()=>m.Columns=n);
        menu.Items.Add(new UI.Separator());
        Add(ButtonLabels31X.Get("ResetMode"),false,()=>{
            if(_desk.Board)_desk.Touch=new DeskProfile31V().Touch;else _desk.Laptop=new();
        });
        menu.IsOpen=true;
    }

    private void ApplyButtonLabels31X()
    {
        DeskModeButton.Content=ButtonLabels31X.Laptop;
        if(_desk.Board)DeskModeButton.Content=ButtonLabels31X.Board;
        Options31V.Content=ButtonLabels31X.Display;
        ViewPicked31V.Content=ButtonLabels31X.Zoom;
        CinemaButton.Content=ButtonLabels31X.Simple;
        RegistrationButton.Content=ButtonLabels31X.Registration;
        ContentSwitch436.Content=ButtonLabels31X.Catalog;
        SupportButton.Content=ButtonLabels31X.Help;
        BtnSearchDevice.Content=ButtonLabels31X.Search;
        RetryScope.Content=ButtonLabels31X.Reselect;
        ResetScope.Content=ButtonLabels31X.AllDevices;
        DeskTitle31V.Text=ButtonLabels31X.ProgramTitle;
        BatteryButton31X.Content=ButtonLabels31X.Battery;
        foreach(var pair in new (UI.ContentControl Control,string Text)[]
        {
            (DeskModeButton,(string)DeskModeButton.Content),
            (Options31V,ButtonLabels31X.Display),
            (ViewPicked31V,ButtonLabels31X.Zoom),
            (CinemaButton,ButtonLabels31X.Simple),
            (RegistrationButton,ButtonLabels31X.Registration),
            (ContentSwitch436,ButtonLabels31X.Catalog),
            (SupportButton,ButtonLabels31X.Help),
            (BtnSearchDevice,ButtonLabels31X.Search),
            (RetryScope,ButtonLabels31X.Reselect),
            (ResetScope,ButtonLabels31X.AllDevices),
            (BatteryButton31X,ButtonLabels31X.Battery)
        })
        {
            System.Windows.Automation.AutomationProperties.SetName(pair.Control,pair.Text);
            pair.Control.ToolTip=pair.Text;
        }
    }
}

internal static class SoftActions34
{
    internal static (double Width,double Height,double Font) Measure(double width,double height)
    {
        double fraction=Math.Clamp((width-820)/680,0,1);
        double scale=Math.Min(fraction,Math.Clamp((height-500)/340,0,1));
        return (Math.Round(304+174*fraction),Math.Round(48+16*scale),Math.Round(15+7*scale));
    }
}
