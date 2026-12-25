using System.IO;
using System.Windows;
using MultiQuest_Management;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new Application();
        string folder=Path.Combine(Path.GetTempPath(),"mq-preview-"+Guid.NewGuid().ToString("N"));
        const string space="com.StoryWing.Solar_System";
        const string world="com.StoryWing.World_Travel";
        var names=new Dictionary<string,string> { [space]="태양계 / 우주", [world]="세계여행" };
        var ledger = new LessonLedger(Path.Combine(folder,"demo.db"));
        var open = new System.Windows.Controls.Button { Content="앱별 배터리 열기 · 모의 기록",Margin=new Thickness(18) };
        var host = new Window { Title="MQ-06U · 격리 시험",Width=390,Height=140,Content=open };
        LessonWindow? view=null;
        open.Click += (_,_) =>
        {
            if(view!=null) {view.Activate();return;}
            view=new LessonWindow(ledger,names) { Title="모의 기록 · 실제 수업 아님",Owner=host,
                WindowStartupLocation=WindowStartupLocation.CenterScreen };
            view.Closed+=(_,_)=>view=null;
            view.Show();
        };
        var time=Environment.TickCount64;
        for(int i=0;i<3;i++)
        {
            var duration=i==0?1200:600;
            for(int t=0;t<=duration;t+=10)
                ledger.Record(new((i+1).ToString("X16"),i==2?world:space,0,1,
                    100+t*1000,100+t*1000,90-t/(i==0?100:i==1?200:150),1+10*t,
                    time+t*1000,$"A-0{i+1}",$"DEMO-0{i+1}",960,540,10,700000));
            ledger.Break((i+1).ToString("X16"));
        }
        ledger.Refresh();
        host.ContentRendered+=(_,_)=>open.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        bool leaving=false;
        host.Closing+=async (_,e)=>
        {
            if(leaving) return;
            e.Cancel=true;
            if(!open.IsEnabled) return;
            open.IsEnabled=false;
            view?.Close();
            await ledger.StopAsync();
            await Task.Run(()=> { if(Directory.Exists(folder)) Directory.Delete(folder,true); });
            leaving=true;
            host.Close();
        };
        app.Run(host);
    }
}
