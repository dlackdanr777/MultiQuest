using System.Text.RegularExpressions;

namespace MQ07;

// Test-only layout model. Does not reference a window or allocate a player.
internal sealed record Tile(string Key, string Label);
internal sealed record Placement(Tile Device, int Left,int Top,int Right,int Bottom,bool IsSelected);
internal static class SlotLayout
{
    static readonly Regex Runs=new("[0-9]+|[^0-9]+",RegexOptions.CultureInvariant);
    static int Compare(Tile a,Tile b)
    {
        string x=a.Label.Trim(),y=b.Label.Trim();
        if ((x.Length==0)!=(y.Length==0)) return x.Length==0 ? 1 : -1;
        var p=Runs.Matches(x);
        var q=Runs.Matches(y);
        for(int i=0;i<Math.Min(p.Count,q.Count);i++)
        {
            string l=p[i].Value,r=q[i].Value;
            bool ld=char.IsAsciiDigit(l[0]),rd=char.IsAsciiDigit(r[0]);
            if(ld!=rd)return ld?-1:1;
            if(ld)
            {
                l=l.TrimStart('0');r=r.TrimStart('0');
                if(l.Length!=r.Length)return l.Length.CompareTo(r.Length);
            }
            int c=StringComparer.OrdinalIgnoreCase.Compare(l,r);
            if(c!=0)return c;
        }
        return p.Count!=q.Count ? p.Count.CompareTo(q.Count) : StringComparer.Ordinal.Compare(a.Key,b.Key);
    }

    internal static Placement[] Arrange(IEnumerable<Tile> devices,string selected,int width,int height)
    {
        var copy=devices.ToArray();
        int n=copy.Length;
        if(n==0)return [];
        if(n>32 || width<n || height<n || copy.Any(t=>string.IsNullOrWhiteSpace(t.Key))
           || copy.Select(t=>t.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=n)
            throw new ArgumentException("size or identity");
        Array.Sort(copy,Compare);
        double best=-1;
        int[] plan=[];
        for(int columns=1;columns<=n;columns++)
        {
            int count=(n+columns-1)/columns;
            var sizes=Enumerable.Range(0,count).Select(i=>n/count+(i<n%count?1:0)).ToArray();
            double area=0;
            foreach(int c in sizes)
            {
                double side=Math.Min(width/(double)c,height/(double)count*16/9);
                area+=c*side*side*9/16;
            }
            if(area>best){best=area;plan=sizes;}
        }
        var result=new Placement[n];
        int index=0;
        for(int y=0;y<plan.Length;y++)
        {
            int c=plan[y];
            for(int x=0;x<c;x++)
            {
                var t=copy[index];
                result[index++]=new(t,x*width/c,y*height/plan.Length,(x+1)*width/c,(y+1)*height/plan.Length,
                    StringComparer.OrdinalIgnoreCase.Equals(t.Key,selected));
            }
        }
        return result;
    }

    internal static void Check()
    {
        int cases=0;
        foreach(var (width,height) in new[]{(1600,900),(1031,687),(850,1200),(1920,1080)})
        for(int n=1;n<=32;n++)
        {
            var devices=Enumerable.Range(0,n).Select(i=>new Tile($"SIM{i:00}",(i+1).ToString())).ToArray();
            var stable=devices.ToArray();
            var before=Arrange(devices,"SIM00",width,height);
            devices[0]=devices[0] with {Label="A-10"};
            var after=Arrange(devices,"SIM00",width,height);
            if(!before[0].IsSelected || !after[^1].IsSelected || after.Count(x=>x.IsSelected)!=1 ||
               !after.Take(n-1).Select((p,i)=>ReferenceEquals(p.Device,stable[i+1])).All(x=>x))
                throw new Exception("device replaced or selection changed");
            int area=0;
            for(int i=0;i<n;i++)
            {
                var p=after[i];
                if(p.Left<0 || p.Top<0 || p.Right>width || p.Bottom>height ||
                    p.Right<=p.Left || p.Bottom<=p.Top)throw new Exception("bounds");
                area+=(p.Right-p.Left)*(p.Bottom-p.Top);
                if(after.Take(i).Any(q=>q.Right>p.Left && p.Right>q.Left && q.Bottom>p.Top && p.Bottom>q.Top))
                    throw new Exception("overlap");
            }
            if(area!=width*height)throw new Exception("gap");
            cases++;
        }
        var test=Arrange([new("b","A-10"),new("a","A-2"),new("d",""),new("c","02"),new("e","2")],"b",900,600);
        if(string.Join("",test.Select(t=>t.Device.Key))!="ceabd")throw new Exception("natural order");
        try
        {
            Arrange([new("a","1"),new("A","2")],"a",900,600);
            throw new Exception("duplicate key accepted");
        }
        catch(ArgumentException){}
        Console.WriteLine($"SLOTS PASS layouts={cases} natural=true collision=true");
    }
}
