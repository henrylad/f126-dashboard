// Archived laps as the server sends them, and the maths the charts need on them.
import type { SetupInfo, Wheels } from '../api/types.ts';

export interface Sample {
  d: number; // lap distance, metres
  t: number; // lap time, ms
  speed: number;
  throttle: number;
  brake: number;
  gear: number;
  ers: number; // ERS store, J
  mode: number; // ERS deploy mode (3 = Boost)
  steer: number; // −1 full left … +1 full right
  rpm: number;
  gLat: number;
  gLon: number;
  /** Mean slip ratio per axle in %; only on your own laps. */
  slipFront: number | null;
  slipRear: number | null;
  /** Race position; 0 on laps recorded before positions were kept. */
  pos?: number;
  /** Race interval to the car one position ahead, ms (0 for the leader). */
  gapMs?: number;
  /** Metres to the nearest car physically ahead on track; null when none or in the pits. */
  aheadM?: number | null;
  /** World position in metres (y is up); missing on laps recorded before positions were kept. */
  x?: number;
  y?: number;
  z?: number;
  /** 2026 overtake mode active. */
  ot?: boolean;
  /** Active aero: 0 corner mode, 1 straight mode. */
  aero?: number;
}

/** Sample channels that are always numbers, so they can be interpolated. */
export type NumKey = { [K in keyof Sample]-?: Sample[K] extends number ? K : never }[keyof Sample];

/** 0 = not counted (out/in-lap, pits, invalid), 1 = slower than PB, 2 = personal best, 3 = fastest overall */
export type MiniColour = 0 | 1 | 2 | 3;
export interface MiniSector { ms: number; colour: MiniColour }

/** timed = clean lap from line to line; the rest are shown but never used as a reference. */
export type LapKind = 'timed' | 'invalid' | 'out' | 'in' | 'pit' | 'partial';

export interface LapStats {
  topSpeed: number;
  avgSpeed: number | null;
  fullThrottlePct: number;
  brakingPct: number;
  deployedJ: number;
  harvestedJ: number;
  boostPct: number;
  ersStartJ: number;
  ersEndJ: number;
  fuelUsedKg: number | null;
  /** Fuel in the tank at the lap's start, kg. */
  fuelStartKg?: number | null;
  wearDeltaPct: number | null;
  compound: number;
  tyreAge: number;
  gearChanges: number;
  /** This lap's speed-trap speed; only known when it set the car's fastest pass so far. */
  speedTrapKmh?: number | null;
  /** Race position at the start and end of the lap. */
  posStart?: number | null;
  posEnd?: number | null;
  /** Closest time gap to a car ahead on track during the lap, s. */
  aheadMinS?: number | null;
  /** Share of the lap within 1.5 s of a car ahead on track (slipstream or dirty air), %. */
  trafficPct?: number | null;
  /** Safety car during the lap: 0 none, 1 Safety Car, 2 VSC, 3 formation lap. */
  safetyCar?: number;
  /** Warnings given during the lap (all kinds, and track limits). */
  warnings?: number | null;
  trackLimitWarnings?: number | null;
  /** A flashback rewound into this lap. */
  flashback?: boolean;
  /** A yellow / blue flag was shown to the car during the lap. */
  yellowFlag?: boolean;
  blueFlag?: boolean;
  /** Per wheel [RL, RR, FL, FR]: tyre wear added during the lap and at its end, %; tyre damage and blistering at its end, %. */
  wearAddedPct?: Wheels<number> | null;
  wearEndPct?: Wheels<number> | null;
  tyreDamageEnd?: Wheels<number> | null;
  blistersEnd?: Wheels<number> | null;
}

export interface Lap {
  id: number; // unique in the session (lap numbers can repeat after the pits)
  carIdx: number;
  lap: number;
  kind: LapKind;
  timeMs: number;
  sectors: [number | null, number | null, number | null];
  samples: Sample[];
  minis: (MiniSector | null)[];
  stats: LapStats;
  /** Set on your laps from earlier sessions (carIdx is -1 then). */
  saved?: { savedAt: string; sessionType: number } | null;
  /** Your setup at the end of the lap; null for other drivers. */
  setup?: SetupInfo | null;
  /** Per-wheel summary from the full-rate frames; your laps and other drivers' fastest, recorded by frame. */
  wheels?: LapWheelStats | null;
  /** Energy per mini sector from the game's counters; only your laps recorded by frame. */
  energy?: EnergySegment[] | null;
  /** Every lift-and-coast stretch; only your laps recorded by frame. */
  coasts?: CoastZone[] | null;
  /** Where Boost and overtake mode were switched; only your laps recorded by frame. */
  ersActions?: ErsAction[] | null;
  /** Settings you changed and flags you were shown; only your laps recorded by frame. */
  changes?: LapChange[] | null;
}

