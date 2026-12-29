using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Border = System.Windows.Controls.Border;
using Binding = System.Windows.Data.Binding;

namespace MultiQuest_Management;

public partial class MainWindow
{
    // One stable WPF host for each registered Device object. Never key by name, IP or
    // sorted position. Only the existing tile owns the RTSP client and decoder.
    private sealed class Surface
    {
        internal readonly MirrorSurfaceHost Host = new();
        internal Border? Home;
        internal DeviceWindow? Viewer;
        internal Surface(Device row)
        {
            BindingOperations.SetBinding(Host,MirrorSurfaceHost.PlayerProperty,
                new Binding("Rtsp.MediaPlayer"){ Source=row, Mode=BindingMode.OneWay });
        }
    }

    private readonly Dictionary<Device,Surface> _surfaces=new(ReferenceEqualityComparer.Instance);
    private bool _clipPending;
    private bool _surfacesClosed;

    private void SeatLoaded(object sender,RoutedEventArgs e)
    {
        if(sender is Border seat && seat.DataContext is Device row)SeatReady(seat,row);
    }

    private void SeatRowChanged(object sender,DependencyPropertyChangedEventArgs e)
    {
        if(sender is not Border seat)return;
        if(e.OldValue is Device old)ForgetSeat(seat,old);
        if(e.NewValue is Device next && (seat.IsLoaded || PresentationSource.FromVisual(seat)!=null))SeatReady(seat,next);
    }

    private void SeatUnloaded(object sender,RoutedEventArgs e)
    {
        if(sender is Border seat && seat.DataContext is Device row)ForgetSeat(seat,row);
    }

    private void ForgetSeat(Border seat,Device row)
    {
        if(!_surfaces.TryGetValue(row,out var link) || !ReferenceEquals(link.Home,seat))return;
        if(ReferenceEquals(seat.Child,link.Host))link.Host.Transfer(null);
        link.Home=null;
    }

    private void SeatReady(Border seat,Device row)
    {
        if(_surfacesClosed || _isShuttingDown || !Devices.Any(d=>ReferenceEquals(d,row)))return;
        if(!_surfaces.TryGetValue(row,out var link))
        {
            link=new Surface(row);
            _surfaces.Add(row,link);
        }
        link.Home=seat;
        if(link.Viewer==null)link.Host.Transfer(seat);
        QueueClipCheck();
    }

    private MirrorSurfaceHost? FindSurface(Device row)=>
        _surfaces.TryGetValue(row,out var link)?link.Host:null;

    private void EnsureRtspVideoViewAttachment(Device device)
    {
        if(device.Rtsp==null || _isShuttingDown || _surfacesClosed)return;
        if(!_surfaces.TryGetValue(device,out var link))
        {
            if(Tiles.ItemContainerGenerator.ContainerFromItem(device) is DependencyObject parent &&
               FindVisualChild<MirrorSeat>(parent) is { IsLoaded:true } seat &&
               ReferenceEquals(seat.DataContext,device))SeatReady(seat,device);
            if(!_surfaces.TryGetValue(device,out link))return;
        }
        // Never assign null and reassign a dependency property: keep the binding
        // alive when the recovery manager replaces a failed tile's MediaPlayer.
        if(!ReferenceEquals(link.Host.Player,device.Rtsp.MediaPlayer))
            BindingOperations.GetBindingExpression(link.Host,MirrorSurfaceHost.PlayerProperty)?.UpdateTarget();
    }

    internal bool ShowMirror(DeviceWindow window,Device row,Border destination)
    {
        Dispatcher.VerifyAccess();
        if(_surfacesClosed || _isShuttingDown || !_viewers31V.TryGetValue(row,out var owner) || !ReferenceEquals(owner,window) ||
            !ReferenceEquals(window.CurrentDevice,row) || !window.IdentityUnchanged ||
            !Devices.Any(d=>ReferenceEquals(d,row)))return false;
        EnsureRtspVideoViewAttachment(row);
        if(!_surfaces.TryGetValue(row,out var link) || link.Home==null ||
            !ReferenceEquals(link.Home.DataContext,row) || !link.Home.IsLoaded ||
            link.Viewer!=null || !ReferenceEquals(link.Home.Child,link.Host))return false;
        try
        {
            link.Host.Transfer(destination);
            if(!link.Host.IsAttached(destination))
                throw new InvalidOperationException("Native video host not attached to detail window.");
            link.Viewer=window;
            row.InViewer=true;
            return true;
        }
        catch(Exception ex)
        {
            Debug.WriteLine($"[Mirror] Window transfer failed: {ex.GetType().Name}");
            link.Viewer=null;
            row.InViewer=false;
            try { link.Host.Transfer(link.Home); }
            catch(Exception rollback) { Debug.WriteLine($"[Mirror] Rollback: {rollback.GetType().Name}"); }
            return false;
        }
    }

