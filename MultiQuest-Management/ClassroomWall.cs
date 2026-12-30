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
    public const int MinimumCellWidth=196;
    public const int MinimumCellHeight=108;
    public static readonly DependencyProperty ClippedProperty =
        DependencyProperty.RegisterAttached("Clipped",typeof(bool),typeof(ClassroomWall),new PropertyMetadata(false));
    public static bool GetClipped(DependencyObject item)=>(bool)item.GetValue(ClippedProperty);
    public static void SetClipped(DependencyObject item,bool value)=>item.SetValue(ClippedProperty,value);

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

    private static int Columns(double width)=>Math.Max(1,(int)(width/MinimumCellWidth));
    private static int GridColumns(double width, int count, int limit)
    {
        int available = Columns(width);
        if (limit > 0) available = Math.Min(available, limit);
        int preferred = (int)Math.Ceiling(Math.Sqrt(Math.Max(1, count)));
        return Math.Min(available, preferred);
    }

    internal static double RequiredHeight(double width, double view, int count)
    {
        int columns = GridColumns(width, count, 0);
        int rows = (count + columns - 1) / columns;
        return Math.Max(view, rows * MinimumCellHeight);
    }

    internal int ColumnLimit { get; set; }

    private int GridRows(double width, double height, int n)
    {
        int columns = GridColumns(width, n, ColumnLimit);
        return (n + columns - 1) / columns;
    }

    private static (double Left, double Top, double Width, double Height) CellBounds(
        int slot, int columns, int rows, double width, double height)
    {
        double cellWidth = width / columns;
        double cellHeight = height / rows;
        return (slot % columns * cellWidth, slot / columns * cellHeight, cellWidth, cellHeight);
    }

    private Size Layout(Size box,bool measuring)
    {
        var items=InternalChildren.Cast<UIElement>()
            .OrderBy(e=>string.IsNullOrWhiteSpace(GetLabel(e)))
            .ThenBy(e=>PerfMath.Sort(GetLabel(e).Trim()),StringComparer.Ordinal)
            .ThenBy(e=>GetStableId(e),StringComparer.Ordinal).ToArray();
        int n=items.Length,tab=0,index=0;
        if(n==0 || box.Width<=0 || box.Height<=0)return box;
        var focus=items.FirstOrDefault(e=>GetSpotlight(e));
        void Cell(UIElement item,Rect bounds)
        {
            if(measuring)item.Measure(bounds.Size);
            else Place(item,bounds,tab++);
        }
        void Fill(int count,Rect zone)
        {
            if(count==0)return;
            // 마지막 행의 빈칸은 실제 컨트롤을 만들지 않고 그대로 남긴다.
            int columns = GridColumns(zone.Width, count, ColumnLimit);
            int rows = GridRows(zone.Width, zone.Height, count);
            for (int slot = 0; slot < count; slot++)
            {
                var cell = CellBounds(slot, columns, rows, zone.Width, zone.Height);
                Cell(items[index++], new Rect(zone.Left + cell.Left, zone.Top + cell.Top,
                    cell.Width, cell.Height));
            }
        }
        if(focus==null || n==1)Fill(n,new Rect(box));
        else
        {
            // Keep legacy panel callers and layout contract tests compatible.
            // The classroom template no longer binds or exposes Spotlight.
            items=items.Where(e=>!ReferenceEquals(e,focus)).ToArray();
            double split=box.Width*.5;
            Cell(focus,new Rect(0,0,split,box.Height));
            Fill(n-1,new Rect(split,0,box.Width-split,box.Height));
        }
        return box;
    }
}