export interface LapChange {
  d: number;
  t: number;
  /** "brake bias" | "fuel mix" | "traction control" | "abs" | "pit limiter" | "flag" */
  what: string;
  from: string;
  to: string;
}

export interface ErsAction {
  d: number;
  t: number;
  /** "boost on" | "boost off" | "overtake earned" | "overtake lost" | "mode none/medium/hotlap" */
  what: string;
  /** Battery charge at that moment, J. */
  ersJ: number;
}

/** Off the throttle and not yet braking. */
export interface CoastZone {
  fromM: number;
  toM: number;
  ms: number;
  entryKmh: number;
  exitKmh: number;
  harvestedJ: number;
  /** Ended on the brakes rather than back on the throttle. */
  intoBraking: boolean;
}

export interface EnergySegment {
  /** 1-based mini sector. */
  index: number;
  fromM: number;
  toM: number;
  timeMs: number;
  deployedJ: number;
  harvestedJ: number;
  boostPct: number;
  overtakePct: number;
  /** Distance with neither pedal above 5 % (lift and coast), and what it harvested. */
  coastM: number;
  coastHarvestJ: number;
}

/** Per wheel, ordered [RL, RR, FL, FR]. */
export interface LapWheelStats {
  /** Tyre surface and carcass temperature, °C; null where the game sent fixed values (AI cars). */
  surfaceAvg: Wheels<number> | null;
  surfaceMax: Wheels<number> | null;
  innerAvg: Wheels<number> | null;
  innerMax: Wheels<number> | null;
  /** PSI; null like the temperatures. */
  pressureAvg: Wheels<number> | null;
  /** Brake temperature, °C. */
  brakeMax: Wheels<number>;
  /** Highest wheelspin and deepest lock, positive slip ratios in %; null on other drivers' laps. */
  spinMax: Wheels<number> | null;
  lockMax: Wheels<number> | null;
  /** Share of the lap beyond 10 % slip, %; null on other drivers' laps. */
  slipPct: Wheels<number> | null;
  /** Lowest ride height, mm. */
  rideFrontMin: number | null;
  rideRearMin: number | null;
  /** Share of the lap with a wheel on a kerb / off the track, %. */
  kerbPct: number;
  offTrackPct: number;
  /** Mean front-minus-rear slip angle while cornering, ° (above zero = understeer). */
  balanceDeg?: number | null;
  /** Share of cornering clearly understeering / oversteering, %. */
  understeerPct?: number | null;
  oversteerPct?: number | null;
  /** Largest sideslip angle of the car, °. */
  sideSlipMaxDeg?: number | null;
}

/** Short date of a lap from an earlier session, e.g. "24 Nov". */
export function savedDate(l: Lap): string {
  if (!l.saved) return '';
  return new Date(l.saved.savedAt).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' });
}

export function interpolate(samples: Sample[], d: number, key: NumKey): number | null {
  if (!samples.length || d < samples[0].d || d > samples[samples.length - 1].d) return null;
  let lo = 0, hi = samples.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if (samples[mid].d <= d) lo = mid; else hi = mid;
  }
  const a = samples[lo], b = samples[hi];
  const f = b.d === a.d ? 0 : (d - a.d) / (b.d - a.d);
  return a[key] + (b[key] - a[key]) * f;
}

/** Sum of the best time in each mini sector across laps — the lap you could have done. */
export function theoreticalBest(laps: Lap[]): number | null {
  const timed = laps.filter((l) => l.kind === 'timed');
  if (!timed.length) return null;
  let sum = 0;
  for (let k = 0; k < (timed[0].minis.length || 0); k++) {
    const times = timed.map((l) => l.minis[k]?.ms).filter((v): v is number => !!v);
    if (!times.length) return null;
    sum += Math.min(...times);
  }
  return sum;
}
