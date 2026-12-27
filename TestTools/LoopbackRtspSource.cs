using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace MultiQuest.TestTools;

public sealed record LocalVideoProfile(
    string Name,
    int Width,
    int Height,
    int FramesPerSecond,
    int BitrateKbps)
{
    public static LocalVideoProfile Default =>
        Parse("640x360-12");

    public static LocalVideoProfile Parse(string value)
    {
        string normalized =
            (value ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            "800x448-8" => new("800x448-8",800,448,8,800),
            "480x270-10" =>
                new("480x270-10", 480, 270, 10, 600),
            "640x360-12" =>
                new("640x360-12", 640, 360, 12, 900),
            "960x540-10" =>
                new("960x540-10", 960, 540, 10, 1500),
            "1280x720-12" => new("1280x720-12",1280,720,12,2500),
            "960x540-15" =>
                new("960x540-15", 960, 540, 15, 1800),
            _ => throw new ArgumentException(
                "지원하지 않는 로컬 영상 프로필입니다.",
                nameof(value))
        };
    }
}

public sealed class LoopbackRtspSourceOptions
{
    public required int RtspPort { get; init; }
    public required int RtpPort { get; init; }
    public required string SourceId { get; init; }
    public bool TestDarkInterval { get; init; }
    public int Generation { get; init; } = 1;
    public LocalVideoProfile Profile { get; init; } =
        LocalVideoProfile.Default;
    public string FfmpegPath { get; init; } = string.Empty;
    public string OutputDirectory { get; init; } = string.Empty;
}

public sealed class LoopbackRtspSource : IAsyncDisposable
{
    private readonly LoopbackRtspSourceOptions _options;
    private readonly ConcurrentDictionary<
        string,
        RtspClientSession> _sessions =
            new(StringComparer.Ordinal);
    private readonly object _encoderLock = new();
    private readonly object _errorLock = new();
    private readonly List<string> _encoderTail = [];
    private readonly object _parameterSetLock = new();
    private TaskCompletionSource _parameterSetsReady =
        NewParameterSetsReady();
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _encoderLifetime;
    private TcpListener? _listener;
    private Process? _encoder;
    private Task? _acceptTask;
    private Task? _encodedTask;
    private Task? _writerTask;
    private Task? _stderrTask;
    private string _sdp = string.Empty;
    private string _lastError = string.Empty;
    private long _encodedFrameCount;
    private long _publishedFrameCount;
    private long _publishedIdrs;
    private long _lastIdrTick = -1;
    public long PublishedIdrs => Interlocked.Read(ref _publishedIdrs);
    public long LastIdrTick => Interlocked.Read(ref _lastIdrTick);
    private long _playRequestCount;
    private long _lastFrameAtUtcMilliseconds;
    private long _lastRtcpKeepAliveTick = -1;
    private long _lastStaticReplayTick = -1;
    private byte[]? _cachedKeyframe;
    private int _generation;
    private int _publishing = 1;
    private int _acceptingConnections = 1;
    private string _spsBase64 = string.Empty;
    private string _ppsBase64 = string.Empty;
    private int _rtpSequence;
    private int _rtpTimestamp;
    private uint _rtpSsrc;

