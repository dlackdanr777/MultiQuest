using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using MultiQuest_Management;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        int checks=0;
        foreach(var area in new[]{new Size(800,340),new Size(1000,520),new Size(1280,620),new Size(1920,920)})
        for(int n=0;n<=32;n++)
        {
            var wall=new ClassroomWall();
            var original=Enumerable.Range(0,n).Select(i=>new Border()).ToArray();
            for(int i=0;i<n;i++)
            {
                ClassroomWall.SetLabel(original[i],$"A-{n-i}");
                ClassroomWall.SetStableId(original[i],i.ToString("D4"));
                wall.Children.Add(original[i]);
            }
            void Verify()
            {
                wall.Measure(area);
                wall.Arrange(new Rect(area));
                var slots=original.Select(e=>LayoutInformation.GetLayoutSlot(e)).ToArray();
                for(int i=0;i<n;i++)
                {
                    var t=slots[i];
                    if(!ReferenceEquals(wall.Children[i],original[i]) || t.Width<=0 || t.Height<=0 ||
                       t.Left<0 || t.Top<0 || t.Right>area.Width+.001 || t.Bottom>area.Height+.001)
                        throw new Exception($"bounds {n} {i}");
                    foreach(var u in slots.Take(i))
                    {
                        var common=Rect.Intersect(t,u);
                        if(common.Width>.001 && common.Height>.001)throw new Exception("overlap");
                    }
                }
                if(n>0 && Math.Abs(slots.Sum(r=>r.Width*r.Height)-area.Width*area.Height)>.01)
                    throw new Exception("gap");
                // The spotlight is first, then each remaining row from left to right.
                var ordered=original.OrderBy(e=>LayoutInformation.GetLayoutSlot(e).Top)
                    .ThenBy(e=>LayoutInformation.GetLayoutSlot(e).Left).ToArray();
                for(int tab=0;tab<ordered.Length;tab++)
                    if(KeyboardNavigation.GetTabIndex(ordered[tab])!=tab)
                        throw new Exception($"visual tab order n={n} tab={tab}");
                checks++;
            }
            Verify();
            if(n<2)continue;
            bool First(int i)=>LayoutInformation.GetLayoutSlot(original[i]).TopLeft==new Point(0,0);
            if(!First(n-1))throw new Exception("natural order");
            ClassroomWall.SetLabel(original[0],"A-0");
            Verify();
            if(!First(0))throw new Exception("rename");
            ClassroomWall.SetSpotlight(original[1],true);
            Verify();
            if(!First(1))throw new Exception("focus");
            ClassroomWall.SetSpotlight(original[1],false);
            ClassroomWall.SetLabel(original[0]," ");
            Verify();
            if(!First(n-1))throw new Exception("unassigned");
        }
        if(checks!=504)throw new Exception("case count");
        CheckClassroomTargets();
        CheckScopeCopy();
        Console.WriteLine($"WALL PASS {checks}");
    }

    private static void CheckScopeCopy()
    {
        int n=0;
        void Require(bool ok){if(!ok)throw new Exception($"scope case {n+1}");n++;}
        Require(ClassroomScopeText.Describe(true,true,16,false,false)=="앱 대상 전체 16대");
        Require(ClassroomScopeText.Describe(true,true,16,true,true)=="앱 대상 전체 16대 · 화면만 확대");
        Require(ClassroomScopeText.Describe(true,true,15,true,false)=="앱 대상 전체 15대 · 확대 기기 제외");
        Require(ClassroomScopeText.Describe(true,false,1,true,false)=="앱 대상 선택 1대 · 확대 기기 제외");
        Require(ClassroomScopeText.Describe(true,false,2,true,true)=="앱 대상 선택 2대 · 확대 기기 포함");
        Require(ClassroomScopeText.Describe(false,false,0,true,false)=="앱 대상 다시 선택");
        var a=new Device { Name="A-2", ManagementNumber=2 };
        var b=new Device { Name="A-2", ManagementNumber=3 };
        Require(ClassroomScopeText.RowLabel(a)=="#02 A-2");
        Require(ClassroomScopeText.RowLabel(a)!=ClassroomScopeText.RowLabel(b));
        a.Serial=a.Name;
        Require(a.WallLabel==string.Empty && ClassroomScopeText.RowLabel(a)=="#02 이름 미설정");
        a.Name=" A-10 ";
        Require(a.WallLabel=="A-10");
        if(n!=10)throw new Exception("scope count");
        Console.WriteLine($"SCOPE PASS {n}");
    }

    // Exercise the same predicate and frozen endpoint used after the dispatch gates.
    // No MainWindow, network, ADB, timers, or API calls.
    private static void CheckClassroomTargets()
    {
        int count=0;
        void Require(bool condition,string why)
        {
            if(!condition)throw new Exception("classroom target: "+why);
            count++;
        }
        static Device New(string id="1ABBCCDD01234567",int port=18081)=>new Device
        {
            Name="A01", Status="Connected", AgentDeviceId=id, AgentHost="127.0.0.1", AgentStatusPort=port
        };
        var a=New();
        var b=New("2ABBCCDD01234567",18082);
        var known=new List<Device>{a,b};
        ClassroomTarget Capture()=>ClassroomTarget.Capture(a,known)??throw new Exception("capture");
        var original=Capture();
        Require(original.IsCurrent(known) && original.Port==18081,"capture");
        Require(ClassroomTarget.Capture(b,known)?.Port==18082,"same host distinct ports");
        a.Name="A09";
        Require(original.IsCurrent(known),"display rename retains identity");
        a.AgentStatusPort=19001;
        Require(!original.IsCurrent(known) && original.Port==18081,"port replacement while queued");
        a.AgentStatusPort=18081;
        Require(!original.IsCurrent(known),"port changed back");
        var before=Capture();
        a.AgentHost="127.0.0.2";
        Require(!before.IsCurrent(known) && before.Host=="127.0.0.1","host replacement");
        before=Capture();
        a.AgentDeviceId="3ABBCCDD01234567";
        Require(!before.IsCurrent(known) && before.Id=="1ABBCCDD01234567","ID replacement");
        before=Capture();
        var replacement=New(a.AgentDeviceId);
        replacement.AgentHost=a.AgentHost;
        known[0]=replacement;
        Require(!before.IsCurrent(known),"row re-registration");
        known[0]=a;
        known.Add(replacement);
        Require(!before.IsCurrent(known) && ClassroomTarget.Capture(a,known)==null,"duplicate ID");
        known.RemoveAt(2);
        foreach(string status in new[]{"Checking","Unstable","Failed","Offline"})
        {
            a.Status=status;
            Require(!ClassroomTarget.Connected(a) && ClassroomTarget.Capture(a,known)==null,status);
        }
        a.Status="Connected";
        Require(!before.IsCurrent(known),"reconnection invalidates old target");
        a.IdentityPendingMessage="pending";
        Require(ClassroomTarget.Capture(a,known)==null,"identity pending");
        a.IdentityPendingMessage="";
        a.IdentityConflictMessage="collision";
        Require(ClassroomTarget.Capture(a,known)==null,"identity conflict");
        a.IdentityConflictMessage="";
        a.AgentDeviceId="";
        Require(ClassroomTarget.Capture(a,known)==null,"legacy missing ID");
        a.AgentDeviceId="B2097CDCF576C50C";
        Require(ClassroomTarget.Capture(a,known)==null,"shared unknown ID");
        a.AgentDeviceId="3ABBCCDD01234567";
        a.AgentHost="";
        Require(ClassroomTarget.Capture(a,known)==null,"missing host");
        a.AgentHost="127.0.0.1";
        a.AgentStatusPort=65536;
        Require(ClassroomTarget.Capture(a,known)==null,"invalid port");
        a.AgentStatusPort=0;
        Require(Capture().Port==18080,"default port");
        if(count!=21)throw new Exception("target case count");
        Console.WriteLine($"TARGET PASS {count}");
    }
}
