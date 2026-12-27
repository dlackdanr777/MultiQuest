using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Size = System.Windows.Size;

namespace MultiQuest_Management;

// Rearrange existing presenters only. The player and native video host stay attached.
public sealed class ClassroomWall : System.Windows.Controls.Panel
{
    private static DependencyProperty SortInput(string name) =>
        DependencyProperty.RegisterAttached(name, typeof(string), typeof(ClassroomWall),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsParentMeasure |
                FrameworkPropertyMetadataOptions.AffectsParentArrange));
    public static readonly DependencyProperty LabelProperty = SortInput("Label");
    public static string GetLabel(DependencyObject child) => (string?)child.GetValue(LabelProperty) ?? "";
    public static void SetLabel(DependencyObject child,string value) => child.SetValue(LabelProperty,value);
    public static readonly DependencyProperty StableIdProperty = SortInput("StableId");
    public static string GetStableId(DependencyObject child) => (string?)child.GetValue(StableIdProperty) ?? "";
    public static void SetStableId(DependencyObject child,string value) => child.SetValue(StableIdProperty,value);

    public static readonly DependencyProperty SpotlightProperty =
        DependencyProperty.RegisterAttached("Spotlight",typeof(bool),typeof(ClassroomWall),
            new FrameworkPropertyMetadata(false,FrameworkPropertyMetadataOptions.AffectsParentMeasure |
                FrameworkPropertyMetadataOptions.AffectsParentArrange));
    public static bool GetSpotlight(DependencyObject item)=>(bool)item.GetValue(SpotlightProperty);
    public static void SetSpotlight(DependencyObject item,bool value)=>item.SetValue(SpotlightProperty,value);

    protected override Size MeasureOverride(Size available) => Layout(new Size(
        double.IsFinite(available.Width) ? available.Width : 960,
        double.IsFinite(available.Height) ? available.Height : 540),true);
    protected override Size ArrangeOverride(Size finalSize) => Layout(finalSize,false);

    // Keyboard order follows the arranged tiles, while the child collection stays untouched.
    private static void Place(UIElement item,Rect bounds,int tab)
    {
        if(KeyboardNavigation.GetTabIndex(item)!=tab)
            KeyboardNavigation.SetTabIndex(item,tab);
        item.Arrange(bounds);
    }

    private Size Layout(Size box,bool measuring)
    {
        var items = InternalChildren.Cast<UIElement>()
            .OrderBy(e=>string.IsNullOrWhiteSpace(GetLabel(e)))
            .ThenBy(e=>PerfMath.Sort(GetLabel(e).Trim()),StringComparer.Ordinal)
            .ThenBy(e=>GetStableId(e),StringComparer.Ordinal).ToArray();
        int n=items.Length;
        if(n==0)return box;
        var original=box;
        double left=0;
        var focus=items.FirstOrDefault(e=>GetSpotlight(e));
        if(focus!=null && n>1)
        {
            left=box.Width*(n<=5 ? 0.55 : 0.42);
            if(measuring)focus.Measure(new Size(left,box.Height));
            else Place(focus,new Rect(0,0,left,box.Height),0);
            items=items.Where(e=>!ReferenceEquals(e,focus)).ToArray();
            n--;
            box=new Size(box.Width-left,box.Height);
        }
        double best=-1;
        int rows=1;
        // Budget for controls above each 16:9 surface. No spare cells in short rows.
        for(int r=1;r<=n;r++)
        {
            double score=0;
            for(int j=0;j<r;j++)
            {
                int k=n/r+(j<n%r?1:0);
                double w=box.Width/k, h=box.Height/r;
                double video=Math.Min(Math.Max(0,w-16),Math.Max(0,h-46)*16/9);
                score+=k*video*video*Math.Min(1,w/246)*Math.Min(1,h/136);
            }
            if(score>best){best=score;rows=r;}
        }
        int index=0;
        int firstTab=items.Length<InternalChildren.Count ? 1 : 0;
        for(int j=0;j<rows;j++)
        {
            int k=n/rows+(j<n%rows?1:0);
            double y=box.Height*j/rows, bottom=box.Height*(j+1)/rows;
            for(int i=0;i<k;i++)
            {
                double x=box.Width*i/k, right=box.Width*(i+1)/k;
                var cell=new Rect(left+x,y,right-x,bottom-y);
                var item=items[index++];
                if(measuring)item.Measure(cell.Size);
                else Place(item,cell,firstTab+index-1);
            }
        }
        return original;
    }
}
