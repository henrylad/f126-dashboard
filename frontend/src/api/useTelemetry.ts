import { useEffect, useRef, useState } from 'react';
import type { PreviousSessionInfo, ServerMessage, Snapshot } from './types.ts';
import { LapView } from '../laps/lapView.ts';

export function useTelemetry() {
  const [snap, setSnap] = useState<Snapshot | null>(null);
  const [connected, setConnected] = useState(false);
  const [previous, setPrevious] = useState<PreviousSessionInfo | null>(null);
  const store = useRef(new LapView());
  /** The last snapshot with a session and your car, of the session the lap store holds. */
  const held = useRef<Snapshot | null>(null);

  useEffect(() => {
    let ws: WebSocket | null = null;
    let retry: ReturnType<typeof setTimeout>;
    let closed = false;
    const connect = () => {
      const proto = location.protocol === 'https:' ? 'wss' : 'ws';
      ws = new WebSocket(`${proto}://${location.host}/ws`);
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
        if (s.session && s.player && s.session.uid === store.current.sessionUid) held.current = s;
        setSnap(s);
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
      ws?.close();
    };
  }, []);

  return {
    snap,
    store: store.current,
    connected,
    /** The last full snapshot of the current lap store's session; stays when the game stops sending or moves on. */
    held: held.current,
    /** The session before the current one, while the server can still export it. */
    previous,
  };
}
