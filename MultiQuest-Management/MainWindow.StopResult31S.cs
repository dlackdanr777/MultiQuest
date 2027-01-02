using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;
using System.Windows.Shell;

namespace MultiQuest_Management;

public partial class MainWindow
{
    private void ShowStopResult31S(int accepted,int uncertain,int failed,string details)
    {
        static M.Brush Ink(string hex)=>(M.Brush)new M.BrushConverter().ConvertFromString(hex)!;
        static C.TextBlock Label(string text,string color,double size)=>new()
        {
            Text=text,Foreground=Ink(color),FontSize=size,TextWrapping=W.TextWrapping.Wrap
        };
        var win=new W.Window {
            Owner=this,Title="앱 종료 요청 결과",WindowStartupLocation=W.WindowStartupLocation.CenterOwner,
            Width=System.Math.Min(496,W.SystemParameters.WorkArea.Width-24),
            MaxHeight=W.SystemParameters.WorkArea.Height-32,SizeToContent=W.SizeToContent.Height,
            WindowStyle=W.WindowStyle.None,ResizeMode=W.ResizeMode.NoResize,ShowInTaskbar=false,
            Background=Ink("#15192F"),UseLayoutRounding=true
        };
        W.Automation.AutomationProperties.SetAutomationId(win,"StopResult37");
        WindowChrome.SetWindowChrome(win,new WindowChrome {
            CaptionHeight=40,GlassFrameThickness=new W.Thickness(0),ResizeBorderThickness=new W.Thickness(0),
            UseAeroCaptionButtons=false,CornerRadius=new W.CornerRadius(0)
        });
        var root=new C.DockPanel();
        var close=new C.Button { Style=(W.Style)FindResource("Close31H"),ToolTip="닫기" };
        W.Automation.AutomationProperties.SetName(close,"닫기");
        W.Automation.AutomationProperties.SetAutomationId(close,"StopClose37");
        close.Click+=(_,_)=>{if(win.IsVisible)win.Close();};
        var bar=new C.ContentControl { Style=(W.Style)FindResource("CompactBar31H"),Tag=win.Title,Content=close };
        C.DockPanel.SetDock(bar,C.Dock.Top);
        root.Children.Add(bar);
        var ok=new C.Button {Style=BtnSearchDevice.Style,Content="확인",Background=Ink("#584BD4"),
            IsDefault=true,IsCancel=true,MinWidth=92,HorizontalAlignment=W.HorizontalAlignment.Right,
            Margin=new W.Thickness(20,10,20,18)};
        W.Automation.AutomationProperties.SetAutomationId(ok,"StopOk37");
        ok.Click+=(_,_)=>{if(win.IsVisible)win.Close();};
        C.DockPanel.SetDock(ok,C.Dock.Bottom);
        root.Children.Add(ok);
        var body=new C.StackPanel { Margin=new W.Thickness(20,18,20,8) };
        var title=Label(uncertain+failed>0?"확인이 필요한 기기가 있어요":accepted>0?"앱 종료 요청을 보냈어요":"요청을 보낸 기기가 없어요","#F2F4FF",20);
        title.FontWeight=W.FontWeights.Bold;
        body.Children.Add(title);
        var counts=new C.Primitives.UniformGrid {Rows=1,Columns=3,Margin=new W.Thickness(-4,16,-4,14)};
        void Add(string label,int value,string color)
        {
            var panel=new C.StackPanel();
            panel.Children.Add(Label(label,"#C4CAE1",13));
            var number=Label($"{value}대",color,22);
            number.FontWeight=W.FontWeights.SemiBold;
            panel.Children.Add(number);
            counts.Children.Add(new C.Border{Child=panel,Background=Ink("#222844"),
                Padding=new W.Thickness(12),Margin=new W.Thickness(4,0,4,0),CornerRadius=new W.CornerRadius(8)});
        }
        Add("요청 접수",accepted,"#73E5C8");
        Add("확인 필요",uncertain,"#FCD178");
        Add("요청 실패",failed,"#FF9EAC");
        body.Children.Add(counts);
        body.Children.Add(Label("각 기기에서 앱이 닫혔는지 확인해 주세요.\n가상 배경이 보이면 헤드셋에서 실제 주변이 보이는지 확인해 주세요.","#CBD2ED",14));
        if(!string.IsNullOrWhiteSpace(details)){
            var rows=Label(details,"#FCD178",14);
            rows.Margin=new W.Thickness(0,12,0,0);
            body.Children.Add(rows);
        }
        root.Children.Add(new C.ScrollViewer {Content=body,VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto});
        win.Content=new C.Border{Child=root,BorderBrush=Ink("#39405E"),BorderThickness=new W.Thickness(1)};
        win.ShowDialog();
    }
}
