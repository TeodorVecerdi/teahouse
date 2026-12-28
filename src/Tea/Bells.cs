namespace Teahouse;

/// <summary>How one process wakes another. The bell is there exactly as long as the process that hung it up.</summary>
public interface IBells {
    /// <summary>Rings the bell. False when nobody is there to hear it any more.</summary>
    bool Ring(string name);
    bool IsHung(string name);
}

/// <summary>
/// One named event for each process. Windows wakes a single waiter for an auto-reset event, so a shared one would reach one session of sixteen.
/// Setting an event never waits for whoever listens, and the system takes the event away when its process ends in any way: a session that
/// died can't hold up a post, and nobody needs a clock to find out who is still alive.
/// </summary>
public sealed class Bells : IBells {
    public bool Ring(string name) {
        return Open(name, static bell => bell.Set());
    }

    public bool IsHung(string name) {
        return Open(name, static _ => true);
    }

    private static bool Open(string name, Func<EventWaitHandle, bool> use) {
        if (!OperatingSystem.IsWindows()) {
            throw new PlatformNotSupportedException("The bells are Windows events.");
        }

        try {
            if (!EventWaitHandle.TryOpenExisting(Bell.Prefix + name, out var bell)) {
                return false;
            }

            using (bell) {
                return use(bell);
            }
        } catch (UnauthorizedAccessException) {
            // It is there, but belongs to an elevated process. That one looks at the board with its own next request.
            return true;
        }
    }
}

/// <summary>This process's own bell. Waiting for it costs nothing.</summary>
public sealed class Bell : IDisposable {
    internal const string Prefix = @"Local\teahouse-";
    private readonly EventWaitHandle m_Event;

    public Bell() {
        Name = Guid.NewGuid().ToString("N");
        m_Event = new EventWaitHandle(false, EventResetMode.AutoReset, Prefix + Name);
    }

    public string Name { get; }

    /// <summary>Sleeps until somebody rings. True when it rang, false when the time was over.</summary>
    public bool Wait(int milliseconds = Timeout.Infinite) {
        return m_Event.WaitOne(milliseconds);
    }

    /// <summary>Wakes this process's own waiter, to let it end.</summary>
    public void Ring() {
        m_Event.Set();
    }

    public void Dispose() {
        m_Event.Dispose();
    }
}
