import { describe, expect, it } from 'vitest';
import { driverLabels, yourLapLabels } from './driverLabels.ts';
import { code } from './format.ts';

// The same cases as backend/tests/PitWall.Server.Tests/DriverLabelsTests.cs: both sides must label laps alike.
const of = (...names: string[]) => driverLabels(new Map(names.map((n, i) => [i, n])), 0);

describe('driverLabels', () => {
  it("labels other drivers' laps by their code and yours by lap alone", () => {
    const d = of('VERSTAPPEN', 'ALONSO', 'NORRIS');
    expect(d.lapLabel(0, 7)).toBe('L7');
    expect(d.lapLabel(1, 5)).toBe('ALO L5');
    expect(d.lapLabel(2, 12)).toBe('NOR L12');
    expect(d.nameOf(1)).toBe('ALONSO');
  });

  it('uses the full name where codes clash', () => {
    // Without names from the game every car is "Car n", and every code is "CAR".
    const d = of('VERSTAPPEN', 'Car 2', 'Car 3', 'HAMILTON', 'HAMANN');
    expect(d.lapLabel(1, 27)).toBe('Car 2 L27');
    expect(d.lapLabel(2, 27)).toBe('Car 3 L27');
    expect(d.lapLabel(3, 4)).toBe('HAMILTON L4');
    expect(d.lapLabel(4, 4)).toBe('HAMANN L4');
  });

  it('adds the car number where names clash', () => {
    const d = of('Player', 'Player', 'Player', 'NORRIS');
    expect(d.lapLabel(1, 3)).toBe('Player #2 L3');
    expect(d.lapLabel(2, 3)).toBe('Player #3 L3');
    expect(d.lapLabel(3, 3)).toBe('NOR L3');
  });

  it('gives cars known by no name labels of their own', () => {
    const d = driverLabels(new Map([[0, 'VERSTAPPEN'], [3, 'NORRIS']]), 0, [5, 7, 3]);
    expect([d.lapLabel(5, 6), d.lapLabel(7, 6), d.lapLabel(3, 6)]).toEqual(['Car 6 L6', 'Car 8 L6', 'NOR L6']);
    expect(d.nameOf(5)).toBe('Car 6');
  });

  it("codes match the server's", () => {
    expect(code('Pérez')).toBe('PÉR');
    expect(code("O'Donnell")).toBe('ODO');
    expect(code('ßanne')).toBe('SSAN');
    expect(code('42')).toBe('');
    expect(driverLabels(new Map(), 0).nameOf(8)).toBe('Car 9');
  });

  it('gives your laps with a repeated number a letter', () => {
    // Qualifying: the game kept lap 2 through the garage, twice.
    const labels = yourLapLabels([{ id: 1, lap: 1 }, { id: 2, lap: 2 }, { id: 3, lap: 2 }, { id: 4, lap: 2 }, { id: 5, lap: 3 }]);
    expect([...labels.values()]).toEqual(['L1', 'L2', 'L2b', 'L2c', 'L3']);
  });
});
