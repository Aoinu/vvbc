// Harness seam: the collectors of as many players as asked for (the runner places one collector, so it is
// registered that many times), read as another player's (no local collector to answer).
public partial class MatchEventReceiverBehaviour
{
    public void PerfCollectors(PlayerEventCollectorBehaviour collector, int count)
    {
        for (int i = 0; i < count; i++) _collectors[i] = collector;
        _collectorCount = count;
        _localCollector = null;
        _scanPending = false;
    }

    // The scan of a new play as its own later frames run it (PerfScanFrames frames).
    public int perfScanFrames;
    public void PerfFinishScan()
    {
        perfScanFrames = 0;
        while (_newPlayScanQueued && perfScanFrames < MaxCollectors)
        {
            perfScanFrames++;
            _ScanNewPlay();
        }
    }
}
