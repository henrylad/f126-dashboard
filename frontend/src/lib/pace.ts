// Race pace from the game's lap history: lap times corrected for the fuel on board,
// which laps are clean enough to compare, and how fast each tyre stint degraded.
import type { CarHistory, TyreStint } from '../api/types.ts';
import type { Lap } from '../laps/lapMath.ts';

/**
 * Lap time cost of fuel weight. 0.03 s per kg is the usual rule of thumb for an F1
 * car; the game doesn't publish its own figure, so treat corrected times as estimates.
 */
export const FUEL_S_PER_KG = 0.03;

/** A lap slower than this share of its stint's median is not race pace (traffic, mistake, safety car). */
export const CLEAN_WITHIN = 1.07;

/**
 * Fuel on board at the start of each lap, from your laps: a straight line through
 * their fuel loads. Every car runs the same distance, so it stands in for the others
 * too. Null without two of your laps with a known fuel load.
 */
export function fuelModel(mine: Lap[]): ((lap: number) => number) | null {
  const pts = mine.filter((l) => l.stats.fuelStartKg !== null && l.stats.fuelStartKg !== undefined).map((l) => [l.lap, l.stats.fuelStartKg!] as const);
  if (new Set(pts.map(([x]) => x)).size < 2) return null;
  const fit = line(pts.map(([x]) => x), pts.map(([, y]) => y))!;
  return (lap) => Math.max(0, fit.intercept + fit.slope * lap);
}

export interface PacedLap {
  lap: number;
  timeMs: number;
  /** Estimated fuel at the lap's start, kg. */
  fuelKg: number | null;
  /** The lap time with an empty tank: timeMs minus what the fuel cost. */
  correctedMs: number | null;
  /** 1-based stint, and how many laps the set had done at the end of this lap. */
  stint: number;
  lapsOnSet: number;
  /** Counts as race pace: valid, not lap 1, not an in- or out-lap, not far off the stint's median. */
  clean: boolean;
}

/** The stint a lap was driven in and its first lap; the last stint runs on. */
function stintOf(stints: TyreStint[], lap: number) {
  let start = 1;
  for (let i = 0; i < stints.length; i++) {
    const end = stints[i].endLap;
    if (end === null || lap <= end || i === stints.length - 1) return { index: i, start, end };
    start = end + 1;
  }
  return { index: 0, start: 1, end: null };
}

export function pacedLaps(car: CarHistory, fuel: ((lap: number) => number) | null): PacedLap[] {
  const laps = car.laps.filter((l) => l.timeMs > 0).map((l) => {
    const st = stintOf(car.stints, l.lap);
    const fuelKg = fuel ? fuel(l.lap) : null;
    // An out-lap starts in the pit lane; an in-lap ends in it (except the last stint, still running).
    const pitLap = (st.index > 0 && l.lap === st.start) || (st.end !== null && l.lap === st.end && st.index < car.stints.length - 1);
    return {
      lap: l.lap, timeMs: l.timeMs, fuelKg: fuelKg === null ? null : Math.round(fuelKg * 100) / 100,
      correctedMs: fuelKg === null ? null : Math.round(l.timeMs - fuelKg * FUEL_S_PER_KG * 1000),
      stint: st.index + 1, lapsOnSet: l.lap - st.start + 1, clean: l.valid && l.lap > 1 && !pitLap,
    };
  });
  // Then drop the outliers of each stint against its median.
  for (const stint of new Set(laps.map((l) => l.stint))) {
    const clean = laps.filter((l) => l.stint === stint && l.clean);
    const median = clean.map((l) => l.timeMs).sort((a, b) => a - b)[Math.floor(clean.length / 2)];
    for (const l of clean) if (l.timeMs > median * CLEAN_WITHIN) l.clean = false;
  }
  return laps;
}

export interface StintPace {
  stint: number;
  visualCompound: number;
  actualCompound: number;
  startLap: number;
  endLap: number | null;
  cleanLaps: number;
  meanMs: number | null;
  meanCorrectedMs: number | null;
  bestCorrectedMs: number | null;
  /** How much slower each lap on the set got, ms per lap, from the fuel-corrected times (raw times without fuel data). */
  degMsPerLap: number | null;
  /** How well a straight line fits (1 = perfectly linear wear). */
  r2: number | null;
  /** Standard deviation of the clean lap times: consistency. */
  sdMs: number | null;
}

/** Each stint of a car: pace, tyre degradation and consistency over its clean laps. Needs 3 clean laps for a trend. */
export function stintPace(car: CarHistory, laps: PacedLap[]): StintPace[] {
  let start = 1;
  return car.stints.map((st, i) => {
    const clean = laps.filter((l) => l.stint === i + 1 && l.clean);
    const times = clean.map((l) => l.correctedMs ?? l.timeMs);
    const fit = clean.length >= 3 ? line(clean.map((l) => l.lapsOnSet), times) : null;
    const out: StintPace = {
      stint: i + 1, visualCompound: st.visualCompound, actualCompound: st.actualCompound, startLap: start, endLap: st.endLap,
      cleanLaps: clean.length,
      meanMs: mean(clean.map((l) => l.timeMs)),
      meanCorrectedMs: clean.every((l) => l.correctedMs !== null) ? mean(clean.map((l) => l.correctedMs!)) : null,
      bestCorrectedMs: clean.length && clean.every((l) => l.correctedMs !== null) ? Math.min(...clean.map((l) => l.correctedMs!)) : null,
      degMsPerLap: fit ? Math.round(fit.slope * 10) / 10 : null,
      r2: fit ? Math.round(fit.r2 * 100) / 100 : null,
      sdMs: clean.length >= 2 ? Math.round(Math.sqrt(times.reduce((s, t) => s + (t - mean(times)!) ** 2, 0) / (times.length - 1))) : null,
    };
    if (st.endLap !== null) start = st.endLap + 1;
    return out;
  });
}

function mean(v: number[]): number | null {
  return v.length ? Math.round(v.reduce((a, b) => a + b, 0) / v.length) : null;
}

/** Least-squares line y = intercept + slope·x, with r². Null without two distinct x. */
function line(x: number[], y: number[]): { slope: number; intercept: number; r2: number } | null {
  const n = x.length;
  const mx = x.reduce((a, b) => a + b, 0) / n, my = y.reduce((a, b) => a + b, 0) / n;
  let sxx = 0, sxy = 0, syy = 0;
  for (let i = 0; i < n; i++) {
    sxx += (x[i] - mx) ** 2;
    sxy += (x[i] - mx) * (y[i] - my);
    syy += (y[i] - my) ** 2;
  }
  if (sxx === 0) return null;
  const slope = sxy / sxx;
  return { slope, intercept: my - slope * mx, r2: syy === 0 ? 1 : (sxy * sxy) / (sxx * syy) };
}