    public LoopbackRtspSource(
        LoopbackRtspSourceOptions options)
    {
        _options = options ??
            throw new ArgumentNullException(nameof(options));
        if (
            options.RtspPort is <= 0 or > 65535 ||
            options.RtpPort is <= 0 or > 65535 ||
            options.RtspPort == options.RtpPort)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "RTSP와 RTP 포트는 유효하고 서로 달라야 합니다.");
        }
        if (string.IsNullOrWhiteSpace(options.SourceId))
        {
            throw new ArgumentException(
                "SourceId가 필요합니다.",
                nameof(options));
        }

        _generation = options.Generation;
    }

    public string Url =>
        $"rtsp://127.0.0.1:{_options.RtspPort}/live/{_generation}";
    public string Host => "127.0.0.1";
    public int RtspPort => _options.RtspPort;
    public int RtpPort => _options.RtpPort;
    private long _darkWrites, _postDarkWrites;
    public long DarkWrites => Interlocked.Read(ref _darkWrites);
    public long PostDarkWrites => Interlocked.Read(ref _postDarkWrites);

    public int Generation =>
        Volatile.Read(ref _generation);
    public long EncodedFrameCount =>
        Interlocked.Read(ref _encodedFrameCount);
    public long PublishedFrameCount =>
        Interlocked.Read(ref _publishedFrameCount);
    public long PlayRequestCount =>
        Interlocked.Read(ref _playRequestCount);
    public long LastFrameAtUtcMilliseconds =>
        Interlocked.Read(ref _lastFrameAtUtcMilliseconds);
    public int ActiveClientCount =>
        _sessions.Count(
            pair => pair.Value.IsPlaying);
    public bool IsPublishing =>
        Volatile.Read(ref _publishing) == 1;
    public bool IsAcceptingConnections =>
        Volatile.Read(ref _acceptingConnections) == 1;
    public int EncoderProcessId =>
        _encoder?.HasExited == false
            ? _encoder.Id
            : 0;
    public IReadOnlyList<string> EncoderTail
    {
        get
        {
            lock (_errorLock)
                return [.. _encoderTail];
        }
    }

    public string LastError
    {
        get
        {
            lock (_errorLock)
                return _lastError;
        }
    }

    public async Task StartAsync(
        CancellationToken cancellationToken = default)
    {
        if (_listener != null)
            return;

        string ffmpegPath = ResolveFfmpegPath();
        string outputDirectory =
            string.IsNullOrWhiteSpace(_options.OutputDirectory)
                ? Path.Combine(
                    Path.GetTempPath(),
                    "MultiQuest-LocalRtsp",
                    _options.RtspPort.ToString(
                        CultureInfo.InvariantCulture))
                : _options.OutputDirectory;
        Directory.CreateDirectory(outputDirectory);

        _lifetime =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
        _rtpSequence =
            SourceHash(_options.SourceId) &
            0xffff;
        _rtpTimestamp =
            SourceHash(
                _options.SourceId);
        _rtpSsrc =
            (uint)SourceHash(
                _options.SourceId +
                ":ssrc");
        _listener =
            new TcpListener(
                IPAddress.Loopback,
                _options.RtspPort);
        _listener.Start();

        _acceptTask = AcceptLoopAsync(_lifetime.Token);
        await StartEncoderAsync(
            ffmpegPath,
            outputDirectory,
            cancellationToken);
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? lifetime =
            _lifetime;
        if (lifetime == null)
            return;

        lifetime.Cancel();
        await StopEncoderAsync();
        _listener?.Stop();

        foreach (RtspClientSession session in
                 _sessions.Values)
        {
            await session.DisposeAsync();
        }
        _sessions.Clear();

        Task?[] owned =
        [
            _acceptTask,
            _encodedTask
        ];
        foreach (Task? task in owned)
        {
            if (task == null)
                continue;
            try
            {
                await task.WaitAsync(
                    TimeSpan.FromSeconds(3));
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
            }
        }

        lifetime.Dispose();
        _lifetime = null;
        _listener = null;
        _acceptTask = null;
        _encodedTask = null;
    }

    public void SetPublishing(bool publishing)
    {
        Interlocked.Exchange(
            ref _publishing,
            publishing ? 1 : 0);
    }

    public void SetAcceptingConnections(bool accepting)
    {
        Interlocked.Exchange(
            ref _acceptingConnections,
            accepting ? 1 : 0);
    }

    public void SetGeneration(int generation)
    {
        if (generation <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(generation));
        Interlocked.Exchange(
            ref _generation,
            generation);
    }

    public async Task DisconnectClientsAsync()
    {
        RtspClientSession[] sessions =
            _sessions.Values.ToArray();
        foreach (RtspClientSession session in sessions)
        {
            if (_sessions.TryRemove(
                    session.Id,
                    out _))
            {
                await session.DisposeAsync();
            }
        }
    }

    public async Task RestartEncoderAsync(
        CancellationToken cancellationToken = default)
    {
        if (_lifetime == null)
            return;
        string ffmpegPath = ResolveFfmpegPath();
        string outputDirectory =
            string.IsNullOrWhiteSpace(_options.OutputDirectory)
                ? Path.Combine(
                    Path.GetTempPath(),
                    "MultiQuest-LocalRtsp",
                    _options.RtspPort.ToString(
                        CultureInfo.InvariantCulture))
                : _options.OutputDirectory;
        await StopEncoderAsync();
        Interlocked.Exchange(ref _encodedFrameCount, 0);
        Interlocked.Exchange(ref _publishedFrameCount, 0);
        Interlocked.Exchange(ref _publishedIdrs, 0);
        Interlocked.Exchange(ref _lastIdrTick, -1);
        await StartEncoderAsync(
            ffmpegPath,
            outputDirectory,
            cancellationToken);
    }

    public ValueTask DisposeAsync() =>
        new(StopAsync());

    private string ResolveFfmpegPath()
    {
        string path = _options.FfmpegPath;
        if (!string.IsNullOrWhiteSpace(path) &&
            File.Exists(path))
        {
            return Path.GetFullPath(path);
        }

        if (!MediaToolResolver.TryResolve(
                "ffmpeg",
                out path))
        {
            throw new FileNotFoundException(
                "로컬 RTSP 인코더를 찾지 못했습니다. " +
                "MQ_FFMPEG_PATH 또는 TestTools\\LocalTools\\ffmpeg.exe를 확인하세요.");
        }

        return path;
    }

    private async Task StartEncoderAsync(
        string ffmpegPath,
        string outputDirectory,
        CancellationToken cancellationToken)
    {
        lock (_encoderLock)
        {
            if (_encoder?.HasExited == false)
                return;
        }
        lock (_parameterSetLock)
        {
            _spsBase64 = string.Empty;
            _ppsBase64 = string.Empty;
            _parameterSetsReady =
                NewParameterSetsReady();
        }

        Directory.CreateDirectory(outputDirectory);
        ProcessStartInfo startInfo =
            new()
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = outputDirectory
            };
        LocalVideoProfile profile =
            _options.Profile;
        string keyFrameInterval =
            profile.FramesPerSecond
                .ToString(
                    CultureInfo.InvariantCulture);
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("warning");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("rawvideo");
        startInfo.ArgumentList.Add("-pixel_format");
        startInfo.ArgumentList.Add("yuv420p");
        startInfo.ArgumentList.Add("-video_size");
        startInfo.ArgumentList.Add(
            $"{profile.Width}x{profile.Height}");
        startInfo.ArgumentList.Add("-framerate");
        startInfo.ArgumentList.Add(
            profile.FramesPerSecond.ToString(
                CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add("pipe:0");
        startInfo.ArgumentList.Add("-an");
        startInfo.ArgumentList.Add("-c:v");
        startInfo.ArgumentList.Add("libx264");
        startInfo.ArgumentList.Add("-preset");
        startInfo.ArgumentList.Add("ultrafast");
        startInfo.ArgumentList.Add("-tune");
        startInfo.ArgumentList.Add("zerolatency");
        startInfo.ArgumentList.Add("-pix_fmt");
        startInfo.ArgumentList.Add("yuv420p");
        startInfo.ArgumentList.Add("-g");
        startInfo.ArgumentList.Add(keyFrameInterval);
        startInfo.ArgumentList.Add("-x264-params");
        startInfo.ArgumentList.Add(
            $"keyint={keyFrameInterval}:" +
            $"min-keyint={keyFrameInterval}:" +
            "scenecut=0:bframes=0:" +
            "repeat-headers=1:slices=1:" +
            "threads=1:lookahead_threads=1");
        startInfo.ArgumentList.Add("-b:v");
        startInfo.ArgumentList.Add(
            $"{profile.BitrateKbps}k");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("h264");
        startInfo.ArgumentList.Add("pipe:1");

        Process process =
            Process.Start(startInfo) ??
            throw new InvalidOperationException(
                "FFmpeg 인코더를 시작하지 못했습니다.");
        lock (_encoderLock)
            _encoder = process;
        _encoderLifetime =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
        _stderrTask = ReadStderrAsync(
            process,
            _encoderLifetime.Token);
        _encodedTask = ReadEncodedStreamAsync(
            process.StandardOutput.BaseStream,
            _encoderLifetime.Token);
        _writerTask = WriteFramesAsync(
            process,
            profile,
            _encoderLifetime.Token);

        try
        {
            if (process.HasExited)
            {
                string detail = string.Join(
                    " | ",
                    EncoderTail.TakeLast(6));
                throw new InvalidOperationException(
                    $"FFmpeg 인코더가 종료되었습니다. code={process.ExitCode}; {detail}");
            }
            await _parameterSetsReady
                .Task
                .WaitAsync(
                    TimeSpan.FromSeconds(10))
                .WaitAsync(
                    cancellationToken);
            _sdp = BuildRtspSdp();
            return;
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(
                "FFmpeg H264 SPS/PPS 수신 시간이 제한을 초과했습니다.");
        }
    }

    private async Task StopEncoderAsync()
    {
        Process? process;
        CancellationTokenSource? lifetime;
        lock (_encoderLock)
        {
            process = _encoder;
            _encoder = null;
            lifetime = _encoderLifetime;
            _encoderLifetime = null;
        }

        lifetime?.Cancel();
        if (process == null)
            return;

        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        try
        {
            await process
                .WaitForExitAsync(
                    CancellationToken.None)
                .WaitAsync(
                    TimeSpan.FromSeconds(2));
        }
        catch (TimeoutException)
        {
            if (!process.HasExited)
                process.Kill(
                    entireProcessTree: true);
            await process
                .WaitForExitAsync(
                    CancellationToken.None);
        }
        finally
        {
            lifetime?.Dispose();
            process.Dispose();
        }
    }

    private async Task AcceptLoopAsync(
        CancellationToken cancellationToken)
    {
        TcpListener? listener = _listener;
        if (listener == null)
            return;
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client =
                    await listener.AcceptTcpClientAsync(
                        cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = HandleClientSafelyAsync(
                client,
                cancellationToken);
        }
    }

    private async Task HandleClientSafelyAsync(
        TcpClient client,
        CancellationToken cancellationToken)
    {
        try
        {
            await HandleClientAsync(
                client,
                cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (IOException)
        {
        }
        catch (SocketException)
        {
        }
        catch (Exception ex)
        {
            RecordError(
                $"RTSP client error: {ex.Message}");
        }
    }

    private async Task HandleClientAsync(
        TcpClient client,
        CancellationToken cancellationToken)
    {
        client.NoDelay = true;
        NetworkStream stream =
            client.GetStream();
        var reader =
            new RtspInputReader(stream);
        RtspClientSession? session = null;
        try
        {
            while (
                !cancellationToken.IsCancellationRequested)
            {
                RtspRequest? request =
                    await ReadRequestAsync(
                        reader,
                        cancellationToken);
                if (request == null)
                    break;

                switch (request.Method)
                {
                    case "OPTIONS":
                        await WriteClientControlAsync(
                            session,
                            stream,
                            BuildResponse(
                                request,
                                200,
                                "Public: OPTIONS, DESCRIBE, SETUP, PLAY, PAUSE, TEARDOWN\r\n"),
                            cancellationToken);
                        break;
                    case "DESCRIBE":
                        if (!IsAcceptingConnections)
                        {
                            await WriteClientControlAsync(
                                session,
                                stream,
                                BuildResponse(
                                    request,
                                    503),
                                cancellationToken);
                            break;
                        }
                                        byte[] sdp =
                                            Encoding.UTF8.GetBytes(
                                                _sdp);
                        await WriteClientControlAsync(
                            session,
                            stream,
                            BuildResponse(
                                request,
                                200,
                                "Content-Base: " +
                                    $"{Url}/\r\n" +
                                "Content-Type: " +
                                    "application/sdp\r\n" +
                                $"Content-Length: {sdp.Length}\r\n",
                                sdp),
                            cancellationToken);
                        break;
                    case "SETUP":
                        session =
                            new RtspClientSession(
                                stream,
                                request.Target);
                        if (!_sessions.TryAdd(
                                session.Id,
                                session))
                        {
                            await session.DisposeAsync();
                            session = null;
                            await WriteClientControlAsync(
                                session,
                                stream,
                                BuildResponse(
                                    request,
                                    500),
                                cancellationToken);
                            break;
                        }
                        await WriteClientControlAsync(
                            session,
                            stream,
                            BuildResponse(
                                request,
                                200,
                                "Transport: " +
                                    "RTP/AVP/TCP;unicast;" +
                                    "interleaved=0-1\r\n" +
                                $"Session: {session.Id};timeout=60\r\n"),
                            cancellationToken);
                        break;
                    case "PLAY":
                        if (session == null)
                        {
                            await WriteClientControlAsync(
                                session,
                                stream,
                                BuildResponse(
                                    request,
                                    454),
                                cancellationToken);
                            break;
                        }
                        int sequence =
                            Volatile.Read(
                                ref _rtpSequence);
                        uint timestamp =
                            unchecked(
                                (uint)
                                Volatile.Read(
                                    ref _rtpTimestamp));
                        string seq =
                            unchecked(
                                (ushort)sequence)
                                .ToString(
                                CultureInfo.InvariantCulture);
                        await WriteClientControlAsync(
                            session,
                            stream,
                            BuildResponse(
                                request,
                                200,
                                "Range: npt=0.000-\r\n" +
                                $"Session: {session.Id}\r\n" +
                                "RTP-Info: url=" +
                                    $"{request.Target}/trackID=0;" +
                                    $"seq={seq};rtptime={timestamp}\r\n"),
                            cancellationToken);
                        session.Play();
                        Interlocked.Increment(
                            ref _playRequestCount);
                        break;
                    case "PAUSE":
                        session?.Pause();
                        await WriteClientControlAsync(
                            session,
                            stream,
                            BuildResponse(
                                request,
                                200,
                                session == null
                                    ? string.Empty
                                    : $"Session: {session.Id}\r\n"),
                            cancellationToken);
                        break;
                    case "TEARDOWN":
                        RtspClientSession? teardown =
                            null;
                        if (session != null)
                            _sessions.TryRemove(
                                session.Id,
                                out teardown);
                        await WriteClientControlAsync(
                            session,
                            stream,
                            BuildResponse(
                                request,
                                200,
                                session == null
                                    ? string.Empty
                                    : $"Session: {session.Id}\r\n"),
                            cancellationToken);
                        if (teardown != null)
                            await teardown
                                .DisposeAsync();
                        return;
                    case "GET_PARAMETER":
                        await WriteClientControlAsync(
                            session,
                            stream,
                            BuildResponse(
                                request,
                                200,
                                session == null
                                    ? string.Empty
                                    : $"Session: {session.Id}\r\n"),
                            cancellationToken);
                        break;
                    default:
                        await WriteControlAsync(
                            stream,
                            BuildResponse(
                                request,
                                405,
                                "Allow: OPTIONS, DESCRIBE, SETUP, PLAY, PAUSE, TEARDOWN\r\n"),
                            cancellationToken);
                        break;
                }
            }
        }
        finally
        {
            if (
                session != null &&
                _sessions.TryRemove(
                    session.Id,
                    out _))
            {
                await session.DisposeAsync();
            }
            client.Dispose();
        }
    }

    private async Task ReadEncodedStreamAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        var buffered = new List<byte>(128 * 1024);
        byte[] readBuffer = new byte[64 * 1024];
        try
        {
            while (
                !cancellationToken.IsCancellationRequested)
            {
                int read =
                    await stream.ReadAsync(
                        readBuffer,
                        cancellationToken);
                if (read <= 0)
                    break;
                buffered.AddRange(
                    readBuffer.AsSpan(
                        0,
                        read).ToArray());
                while (TryExtractNal(
                           buffered,
                           out byte[] nal))
                {
                    ForwardNalUnit(nal);
                }
            }
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static bool TryExtractNal(
        List<byte> buffered,
        out byte[] nal)
    {
        nal = Array.Empty<byte>();
        int first =
            FindStartCode(
                buffered,
                0,
                out int firstLength);
        if (first < 0)
            return false;
        if (first > 0)
            buffered.RemoveRange(0, first);
        int next =
            FindStartCode(
                buffered,
                firstLength,
                out _);
        if (next < 0)
            return false;

        nal = buffered
            .GetRange(
                firstLength,
                next - firstLength)
            .ToArray();
        buffered.RemoveRange(0, next);
        return true;
    }

    private static int FindStartCode(
        List<byte> buffer,
        int start,
        out int length)
    {
        length = 0;
        for (
            int index = start;
            index + 2 < buffer.Count;
            index++)
        {
            if (
                buffer[index] == 0 &&
                buffer[index + 1] == 0)
            {
                if (
                    index + 3 < buffer.Count &&
                    buffer[index + 2] == 0 &&
                    buffer[index + 3] == 1)
                {
                    length = 4;
                    return index;
                }
                if (buffer[index + 2] == 1)
                {
                    length = 3;
                    return index;
                }
            }
        }

        return -1;
    }

    private void ForwardNalUnit(byte[] nal)
    {
        if (nal.Length == 0)
            return;
        RecordParameterSets(nal);
        int nalType = nal[0] & 0x1f;
        bool frameEnd =
            nalType is >= 1 and <= 5;
        if (frameEnd)
        {
            Interlocked.Increment(
                ref _encodedFrameCount);
            if (IsPublishing)
            {
                // This encoder is explicitly configured with slices=1.
                if (nalType == 5)
                {
                    Volatile.Write(ref _cachedKeyframe, (byte[])nal.Clone());
                    Interlocked.Exchange(ref _lastIdrTick, Environment.TickCount64);
                    Interlocked.Increment(ref _publishedIdrs);
                }
                Interlocked.Increment(
                    ref _publishedFrameCount);
                Interlocked.Exchange(
                    ref _lastFrameAtUtcMilliseconds,
                    DateTimeOffset.UtcNow
                        .ToUnixTimeMilliseconds());
            }
        }

        if (!IsPublishing)
        {
            ForwardRtcpKeepAliveIfDue();
            ForwardStaticKeyframeIfDue();
            return;
        }
        ForwardRtpNal(nal, frameEnd);
    }

    private void ForwardRtpNal(byte[] nal, bool frameEnd)
    {
        const int maxPayload = 1200;
        if (nal.Length <= maxPayload)
        {
            ForwardRtpPacket(
                nal,
                frameEnd);
            return;
        }

        byte nalHeader = nal[0];
        byte fuIndicator =
            (byte)((nalHeader & 0xe0) | 28);
        byte nalUnitType =
            (byte)(nalHeader & 0x1f);
        int offset = 1;
        bool first = true;
        while (offset < nal.Length)
        {
            int remaining =
                nal.Length - offset;
            int chunk =
                Math.Min(
                    maxPayload - 2,
                    remaining);
            bool last =
                offset + chunk >=
                nal.Length;
            byte[] payload =
                new byte[chunk + 2];
            payload[0] = fuIndicator;
            payload[1] =
                (byte)(
                    nalUnitType |
                    (first ? 0x80 : 0) |
                    (last ? 0x40 : 0));
            Array.Copy(
                nal,
                offset,
                payload,
                2,
                chunk);
            ForwardRtpPacket(
                payload,
                last && frameEnd);
            offset += chunk;
            first = false;
        }
    }

    private void ForwardStaticKeyframeIfDue()
    {
        long now = Environment.TickCount64;
        long previous = Interlocked.Read(ref _lastStaticReplayTick);
        if (previous >= 0 && now - previous < 500)
            return;
        byte[]? keyframe = Volatile.Read(ref _cachedKeyframe);
        if (keyframe == null)
            return;
        Interlocked.Exchange(ref _lastStaticReplayTick, now);
        ForwardRtpNal(keyframe, true);
    }

    private void ForwardRtcpKeepAliveIfDue()
    {
        long now = Environment.TickCount64;
        long previous = Interlocked.Read(ref _lastRtcpKeepAliveTick);
        if (previous >= 0 && now - previous < 500)
            return;
        Interlocked.Exchange(ref _lastRtcpKeepAliveTick, now);

        byte[] packet = new byte[32];
        packet[0] = (byte)'$';
        packet[1] = 1;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2, 2), 28);
        packet[4] = 0x80;
        packet[5] = 200;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6, 2), 6);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8, 4), 0x4D514352);
        ulong seconds =
            (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds() +
            2_208_988_800UL;
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(12, 4), (uint)seconds);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(16, 4), 0);
        BinaryPrimitives.WriteUInt32BigEndian(
            packet.AsSpan(20, 4),
            unchecked((uint)(
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 90)));
        foreach (RtspClientSession session in _sessions.Values)
        {
            if (session.IsPlaying)
                session.TryEnqueue(packet);
        }
    }

    private void ForwardRtpPacket(
        byte[] payload,
        bool marker)
    {
        byte[] packet =
            new byte[payload.Length + 12];
        packet[0] = 0x80;
        packet[1] =
            (byte)(
                96 |
                (marker ? 0x80 : 0));
        int sequenceValue =
            Interlocked.Increment(
                ref _rtpSequence) -
            1;
        ushort sequence =
            unchecked(
                (ushort)sequenceValue);
        WriteNetworkUInt16(
            packet,
            2,
            sequence);
        uint timestamp =
            unchecked(
                (uint)
                Volatile.Read(
                    ref _rtpTimestamp));
        WriteNetworkUInt32(
            packet,
            4,
            timestamp);
        WriteNetworkUInt32(
            packet,
            8,
            _rtpSsrc);
        payload.CopyTo(
            packet.AsSpan(12));

        if (marker)
        {
            uint next =
                (uint)(90_000 /
                    _options.Profile
                        .FramesPerSecond);
            unchecked
            {
                Interlocked.Add(
                    ref _rtpTimestamp,
                    (int)next);
            }
        }

        byte[] envelope =
            new byte[packet.Length + 4];
        envelope[0] = (byte)'$';
        envelope[1] = 0;
        envelope[2] =
            (byte)(packet.Length >> 8);
        envelope[3] =
            (byte)packet.Length;
        packet.CopyTo(
            envelope.AsSpan(4));

        foreach (RtspClientSession session in
                 _sessions.Values)
        {
            if (session.IsPlaying)
                session.TryEnqueue(
                    envelope);
        }
    }

    private static void WriteNetworkUInt16(
        byte[] target,
        int offset,
        ushort value)
    {
        target[offset] =
            (byte)(value >> 8);
        target[offset + 1] =
            (byte)value;
    }

    private static void WriteNetworkUInt32(
        byte[] target,
        int offset,
        uint value)
    {
        target[offset] =
            (byte)(value >> 24);
        target[offset + 1] =
            (byte)(value >> 16);
        target[offset + 2] =
            (byte)(value >> 8);
        target[offset + 3] =
            (byte)value;
    }

    private async Task WriteFramesAsync(
        Process process,
        LocalVideoProfile profile,
        CancellationToken cancellationToken)
    {
        var generator =
            new LocalVideoFrameGenerator(
                profile.Width,
                profile.Height,
                _options.SourceId);
        Stream input = process.StandardInput.BaseStream;
        using var timer =
            new PeriodicTimer(
                TimeSpan.FromMilliseconds(
                    1000d / profile.FramesPerSecond));
        long frameNumber = 0;
        var timeline = Stopwatch.StartNew();
        byte[]? black = null;
        if (_options.TestDarkInterval)
        {
            int area = profile.Width * profile.Height;
            black = new byte[area + area / 2];
            Array.Fill(black,(byte)16,0,area);
            Array.Fill(black,(byte)128,area,area / 2);
        }
        while (
            !cancellationToken.IsCancellationRequested &&
            !process.HasExited)
        {
            double seconds = timeline.Elapsed.TotalSeconds;
            bool inject = black != null && seconds is >= 50 and < 195;
            ReadOnlyMemory<byte> frame =
                inject
                    ? new ReadOnlyMemory<byte>(black!)
                    : generator.CreateFrame(
                    frameNumber++,
                    Generation);
            await input.WriteAsync(
                frame,
                cancellationToken);
            await input.FlushAsync(
                cancellationToken);
            if (inject) Interlocked.Increment(ref _darkWrites);
            else if (black != null && seconds >= 195) Interlocked.Increment(ref _postDarkWrites);
            if (!await timer.WaitForNextTickAsync(
                    cancellationToken))
            {
                break;
            }
        }
    }

    private async Task ReadStderrAsync(
        Process process,
        CancellationToken cancellationToken)
    {
        try
        {
            while (
                !cancellationToken.IsCancellationRequested)
            {
                string? line =
                    await process
                        .StandardError
                        .ReadLineAsync(
                            cancellationToken);
                if (line == null)
                    break;
                lock (_errorLock)
                {
                    _encoderTail.Add(line);
                    if (_encoderTail.Count > 100)
                        _encoderTail.RemoveAt(0);
                    if (line.Contains(
                            "error",
                            StringComparison.OrdinalIgnoreCase) ||
                        line.Contains(
                            "failed",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        _lastError = line;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static async Task<RtspRequest?> ReadRequestAsync(
        RtspInputReader reader,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            int leading =
                await reader.PeekByteAsync(
                    cancellationToken);
            if (leading < 0)
                return null;
            if (leading != '$')
                break;
            await reader.SkipInterleavedFrameAsync(
                cancellationToken);
        }
        string? requestLine =
            await reader.ReadLineAsync(
                cancellationToken);
        if (string.IsNullOrWhiteSpace(requestLine))
            return null;
        string[] parts =
            requestLine.Split(' ', 3);
        if (parts.Length < 2)
            return null;
        var headers =
            new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            string? line =
                await reader.ReadLineAsync(
                    cancellationToken);
            if (line == null || line.Length == 0)
                break;
            string[] header =
                line.Split(':', 2);
            if (header.Length == 2)
                headers[header[0].Trim()] =
                    header[1].Trim();
        }

        return new RtspRequest(
            parts[0].ToUpperInvariant(),
            parts[1],
            headers);
    }

    private static async Task WriteControlAsync(
        NetworkStream stream,
        byte[] response,
        CancellationToken cancellationToken)
    {
        await stream.WriteAsync(
            response,
            cancellationToken);
        await stream.FlushAsync(
            cancellationToken);
    }

    private static Task WriteClientControlAsync(
        RtspClientSession? session,
        NetworkStream stream,
        byte[] response,
        CancellationToken cancellationToken) =>
        session == null
            ? WriteControlAsync(
                stream,
                response,
                cancellationToken)
            : session.WriteControlAsync(
                response,
                cancellationToken);

    private static byte[] BuildResponse(
        RtspRequest request,
        int status,
        string headers = "",
        byte[]? body = null)
    {
        body ??= Array.Empty<byte>();
        string reason =
            status switch
            {
                200 => "OK",
                204 => "No Content",
                400 => "Bad Request",
                405 => "Method Not Allowed",
                454 => "Session Not Found",
                500 => "Internal Server Error",
                503 => "Service Unavailable",
                _ => "RTSP"
            };
        string cseq =
            request.Headers.TryGetValue(
                "CSeq",
                out string? value)
                ? $"CSeq: {value}\r\n"
                : string.Empty;
        string head =
            $"RTSP/1.0 {status} {reason}\r\n" +
            cseq +
            headers +
            "Server: MultiQuest-LocalRTSP\r\n" +
            $"Date: {DateTimeOffset.UtcNow:R}\r\n" +
            (body.Length > 0
                ? $"Content-Length: {body.Length}\r\n"
                : "Content-Length: 0\r\n") +
            "\r\n";
        byte[] prefix =
            Encoding.UTF8.GetBytes(head);
        byte[] result =
            new byte[prefix.Length + body.Length];
        prefix.CopyTo(result, 0);
        body.CopyTo(result, prefix.Length);
        return result;
    }

    private string BuildRtspSdp()
    {
        string sps;
        string pps;
        lock (_parameterSetLock)
        {
            sps = _spsBase64;
            pps = _ppsBase64;
        }
        if (sps.Length == 0 || pps.Length == 0)
            throw new InvalidOperationException(
                "H264 SPS/PPS가 아직 준비되지 않았습니다.");
        byte[] spsBytes =
            Convert.FromBase64String(sps);
        string profileLevel =
            spsBytes.Length >= 4
                ? Convert
                    .ToHexString(
                        spsBytes
                            .AsSpan(
                                1,
                                3))
                    .ToLowerInvariant()
                : "42e01f";
        return
            "v=0\r\n" +
            "o=- 0 0 IN IP4 127.0.0.1\r\n" +
            "s=MultiQuest Local RTSP\r\n" +
            "c=IN IP4 127.0.0.1\r\n" +
            "t=0 0\r\n" +
            "a=control:*\r\n" +
            "m=video 0 RTP/AVP 96\r\n" +
            "a=rtpmap:96 H264/90000\r\n" +
            "a=fmtp:96 packetization-mode=1;" +
                $"profile-level-id={profileLevel};" +
                $"sprop-parameter-sets={sps},{pps}\r\n" +
            "a=control:trackID=0\r\n";
    }

    private void RecordParameterSets(
        ReadOnlySpan<byte> payload)
    {
        if (payload.Length == 0)
            return;
        int nalType = payload[0] & 0x1f;
        if (nalType is 7 or 8)
        {
            StoreParameterSet(
                nalType,
                payload);
            return;
        }
        if (nalType != 24 ||
            payload.Length < 4)
        {
            return;
        }

        int offset = 1;
        while (offset + 2 <= payload.Length)
        {
            int length =
                payload[offset] << 8 |
                payload[offset + 1];
            offset += 2;
            if (
                length <= 0 ||
                offset + length >
                    payload.Length)
            {
                return;
            }
            ReadOnlySpan<byte> nal =
                payload.Slice(
                    offset,
                    length);
            int nestedType =
                nal[0] & 0x1f;
            if (nestedType is 7 or 8)
                StoreParameterSet(
                    nestedType,
                    nal);
            offset += length;
        }
    }

    private void StoreParameterSet(
        int nalType,
        ReadOnlySpan<byte> payload)
    {
        string encoded =
            Convert.ToBase64String(
                payload);
        bool ready;
        lock (_parameterSetLock)
        {
            if (nalType == 7)
                _spsBase64 = encoded;
            else
                _ppsBase64 = encoded;
            ready =
                _spsBase64.Length > 0 &&
                _ppsBase64.Length > 0;
        }
        if (ready)
            _parameterSetsReady
                .TrySetResult();
    }

    private static TaskCompletionSource
        NewParameterSetsReady() =>
        new(
            TaskCreationOptions
                .RunContinuationsAsynchronously);

    private static int SourceHash(string value)
    {
        unchecked
        {
            return value.Aggregate(
                17,
                (current, character) =>
                    current * 31 +
                    character);
        }
    }

    private void RecordError(string error)
    {
        lock (_errorLock)
        {
            _lastError = error;
            _encoderTail.Add(error);
            if (_encoderTail.Count > 100)
                _encoderTail.RemoveAt(0);
        }
    }

    private sealed record RtspRequest(
        string Method,
        string Target,
        IReadOnlyDictionary<string, string> Headers);

    private sealed class RtspInputReader
    {
        private const int MaxLineLength = 16 * 1024;
        private readonly NetworkStream _stream;
        private readonly byte[] _buffer =
            new byte[4096];
        private int _position;
        private int _length;

        public RtspInputReader(NetworkStream stream)
        {
            _stream = stream;
        }

        public async ValueTask<int> PeekByteAsync(
            CancellationToken cancellationToken)
        {
            if (
                _position >= _length &&
                !await FillAsync(cancellationToken))
            {
                return -1;
            }
            return _buffer[_position];
        }

        public async ValueTask<int> ReadByteAsync(
            CancellationToken cancellationToken)
        {
            int value =
                await PeekByteAsync(
                    cancellationToken);
            if (value >= 0)
                _position++;
            return value;
        }

        public async Task<string?> ReadLineAsync(
            CancellationToken cancellationToken)
        {
            var bytes =
                new List<byte>(256);
            while (true)
            {
                int value =
                    await ReadByteAsync(
                        cancellationToken);
                if (value < 0)
                    return bytes.Count == 0
                        ? null
                        : Encoding.ASCII.GetString(
                            bytes.ToArray());
                if (value == '\n')
                {
                    if (
                        bytes.Count > 0 &&
                        bytes[^1] == '\r')
                    {
                        bytes.RemoveAt(
                            bytes.Count - 1);
                    }
                    return Encoding.ASCII.GetString(
                        bytes.ToArray());
                }
                bytes.Add((byte)value);
                if (bytes.Count > MaxLineLength)
                    throw new InvalidDataException(
                        "RTSP request line is too long.");
            }
        }

        public async Task SkipInterleavedFrameAsync(
            CancellationToken cancellationToken)
        {
            int marker =
                await ReadByteAsync(
                    cancellationToken);
            if (marker != '$')
                throw new InvalidDataException(
                    "Expected an RTSP interleaved frame.");
            int channel =
                await ReadByteAsync(
                    cancellationToken);
            int high =
                await ReadByteAsync(
                    cancellationToken);
            int low =
                await ReadByteAsync(
                    cancellationToken);
            if (
                channel < 0 ||
                high < 0 ||
                low < 0)
            {
                throw new EndOfStreamException();
            }
            int remaining =
                high << 8 |
                low;
            while (remaining > 0)
            {
                int take =
                    Math.Min(
                        remaining,
                        _length - _position);
                if (take == 0)
                {
                    if (
                        await ReadByteAsync(
                            cancellationToken) < 0)
                    {
                        throw new EndOfStreamException();
                    }
                    remaining--;
                    continue;
                }
                _position += take;
                remaining -= take;
            }
        }

        private async ValueTask<bool> FillAsync(
            CancellationToken cancellationToken)
        {
            int read =
                await _stream.ReadAsync(
                    _buffer,
                    cancellationToken);
            _position = 0;
            _length = read;
            return read > 0;
        }
    }

    private sealed class RtspClientSession :
        IAsyncDisposable
    {
        private readonly CancellationTokenSource
            _lifetime = new();
        private readonly Channel<byte[]> _packets =
            Channel.CreateBounded<byte[]>(
                new BoundedChannelOptions(192)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode =
                        BoundedChannelFullMode.DropOldest
                });
        private readonly SemaphoreSlim _writeGate =
            new(1, 1);
        private int _playing;

        public RtspClientSession(
            NetworkStream stream,
            string target)
        {
            Stream = stream;
            Target = target;
            Writer =
                Task.Run(WriteLoopAsync);
        }

        public string Id { get; } =
            Guid.NewGuid().ToString("N");
        public string Target { get; }
        public bool IsPlaying =>
            Volatile.Read(ref _playing) == 1;
        private NetworkStream Stream { get; }
        private Task Writer { get; }

        public void Play() =>
            Interlocked.Exchange(ref _playing, 1);

        public void Pause() =>
            Interlocked.Exchange(ref _playing, 0);

        public bool TryEnqueue(byte[] packet) =>
            IsPlaying &&
            _packets.Writer.TryWrite(packet);

        private async Task WriteLoopAsync()
        {
            try
            {
                await foreach (byte[] packet in
                               _packets.Reader.ReadAllAsync(
                                   _lifetime.Token))
                {
                    if (!IsPlaying)
                        continue;
                    await WriteAsync(
                        packet,
                        _lifetime.Token);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public async Task WriteControlAsync(
            byte[] response,
            CancellationToken cancellationToken)
        {
            await _writeGate.WaitAsync(
                cancellationToken);
            try
            {
                await Stream.WriteAsync(
                    response,
                    cancellationToken);
                await Stream.FlushAsync(
                    cancellationToken);
            }
            finally
            {
                _writeGate.Release();
            }
        }

        private async Task WriteAsync(
            byte[] packet,
            CancellationToken cancellationToken)
        {
            await _writeGate.WaitAsync(
                cancellationToken);
            try
            {
                await Stream.WriteAsync(
                    packet,
                    cancellationToken);
            }
            finally
            {
                _writeGate.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            Pause();
            _packets.Writer.TryComplete();
            _lifetime.Cancel();
            try
            {
                await Writer.WaitAsync(
                    TimeSpan.FromSeconds(1));
            }
            catch (TimeoutException)
            {
            }
            _lifetime.Dispose();
            _writeGate.Dispose();
            Stream.Dispose();
        }
    }

    private sealed class LocalVideoFrameGenerator
    {
        private static readonly string HexGlyphs =
            "0123456789ABCDEF";
        private static readonly IReadOnlyDictionary<
            char,
            string[]> Glyphs =
                new Dictionary<char, string[]>
                {
                    ['0'] =
                    [
                        "11111",
                        "10001",
                        "10011",
                        "10101",
                        "11001",
                        "10001",
                        "11111"
                    ],
                    ['1'] =
                    [
                        "00100",
                        "01100",
                        "00100",
                        "00100",
                        "00100",
                        "00100",
                        "01110"
                    ],
                    ['2'] =
                    [
                        "11111",
                        "00001",
                        "00001",
                        "11111",
                        "10000",
                        "10000",
                        "11111"
                    ],
                    ['3'] =
                    [
                        "11111",
                        "00001",
                        "00001",
                        "01111",
                        "00001",
                        "00001",
                        "11111"
                    ],
                    ['4'] =
                    [
                        "10001",
                        "10001",
                        "10001",
                        "11111",
                        "00001",
                        "00001",
                        "00001"
                    ],
                    ['5'] =
                    [
                        "11111",
                        "10000",
                        "10000",
                        "11111",
                        "00001",
                        "00001",
                        "11111"
                    ],
                    ['6'] =
                    [
                        "11111",
                        "10000",
                        "10000",
                        "11111",
                        "10001",
                        "10001",
                        "11111"
                    ],
                    ['7'] =
                    [
                        "11111",
                        "00001",
                        "00010",
                        "00100",
                        "01000",
                        "01000",
                        "01000"
                    ],
                    ['8'] =
                    [
                        "11111",
                        "10001",
                        "10001",
                        "11111",
                        "10001",
                        "10001",
                        "11111"
                    ],
                    ['9'] =
                    [
                        "11111",
                        "10001",
                        "10001",
                        "11111",
                        "00001",
                        "00001",
                        "11111"
                    ],
                    ['A'] =
                    [
                        "01110",
                        "10001",
                        "10001",
                        "11111",
                        "10001",
                        "10001",
                        "10001"
                    ],
                    ['B'] =
                    [
                        "11110",
                        "10001",
                        "10001",
                        "11110",
                        "10001",
                        "10001",
                        "11110"
                    ],
                    ['C'] =
                    [
                        "01111",
                        "10000",
                        "10000",
                        "10000",
                        "10000",
                        "10000",
                        "01111"
                    ],
                    ['D'] =
                    [
                        "11110",
                        "10001",
                        "10001",
                        "10001",
                        "10001",
                        "10001",
                        "11110"
                    ],
                    ['E'] =
                    [
                        "11111",
                        "10000",
                        "10000",
                        "11110",
                        "10000",
                        "10000",
                        "11111"
                    ],
                    ['F'] =
                    [
                        "11111",
                        "10000",
                        "10000",
                        "11110",
                        "10000",
                        "10000",
                        "10000"
                    ]
                };
        private readonly int _width;
        private readonly int _height;
        private readonly int _chromaWidth;
        private readonly int _chromaHeight;
        private readonly string _sourceLabel;
        private readonly byte[] _frame;
        private readonly byte _backgroundY;
        private readonly byte _backgroundU;
        private readonly byte _backgroundV;

        public LocalVideoFrameGenerator(
            int width,
            int height,
            string sourceId)
        {
            _width = width;
            _height = height;
            _chromaWidth = width / 2;
            _chromaHeight = height / 2;
            _frame =
                new byte[
                    width * height +
                    _chromaWidth * _chromaHeight * 2];
            int hash =
                sourceId.Aggregate(
                    17,
                    (current, value) =>
                        unchecked(
                            current * 31 +
                            value));
            int palette =
                (hash & int.MaxValue) % 4;
            (_backgroundY, _backgroundU, _backgroundV) =
                palette switch
                {
                    0 => ((byte)36, (byte)96, (byte)184),
                    1 => ((byte)34, (byte)176, (byte)96),
                    2 => ((byte)32, (byte)184, (byte)144),
                    _ => ((byte)38, (byte)128, (byte)208)
                };
            string normalized =
                sourceId
                    .Where(
                        value =>
                            HexGlyphs.Contains(
                                value))
                    .TakeLast(8)
                    .Aggregate(
                        string.Empty,
                        (current, value) =>
                            current + value);
            _sourceLabel =
                normalized.Length == 0
                    ? "0"
                    : normalized;
        }

        public ReadOnlyMemory<byte> CreateFrame(
            long frameNumber,
            int generation)
        {
            Array.Fill(
                _frame,
                _backgroundY,
                0,
                _width * _height);
            Array.Fill(
                _frame,
                _backgroundU,
                _width * _height,
                _chromaWidth * _chromaHeight);
            Array.Fill(
                _frame,
                _backgroundV,
                _width * _height +
                    _chromaWidth * _chromaHeight,
                _chromaWidth * _chromaHeight);

            int squareSize =
                Math.Max(20, _height / 6);
            int movingRange =
                Math.Max(1, _width - squareSize - 16);
            int x =
                8 +
                (int)(
                    frameNumber *
                        11 %
                    movingRange);
            int y =
                Math.Max(
                    52,
                    _height / 2 -
                        squareSize / 2);
            DrawRect(
                x,
                y,
                squareSize,
                squareSize,
                224,
                128,
                128);

            int pulse =
                (int)(frameNumber % _width);
            DrawRect(
                0,
                _height - 12,
                pulse,
                12,
                210,
                104,
                168);

            DrawHexText(
                _sourceLabel,
                8,
                8,
                2);
            DrawHexText(
                frameNumber.ToString(
                    "X8",
                    CultureInfo.InvariantCulture),
                8,
                26,
                2);
            DrawHexText(
                generation.ToString(
                    "X4",
                    CultureInfo.InvariantCulture),
                _width - 56,
                8,
                2);

            return _frame;
        }

        private void DrawHexText(
            string text,
            int x,
            int y,
            int scale)
        {
            int cursor = x;
            foreach (char value in text)
            {
                if (!Glyphs.TryGetValue(
                        value,
                        out string[]? glyph))
                {
                    cursor += 6 * scale;
                    continue;
                }
                for (int row = 0;
                     row < glyph.Length;
                     row++)
                {
                    for (int column = 0;
                         column < glyph[row].Length;
                         column++)
                    {
                        if (glyph[row][column] == '1')
                            DrawRect(
                                cursor +
                                    column * scale,
                                y + row * scale,
                                scale,
                                scale,
                                235,
                                128,
                                128);
                    }
                }
                cursor += 6 * scale;
            }
        }

        private void DrawRect(
            int x,
            int y,
            int width,
            int height,
            byte luminance,
            byte chromaU,
            byte chromaV)
        {
            int left =
                Math.Clamp(x, 0, _width);
            int top =
                Math.Clamp(y, 0, _height);
            int right =
                Math.Clamp(
                    x + width,
                    0,
                    _width);
            int bottom =
                Math.Clamp(
                    y + height,
                    0,
                    _height);
            for (int row = top;
                 row < bottom;
                 row++)
            {
                Array.Fill(
                    _frame,
                    luminance,
                    row * _width + left,
                    Math.Max(0, right - left));
            }

            int yPlane =
                _width * _height;
            int uStart = yPlane;
            int vStart =
                uStart +
                _chromaWidth * _chromaHeight;
            int chromaLeft = left / 2;
            int chromaRight =
                (right + 1) / 2;
            int chromaTop = top / 2;
            int chromaBottom =
                (bottom + 1) / 2;
            for (int row = chromaTop;
                 row < chromaBottom;
                 row++)
            {
                int length =
                    Math.Max(
                        0,
                        chromaRight -
                        chromaLeft);
                int offset =
                    row * _chromaWidth +
                    chromaLeft;
                Array.Fill(
                    _frame,
                    chromaU,
                    uStart + offset,
                    length);
                Array.Fill(
                    _frame,
                    chromaV,
                    vStart + offset,
                    length);
            }
        }
    }
}
