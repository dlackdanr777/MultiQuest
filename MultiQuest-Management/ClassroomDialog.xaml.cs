using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;
using StackPanel = System.Windows.Controls.StackPanel;
using Brush = System.Windows.Media.Brush;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace MultiQuest_Management;

internal enum LessonGroup { XR, Coding, English, Farm, Activity, Brain }

internal sealed record ClassroomChoice(LessonGroup Group, int Index, int? Unit = null)
{
    // Same zero-based package/stage tags as MainWindow. Coding units alone are 1..4.
    internal static readonly string[] XrLabels =
        { "영어마을","해양탐험","한국사","태양계 탐사","소방안전","쥬라기공원","브레인팝","스마트팜","박물관","세계여행" };
    internal static readonly string[] Images =
        { "EnglishTown","OceanAdventure","KoreaHistory","SolarSystem","FireSafety","Jurassic","BrainPop","SmartFarm","Musium","WorldMap" };
    private static readonly string[] Plants = { "딸기","당근","블루베리" };
    private static readonly string[] Difficulty = { "쉬움","보통","어려움" };
    internal static ClassroomChoice Experience(int index) => new(LessonGroup.XR,index);

    internal string Label => Group switch
    {
        LessonGroup.XR => XrLabels[Index],
        LessonGroup.Coding => $"코딩 {Index+1}단계" + (Unit.HasValue ? $" {Unit}단원" : ""),
        LessonGroup.English => $"영어 {Index+1}과",
        LessonGroup.Farm => "스마트팜 · " + Plants[Index],
        LessonGroup.Brain => MainWindow.GetBrainStageLabel(Index),
        LessonGroup.Activity => MainWindow.GetMindStepSceneLabel(Index) +
            (Unit is int level ? " · "+Difficulty[level] : ""),
        _ => throw new ArgumentOutOfRangeException()
    };
    internal bool Complete => Group switch
    {
        LessonGroup.XR => Index is >=0 and <=9 and not 6 and not 7 && Unit is null,
        LessonGroup.Coding => Index is >=0 and <28 && Unit is >=1 and <=4,
        LessonGroup.English => Index is >=0 and <10 && Unit is null,
        LessonGroup.Farm => Index is >=0 and <3 && Unit is null,
        LessonGroup.Brain => Index is >=0 and <4 && Unit is null,
        LessonGroup.Activity => Index==5 ? Unit is >=0 and <=2 : Index is >=0 and <5 && Unit is null,
        _ => false
    };
}

public partial class ClassroomDialog : Window
{
    private readonly bool _stop;
    private readonly bool _validTargetCount;
    private readonly string[] _tabs = {
        ButtonLabels31X.XR,
        ButtonLabels31X.Coding,
        ButtonLabels31X.Language,
        ButtonLabels31X.Farm,
        ButtonLabels31X.Activity,
        ButtonLabels31X.Brain
    };
    internal static int Count31U(LessonGroup group) => Counts[(int)group];
    private static readonly int[] Counts = { 10,28,10,3,6,4 };
    private readonly Dictionary<LessonGroup,Button> _groups = new();
    internal ClassroomChoice? Chosen { get; private set; }
    private static Brush ColorOf(string hex) =>
        (Brush)new System.Windows.Media.BrushConverter().ConvertFromString(hex)!;

