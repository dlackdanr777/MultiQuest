using System.IO;
using System.Windows;
using LibVLCSharp.Shared;
using LibVLCSharp.WPF;

namespace MultiQuest_Management;

internal sealed class IntegrationVideoProbeWindow : Window
{
    public IntegrationVideoProbeWindow(
        LibVLC libVlc,
        QuestAgentInfo agent,
        RtspQualityManager qualityManager,
        RtspOperationProfile profile)
    {
        DeviceId = agent.DeviceId;
        Tile = new RtspTileViewModel(
            libVlc,
            agent,
            qualityManager,
            disableHardwareDecoding: true,
            profile,
            snapshotDirectory:
                Path.Combine(
                    IntegrationTestRuntime.DataRoot,
                    "Video",
                    "Snapshots",
                    agent.DeviceId));
        var videoView = new VideoView
        {
            MediaPlayer = Tile.MediaPlayer
        };
        Tile.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName ==
                nameof(RtspTileViewModel.MediaPlayer))
            {
                videoView.MediaPlayer =
                    Tile.MediaPlayer;
            }
        };

        Width = 320;
        Height = 180;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Opacity = 0.01;
        Left = 0;
        Top = 0;
        Content = videoView;
    }

    public string DeviceId { get; }
    public RtspTileViewModel Tile { get; }

    public void Start(int activeStreamCount)
    {
        Show();
        Tile.Start(activeStreamCount);
    }

    protected override void OnClosed(EventArgs e)
    {
        Tile.Dispose();
        base.OnClosed(e);
    }
}
