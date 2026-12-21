namespace MultiQuest.EmulatorTools;

internal sealed class EmulatorRunLock : IDisposable
{
    private readonly string _path;
    private readonly FileStream _stream;

    private EmulatorRunLock(
        string path,
        FileStream stream)
    {
        _path = path;
        _stream = stream;
    }

    public static EmulatorRunLock Acquire(
        string managerRoot,
        int timeoutMilliseconds = 10_000)
    {
        string path = Path.Combine(
            Path.GetFullPath(managerRoot),
            "TestResults",
            "emulator-run.lock");
        Directory.CreateDirectory(
            Path.GetDirectoryName(path)!);
        var stopwatch =
            System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                var stream = new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    1,
                    FileOptions.DeleteOnClose);
                return new EmulatorRunLock(
                    path,
                    stream);
            }
            catch (IOException)
                when (stopwatch.ElapsedMilliseconds <
                      timeoutMilliseconds)
            {
                Thread.Sleep(100);
            }
            catch (IOException ex)
            {
                throw new InvalidOperationException(
                    "다른 에뮬레이터 테스트 실행이 활성 상태입니다.",
                    ex);
            }
        }
    }

    public void Dispose()
    {
        _stream.Dispose();
        try
        {
            if (File.Exists(_path))
                File.Delete(_path);
        }
        catch (IOException)
        {
        }
    }
}
