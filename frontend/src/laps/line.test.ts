import { describe, expect, it } from 'vitest';
import { lap, sample } from './testLaps.ts';
import { apexOf, hasLine, insideOffset, linePoints } from './line.ts';

/** A lap round a circle of radius `r` (metres) centred on the origin, a sample every 4 m. */
function round(r: number, id = 1) {
  const len = 2 * Math.PI * 100;
  const samples = Array.from({ length: Math.floor(len / 4) + 1 }, (_, i) => {
    const d = i * 4, a = d / 100; // angle along the reference circle
    return { ...sample(d, d * 20, 150 + 50 * Math.cos(a)), x: r * Math.cos(a), z: r * Math.sin(a) };
  });
  return lap(id, 60_000, [], 'timed', samples);
}

describe('racing line', () => {
  it('knows laps recorded without positions', () => {
    expect(hasLine(lap(1, 60_000, []))).toBe(false);
    expect(hasLine(round(100))).toBe(true);
  });

  it('takes the points within a stretch of the lap', () => {
    expect(linePoints(round(100), 100, 120).map((p) => p.d)).toEqual([100, 104, 108, 112, 116, 120]);
  });

  it('measures how far inside or outside the reference a lap ran', () => {
    const ref = round(100);
    // The circle turns towards its centre: a smaller radius is inside, a larger one outside.
    expect(insideOffset(round(98.5, 2), ref, 300)).toBeCloseTo(1.5, 1);
    expect(insideOffset(round(102, 3), ref, 300)).toBeCloseTo(-2, 1);
  });

  it('has no inside on a straight', () => {
    const straight = (z: number, id: number) => lap(id, 10_000, [], 'timed', [0, 100, 200, 300].map((d) => ({ ...sample(d, d * 10), x: d, z })));
    expect(insideOffset(straight(1, 2), straight(0, 1), 150)).toBeNull();
  });

  it('finds the apex as the reference lap\'s slowest point', () => {
    // Speed is lowest where cos(d/100) = -1, at d = 100π ≈ 314 m.
    expect(apexOf(round(100), 200, 400)!.d).toBe(316);
  });
});
