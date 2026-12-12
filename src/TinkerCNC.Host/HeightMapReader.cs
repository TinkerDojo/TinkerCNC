using TinkerCNC.Jobs;

namespace TinkerCNC.Host;

/// <summary>Asks the machine for the height map it follows (<see cref="HeightMap.Show"/>) and reads its reply.</summary>
public static class HeightMapReader
{
    /// <summary>How long the machine has to print the map; it answers at once, also while a program runs.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private const string EndOfReply = "ok";

    /// <summary>The map on the machine, probed over <paramref name="area"/>; null when the reply is not such a map.</summary>
    /// <exception cref="TimeoutException">The reply did not end within <see cref="Timeout"/>.</exception>
    public static async Task<MeasuredHeightMap?> ReadAsync(MachineSession session, HeightMapArea area, CancellationToken ct = default)
    {
        var reply = new List<string>();
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Collect(string text)
        {
            lock (reply) reply.Add(text);
            if (text.Split('\n').Any(line => line.Trim() == EndOfReply)) ended.TrySetResult();
        }

        session.TextReceived += Collect;
        try
        {
            await session.SendAsync(HeightMap.Show);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Timeout);
            try
            {
                await ended.Task.WaitAsync(limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new LocalizedTimeoutException(HostTexts.Of("Session.ReplyTimeout", HeightMap.Show, Timeout.TotalSeconds));
            }
        }
        finally
        {
            session.TextReceived -= Collect;
        }
        lock (reply) return HeightMapReport.Read(reply, area);
    }
}
