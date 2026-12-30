using System.Collections.Generic;
using System.Windows;
using System.Windows.Media.Imaging;
using UI=System.Windows.Controls;

namespace MultiQuest_Management;

public static class AdventureBoard
{
    public static readonly DependencyProperty ArmedProperty=DependencyProperty.RegisterAttached(
        "Armed",typeof(bool),typeof(AdventureBoard),new PropertyMetadata(false));
    public static bool GetArmed(DependencyObject b)=>(bool)b.GetValue(ArmedProperty);
    public static void SetArmed(DependencyObject b,bool value)=>b.SetValue(ArmedProperty,value);
}

public partial class MainWindow
{
    private readonly Dictionary<string,BitmapImage> _art=new();
    private bool _catalogVisible;
    private UI.Button? _mirrorTab,_groupTab;
    private double RailWidth()=>_desk.Active.Fold?88:_desk.Active.Panel(ActualWidth)*.54;

    private void ShowAdventure(bool catalog)
    {
        if(!catalog && _catalogVisible)ClearBoard31U();
        _catalogVisible=catalog;
        if(_mirrorTab!=null)AdventureBoard.SetArmed(_mirrorTab,!catalog);
        if(_groupTab!=null)AdventureBoard.SetArmed(_groupTab,catalog);
        if(_mirrorTab!=null)_mirrorTab.Background=catalog?BoardNormal31U:BoardSelected31U;
        if(_groupTab!=null)_groupTab.Background=catalog?BoardSelected31U:BoardNormal31U;
        // Keep the video hosts attached and measured across navigation.
        TileViewport.Visibility=catalog?Visibility.Hidden:Visibility.Visible;
        AdventurePage.Visibility=BoardHint31U.Visibility=catalog?Visibility.Visible:Visibility.Collapsed;
        NoDevices.Visibility=!catalog && Devices.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(catalog)LayoutAdventure();
    }

    private void ResizeAdventure(object sender,SizeChangedEventArgs e)=>LayoutAdventure();
    private void AdventureScrolled(object sender,UI.ScrollChangedEventArgs e)
    {
        if(e.ViewportWidthChange!=0 || e.ViewportHeightChange!=0)LayoutAdventure();
    }
    private void LayoutAdventure()
    {
        if(!_catalogVisible || BoardChoices31U==null || BoardScroll31U.ViewportWidth<=0)return;
        var plan=AdventurePolicy.Layout(BoardChoices31U.Children.Count,BoardScroll31U.ViewportWidth,
            BoardScroll31U.ViewportHeight,_desk.Active.Icon);
        BoardChoices31U.Columns=plan.Columns;
        BoardChoices31U.Height=plan.Height;
    }
}
