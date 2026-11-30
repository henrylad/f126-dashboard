import { describe, expect, it } from 'vitest';
import type { CarHistory } from '../api/types.ts';
import { lap } from '../laps/testLaps.ts';
import { FUEL_S_PER_KG, fuelModel, pacedLaps, stintPace } from './pace.ts';

/** Your laps 2–4 with 100, 98.4 and 96.8 kg on board: 1.6 kg a lap. */
const mine = [2, 3, 4].map((n) => {
  const l = lap(n, 90_000, []);
  return { ...l, lap: n, stats: { ...l.stats, fuelStartKg: 100 - (n - 2) * 1.6 } };
});

/**
 * A 10-lap race, pit stop at the end of lap 5. Fuel burn makes each lap 48 ms faster
 * (1.6 kg × 30 ms); the mediums lose 100 ms a lap, the hards 50 ms. Lap 4 is a mistake.
 */
function car(): CarHistory {
  const fuel = (n: number) => 1.6 * (n - 1) * FUEL_S_PER_KG * 1000;
  const time = (n: number) => n <= 5 ? 90_000 + 100 * n - fuel(n) : 91_000 + 50 * (n - 5) - fuel(n);
  return {
    carIdx: 3, driver: 'NORRIS', teamId: 484, isPlayer: false, bestLap: 2,
    laps: Array.from({ length: 10 }, (_, i) => {
      const n = i + 1;
      const t = n === 4 ? 99_000 : n === 5 ? 110_000 : n === 6 ? 112_000 : time(n);
      return { lap: n, timeMs: Math.round(t), s1Ms: 0, s2Ms: 0, s3Ms: 0, valid: true, s1Valid: true, s2Valid: true, s3Valid: true };
    }),
    stints: [{ endLap: 5, actualCompound: 17, visualCompound: 17 }, { endLap: null, actualCompound: 18, visualCompound: 18 }],
  };
}

describe('fuelModel', () => {
  it('fits the fuel load per lap through your laps', () => {
    const fuel = fuelModel(mine)!;
    expect(fuel(2)).toBeCloseTo(100, 5);
    expect(fuel(10)).toBeCloseTo(87.2, 5);
    expect(fuel(200)).toBe(0);
  });

  it('needs two of your laps with a fuel load', () => {
    expect(fuelModel(mine.slice(0, 1))).toBeNull();
  });
});

describe('pacedLaps', () => {
  it('leaves out lap 1, in- and out-laps and mistakes', () => {
    const laps = pacedLaps(car(), fuelModel(mine));
    expect(laps.filter((l) => l.clean).map((l) => l.lap)).toEqual([2, 3, 7, 8, 9, 10]);
    expect(laps.map((l) => l.stint)).toEqual([1, 1, 1, 1, 1, 2, 2, 2, 2, 2]);
    expect(laps[6].lapsOnSet).toBe(2);
  });

  it('takes the fuel out of the lap time', () => {
    const [, second] = pacedLaps(car(), fuelModel(mine));
    expect(second.fuelKg).toBeCloseTo(100, 2);
    expect(second.correctedMs).toBe(second.timeMs - 3000);
  });
});

describe('stintPace', () => {
  it('finds each stint\'s tyre degradation once the fuel is taken out', () => {
    const c = car();
    const [mediums, hards] = stintPace(c, pacedLaps(c, fuelModel(mine)));
    expect(mediums.cleanLaps).toBe(2);
    expect(mediums.degMsPerLap).toBeNull(); // two clean laps are not a trend
    expect(hards).toMatchObject({ stint: 2, visualCompound: 18, startLap: 6, endLap: null, cleanLaps: 4 });
    expect(hards.degMsPerLap).toBeCloseTo(50, 0);
    expect(hards.r2).toBeGreaterThan(0.99);
  });

  it('falls back to raw lap times without fuel data', () => {
    const c = car();
    const [, hards] = stintPace(c, pacedLaps(c, null));
    // Raw times hide part of the wear behind the fuel burning off: 50 − 48 ms.
    expect(hards.degMsPerLap).toBeCloseTo(2, 0);
    expect(hards.meanCorrectedMs).toBeNull();
  });
});
