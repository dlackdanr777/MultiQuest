#if DEBUG
using System;
using System.Diagnostics;
using System.Windows.Threading;
using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;

namespace MultiQuest_Management;
public partial class MainWindow
{
    private W.Window? _lab31R;
    private string _latest31R="첫 표본을 기다리는 중";
    private long _stamp31R;
    private void InstallLab31R(Func<bool> live,Func<string> stats,Func<string,bool> mark)
    {
        var open=new C.Button{Content="실기 테스트",Style=BtnSearchDevice.Style};
        SecondaryTools.Children.Add(open);
        open.Click+=(_,_)=>{
            if(_lab31R!=null){_lab31R.WindowState=W.WindowState.Normal;_lab31R.Activate();return;}
            static M.SolidColorBrush Brush(byte r,byte g,byte b)=>new(M.Color.FromRgb(r,g,b));
            var panel=new C.StackPanel{Margin=new W.Thickness(18)};
            var win=new W.Window{Owner=this,Title="MultiQuest   /   DEBUG   ·   실기 테스트",Width=810,Height=560,
                MinWidth=420,MinHeight=350,WindowStartupLocation=W.WindowStartupLocation.CenterOwner,
                Background=Brush(11,14,26),Content=new C.ScrollViewer{Content=panel,VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto}};
            _lab31R=win;
            C.TextBlock Label(string text,double size=14){
                var label=new C.TextBlock{Text=text,Foreground=Brush(229,233,255),FontSize=size,
                    TextWrapping=W.TextWrapping.Wrap,Margin=new W.Thickness(0,5,0,7)};
                panel.Children.Add(label);return label;
            }
            Label("화면 유지와 영상 복귀",22).Foreground=Brush(110,235,202);
            var state=Label("");
            Label("버튼을 누르면 지금 시각을 기록해요. 기기 전원이나 화면 공유 설정은 바뀌지 않아요.");
            var bar=new C.WrapPanel();panel.Children.Add(bar);
            var hint=Label("기기를 벗고 3분 동안 60초마다 물체를 움직여 영상이 바뀌는지 확인하세요.");
            var watch=new Stopwatch();
            int next=60;
            var buttons=new System.Collections.Generic.List<C.Button>();
            void Add(string caption,string code){
                var b=new C.Button{Content=caption,Style=BtnSearchDevice.Style,Margin=new W.Thickness(0,0,6,6)};
                b.Click+=(_,_)=>{
                    if(!mark("lab31r="+code)){hint.Text="기록을 시작하거나 저장 상태를 확인하세요.";return;}
                    if(code=="off"){watch.Restart();next=60;}
                    hint.Text=caption+"  ·  "+DateTime.Now.ToString("HH:mm:ss")+" 기록됨";
                };
                buttons.Add(b);bar.Children.Add(b);
            }
            Add("벗음 · 3분 시작","off");Add("다시 착용","on");Add("전원 버튼 누름","power");
            Add("검은 화면","black");Add("화면 정지","freeze");Add("픽셀 깨짐","pixel");
            Add("패스스루 이상","passthrough");Add("움직임 확인","motion");Add("절전 확인","sleep");
            Label("기기별 최신 표본   ·   요청 횟수는 실제 센서 동작을 보장하지 않아요.");
            var data=Label("대기 중",14);
            data.Background=Brush(24,29,51);data.Padding=new W.Thickness(12);
            Label("기록을 끝내려면 메인 창의 기록 버튼을 누르세요. 진단 ZIP은 다운로드에 저장됩니다.");
            void Paint(){
                bool ok=live();
                foreach(var b in buttons)b.IsEnabled=ok;
                if(!ok)watch.Reset();
                if(watch.Elapsed.TotalSeconds>=next && next<180){
                    hint.Text=mark("lab31r="+next+"s")?$"{next}초 경과 · 물체를 움직여 보고 움직임 확인을 누르세요.":"기록 누락";
                    next+=60;
                }
                if(watch.Elapsed.TotalSeconds>=180){
                    watch.Reset();hint.Text=mark("lab31r=180s")?"3분 경과 · 실제 화면을 확인해 주세요.":"3분 경과 · 기록 누락";
                }
                state.Text=stats()+(watch.IsRunning?$"   ·   {180-(int)watch.Elapsed.TotalSeconds}초 남음":"");
                data.Text=ok && Environment.TickCount64-_stamp31R<4000?_latest31R:"최신 기록 없음";
            }
            var timer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromSeconds(1)};
            timer.Tick+=(_,_)=>Paint();
            win.Closed+=(_,_)=>{timer.Stop();_lab31R=null;};
            Paint();win.Show();timer.Start();
        };
    }
}
#endif