    internal ClassroomDialog(Window owner,string title,string[] labels,string[] excluded,
        bool stop=false,bool listOnly=false,bool coding=false,bool english=false,bool activity=false,
        ClassroomChoice? initial=null)
    {
        InitializeComponent();
        Owner=owner;
        var source=owner as MainWindow ?? owner.Owner as MainWindow;
        if(!listOnly && source!=null)
            Accept.ContentTemplate=source.TryFindResource(stop?"Icon31XAllDeviceStopAppBtn_Click":"Icon31XLaunchClassroom") as DataTemplate;
        Title=title;
        _stop=stop;
        _validTargetCount=!listOnly && ClassroomScopeText.CanDispatch(labels.Length);
        var area=SystemParameters.WorkArea;
        if(owner is MainWindow manager)area=manager.DialogWorkArea;
        else if(owner.Owner is MainWindow parent)area=parent.DialogWorkArea;
        Width=Math.Min(stop||listOnly?565:830,Math.Max(MinWidth,area.Width-36));
        Height=Math.Min(stop||listOnly?430:628,Math.Max(MinHeight,area.Height-48));
        Heading.Text=stop?"수업 앱을 종료할까요?":listOnly?"명령 대상 확인":title;
        Overview.Text=$"대상 기기  {labels.Length}대"+(stop?"    헤드셋 전원은 켜져 있습니다.":"");
        foreach(var name in labels)
        {
            Roster.Children.Add(new System.Windows.Controls.Border{
                Background=ColorOf("#2A3251"),CornerRadius=new CornerRadius(6),
                Margin=new Thickness(0,3,5,1),Padding=new Thickness(8,4,8,4),
                Child=new TextBlock { Text=name, TextWrapping=TextWrapping.Wrap,MaxWidth=220 }
            });
        }
        if(excluded.Length!=0)
        {
            Excluded.Visibility=Visibility.Visible;
            Excluded.Text=$"명령 제외 {excluded.Length}대   "+string.Join("   ·   ",excluded);
        }
        if(listOnly)
        {
            Accept.Visibility=Visibility.Collapsed;
            Back.Content=ButtonLabels31X.Close;
            Selection.Text="전체보기를 열어도 목록의 선택은 유지됩니다.";
        }
        else if(stop)
        {
            Back.Content="아니요";
            Back.IsDefault=true;
            Accept.Content=$"앱 종료 · {labels.Length}대";
            Accept.Background=ColorOf("#812D48");
            Accept.IsEnabled=_validTargetCount;
            Selection.Text="종료 대상을 확인하세요.";
        }
        else
        {
            Accept.Content=$"{labels.Length}대 실행";
            foreach(var group in Enum.GetValues<LessonGroup>())
            {
                if(group==LessonGroup.Coding && !coding || group==LessonGroup.English && !english ||
                   group==LessonGroup.Activity && !activity)continue;
                var button=NewButton(_tabs[(int)group]);
                button.ContentTemplate=source?.TryFindResource("Icon31X"+group) as DataTemplate;
                button.Click+=(_,_)=>ShowGroup(group,null);
                Groups.Children.Add(button);
                _groups[group]=button;
            }
            if(initial!=null && !_groups.ContainsKey(initial.Group))initial=null;
            ShowGroup(initial?.Group??LessonGroup.XR,initial);
        }
        ContentRendered+=(_,_)=>{
            if (!stop && !listOnly && Choices.Children.Count>0) Choices.Children[0].Focus();
            else Back.Focus();
        };
    }

    private Button NewButton(string label)
    {
        var b=new Button{Style=(Style)FindResource("Option"),Content=label};
        AutomationProperties.SetName(b,label);
        return b;
    }

    private void LayoutChoices31G(object sender, SizeChangedEventArgs e) => FitChoices31G();

    private void FitChoices31G()
    {
        double width=Choices.ActualWidth;
        if(width<100) return;
        int columns=Math.Clamp((int)(width/135),1,5);
        double cell=Math.Floor(width/columns)-9;
        foreach(var b in Choices.Children.OfType<Button>())
            if(b.Tag is ClassroomChoice {Group:LessonGroup.XR} && b.Width!=cell) b.Width=cell;
    }

