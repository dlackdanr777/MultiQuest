using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media.Imaging;

using UI=System.Windows.Controls;
using Media=System.Windows.Media;
namespace MultiQuest_Management;

public partial class MainWindow
{
    private readonly BoardSelection31U _board31U=new();
    private UI.Button? _marked31U;
    private bool _boardSending31U;
    private static readonly Media.Brush BoardSelected31U=BoardInk31U(100,77,222);
    private static readonly Media.Brush BoardNormal31U=BoardInk31U(31,39,64);
    private static Media.Brush BoardInk31U(byte r,byte g,byte b)
    {
        var brush=new Media.SolidColorBrush(Media.Color.FromRgb(r,g,b));
        brush.Freeze();
        return brush;
    }
    private void ClearBoard31U()
    {
        _board31U.Clear();
        if(_marked31U!=null)
        {
            AdventureBoard.SetArmed(_marked31U,false);
            AutomationProperties.SetHelpText(_marked31U,ButtonLabels31X.Get("ArmHint"));
            _marked31U=null;
        }
        if(ClassroomLaunch!=null)ClassroomLaunch.IsEnabled=false;
        if(BoardHint31U!=null)BoardHint31U.Text=ButtonLabels31X.Get("ArmHint");
    }
    private void SyncBoard31U(bool all,int count)
    {
        if(BoardScope31U==null)return;
        if(_board31U.Selected && (ClassroomCommandsBlocked || !_board31U.Matches(_displayedScope,all)))ClearBoard31U();
        ViewPicked31V.IsEnabled=!ScopeBlocked && !all && count>0 && count<=20;
        BoardScope31U.Text=count==0
            ?ButtonLabels31X.CheckTargets
            :ButtonLabels31X.Format(all?"AllCount":"SelectedCount",count);
        BoardChoices31U.IsEnabled=!ClassroomCommandsBlocked && !_boardSending31U &&
            !IntegrationTestRuntime.ReceiveIsolation && ClassroomScopeText.CanDispatch(count);
        ClassroomLaunch.IsEnabled=BoardChoices31U.IsEnabled && _board31U.Selected;
    }
    private UI.Button BoardButton31U(string text)
    {
        var b=new UI.Button {Style=(Style)FindResource("Desk"),Background=BoardNormal31U,
            MinHeight=_desk.Board?48:38,Margin=new Thickness(3),Padding=new Thickness(5),FontSize=16,
            Content=new UI.TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center}};
        AutomationProperties.SetName(b,text);
        return b;
    }
    private UI.Button SoftTab34(string text,string key)
    {
        var tab=BoardButton31U(text);
        tab.Style=(Style)FindResource("SoftNav34");
        tab.Content=text;
        tab.ToolTip=text;
        tab.MinHeight=_desk.Active.Fold?54:_desk.Board?76:66;
        tab.FontSize=_desk.Active.Fold?12:_desk.Board?16:14;
        tab.ContentTemplate=(DataTemplate)FindResource("Icon31X"+key);
        return tab;
    }
    private void BuildBoard31U(LessonGroup group,ClassroomChoice? detail=null)
    {
        ClearBoard31U();
        if(!LessonAllowed(new ClassroomChoice(group,0))){group=LessonGroup.XR;detail=null;}
        var mode=_desk.Active;
        mode.Group=(int)group;
        QueueDesk31V();
        BoardGroups31U.Children.Clear();
        BoardChoices31U.Children.Clear();
        string[] labels={
            ButtonLabels31X.XR,
            ButtonLabels31X.Coding,
            ButtonLabels31X.Language,
            ButtonLabels31X.Farm,
            ButtonLabels31X.Activity,
            ButtonLabels31X.Brain
        };
        _mirrorTab=SoftTab34(ButtonLabels31X.Get("Mirror"),"Mirror");
        AutomationProperties.SetAutomationId(_mirrorTab,"AdventureMirror");
        _mirrorTab.Click+=(_,_)=>ShowAdventure(false);
        BoardGroups31U.Children.Add(_mirrorTab);
        _groupTab=null;
        foreach(var g in Enum.GetValues<LessonGroup>())
        {
            if(!LessonAllowed(new ClassroomChoice(g,0)))continue;
            var tab=SoftTab34(labels[(int)g],g.ToString());
            AutomationProperties.SetAutomationId(tab,"Group31X-"+g);
            if(g==group)_groupTab=tab;
            tab.Click+=(_,_)=>{ BuildBoard31U(g); ShowAdventure(true); };
            BoardGroups31U.Children.Add(tab);
        }
        bool nested=detail!=null && (group==LessonGroup.Coding || group==LessonGroup.Activity && detail.Index==5);
        if(nested)
        {
            var back=BoardButton31U(ButtonLabels31X.Back);
            back.Content=ButtonLabels31X.Back;
            back.ContentTemplate=(DataTemplate)FindResource("Icon31XBack");
            AutomationProperties.SetAutomationId(back,"ChoiceBack31X");
            back.Click+=(_,_)=>BuildBoard31U(group);
            BoardChoices31U.Children.Add(back);
        }
        int count=nested?(group==LessonGroup.Coding?4:3):ClassroomDialog.Count31U(group);
        for(int i=0;i<count;i++)
        {
            var choice=nested?(detail! with {Unit=group==LessonGroup.Coding?i+1:i}):new ClassroomChoice(group,i);
            var b=BoardButton31U(choice.Label);
            b.Tag=choice;
            AutomationProperties.SetAutomationId(
                b,
                $"Choice31X-{choice.Group}-{choice.Index}-{choice.Unit?.ToString() ?? "none"}");
            b.Style=(Style)FindResource("AdventureCard");
            b.MinHeight=0;
            b.Margin=new Thickness(6);
            b.ToolTip=choice.Label;
            var caption=(UI.TextBlock)b.Content;
            caption.FontSize=_desk.Board?21:18;
            caption.FontWeight=FontWeights.SemiBold;
            caption.TextWrapping=TextWrapping.NoWrap;
            var asset=group switch{
                LessonGroup.XR=>ClassroomChoice.Images[i], LessonGroup.Farm=>"SmartFarm",
                LessonGroup.Brain=>"BrainPop",LessonGroup.Coding=>"Coding",
                LessonGroup.English=>"EnglishTown",_=>"ActivityIcon"};
            asset=(group is LessonGroup.XR or LessonGroup.Brain or LessonGroup.Farm
                ? "Soft34/Lessons/" : "Adventure/")+asset;
            try
            {
                if(!_art.TryGetValue(asset,out var img))
                {
                    img=new BitmapImage();
                    img.BeginInit();
                    img.CacheOption=BitmapCacheOption.OnLoad;
                    img.UriSource=new Uri($"pack://application:,,,/Images/{asset}.png");
                    img.EndInit();
                    img.Freeze();
                    _art.Add(asset,img);
                }
                var panel=new UI.Grid();
                panel.RowDefinitions.Add(new UI.RowDefinition());
                panel.RowDefinitions.Add(new UI.RowDefinition {Height=GridLength.Auto});
                b.Content=null;
                var label=new UI.Viewbox{Child=caption,StretchDirection=UI.StretchDirection.DownOnly,
                    Margin=new Thickness(1,6,1,1),MaxHeight=32};
                UI.Grid.SetRow(label,1);
                var picture=new System.Windows.Shapes.Rectangle {Width=300,Height=300,RadiusX=55,RadiusY=55,
                    Fill=new Media.ImageBrush(img){Stretch=Media.Stretch.Uniform}};
                var cover=new UI.Grid {Width=324,Height=324};
                cover.Children.Add(picture);
                var ring=new System.Windows.Shapes.Rectangle {RadiusX=67,RadiusY=67,StrokeThickness=4,
                    IsHitTestVisible=false,Stroke=Media.Brushes.MediumPurple};
                ring.SetBinding(UIElement.VisibilityProperty,new System.Windows.Data.Binding {
                    Source=b,Path=new PropertyPath(AdventureBoard.ArmedProperty),
                    Converter=new UI.BooleanToVisibilityConverter() });
                cover.Children.Add(ring);
                panel.Children.Add(new UI.Viewbox{Child=cover,Stretch=Media.Stretch.Uniform});
                panel.Children.Add(label);
                b.Content=panel;
            }
            catch(Exception ex) when(ex is System.IO.IOException or NotSupportedException or
                InvalidOperationException or UnauthorizedAccessException or ArgumentException or FormatException)
            { b.Content=caption; }
            b.Click+=async (_,_)=>await PickBoard31U(b,choice);
            BoardChoices31U.Children.Add(b);
        }
        DeskTitle31V.Text=labels[(int)group]+"   "+count;
        ShowAdventure(_catalogVisible);
        LayoutAdventure();
        BoardScroll31U.ScrollToTop();
    }

    private async Task PickBoard31U(UI.Button b,ClassroomChoice choice)
    {
        if(_boardSending31U || !b.IsVisible || !BoardChoices31U.Children.Contains(b) ||
            ClassroomCommandsBlocked || IntegrationTestRuntime.ReceiveIsolation || !LessonAllowed(choice))
        { ClearBoard31U();return; }
        if(!choice.Complete)
        {
            if(choice.Group==LessonGroup.XR)BuildBoard31U(choice.Index==6?LessonGroup.Brain:LessonGroup.Farm);
            else BuildBoard31U(choice.Group,choice);
            return;
        }
        var current=ClassroomTargets();
        bool all=_classTargets.Count==0;
        if(current==null || !ScopeUnchanged(current,all)){ClearBoard31U();return;}
        if(ReferenceEquals(_marked31U,b) && !_board31U.Matches(current,all))
        {
            ClearBoard31U();
            ShowMsg("기기 목록이 바뀌었어요. 실행할 기기를 다시 확인해 주세요.");
            return;
        }
        if(!ReferenceEquals(_marked31U,b))ClearBoard31U();
        var scope=_board31U.Press(b,current,all);
        if(scope==null)
        {
            _marked31U=b;
            ClassroomLaunch.IsEnabled=true;
            AdventureBoard.SetArmed(b,true);
            BoardHint31U.Text=string.Format(
                System.Globalization.CultureInfo.CurrentUICulture,
                ButtonLabels31X.Get("ArmedHint"),
                choice.Label,
                current.Length);
            AutomationProperties.SetHelpText(b,BoardHint31U.Text);
            return;
        }
        ClearBoard31U();
        if(!ScopeUnchanged(scope,all))return;
        _boardSending31U=true;
        BoardChoices31U.IsEnabled=false;
        try { await SendBoard31U(scope,choice); }
        finally
        {
            _boardSending31U=false;
            if(!_isShuttingDown)UpdateWall();
        }
    }
}
