namespace ULTRAKILL.Bloodlink.Core
{
    // Periodic discovery timers (trams, puzzles, blood fillers, world
    // mechanisms, waves, arenas, melee recovery, boss caches, HUD pits) were
    // reset together on scene load and kept firing in the same frame every few
    // seconds. Each one is a native FindObjectsByType pass over every behaviour
    // of the scene, so several of them aligned into one 15-30 ms hitch.
    // A periodic caller may run its scan only on a frame where no other
    // uncached native scan has run yet; otherwise it keeps its previous result
    // and retries next frame. On-demand callers (snapshots, resolves, joins)
    // are never deferred: they still scan and only mark the frame as used.
    internal sealed class SceneScanGate
    {
        private int lastScanFrame = int.MinValue;
        private int scansThisFrame;
        internal int Deferred { get; private set; }
        internal bool UsedIn(int frame) => lastScanFrame == frame;
        internal int ScansIn(int frame) => lastScanFrame == frame ? scansThisFrame : 0;
        internal void Note(int frame)
        {
            if (lastScanFrame != frame) { lastScanFrame = frame; scansThisFrame = 0; }
            scansThisFrame++;
        }
        // True when a periodic scan may run now (and records it).
        internal bool TryAcquire(int frame)
        {
            if (lastScanFrame == frame) { Deferred++; return false; }
            Note(frame);
            return true;
        }
        internal void Defer() => Deferred++;
        internal int TakeDeferred() { int value = Deferred; Deferred = 0; return value; }
        internal void Reset() { lastScanFrame = int.MinValue; scansThisFrame = 0; Deferred = 0; }
    }
}
