module ide.asks;
using ide.events;
using ide.singletons;

// The IDE's asks out to the host (Docs/engine.md §1.2–1.4): each Ask of the frame is a row of `ideRequests`, numbered
// from 1, so the host carries each out once however many frames it reads it in.

/// The last 16 asks: (number from 1, Verb, the pointer's buttons, what with). The host does each number it hasn't yet.
outbox uint4 ideRequests[16];

/// Every Ask sent this frame is out to the host, numbered.
public void Send() { SendAsks(); }

void SendAsks(Ask a, Asks asks)
{
    uint n = asks.count++;
    ideRequests[n % 16] = uint4(n + 1, uint(a.verb), a.buttons, a.with);
}
