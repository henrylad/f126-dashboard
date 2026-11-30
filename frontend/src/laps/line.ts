// The racing line: where on the track a lap went, from the world position each
// sample keeps. Laps recorded before positions were kept have none.
import type { Lap, Sample } from './lapMath.ts';

export interface LinePoint { d: number; x: number; z: number }

/** Whether a lap carries world positions (older laps load with none). */
export const hasLine = (l: Lap) => l.samples.some((s) => (s.x ?? 0) !== 0 || (s.z ?? 0) !== 0);

const withPos = (s: Sample): s is Sample & { x: number; z: number } => s.x !== undefined && s.z !== undefined;

/** A lap's positions between two lap distances. */
export function linePoints(l: Lap, from: number, to: number): LinePoint[] {
  return l.samples.filter((s) => s.d >= from && s.d <= to && withPos(s)).map((s) => ({ d: s.d, x: s.x!, z: s.z! }));
}

/** World position at a lap distance, interpolated; null outside the lap or without positions. */
export function positionAt(l: Lap, d: number): { x: number; z: number } | null {
  const s = l.samples;
  if (s.length < 2 || d < s[0].d || d > s[s.length - 1].d) return null;
  let lo = 0, hi = s.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if (s[mid].d <= d) lo = mid; else hi = mid;
  }
  const a = s[lo], b = s[hi];
  if (!withPos(a) || !withPos(b)) return null;
  const f = b.d === a.d ? 0 : (d - a.d) / (b.d - a.d);
  return { x: a.x + (b.x - a.x) * f, z: a.z + (b.z - a.z) * f };
}

/**
 * How far a lap ran from the reference lap's line at lap distance `d`, in metres,
 * positive towards the inside of the corner the reference is turning through and
 * negative towards the outside. Null on a straight (no turn to tell inside from
 * outside) or where either lap has no position.
 */
export function insideOffset(lap: Lap, ref: Lap, d: number, window = 20): number | null {
  const r0 = positionAt(ref, d - window), r = positionAt(ref, d), r1 = positionAt(ref, d + window), p = positionAt(lap, d);
  if (!r0 || !r || !r1 || !p) return null;
  const h1 = { x: r.x - r0.x, z: r.z - r0.z }, h2 = { x: r1.x - r.x, z: r1.z - r.z };
  const turn = h1.x * h2.z - h1.z * h2.x;
  const h = { x: r1.x - r0.x, z: r1.z - r0.z };
  const len = Math.hypot(h.x, h.z);
  // Under ~1° of heading change over the window there is no inside to speak of.
  if (len === 0 || Math.abs(turn) / (Math.hypot(h1.x, h1.z) * Math.hypot(h2.x, h2.z) || 1) < 0.02) return null;
  const side = (h.x * (p.z - r.z) - h.z * (p.x - r.x)) / len;
  return side * Math.sign(turn);
}

/** The reference lap's slowest point between two distances: the apex of the corner there. */
export function apexOf(ref: Lap, from: number, to: number): Sample | null {
  let apex: Sample | null = null;
  for (const s of ref.samples) if (s.d >= from && s.d <= to && (!apex || s.speed < apex.speed)) apex = s;
  return apex;
}
