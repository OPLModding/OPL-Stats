namespace Codebase;

// A native contact can be delivered after several later physics steps. Keep
// its physical clock/step in a bounded ring, independent of delivery order.
internal sealed class ShotReleaseHistory
{
    private struct Entry
    {
        internal string Actor;
        internal float NativeTime;
        internal double SimulationTime;
        internal long Step;
    }

    private readonly Entry[] entries = new Entry[8];
    private int next, count;

    internal void Record(string actor, float nativeTime, double simulationTime, long step)
    {
        entries[next] = new Entry { Actor = actor, NativeTime = nativeTime, SimulationTime = simulationTime, Step = step };
        next = (next + 1) % entries.Length;
        if (count < entries.Length) count++;
    }

    internal bool TryFind(string actor, float nativeTime, out double simulationTime, out long step)
    {
        for (int i = 1; i <= count; i++)
        {
            Entry entry = entries[(next - i + entries.Length) % entries.Length];
            if (entry.Actor != actor || entry.NativeTime != nativeTime) continue;
            simulationTime = entry.SimulationTime;
            step = entry.Step;
            return true;
        }
        simulationTime = 0;
        step = -1;
        return false;
    }
}
