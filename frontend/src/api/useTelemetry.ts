import { useEffect, useRef, useState } from 'react';
import type { KeptPart, PreviousSessionInfo, ServerMessage, Snapshot } from './types.ts';
import { LapView } from '../laps/lapView.ts';
import { TelemetryHistory } from '../components/telemetry/history.ts';

/** The parts of the snapshot a tick may leave out, as last received. */
interface Known { session: Snapshot['session']; events: Snapshot['events']; setup: SetupOf; tyreSets: TyreSetsOf }
type SetupOf = NonNullable<Snapshot['player']>['setup'];
type TyreSetsOf = NonNullable<Snapshot['player']>['tyreSets'];

const unknown = (): Known => ({ session: null, events: [], setup: null, tyreSets: null });

/** Puts back the parts the server left out because they haven't changed, and remembers the ones it sent. */
export function restoreKept(s: Snapshot, kept: KeptPart[] | undefined, known: Known) {
  for (const part of kept ?? []) {
    if (part === 'session') s.session = known.session;
    else if (part === 'events') s.events = known.events;
    else if (part === 'player.setup' && s.player) s.player.setup = known.setup;
    else if (part === 'player.tyreSets' && s.player) s.player.tyreSets = known.tyreSets;
  }
  if (s.session) known.session = s.session;
  known.events = s.events;
  if (s.player?.setup) known.setup = s.player.setup;
  if (s.player?.tyreSets) known.tyreSets = s.player.tyreSets;
}

export function useTelemetry() {
  const [snap, setSnap] = useState<Snapshot | null>(null);
  const [connected, setConnected] = useState(false);
  const [previous, setPrevious] = useState<PreviousSessionInfo | null>(null);
  const store = useRef(new LapView());
  /** Your car over the last two minutes for the Telemetry tab, recorded whichever tab is shown. */
  const history = useRef(new TelemetryHistory());
  /** The last snapshot with a session and your car, of the session the lap store holds. */
  const held = useRef<Snapshot | null>(null);

  useEffect(() => {
    let ws: WebSocket | null = null;
    let retry: ReturnType<typeof setTimeout>;
    let closed = false;
    // Rendering is decoupled from the socket: every tick is recorded, but the dashboard
    // redraws at most once per display frame with the newest one, and not at all while
    // the page can't be seen (a background tab, or behind the game: browsers pause
    // animation frames then). It catches up in one render when it is shown again.
    let frame = 0;
    let newest: Snapshot | null = null;
    const render = () => {
      frame = 0;
      setSnap(newest);
    };
    const connect = () => {
      const proto = location.protocol === 'https:' ? 'wss' : 'ws';
      ws = new WebSocket(`${proto}://${location.host}/ws`);
      // The server sends a new connection everything again.
      const known = unknown();
      ws.onopen = () => setConnected(true);
      ws.onmessage = (e) => {
        const msg: ServerMessage = JSON.parse(e.data);
        if (msg.type === 'history') {
          if (msg.laps.sessionUid !== store.current.sessionUid) held.current = null;
          store.current.loadHistory(msg.laps);
          setPrevious(msg.previous ?? null);
          if (msg.held?.session?.uid === msg.laps.sessionUid) held.current = msg.held;
          return;
        }
        store.current.applyDelta(msg.laps);
        const s = msg.snapshot;
        restoreKept(s, msg.kept, known);
        history.current.push(s);
        if (s.session && s.player && s.session.uid === store.current.sessionUid) held.current = s;
        newest = s;
        if (!frame) frame = requestAnimationFrame(render);
      };
      ws.onclose = () => {
        setConnected(false);
        if (!closed) retry = setTimeout(connect, 1000);
      };
    };
    connect();
    return () => {
      closed = true;
      clearTimeout(retry);
      cancelAnimationFrame(frame);
      ws?.close();
    };
  }, []);

  return {
    snap,
    store: store.current,
    history: history.current,
    connected,
    /** The last full snapshot of the current lap store's session; stays when the game stops sending or moves on. */
    held: held.current,
    /** The session before the current one, while the server can still export it. */
    previous,
  };
}
