import { describe, expect, it } from 'vitest';
import { LapView } from './lapView.ts';
import { interpolate, type Sample } from './lapMath.ts';
import { lap, sample } from './testLaps.ts';
import type { LapDelta } from '../api/types.ts';

/** The trace worked out from scratch, as it used to be on every tick. */
const fromScratch = (v: LapView) => v.current.flatMap((sm) => {
  const t = interpolate(v.bestLap!.samples, sm.d, 't');
  return t === null ? [] : [{ d: sm.d, ms: sm.t - t }];
});

const best = lap(1, 100_000, [], 'timed', Array.from({ length: 101 }, (_, i) => sample(i * 50, i * 1000)));

function view() {
  const v = new LapView();
  v.loadHistory({
    sessionUid: 's', playerIdx: 0, playerBestLapId: 1, laps: [best], driverBests: [], outline: [],
    minis: [], lastMinis: [], current: [], savedLaps: [],
  });
  return v;
}

const delta = (from: number, samples: Sample[]): LapDelta => ({
  playerIdx: 0, playerBestLapId: 1, minis: [], lastMinis: [], current: { from, samples },
  addedLaps: [], removedLapIds: [], driverBests: [], outline: [],
});

describe('LapView.deltaTrace', () => {
  it('stays the same as working it out from scratch while the lap grows and rewinds', () => {
    const v = view();
    let n = 0;
    const drive = (count: number) => {
      const samples = Array.from({ length: count }, (_, k) => sample((n + k) * 7, (n + k) * 150));
      v.applyDelta(delta(n, samples));
      n += count;
    };

    drive(5);
    expect(v.deltaTrace()).toEqual(fromScratch(v));
    drive(2);
    drive(3);
    expect(v.deltaTrace()).toEqual(fromScratch(v));

    // A flashback: the server resends the lap from an earlier sample.
    n = 4;
    drive(6);
    expect(v.current).toHaveLength(10);
    expect(v.deltaTrace()).toEqual(fromScratch(v));

    // Past the end of the best lap there is nothing to compare with.
    n = 10;
    v.applyDelta(delta(10, [sample(6000, 200_000)]));
    expect(v.deltaTrace()).toEqual(fromScratch(v));
  });

  it('starts over when the best lap changes, and is empty without one', () => {
    const v = view();
    v.applyDelta(delta(0, [sample(10, 100), sample(20, 300)]));
    expect(v.deltaTrace()).toHaveLength(2);

    const faster = lap(2, 90_000, [], 'timed', [sample(0, 0), sample(5000, 90_000)]);
    v.applyDelta({ ...delta(2, []), addedLaps: [faster], playerBestLapId: 2 });
    expect(v.deltaTrace()).toEqual(fromScratch(v));

    v.applyDelta({ ...delta(2, []), playerBestLapId: null });
    expect(v.deltaTrace()).toEqual([]);
  });
});
