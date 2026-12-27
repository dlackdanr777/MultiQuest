using MultiQuest_Management;

if (args.Length!=0)
{
    if (args is not ["--rgb",var file]) throw new ArgumentException("expected --rgb file");
    const int frame=96*54*3;
    if (new FileInfo(file).Length!=40*frame) throw new InvalidDataException("frame count");
    var rgb=File.ReadAllBytes(file);
    for(int i=0;i<40;i++)
    {
        if(PictureWatch.IsBlack(rgb.AsSpan(i*frame,frame))!=(i>=8 && i<32))
            throw new InvalidDataException($"classifier mismatch at frame {i}");
    }
    Console.WriteLine("CODEC PASS frames=40 dark=24 bright=16");
    return;
}

// Deliberately use the production gate and clock-taking policy, not another classifier.
int passed = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine($"PASS {name}");
    passed++;
}

foreach (int n in new[] { 13, 16 })
{
    foreach (bool reverse in new[] { false, true })
    {
        var gate = new PictureProbeGate();
        var watches = Enumerable.Range(0, n).Select(_ => new PictureWatch()).ToArray();
        var ids = Enumerable.Range(0, n).Select(i => $"sim{i}").ToArray();
        var served = new int[n];
        int warnings = 0, restored = 0;
        bool prior = false;
        for (long t = 0; t < 43_200_000; t += 2000)
        {
            int issued = 0;
            long minute = t % 3_600_000;
            for (int k = 0; k < n; k++)
            {
                int i = reverse ? n - 1 - k : k;
                var w = watches[i];
                bool dark = i == 12 && minute >= 50_000 && minute < 195_000;
                if (w.Poll(t, ids[i], 1, 1, t+1, t+1) && gate.TryReserve(ids[i], t))
                {
                    issued++;
                    served[i]++;
                    w.Result(t + 1, w.Begin(t), dark);
                }
                if (w.Stuck(t + 1) || (i != 12 && w.Suspect))
                    throw new Exception($"Unexpected stall or neighbour warning at {t} for {i}");
                if (i != 12) continue;
                if (!prior && w.Suspect)
                {
                    if (!dark) throw new Exception("Warning outside injected interval");
                    warnings++;
                }
                if (prior && !w.Suspect)
                {
                    if (dark || w.LastBright != t + 1) throw new Exception("Reset is not recovery");
                    restored++;
                }
                prior = w.Suspect;
            }
            if (issued > 2) throw new Exception("Probe budget");
        }
        Check(served.All(x => x > 0) && warnings == 12 && restored == 12 && !prior,
              $"fifo-dark n={n} reverse={reverse} hours=12 warnings={warnings} restored={restored}");
    }
}

var sample = new PictureWatch();
sample.Poll(0,"A",1,1,1,1);
int old = sample.Begin(0);
sample.Poll(1,"A",1,2,2,2);
sample.Result(2,old,false);
Check(sample.LastBright == -1, "generation change rejects late callback");
old = sample.Begin(3);
sample.Clear();
sample.Result(4,old,true);
Check(sample.Count == 0, "clear invalidates in-flight sample");
sample.Poll(100,"A",2,2,3,3);
sample.Result(6101,sample.Begin(100),false);
Check(sample.LastBright == -1, "expired sample");
sample.Poll(10000,"A",2,2,4,4);
old = sample.Begin(10000);
sample.Poll(10001,"B",2,2,5,5);
sample.Result(10002,old,true);
Check(sample.Count == 0,"identity swap");
var queue = new PictureProbeGate();
queue.TryReserve("1",0);
queue.TryReserve("2",0);
queue.TryReserve("gone",0);
queue.Cancel("gone");
Check(queue.TryReserve("next",2000),"cancelled waiter");
queue.TryReserve("3",2000);
queue.TryReserve("stale",2000);
Check(queue.TryReserve("live",8001),"expired waiter");
MQ07.SlotLayout.Check();
Console.WriteLine($"VIRTUAL PASS {passed}");
