namespace AdaletVPN.Core;

/// <summary>Exclusive gateway for non-authentication AKİS reads.</summary>
public sealed class CardAccessCoordinator
{
    private readonly object sync = new();
    private TaskCompletionSource? active;
    private bool paused, faulted;

    public static bool AllowsRead(ConnectionState state) => state is ConnectionState.Disconnected or ConnectionState.Error;
    public bool IsPaused { get { lock (sync) return paused; } }
    public bool IsFaulted { get { lock (sync) return faulted; } }

    public async Task<bool> TryRunAsync(Func<Task> read)
    {
        TaskCompletionSource finished;
        lock (sync)
        {
            if (paused || faulted || active is not null) return false;
            active = finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        try
        {
            // The callback must await its worker's disposal, not merely its reply.
            await read();
            return true;
        }
        catch (VpnException error) when (error.Code == "card_cleanup")
        {
            FailClosed();
            throw;
        }
        finally
        {
            lock (sync)
            {
                active = null;
                finished.SetResult();
            }
        }
    }

    public Task WaitForIdleAsync()
    {
        lock (sync) return active?.Task ?? Task.CompletedTask;
    }

    public async Task PauseAndDrainAsync()
    {
        Task pending;
        lock (sync)
        {
            paused = true; // Close the gate BEFORE awaiting existing reads.
            pending = active?.Task ?? Task.CompletedTask;
        }
        // Do not cancel this wait with the VPN request. A driver call may still
        // be finishing, and cancelling a wait does not release a card session.
        await pending;
        if (IsFaulted) throw new VpnException("card_cleanup");
    }

    public void Resume()
    {
        lock (sync)
        {
            if (faulted) return;
            if (active is not null) throw new InvalidOperationException("Card access is still active.");
            paused = false;
        }
    }

    public void FailClosed()
    {
        lock (sync) paused = faulted = true;
    }
}
