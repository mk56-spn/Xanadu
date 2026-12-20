module ide.requests;
using ide.events;
using ide.singletons;

// Sends the IDE's Request events to the host (Docs/engine.md §1.2–1.4). Requests are numbered from 1, because the host can
// read the same row in several frames and must carry it out only once.

/// The last 16 requests: (number, RequestKind, pointer buttons, target).
outbox uint4 ideRequests[16];

/// Writes this frame's requests to the outbox.
public void Send() { SendRequests(); }

void SendRequests(Request request, RequestCount requests)
{
    uint n = requests.count++;
    ideRequests[n % 16] = uint4(n + 1, uint(request.kind), request.buttons, request.target);
}
