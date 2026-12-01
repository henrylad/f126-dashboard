// Who drove each car of a session and how their laps are labelled. The server labels
// the files it builds (field_frames.csv, corners.csv) the same way, in
// backend/src/PitWall.Server/Export/DriverLabels.cs, so every file of an export joins
// on its lap column. Keep the two in step.
import { code } from './format.ts';

export interface DriverLabels {
  /** The driver of a car; "Car n" when the game never named it. */
  nameOf(idx: number): string;
  /** "L7" for your laps, "ALO L5" for another driver's. */
  lapLabel(idx: number, lap: number): string;
}

export const fallbackName = (idx: number) => `Car ${idx + 1}`;

/**
 * Other drivers' laps are labelled by their three-letter code. When codes clash (two
 * drivers share one, or the game sent no names and every car is "Car n", code "CAR")
 * the full name is used, and when names clash too, the car number is added.
 * @param known Each car's name by index, as far as known.
 * @param playerIdx Your car, whose laps are labelled by lap number alone.
 * @param cars Cars whose laps are exported; unnamed ones are "Car n" and take part in the
 *   clash check like the rest.
 */
export function driverLabels(known: Map<number, string>, playerIdx: number, cars: number[] = []): DriverLabels {
  const names = new Map(known);
  for (const idx of cars) if (!names.has(idx)) names.set(idx, fallbackName(idx));
  const others = [...names].filter(([idx]) => idx !== playerIdx);
  const labels = new Map<number, string>();
  for (const [idx, name] of others) {
    const c = code(name);
    labels.set(idx, c && others.filter(([, n]) => code(n) === c).length === 1 ? c
      : others.filter(([, n]) => n === name).length === 1 ? name
      : `${name} #${idx + 1}`);
  }
  const nameOf = (idx: number) => names.get(idx) ?? fallbackName(idx);
  return {
    nameOf,
    lapLabel: (idx, lap) => (idx === playerIdx ? `L${lap}` : `${labels.get(idx) ?? code(nameOf(idx))} L${lap}`),
  };
}