    internal void ReturnMirror(DeviceWindow window,Device row)
    {
        Dispatcher.VerifyAccess();
        if(!_surfaces.TryGetValue(row,out var link) || !ReferenceEquals(window,link.Viewer))return;
        link.Viewer=null;
        try
        {
            var home=link.Home;
            if(home==null || !home.IsLoaded || !ReferenceEquals(home.DataContext,row) ||
                !Devices.Any(d=>ReferenceEquals(d,row)))home=null;
            link.Host.Transfer(home);
        }
        catch(Exception ex)
        {
            Debug.WriteLine($"[Mirror] Return failed: {ex.GetType().Name}");
            // Never let the closing top-level window destroy a borrowed child.
            link.Host.Transfer(null);
            if(!_isShuttingDown) Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>
            {
                if(_surfaces.TryGetValue(row,out var same) && ReferenceEquals(same,link) &&
                    same.Viewer==null && same.Home is {IsLoaded:true,Child:null} home &&
                    ReferenceEquals(home.DataContext,row))SeatReady(home,row);
            }));
        }
        finally
        {
            row.InViewer=false;
            QueueClipCheck();
        }
    }

    private void CloseMirror(object sender,RoutedEventArgs args)
    {
        if(CardDevice(sender) is Device row && _viewers31V.TryGetValue(row,out var viewer) &&
            ReferenceEquals(viewer.CurrentDevice,row))
        {
            if(viewer.HasActiveCommand){ShowMsg("기기 명령이 끝난 뒤 목록으로 돌려 주세요.");return;}
            viewer.Close();
        }
    }

    private void ReleaseSurface(Device row)
    {
        if(!_surfaces.Remove(row,out var link))return;
        row.InViewer=false;
        try
        {
            link.Host.Transfer(null);
            BindingOperations.ClearBinding(link.Host,MirrorSurfaceHost.PlayerProperty);
        }
        finally { link.Host.Dispose(); }
    }

    private void ShutdownSurfaces()
    {
        _surfacesClosed=true;
        foreach(var row in _surfaces.Keys.ToArray())
        {
            try {ReleaseSurface(row);}
            catch(Exception ex){ Debug.WriteLine($"[Mirror] Detach: {ex.GetType().Name}"); }
        }
    }

    private void SurfaceSizeChanged(object sender,SizeChangedEventArgs e)=>QueueClipCheck();
    private void ViewportVisibleChanged(object sender,DependencyPropertyChangedEventArgs e)
    {
        if(e.NewValue is true){UpdateViewport();QueueClipCheck();}
    }
    private void WallScrolled(object sender,System.Windows.Controls.ScrollChangedEventArgs e)=>QueueClipCheck();
    private void QueueClipCheck()
    {
        if (_clipPending || _isShuttingDown || _surfacesClosed || Dispatcher.HasShutdownStarted)return;
        _clipPending=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>
        {
            _clipPending=false;
            if(_isShuttingDown || !TileViewport.IsVisible)return;
            foreach(var link in _surfaces.Values)
            {
                var seat=link.Home;
                if(seat==null || !seat.IsLoaded || !TileViewport.IsAncestorOf(seat))continue;
                var origin=seat.TranslatePoint(new System.Windows.Point(0,0),TileViewport);
                bool clipped=origin.Y<-.5 || origin.Y+seat.ActualHeight>TileViewport.ActualHeight+.5;
                if(ClassroomWall.GetClipped(seat)!=clipped)ClassroomWall.SetClipped(seat,clipped);
            }
        }));
    }
}

// A distinct type for a template lookup. A header/diagnostic Border is never a video destination.
public sealed class MirrorSeat : Border { }
