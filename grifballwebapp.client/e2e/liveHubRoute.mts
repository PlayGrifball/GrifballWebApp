// The live hub (hub/LiveHub) at the Playwright page.route/routeWebSocket level, for a test or a pictured state that pushes a change down it.
import type { Page, WebSocketRoute } from '@playwright/test';
import { RS, liveHubReplies, negotiateResponse } from './hubMock.mts';

/**
 * A minimal live hub (hub/LiveHub): a negotiate offering WebSockets, then the JSON hub protocol over one, answering the
 * invocations the client waits on (Watch, Unwatch, Viewing). RS, negotiateResponse and liveHubReplies are shared with
 * e2e/hubMock.mts, which answers the same hub for Lighthouse and the layout test (over a real socket there, so it can't
 * share the rest of this route-based code). `changed(topic)` sends a Changed (a notice: the page reads it again) down the
 * newest open socket, `snapshot(topic, data)` a Snapshot (the topic's data with it, as JSON: the page shows it as it is).
 * `presence`: who is on the site (PRESENCE unless given).
 */
export async function routeLiveHub(page: Page, presence?: object) {
  let negotiated = false;
  const watched = new Set<string>();
  await page.route('**/hub/LiveHub/negotiate**', route => {
    negotiated = true;
    return route.fulfill({ body: negotiateResponse(), contentType: 'application/json' });
  });
  const sockets: WebSocketRoute[] = [];
  await page.routeWebSocket(/\/hub\/LiveHub/, ws => {
    // The page may restart the connection once the session is known, so only the newest open socket is used.
    ws.onClose(() => sockets.splice(sockets.indexOf(ws), 1));
    ws.onMessage(message => {
      const text = String(message);
      // The first message is the handshake request; answer it, then the connection is open.
      if (text.includes('"protocol"')) {
        ws.send(`{}${RS}`);
        sockets.push(ws);
        return;
      }
      for (const raw of text.split(RS).filter(m => m.trim())) {
        const invocation = JSON.parse(raw) as { target?: string, arguments?: unknown[] };
        if (invocation.target === 'Watch')
          for (const topic of invocation.arguments?.[0] as string[])
            watched.add(topic);
      }
      for (const reply of liveHubReplies(text, presence))
        ws.send(reply);
    });
  });
  return {
    negotiated: () => negotiated,
    /** The topics the page has watched on the hub. */
    watched: () => [...watched],
    open: () => sockets.length,
    changed: (topic: string) => sockets[sockets.length - 1].send(JSON.stringify({ type: 1, target: 'Changed', arguments: [topic] }) + RS),
    snapshot: (topic: string, data: unknown) =>
      sockets[sockets.length - 1].send(JSON.stringify({ type: 1, target: 'Snapshot', arguments: [topic, JSON.stringify(data)] }) + RS),
  };
}
