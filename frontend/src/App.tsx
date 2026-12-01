import { memo, useState, type ReactNode } from 'react';
import { useTelemetry } from './api/useTelemetry.ts';
import { Header } from './components/Header.tsx';
import { TimingTower } from './components/TimingTower.tsx';
import { TrackMap } from './components/TrackMap.tsx';
import { Traces } from './components/Traces.tsx';
import { Cockpit } from './components/Cockpit.tsx';
import { Energy } from './components/Energy.tsx';
import { Tyres } from './components/Tyres.tsx';
import { Damage } from './components/Damage.tsx';
import { Feed } from './components/Feed.tsx';
import { LapAnalysisTab } from './components/analysis/LapAnalysis.tsx';
import { Telemetry } from './components/telemetry/Telemetry.tsx';

const STALE_MS = 3000;

type Tab = 'live' | 'telemetry' | 'laps';
const TABS: Tab[] = ['live', 'telemetry', 'laps'];
const TAB_KEY = 'pitwall.tab';

function savedTab(): Tab {
  try {
    const t = localStorage.getItem(TAB_KEY) as Tab | null;
    return t && TABS.includes(t) ? t : 'live';
  } catch {
    return 'live';
  }
}

export function App() {
  const { snap: live, store, history, connected, held, previous } = useTelemetry();
  const waiting = !live || live.lastPacketAgoMs === null || live.lastPacketAgoMs > STALE_MS;
  // When the session ends the game stops sending or moves on to a new session id, and the
  // live snapshot loses the session and your car. Keep showing what was recorded until a
  // new session starts, so it can still be looked at and exported.
  const current = live?.session && live.player ? live : null;
  const snap = current ?? held;
  const ended = !current && !!held;
  const [tab, setTab] = useState<Tab>(savedTab);
  const pick = (t: Tab) => {
    setTab(t);
    try { localStorage.setItem(TAB_KEY, t); } catch { /* per-browser convenience only */ }
  };

  return (
    <div className="app">
      <Header snap={snap ?? live} connected={connected} stale={waiting} />
      <nav className="tabs" role="tablist">
        <button role="tab" aria-selected={tab === 'live'} className={tab === 'live' ? 'on' : ''} onClick={() => pick('live')}>Live</button>
        <button role="tab" aria-selected={tab === 'telemetry'} className={tab === 'telemetry' ? 'on' : ''} onClick={() => pick('telemetry')}>Telemetry</button>
        <button role="tab" aria-selected={tab === 'laps'} className={tab === 'laps' ? 'on' : ''} onClick={() => pick('laps')}>
          Lap analysis{store.laps.length ? <span className="count num">{store.laps.length}</span> : null}
        </button>
      </nav>
      {live?.wrongFormat && (
        <div className="banner">
          The game is sending <b>packet format {live.wrongFormat}</b>. In F1 25 go to
          <b> Settings → Telemetry Settings → UDP Format</b> and choose <b>2026</b>.
        </div>
      )}
      {ended && (
        <div className="banner">
          <b>The session has ended.</b> This is what was recorded; it stays here until the next
          session starts. Download it with <b>Lap analysis → Export session (ZIP)</b>.
        </div>
      )}
      {!snap?.session || !snap.player ? (
        <Setup connected={connected} />
      ) : (
        <>
        {/* Every tab stays mounted so selections and scroll survive switching; only the shown one renders. */}
        <div className="tab-body" hidden={tab !== 'laps'}>
          <Pane shown={tab === 'laps'}><LapAnalysisTab snap={snap} store={store} previous={previous} version={store.version} /></Pane>
        </div>
        <div className="tab-body" hidden={tab !== 'telemetry'}>
          <Pane shown={tab === 'telemetry'}><Telemetry snap={snap} store={store} history={history} /></Pane>
        </div>
        <main className="main" hidden={tab !== 'live'}>
          <Pane shown={tab === 'live'}>
            <div className="col">
              <TimingTower cars={snap.cars} sessionType={snap.session.sessionType} />
            </div>
            <div className="center">
              <TrackMap snap={snap} store={store} />
              <Traces snap={snap} store={store} />
            </div>
            <div className="col scroll right">
              <Cockpit p={snap.player} />
              <Energy p={snap.player} />
              <Tyres p={snap.player} />
              <Damage p={snap.player} />
              <Feed snap={snap} />
            </div>
          </Pane>
        </main>
        </>
      )}
    </div>
  );
}

/**
 * A tab's content. A hidden tab doesn't re-render on new ticks: it keeps what it last
 * showed, and catches up in one render when it is shown again.
 */
const Pane = memo(function Pane({ children }: { shown: boolean; children: ReactNode }) {
  return <>{children}</>;
}, (_, next) => !next.shown);

function Setup({ connected }: { connected: boolean }) {
  return (
    <div className="empty">
      <h1>Waiting for telemetry</h1>
      <p>
        {connected
          ? 'The dashboard server is running but no 2026-format packets have arrived yet.'
          : 'Connecting to the dashboard server…'}
      </p>
      <ol>
        <li>In F1 25 open <b>Settings → Telemetry Settings</b>.</li>
        <li>Set <b>UDP Telemetry</b> to <code>On</code> and <b>UDP Format</b> to <code>2026</code>.</li>
        <li>Set <b>UDP IP Address</b> to this computer’s IP and port to <code>20777</code>.</li>
        <li>Set <b>UDP Send Rate</b> to <code>60Hz</code>, then get on track.</li>
      </ol>
      <p>No game handy? Start the server with <code>--sim</code> for a simulated race.</p>
    </div>
  );
}
