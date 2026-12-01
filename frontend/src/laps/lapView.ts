// The browser's copy of the server's lap history. The server does all the lap
// analysis; this applies its history and delta messages and answers the questions
// the components ask (current lap, best lap, live delta, ...).
import type { LapDelta, LapHistory, OutlinePoint } from '../api/types.ts';
import { interpolate, type Lap, type MiniSector, type Sample } from './lapMath.ts';

export const OUTLINE_BINS = 800;
export const MINI_SECTORS = 25;

const emptyMinis = () => new Array<MiniSector | null>(MINI_SECTORS).fill(null);

export class LapView {
  sessionUid = '';
  playerIdx = -1;
  outline: (OutlinePoint | null)[] = new Array(OUTLINE_BINS).fill(null);
  outlineFilled = 0;
  /** Goes up whenever the outline changes. */
  outlineVersion = 0;
  /** Every completed player lap this session, oldest first. */
  laps: Lap[] = [];
  /** Player's current lap so far. */
  current: Sample[] = [];
  /** Player's mini sectors on the current lap, and on the lap before. */
  minis: (MiniSector | null)[] = emptyMinis();
  lastMinis: (MiniSector | null)[] = emptyMinis();
  /** Your fastest laps on this track from earlier sessions, fastest first. */
  savedLaps: Lap[] = [];
  /** Goes up whenever the finished laps change (yours, other drivers' bests, saved ones). */
  version = 0;
  private bestLapId: number | null = null;
  private others = new Map<number, Lap>();
  /** Deltas are only meaningful on top of a history. */
  private loaded = false;
  /** Lowest index of `current` changed since the delta trace was last brought up to date. */
  private changedFrom = 0;
  /**
   * The delta trace so far, against `ref`, and for each sample of the current lap how
   * many points came before it, so a flashback can cut the trace back to where it was.
   */
  private trace: { ref: Lap | null; pts: { d: number; ms: number }[]; cut: number[] } = { ref: null, pts: [], cut: [] };

  get lastLap(): Lap | null { return this.laps.at(-1) ?? null; }
  get bestLap(): Lap | null { return this.laps.find((l) => l.id === this.bestLapId) ?? null; }

  /** Every other driver's fastest valid lap, fastest first. */
  driverBests(): Lap[] {
    return [...this.others.values()].filter((l) => l.carIdx !== this.playerIdx).sort((a, b) => a.timeMs - b.timeMs);
  }

  loadHistory(h: LapHistory) {
    this.sessionUid = h.sessionUid;
    this.playerIdx = h.playerIdx;
    this.bestLapId = h.playerBestLapId;
    this.laps = h.laps;
    this.others = new Map(h.driverBests.map((l) => [l.carIdx, l]));
    this.outline = h.outline;
    this.outlineFilled = h.outline.filter(Boolean).length;
    this.outlineVersion++;
    this.minis = h.minis;
    this.lastMinis = h.lastMinis;
    this.current = h.current;
    this.changedFrom = 0;
    this.savedLaps = h.savedLaps ?? [];
    this.loaded = true;
    this.version++;
  }

  /** Applies a delta. Idempotent: a delta already contained in the history changes nothing. */
  applyDelta(d: LapDelta) {
    if (!this.loaded) return;
    if (d.playerIdx !== this.playerIdx || d.playerBestLapId !== this.bestLapId || d.driverBests.length) this.version++;
    this.playerIdx = d.playerIdx;
    this.bestLapId = d.playerBestLapId;
    this.minis = d.minis;
    this.lastMinis = d.lastMinis;

    // Components redraw on every snapshot, so these are updated in place.
    this.current.length = Math.min(d.current.from, this.current.length);
    this.changedFrom = Math.min(this.changedFrom, this.current.length);
    this.current.push(...d.current.samples);

    if (d.removedLapIds.length || d.addedLaps.length) {
      const removed = new Set(d.removedLapIds);
      const known = new Set(this.laps.map((l) => l.id));
      this.laps = [...this.laps.filter((l) => !removed.has(l.id)), ...d.addedLaps.filter((l) => !known.has(l.id))];
      this.version++;
    }
    for (const l of d.driverBests) this.others.set(l.carIdx, l);
    if (d.outline.length) this.outlineVersion++;
    for (const p of d.outline) {
      if (!this.outline[p.i]) this.outlineFilled++;
      this.outline[p.i] = { x: p.x, z: p.z };
    }
  }

  /** Live delta (ms) of the current lap against the best lap at the same distance. */
  delta(): number | null {
    const ref = this.bestLap?.samples;
    const cur = this.current.at(-1);
    if (!ref || !cur || ref.length < 2) return null;
    const t = interpolate(ref, cur.d, 't');
    return t === null ? null : cur.t - t;
  }

  /**
   * Delta to the best lap along the whole current lap, for plotting. Kept up to date
   * incrementally: a tick adds a sample or two to a lap of thousands. The array is
   * reused, so read it before the next call.
   */
  deltaTrace(): { d: number; ms: number }[] {
    const best = this.bestLap;
    const tr = this.trace;
    if (tr.ref !== best || !best || best.samples.length < 2) {
      tr.ref = best;
      tr.pts.length = 0;
      tr.cut.length = 0;
      if (!best || best.samples.length < 2) return tr.pts;
    }
    const keep = Math.min(this.changedFrom, tr.cut.length);
    if (keep < tr.cut.length) {
      tr.pts.length = tr.cut[keep];
      tr.cut.length = keep;
    }
    this.changedFrom = Infinity;
    const ref = best.samples;
    for (let i = tr.cut.length; i < this.current.length; i++) {
      tr.cut.push(tr.pts.length);
      const sm = this.current[i];
      const t = interpolate(ref, sm.d, 't');
      if (t !== null) tr.pts.push({ d: sm.d, ms: sm.t - t });
    }
    return tr.pts;
  }
}