    private void ShowGroup(LessonGroup group,ClassroomChoice? initial)
    {
        if(!_groups.ContainsKey(group))return;
        foreach(var item in _groups)
            item.Value.Background=ColorOf(item.Key==group?"#5F50DB":"#252A45");
        Choices.Children.Clear();
        Chosen=initial?.Complete==true?initial:null;
        bool detail=initial!=null && (group==LessonGroup.Coding || group==LessonGroup.Activity && initial.Index==5);
        Subheading.Visibility=detail?Visibility.Visible:Visibility.Collapsed;
        if(detail)
        {
            Subheading.Text=group==LessonGroup.Coding?$"코딩 {initial!.Index+1}단계  ·  단원 선택":"페인트 대결  ·  난이도 선택";
            var back=NewButton(group==LessonGroup.Coding?"단계 다시 선택":"종목 다시 선택");
            back.Click+=(_,_)=>ShowGroup(group,null);
            Choices.Children.Add(back);
        }
        int count=detail?(group==LessonGroup.Coding?4:3):Counts[(int)group];
        for(int i=0;i<count;i++)
        {
            var option=detail?(initial! with {Unit=group==LessonGroup.Coding?i+1:i}):new ClassroomChoice(group,i);
            var button=NewButton(option.Label);
            button.Tag=option;
            if(group==LessonGroup.XR)
            {
                button.Width=140;
                button.Padding=new Thickness(4,11,4,10);
                button.FontSize=13;
                var panel=new StackPanel();
                try
                {
                    var bitmap=new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.DecodePixelWidth=176;
                    bitmap.CacheOption=BitmapCacheOption.OnLoad;
                    bitmap.UriSource=new Uri($"pack://application:,,,/Images/{ClassroomChoice.Images[i]}.png");
                    bitmap.EndInit();
                    panel.Children.Add(new Image{Source=bitmap,Height=71,Width=71,Stretch=System.Windows.Media.Stretch.Uniform,Margin=new Thickness(0,0,0,8)});
                }
                catch(Exception ex) when(ex is System.IO.IOException or NotSupportedException or
                    InvalidOperationException or System.UnauthorizedAccessException or ArgumentException or FormatException)
                {
                    System.Diagnostics.Debug.WriteLine($"[Classroom] Icon {i}: {ex.GetType().Name}");
                }
                panel.Children.Add(new TextBlock{Text=option.Label,HorizontalAlignment=System.Windows.HorizontalAlignment.Center});
                button.Content=panel;
            }
            button.Click+=(_,_)=>Pick(option);
            Choices.Children.Add(button);
        }
        UpdateChoice();
        FitChoices31G();
        ReviewScroll.ScrollToTop();
        if(IsLoaded && Choices.Children.Count>0)
            Choices.Children[detail?1:0].Focus();
    }

    private void Pick(ClassroomChoice option)
    {
        if(option.Group==LessonGroup.XR && option.Index is 6 or 7)
        {
            ShowGroup(option.Index==6?LessonGroup.Brain:LessonGroup.Farm,null);
            return;
        }
        if(!option.Complete){ShowGroup(option.Group,option);return;}
        Chosen=option;
        UpdateChoice();
    }

    private void UpdateChoice()
    {
        Accept.IsEnabled=_validTargetCount && Chosen!=null;
        Selection.Text=Chosen==null?"실행할 앱을 선택하세요.":"선택한 앱   ·   "+Chosen.Label;
        foreach(var b in Choices.Children.OfType<Button>())
            if(b.Tag is ClassroomChoice option)
            {
                b.Background=ColorOf(option==Chosen?"#373067":"#1B213B");
                b.BorderBrush=ColorOf(option==Chosen?"#9C8DFF":"#2C3351");
                AutomationProperties.SetHelpText(b,option==Chosen?"선택됨":"");
            }
    }

    private void AcceptClick(object sender,RoutedEventArgs e)
    {
        if(_validTargetCount && Accept.IsEnabled && (_stop || Chosen?.Complete==true))DialogResult=true;
    }

    private void ReviewKeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Escape)return;
        e.Handled=true;
        DialogResult=false;
    }
}
