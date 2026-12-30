using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Border = System.Windows.Controls.Border;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace MultiQuest_Management;

// A row has one rendering HWND and one existing RtspTileViewModel. WPF moves this
// HwndHost between two connected Borders on the same dispatcher. Moving never
// changes the player binding. Only a real stream replacement changes Player.
internal sealed class MirrorSurfaceHost : HwndHost
{
    private const uint ChildVisibleClipChildren = 0x56000004; // STATIC SS_BLACKRECT during surface creation
    private const int EraseBackground = 0x0014;
    private const int WindowPositionChanging = 0x0046;
    private const int NoSize = 0x0001;
    private const int NoCopyBits = 0x0100;
    private IntPtr _output;

    internal MirrorSurfaceHost()
    {
        Focusable=false;
        IsHitTestVisible=false;
    }

    public static readonly DependencyProperty PlayerProperty =
        DependencyProperty.Register(nameof(Player),typeof(MediaPlayer),typeof(MirrorSurfaceHost),
            new PropertyMetadata(null,PlayerChanged));
    public MediaPlayer? Player
    {
        get => (MediaPlayer?)GetValue(PlayerProperty);
        set => SetValue(PlayerProperty,value);
    }

    private static void PlayerChanged(DependencyObject sender,DependencyPropertyChangedEventArgs e)
    {
        var host=(MirrorSurfaceHost)sender;
        host.Unhook(e.OldValue as MediaPlayer);
        host.Hook(e.NewValue as MediaPlayer);
    }

    private void Hook(MediaPlayer? player)
    {
        if(_output!=IntPtr.Zero && player!=null && player.NativeReference!=IntPtr.Zero &&
            player.Hwnd!=_output)player.Hwnd=_output;
    }

    private void Unhook(MediaPlayer? player)
    {
        if(_output!=IntPtr.Zero && player!=null && player.NativeReference!=IntPtr.Zero &&
            player.Hwnd==_output)player.Hwnd=IntPtr.Zero;
    }

    internal bool IsAttached(Border target)
    {
        VerifyAccess();
        return ReferenceEquals(target.Child,this) && _output!=IntPtr.Zero &&
            PresentationSource.FromVisual(target) is HwndSource source &&
            source.Handle!=IntPtr.Zero && GetParent(_output)==source.Handle;
    }

    internal void Transfer(Border? destination)
    {
        VerifyAccess();
        if(destination!=null && (destination.Dispatcher!=Dispatcher ||
           destination.Child!=null && !ReferenceEquals(destination.Child,this)))
            throw new InvalidOperationException("The mirror destination is unavailable.");
        var previous=Parent as Border;
        if(ReferenceEquals(previous,destination))return;
        if(Parent!=null && previous==null)throw new InvalidOperationException("Unexpected mirror owner.");
        IntPtr original=_output;
        try
        {
            if(previous!=null)previous.Child=null;
            if(destination!=null)destination.Child=this;
            if(destination!=null && original!=IntPtr.Zero && original!=_output)
                throw new InvalidOperationException("Native mirror handle changed.");
        }
        catch
        {
            if(destination!=null && ReferenceEquals(destination.Child,this))destination.Child=null;
            if(previous!=null && previous.Child==null && Parent==null)previous.Child=this;
            throw;
        }
    }

    // 크기가 달라질 때 이전 영상 영역을 새 크기로 복사하지 않는다.
    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (hwnd == _output && hwnd != IntPtr.Zero)
        {
            if (msg == WindowPositionChanging && lParam != IntPtr.Zero)
            {
                // WINDOWPOS: HWND 두 개, 좌표와 크기 네 개 다음에 UINT flags가 온다.
                int offset = IntPtr.Size * 2 + sizeof(int) * 4;
                int flags = Marshal.ReadInt32(lParam, offset);
                if ((flags & NoSize) == 0)
                    Marshal.WriteInt32(lParam, offset, flags | NoCopyBits);
            }
            else if (msg == EraseBackground && wParam != IntPtr.Zero &&
                GetClientRect(hwnd, out var rect) && FillRect(wParam, ref rect, GetStockObject(4)) != 0)
            {
                // WS_CLIPCHILDREN으로 디코더 자식 창을 제외하고 노출된 바탕만 검게 칠한다.
                handled = true;
                return (IntPtr)1;
            }
        }
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ClientRect31Z
    {
        internal int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetClientRect(IntPtr hwnd, out ClientRect31Z rect);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int FillRect(IntPtr dc, ref ClientRect31Z rect, IntPtr brush);
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern IntPtr GetStockObject(int index);

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        var window=CreateWindowExW(0,"STATIC","",ChildVisibleClipChildren,
            0,0,0,0,hwndParent.Handle,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(window==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        _output=window;
        try
        {
            Hook(Player);
            return new HandleRef(this,window);
        }
        catch
        {
            _output=IntPtr.Zero;
            DestroyWindow(window);
            throw;
        }
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        try { if(_output==hwnd.Handle)Unhook(Player); }
        finally
        {
            _output=IntPtr.Zero;
            if(hwnd.Handle!=IntPtr.Zero)DestroyWindow(hwnd.Handle);
        }
    }

    [DllImport("user32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, SetLastError=true)]
    private static extern IntPtr CreateWindowExW(uint extended,string className,string title,
        uint styles,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32.dll", ExactSpelling=true)]
    private static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32.dll", ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);
}
