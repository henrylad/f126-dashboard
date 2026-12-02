// Everything the dashboard knows about the current session, as a ZIP of CSV files:
// session facts, one row per lap, every sample, speed traps and tyre sets.
import type { CarHistory, ClassificationRow, LoggedEvent, PreviousSession, SessionField, SetupInfo, Snapshot, TyreStint } from '../api/types.ts';
import type { Lap, LapWheelStats } from '../laps/lapMath.ts';
import { LapView } from '../laps/lapView.ts';
import { LAP_EXTRA_HEADER, SAMPLE_EXTRA_HEADER, lapExtra, sampleExtra, toCsv, type Cell } from './csv.ts';
import { driverLabels, yourLapLabels } from './driverLabels.ts';
import { ACTUAL_TO_LABEL, SESSION_TYPES, WEATHER, team, trackName } from './meta.ts';
import { zip, zipDeflated } from './zip.ts';
import { fuelModel, pacedLaps, stintPace } from './pace.ts';

const COMPOUNDS: Record<number, string> = { 16: 'soft', 17: 'medium', 18: 'hard', 7: 'inter', 8: 'wet' };
const ERS_MODE = ['none', 'medium', 'hotlap', 'boost'];

/** Setup fields in a fixed column order, with their CSV names. */
const SETUP: [keyof SetupInfo, string][] = [
  ['frontWing', 'front_wing'], ['rearWing', 'rear_wing'], ['onThrottle', 'diff_on_throttle_pct'], ['offThrottle', 'diff_off_throttle_pct'],
  ['frontCamber', 'front_camber_deg'], ['rearCamber', 'rear_camber_deg'], ['frontToe', 'front_toe_deg'], ['rearToe', 'rear_toe_deg'],
  ['frontSuspension', 'front_suspension'], ['rearSuspension', 'rear_suspension'], ['frontAntiRollBar', 'front_anti_roll_bar'],
  ['rearAntiRollBar', 'rear_anti_roll_bar'], ['frontRideHeight', 'front_ride_height'], ['rearRideHeight', 'rear_ride_height'],
  ['brakePressure', 'brake_pressure_pct'], ['brakeBias', 'brake_bias_pct'], ['engineBraking', 'engine_braking_pct'],
  ['ballast', 'ballast'], ['fuelLoad', 'fuel_load_kg'], ['nextFrontWing', 'next_front_wing'],
];
const TYRE_PSI = ['tyre_pressure_rl_psi', 'tyre_pressure_rr_psi', 'tyre_pressure_fl_psi', 'tyre_pressure_fr_psi'];
const SETUP_HEADER = [...SETUP.map(([, name]) => `setup_${name}`), ...TYRE_PSI.map((n) => `setup_${n}`)];
const setupCells = (s: SetupInfo | null | undefined): Cell[] =>
  s ? [...SETUP.map(([k]) => s[k] as number), ...s.tyresPressure] : new Array<Cell>(SETUP_HEADER.length).fill(null);

const MINIS = 25;

/** Per-wheel lap summary (your laps recorded by frame), in [RL, RR, FL, FR] order. */
const WHEELS = ['rl', 'rr', 'fl', 'fr'];
const WHEEL_STATS: [keyof LapWheelStats, string][] = [
  ['surfaceAvg', 'tyre_surface_avg_{w}_c'], ['surfaceMax', 'tyre_surface_max_{w}_c'],
  ['innerAvg', 'tyre_inner_avg_{w}_c'], ['innerMax', 'tyre_inner_max_{w}_c'],
  ['pressureAvg', 'tyre_pressure_avg_{w}_psi'], ['brakeMax', 'brake_temp_max_{w}_c'],
  ['spinMax', 'spin_max_{w}_pct'], ['lockMax', 'lock_max_{w}_pct'], ['slipPct', 'slip_over_10pct_{w}_pct'],
];
const WHEEL_HEADER = [
  ...WHEEL_STATS.flatMap(([, name]) => WHEELS.map((w) => name.replace('{w}', w))),
  'ride_height_front_min_mm', 'ride_height_rear_min_mm', 'kerb_pct', 'off_track_pct',
  'balance_deg', 'understeer_pct', 'oversteer_pct', 'side_slip_max_deg',
];
const wheelCells = (w: LapWheelStats | null | undefined): Cell[] =>
  w ? [...WHEEL_STATS.flatMap(([k]) => (w[k] as number[] | null) ?? [null, null, null, null]), w.rideFrontMin, w.rideRearMin, w.kerbPct, w.offTrackPct,
    w.balanceDeg, w.understeerPct, w.oversteerPct, w.sideSlipMaxDeg]
    : new Array<Cell>(WHEEL_HEADER.length).fill(null);

/** Tyre wear, damage and blistering per wheel, for every car's laps. */
const TYRE_HEADER = [
  ...WHEELS.map((w) => `wear_added_${w}_pct`), ...WHEELS.map((w) => `wear_end_${w}_pct`),
  ...WHEELS.map((w) => `tyre_damage_end_${w}_pct`), ...WHEELS.map((w) => `blisters_end_${w}_pct`),
];
const four = (v: number[] | null | undefined): Cell[] => v ?? [null, null, null, null];
const tyreCells = (l: Lap): Cell[] =>
  [...four(l.stats.wearAddedPct), ...four(l.stats.wearEndPct), ...four(l.stats.tyreDamageEnd), ...four(l.stats.blistersEnd)];

const compoundName = (visual: number) => COMPOUNDS[visual] ?? String(visual);
const actualName = (actual: number) => ACTUAL_TO_LABEL[actual] ?? String(actual);

/** The stint a lap was driven in, with its first lap; the last stint runs on. */
function stintOf(stints: TyreStint[], lap: number): { stint: TyreStint; index: number; startLap: number } | null {
  let start = 1;
  for (let i = 0; i < stints.length; i++) {
    const end = stints[i].endLap;
    if (end === null || lap <= end || i === stints.length - 1) return { stint: stints[i], index: i, startLap: start };
    start = end + 1;
  }
  return null;
}

/** Every lap of every car from the game's session history, with the tyres it was driven on. */
function fieldLapsCsv(history: CarHistory[], fuel: ((lap: number) => number) | null): string {
  const rows: Cell[][] = [];
  for (const car of history) {
    const t = car.teamId >= 0 ? team(car.teamId).name : '';
    const paced = new Map(pacedLaps(car, fuel).map((l) => [l.lap, l]));
    for (const l of car.laps) {
      const s = stintOf(car.stints, l.lap);
      const pl = paced.get(l.lap);
      rows.push([
        car.driver, t, car.carIdx, car.isPlayer, l.lap, l.timeMs || null, l.s1Ms || null, l.s2Ms || null, l.s3Ms || null,
        l.valid, l.s1Valid, l.s2Valid, l.s3Valid, l.lap === car.bestLap,
        s ? s.index + 1 : null, s ? compoundName(s.stint.visualCompound) : null, s ? actualName(s.stint.actualCompound) : null,
        s ? l.lap - s.startLap + 1 : null,
        pl?.fuelKg, pl?.correctedMs, pl?.clean ?? false,
      ]);
    }
  }
  return toCsv([
    'driver', 'team', 'car_idx', 'is_player', 'lap', 'lap_time_ms', 's1_ms', 's2_ms', 's3_ms', 'valid', 's1_valid', 's2_valid', 's3_valid',
    'is_best', 'stint', 'compound', 'actual_compound', 'laps_on_set', 'fuel_kg_est', 'fuel_corrected_ms', 'clean',
  ], rows);
}

/** Every car's stints: pace, degradation and consistency over the clean laps. */
function stintPaceCsv(history: CarHistory[], fuel: ((lap: number) => number) | null): string {
  const rows: Cell[][] = [];
  for (const car of history) {
    const t = car.teamId >= 0 ? team(car.teamId).name : '';
    for (const st of stintPace(car, pacedLaps(car, fuel))) {
      rows.push([car.driver, t, car.carIdx, car.isPlayer, st.stint, compoundName(st.visualCompound), actualName(st.actualCompound),
        st.startLap, st.endLap ?? car.laps.at(-1)?.lap ?? null, st.endLap === null, st.cleanLaps, st.meanMs, st.meanCorrectedMs,
        st.bestCorrectedMs, st.degMsPerLap, st.r2, st.sdMs]);
    }
  }
  return toCsv([
    'driver', 'team', 'car_idx', 'is_player', 'stint', 'compound', 'actual_compound', 'start_lap', 'end_lap', 'running',
    'clean_laps', 'mean_ms', 'mean_fuel_corrected_ms', 'best_fuel_corrected_ms', 'deg_ms_per_lap', 'deg_r2', 'lap_time_sd_ms',
  ], rows);
}

/** Each car's strategy: one row per tyre stint. */
function stintsCsv(history: CarHistory[]): string {
  const rows: Cell[][] = [];
  for (const car of history) {
    const lastLap = car.laps.at(-1)?.lap ?? null;
    let start = 1;
    car.stints.forEach((st, i) => {
      const end = st.endLap ?? lastLap;
      rows.push([car.driver, car.teamId >= 0 ? team(car.teamId).name : '', car.carIdx, car.isPlayer, i + 1,
        compoundName(st.visualCompound), actualName(st.actualCompound), start, end, end === null ? null : end - start + 1, st.endLap === null]);
      if (st.endLap !== null) start = st.endLap + 1;
    });
  }
  return toCsv(['driver', 'team', 'car_idx', 'is_player', 'stint', 'compound', 'actual_compound', 'start_lap', 'end_lap', 'laps', 'running'], rows);
}

const COMPOUND_LETTERS: Record<number, string> = { 16: 'S', 17: 'M', 18: 'H', 7: 'I', 8: 'W' };
const RESULT_STATUS = ['invalid', 'inactive', 'active', 'finished', 'did not finish', 'disqualified', 'not classified', 'retired'];
const RESULT_REASON = ['invalid', 'retired', 'finished', 'terminal damage', 'inactive', 'not enough laps completed', 'black flagged',
  'red flagged', 'mechanical failure', 'session skipped', 'session simulated'];

/** The final result, with each car's stints as e.g. "M 1-14, H 15-30". */
function classificationCsv(rows: ClassificationRow[]): string {
  return toCsv([
    'position', 'driver', 'team', 'car_idx', 'is_player', 'laps', 'grid', 'positions_gained', 'points', 'pit_stops',
    'result', 'reason', 'best_lap_ms', 'race_time_s', 'penalties_s', 'penalties', 'race_time_with_penalties_s', 'stints',
  ], rows.map((r) => {
    let start = 1;
    const stints = r.stints.map((st) => {
      const text = `${COMPOUND_LETTERS[st.visualCompound] ?? st.visualCompound} ${start}-${st.endLap ?? ''}`;
      if (st.endLap !== null) start = st.endLap + 1;
      return text;
    }).join(', ');
    return [
      r.position, r.driver, r.teamId >= 0 ? team(r.teamId).name : '', r.carIdx, r.isPlayer, r.laps, r.grid || null, r.grid ? r.grid - r.position : null,
      r.points, r.pitStops, RESULT_STATUS[r.resultStatus] ?? r.resultStatus, RESULT_REASON[r.resultReason] ?? r.resultReason,
      r.bestLapMs || null, r.totalRaceTimeS || null, r.penaltiesS, r.penalties, r.totalRaceTimeS ? r.totalRaceTimeS + r.penaltiesS : null, stints,
    ];
  }));
}

/** What kind of event a code is, so a slow lap can be explained by filtering one column. */
const EVENT_GROUPS: Record<string, string> = {
  SSTA: 'session', SEND: 'session', LGOT: 'session', STLG: 'session', CHQF: 'session', RCWN: 'session',
  SCAR: 'safety car', RDFL: 'safety car', REDF: 'safety car',
  PENA: 'penalty', DTSV: 'penalty', SGSV: 'penalty',
  OVTK: 'overtake', COLL: 'collision', FLBK: 'flashback', RTMT: 'retirement',
  FTLP: 'timing', SPTP: 'timing', TMPT: 'pits', DRSE: 'drs', DRSD: 'drs',
};

function eventsCsv(events: LoggedEvent[], nameOf: (idx: number) => string): string {
  return toCsv([
    'session_time_s', 'code', 'group', 'text', 'driver', 'other_driver', 'lap', 'lap_distance_m', 'your_lap', 'your_lap_distance_m',
    'kind', 'reason', 'value', 'penalty_lap', 'places_gained', 'track_limits',
  ], events.map((e) => [
    e.t, e.code, EVENT_GROUPS[e.code] ?? 'other', e.text, e.vehicle === null ? null : nameOf(e.vehicle), e.other === null ? null : nameOf(e.other),
    e.place?.lap, e.place?.lapDistance, e.playerPlace?.lap, e.playerPlace?.lapDistance,
    e.kind, e.reason, e.value, e.lap, e.placesGained,
    e.trackLimits,
  ]));
}

/** Words for the settings where the game's numbers aren't obvious; the rest stay numbers. */
const SETTING_NAMES: Record<string, string[]> = {
  steeringAssist: ['off', 'on'], brakingAssist: ['off', 'low', 'medium', 'high'],
  gearboxAssist: ['', 'manual', 'manual + suggested gear', 'automatic'], absAssist: ['off', 'on'],
  tractionControlAssist: ['off', 'medium', 'full'], pitAssist: ['off', 'on'], pitReleaseAssist: ['off', 'on'],
  ersAssist: ['off', 'on'], dynamicRacingLine: ['off', 'corners only', 'full'], dynamicRacingLineType: ['2D', '3D'],
  forecastAccuracy: ['perfect', 'approximate'], surfaceType: ['simplified', 'realistic'], tyreTemperature: ['surface only', 'surface and carcass'],
  lowFuelMode: ['easy', 'hard'], raceStarts: ['manual', 'assisted'], cornerCuttingStringency: ['regular', 'strict'],
  parcFermeRules: ['off', 'on'], equalCarPerformance: ['off', 'on'],
};
const snake = (k: string) => k.replace(/[A-Z]/g, (c) => `_${c.toLowerCase()}`);

/** The session's assists and rules as session.csv rows (setting_*). */
function settingsRows(settings: Record<string, number> | null | undefined): [string, Cell][] {
  if (!settings) return [];
  return Object.entries(settings).map(([k, v]) => [`setting_${snake(k)}`, SETTING_NAMES[k]?.[v] || v]);
}

const WEATHER_NAMES = ['clear', 'light cloud', 'overcast', 'light rain', 'heavy rain', 'storm'];

interface Owned { lap: Lap; group: 'yours' | 'driver best'; driver: string; team: string; label: string }

/**
 * Fetches what only the server holds (the whole field's data and your full-rate
 * frames) and builds the ZIP. Each part the server cannot give is left out on its own,
 * and the README's export notes say which and why.
 */
/** CSV files the server builds itself, because they need data only it holds (full-rate frames). */
export const SERVER_CSV = ['frames.csv', 'field_frames.csv', 'corners.csv', 'corner_summary.csv'] as const;

export async function fetchSessionExport(snap: Snapshot, store: LapView, get: typeof fetch = fetch, now = new Date()) {
  // Asked for by session, so a session that has already ended still exports in full.
  const q = `?session=${encodeURIComponent(store.sessionUid)}`;
  const [field, ...csv] = await Promise.all([
    get(`/api/session/field${q}`).then((r) => (r.ok ? (r.json() as Promise<SessionField>) : null)).catch(() => null),
    ...SERVER_CSV.map((name) => get(`/api/session/${name}${q}`).then((r) => (r.ok ? r.text() : null)).catch(() => null)),
  ]);
  // Asked for by session, so they are this session's or empty: each is kept on its own.
  const frames = Object.fromEntries(SERVER_CSV.map((name, i) => [name, csv[i]]));
  // A session change between the dashboard's laps and this request would mix two sessions.
  const sameSession = field && field.sessionUid === store.sessionUid;
  const notes = !field ? [`The server had no data on the whole field for session ${store.sessionUid}: it was unreachable, was restarted, or has moved on several sessions since.`]
    : !sameSession ? [`The server's data on the whole field was for another session (${field.sessionUid}), so it was left out.`]
    : [];
  const { name, files } = sessionFiles(snap, store, now, sameSession ? field : null, frames, notes);
  return { name, data: await zipDeflated(files, now) };
}

/** Exports the session before the current one, which only the server still holds. Null when it has gone. */
export async function fetchPreviousSessionExport(get: typeof fetch = fetch, now = new Date()) {
  const r = await get('/api/session/previous');
  if (!r.ok) return null;
  const previous = (await r.json()) as PreviousSession;
  const store = new LapView();
  store.loadHistory(previous.laps);
  return fetchSessionExport(previous.held, store, get, now);
}

/**
 * @param field The whole field's laps, result and events from the server (GET /api/session/field);
 *   without it the field files are left out.
 * @param serverCsv The server's own CSV files by name (frames.csv, field_frames.csv, corners.csv, corner_summary.csv).
 */
export function sessionExport(
  snap: Snapshot, store: LapView, now = new Date(), field?: SessionField | null, serverCsv?: Record<string, string | null> | null,
): { name: string; data: Uint8Array<ArrayBuffer> } {
  const { name, files } = sessionFiles(snap, store, now, field, serverCsv, []);
  return { name, data: zip(files, now) };
}

/** The export's files and the ZIP's name. */
function sessionFiles(
  snap: Snapshot, store: LapView, now: Date, field: SessionField | null | undefined, serverCsv: Record<string, string | null> | null | undefined,
  notes: string[],
): { name: string; files: { name: string; text: string }[] } {
  const s = snap.session;
  const p = snap.player;
  const car = (idx: number) => snap.cars.find((c) => c.idx === idx);
  // Names come from the snapshot, then the session history (cars no longer running), the
  // same order the server uses, so its files and these label laps alike.
  const names = new Map(snap.cars.map((c) => [c.idx, c.name]));
  for (const h of field?.history ?? []) if (!names.has(h.carIdx)) names.set(h.carIdx, h.driver);
  const drivers = driverLabels(names, p?.idx ?? store.playerIdx, store.driverBests().map((l) => l.carIdx));
  const driverOf = drivers.nameOf;
  const teamOf = (idx: number) => { const c = car(idx); return c && c.teamId >= 0 ? team(c.teamId).name : ''; };

  const yours = yourLapLabels(store.laps);
  const laps: Owned[] = [
    ...store.laps.map((lap) => ({ lap, group: 'yours' as const, driver: driverOf(lap.carIdx), team: teamOf(lap.carIdx), label: yours.get(lap.id)! })),
    ...store.driverBests().map((lap) => ({ lap, group: 'driver best' as const, driver: driverOf(lap.carIdx), team: teamOf(lap.carIdx), label: drivers.lapLabel(lap.carIdx, lap.lap) })),
  ];

  const session: [string, Cell][] = [
    ['exported_at', now.toISOString()],
    ['source', snap.source],
    ['game_version', snap.gameVersion],
    ['session_uid', s?.uid],
    ['track', s ? trackName(s.trackId) : null],
    ['track_id', s?.trackId],
    ['track_length_m', s?.trackLength],
    ['session_type', s ? SESSION_TYPES[s.sessionType] ?? s.sessionType : null],
    ['total_laps', s?.totalLaps],
    ['session_time_s', snap.sessionTime],
    ['time_left_s', s?.timeLeft],
    ['weather', s ? WEATHER[s.weather] ?? s.weather : null],
    ['track_temp_c', s?.trackTemp],
    ['air_temp_c', s?.airTemp],
    ['pit_speed_limit_kmh', s?.pitSpeedLimit],
    ['sector2_start_m', s?.sector2Start],
    ['sector3_start_m', s?.sector3Start],
    ['player', p ? driverOf(p.idx) : null],
    ['player_team', p ? teamOf(p.idx) : null],
    ['player_position', p?.race.position],
    ['player_speed_trap_kmh', p?.speedTrapKmh || null],
    ['player_speed_trap_lap', p && p.race.speedTrapLap !== 255 ? p.race.speedTrapLap : null],
    ['your_laps', store.laps.length],
    ['driver_best_laps', store.driverBests().length],
    ...SETUP_HEADER.map((name, i): [string, Cell] => [`current_${name}`, setupCells(p?.setup)[i]]),
    ...settingsRows(field?.settings),
  ];

  const lapHeader = [
    'group', 'driver', 'team', 'car_idx', 'lap', 'lap_number', 'kind', 'lap_time_ms', 's1_ms', 's2_ms', 's3_ms',
    ...Array.from({ length: MINIS }, (_, k) => `mini_${k + 1}_ms`),
    'top_speed_kmh', 'avg_speed_kmh', 'speed_trap_kmh', 'full_throttle_pct', 'braking_pct', 'gear_changes',
    'deployed_mj', 'harvested_mj', 'net_mj', 'boost_pct', 'battery_start_mj', 'battery_end_mj',
    'fuel_used_kg', 'tyre_wear_added_pct', 'compound', 'tyre_age_laps', 'samples',
    ...LAP_EXTRA_HEADER,
    ...TYRE_HEADER,
    ...WHEEL_HEADER,
    ...SETUP_HEADER,
  ];
  const ms = (v: number | null | undefined) => (v === null || v === undefined ? null : Math.round(v));
  const lapRows = laps.map(({ lap: l, group, driver, team: t, label }): Cell[] => {
    const st = l.stats;
    return [
      group, driver, t, l.carIdx, label, l.lap, l.kind, l.timeMs, ms(l.sectors[0]), ms(l.sectors[1]), ms(l.sectors[2]),
      ...Array.from({ length: MINIS }, (_, k) => ms(l.minis[k]?.ms)),
      st.topSpeed, st.avgSpeed, st.speedTrapKmh ?? null, st.fullThrottlePct, st.brakingPct, st.gearChanges,
      st.deployedJ / 1e6, st.harvestedJ / 1e6, (st.harvestedJ - st.deployedJ) / 1e6, st.boostPct, st.ersStartJ / 1e6, st.ersEndJ / 1e6,
      st.fuelUsedKg, st.wearDeltaPct, COMPOUNDS[st.compound] ?? st.compound, st.tyreAge, l.samples.length,
      ...lapExtra(l),
      ...tyreCells(l),
      ...wheelCells(l.wheels),
      ...setupCells(l.setup),
    ];
  });

  const sampleHeader = [
    'group', 'driver', 'lap', 'lap_number', 'kind', 'distance_m', 'time_ms', 'speed_kmh', 'throttle', 'brake', 'gear',
    'rpm', 'steer', 'g_lat', 'g_lon', 'ers_j', 'ers_mode', 'slip_front_pct', 'slip_rear_pct', ...SAMPLE_EXTRA_HEADER,
  ];
  const sampleRows: Cell[][] = [];
  for (const { lap: l, group, driver, label } of laps) {
    for (const x of l.samples) {
      sampleRows.push([group, driver, label, l.lap, l.kind, x.d, x.t, x.speed, x.throttle, x.brake, x.gear,
        x.rpm, x.steer, x.gLat, x.gLon, x.ers, ERS_MODE[x.mode] ?? x.mode, x.slipFront, x.slipRear, ...sampleExtra(x)]);
    }
  }

  const trapRows = [...snap.cars]
    .filter((c) => c.speedTrapKmh > 0)
    .sort((a, b) => b.speedTrapKmh - a.speedTrapKmh)
    .map((c, i): Cell[] => [i + 1, c.name, c.teamId >= 0 ? team(c.teamId).name : '', c.idx, c.isPlayer, c.speedTrapKmh, c.speedTrapLap === 255 ? null : c.speedTrapLap]);

  // Laps recorded by frame have these lists even when empty ("no lift and coast" is a finding too).
  // Laps recorded by frame (yours, and other drivers' fastest) have these lists even when empty:
  // "no lift and coast" is a finding too.
  const mineWith = <K extends 'energy' | 'coasts' | 'ersActions' | 'changes'>(k: K) => laps.filter((o) => Array.isArray(o.lap[k]));
  const LAP_COLS = ['driver', 'lap', 'lap_number', 'kind', 'lap_time_ms'];
  const lapCells = (o: Owned): Cell[] => [o.driver, o.label, o.lap.lap, o.lap.kind, o.lap.timeMs];
  const kj = (j: number) => j / 1000;

  const files = [
    { name: 'README.txt', text: README },
    { name: 'session.csv', text: toCsv(['key', 'value'], session) },
    { name: 'laps.csv', text: toCsv(lapHeader, lapRows) },
    { name: 'samples.csv', text: toCsv(sampleHeader, sampleRows) },
    { name: 'speed_traps.csv', text: toCsv(['rank', 'driver', 'team', 'car_idx', 'is_player', 'speed_trap_kmh', 'lap'], trapRows) },
  ];
  // Left out when they are just a header line (no lap has kept its frames yet).
  for (const name of SERVER_CSV) {
    const text = serverCsv?.[name];
    if (typeof text === 'string' && text.indexOf('\n') < text.length - 1) files.push({ name, text });
  }
  const energy = mineWith('energy');
  if (energy.length) {
    files.push({
      name: 'energy_segments.csv',
      text: toCsv(
        [...LAP_COLS, 'segment', 'from_m', 'to_m', 'time_ms', 'deployed_kj', 'harvested_kj', 'net_kj',
          'boost_pct', 'overtake_pct', 'coast_m', 'coast_harvested_kj'],
        energy.flatMap((o) => o.lap.energy!.map((e) => [...lapCells(o), e.index, e.fromM, e.toM, e.timeMs, kj(e.deployedJ), kj(e.harvestedJ),
          kj(e.harvestedJ - e.deployedJ), e.boostPct, e.overtakePct, e.coastM, kj(e.coastHarvestJ)])),
      ),
    });
  }
  const coasts = mineWith('coasts');
  if (coasts.length) {
    files.push({
      name: 'lift_and_coast.csv',
      text: toCsv(
        [...LAP_COLS, 'from_m', 'to_m', 'length_m', 'time_ms', 'entry_kmh', 'exit_kmh', 'harvested_kj', 'ends_on'],
        coasts.flatMap((o) => o.lap.coasts!.map((c) => [...lapCells(o), c.fromM, c.toM, Math.round((c.toM - c.fromM) * 10) / 10, c.ms,
          c.entryKmh, c.exitKmh, kj(c.harvestedJ), c.intoBraking ? 'brake' : 'throttle'])),
      ),
    });
  }
  const actions = mineWith('ersActions');
  if (actions.length) {
    files.push({
      name: 'ers_actions.csv',
      text: toCsv(
        [...LAP_COLS, 'distance_m', 'time_ms', 'action', 'battery_mj'],
        actions.flatMap((o) => o.lap.ersActions!.map((a) => [...lapCells(o), a.d, a.t, a.what, a.ersJ / 1e6])),
      ),
    });
  }
  const changes = mineWith('changes');
  if (changes.length) {
    files.push({
      name: 'lap_changes.csv',
      text: toCsv(
        [...LAP_COLS, 'distance_m', 'time_ms', 'what', 'from', 'to'],
        changes.flatMap((o) => o.lap.changes!.map((c) => [...lapCells(o), c.d, c.t, c.what, c.from, c.to])),
      ),
    });
  }
  if (field?.history.length) {
    const fuel = fuelModel(store.laps);
    files.push({ name: 'field_laps.csv', text: fieldLapsCsv(field.history, fuel) });
    files.push({ name: 'stint_pace.csv', text: stintPaceCsv(field.history, fuel) });
    files.push({ name: 'tyre_stints.csv', text: stintsCsv(field.history) });
  }
  if (field?.pitStops?.length) {
    files.push({
      name: 'pit_stops.csv',
      text: toCsv(
        ['driver', 'team', 'car_idx', 'is_player', 'stop', 'session_time_s', 'lap', 'pit_lane_ms', 'stationary_ms',
          'compound_before', 'compound_after', 'tyre_age_before_laps', 'served_penalty'],
        field.pitStops.map((st) => {
          const n = field.pitStops!.filter((o) => o.carIdx === st.carIdx && o.t <= st.t).length;
          return [driverOf(st.carIdx), teamOf(st.carIdx), st.carIdx, st.carIdx === p?.idx, n, st.t, st.lap, st.laneMs, st.stationaryMs,
            compoundName(st.compoundBefore), compoundName(st.compoundAfter), st.tyreAgeBefore, st.servedPenalty];
        }),
      ),
    });
  }
  if (field?.damage?.length) {
    files.push({
      name: 'damage.csv',
      text: toCsv(
        ['session_time_s', 'driver', 'team', 'car_idx', 'is_player', 'lap', 'lap_distance_m', 'part', 'from_pct', 'to_pct'],
        field.damage.map((d) => [d.t, driverOf(d.carIdx), teamOf(d.carIdx), d.carIdx, d.carIdx === p?.idx, d.place?.lap, d.place?.lapDistance, d.part, d.from, d.to]),
      ),
    });
  }
  if (field?.conditions?.length) {
    const len = s?.trackLength ?? 0;
    const zone = (z: { start: number; end: number }) => (len ? `${Math.round(z.start * len)}-${Math.round(z.end * len)} m` : `${z.start}-${z.end}`);
    files.push({
      name: 'conditions.csv',
      text: toCsv(
        ['session_time_s', 'weather', 'track_temp_c', 'air_temp_c', 'rain_pct', 'safety_car', 'yellow_flag_zones', 'your_lap', 'your_lap_distance_m'],
        field.conditions.map((c) => [c.t, WEATHER_NAMES[c.weather] ?? c.weather, c.trackTemp, c.airTemp, c.rainPct,
          ['none', 'safety car', 'virtual safety car', 'formation lap'][c.safetyCar] ?? c.safetyCar,
          c.yellowZones.map(zone).join('; '), c.playerPlace?.lap, c.playerPlace?.lapDistance]),
      ),
    });
  }
  if (field?.tyreSets?.length) {
    files.push({
      name: 'field_tyre_sets.csv',
      text: toCsv(
        ['driver', 'team', 'car_idx', 'is_player', 'set', 'compound', 'actual_compound', 'wear_pct', 'laps_left', 'usable_life_laps', 'lap_delta_ms', 'available', 'fitted'],
        field.tyreSets.flatMap((c) => c.sets.sets.map((t, i): Cell[] => [driverOf(c.carIdx), teamOf(c.carIdx), c.carIdx, c.carIdx === p?.idx, i + 1,
          compoundName(t.visualCompound), actualName(t.actualCompound), t.wear, t.lifeSpan, t.usableLife, t.lapDeltaMs, t.available, t.fitted])),
      ),
    });
  }
  if (field?.classification.length) files.push({ name: 'classification.csv', text: classificationCsv(field.classification) });
  if (field?.events.length) files.push({ name: 'events.csv', text: eventsCsv(field.events, driverOf) });
  if (p?.tyreSets) {
    files.push({
      name: 'tyre_sets.csv',
      text: toCsv(
        ['set', 'compound', 'actual_compound', 'wear_pct', 'laps_left', 'usable_life_laps', 'lap_delta_ms', 'available', 'fitted', 'recommended_session'],
        p.tyreSets.sets.map((t, i) => [i + 1, COMPOUNDS[t.visualCompound] ?? t.visualCompound, ACTUAL_TO_LABEL[t.actualCompound] ?? t.actualCompound,
          t.wear, t.lifeSpan, t.usableLife, t.lapDeltaMs, t.available, t.fitted, SESSION_TYPES[t.recommendedSession] ?? t.recommendedSession]),
      ),
    });
  }

  files[0].text = README + exportNotes(new Set(files.map((f) => f.name)), field, serverCsv, store, notes);

  const track = s ? trackName(s.trackId).toLowerCase().replace(/[^a-z0-9]+/g, '-') : 'session';
  const stamp = now.toISOString().slice(0, 16).replace('T', '_').replace(':', '-');
  return { name: `pitwall-${track}-${stamp}.zip`, files };
}

/** Why files the README describes are missing from this export, so nobody has to guess. */
function exportNotes(
  has: Set<string>, field: SessionField | null | undefined, serverCsv: Record<string, string | null> | null | undefined,
  store: LapView, given: string[],
): string {
  const notes = [...given];
  const missing = (names: string[], why: string) => {
    const gone = names.filter((n) => !has.has(n));
    if (gone.length) notes.push(`${gone.join(', ')}: ${why}`);
  };
  if (!field) {
    notes.push('field_laps.csv, stint_pace.csv, tyre_stints.csv, pit_stops.csv, damage.csv, conditions.csv, field_tyre_sets.csv, '
      + 'classification.csv, events.csv and the setting_* rows of session.csv are missing: they come from the server\'s data on the whole field.');
  } else {
    missing(['field_laps.csv', 'stint_pace.csv', 'tyre_stints.csv'], 'the game sent no lap history for any car.');
    missing(['pit_stops.csv'], 'nobody pitted.');
    missing(['damage.csv'], 'no car was damaged.');
    missing(['conditions.csv'], 'the game sent no session data.');
    missing(['field_tyre_sets.csv'], 'the game sent no car\'s tyre sets.');
    missing(['classification.csv'], 'the session has no final result (it hadn\'t ended).');
    missing(['events.csv'], 'race control reported nothing.');
  }
  if (!serverCsv) {
    missing([...SERVER_CSV], 'the server builds these, and wasn\'t asked.');
  } else {
    for (const name of SERVER_CSV) {
      if (has.has(name)) continue;
      const text = serverCsv[name];
      notes.push(`${name}: ${typeof text !== 'string' ? 'the server could not be reached for it.'
        : name === 'frames.csv' ? 'none of your laps has its full-rate frames on the server (laps from before the server last started have none).'
        : name === 'field_frames.csv' ? 'no other driver\'s fastest lap has its full-rate frames on the server.'
        : 'no timed lap to find the corners on.'}`);
    }
  }
  missing(['energy_segments.csv', 'lift_and_coast.csv', 'ers_actions.csv', 'lap_changes.csv'],
    store.laps.length ? 'no lap was recorded at the game\'s full rate (or nothing of the kind happened).' : 'no laps yet.');
  missing(['tyre_sets.csv'], 'the game hasn\'t sent your tyre sets.');
  return notes.length ? `\nExport notes\n------------\n\n${notes.map((n) => `- ${n}`).join('\n')}\n` : '';
}

const README = `Pit Wall session export
======================

Everything the dashboard recorded in this session: your laps (every kind) and each
other driver's fastest lap. Numbers use a dot as decimal separator. Files with one
row per lap or event start with driver and lap (e.g. "L7" or "NOV L5"), the same in
every file, so they join on those two columns. Where two drivers share a code, or the
game sent no names ("Car 3"), the lap carries the full name instead ("Car 3 L5").

session.csv      Track, session type, weather, temperatures, your speed trap and your
                 current car setup (current_setup_*), as key,value pairs. setting_* are
                 the session's assists (traction control, ABS, gearbox, racing line, ...)
                 and rules (AI difficulty, damage, corner cutting, safety car, ...);
                 laps with assists on don't compare with laps without.
laps.csv         One row per lap. group = yours / driver best. kind = timed (clean lap
                 from line to line), invalid, out, in, pit or partial.
                 s1..s3 and mini_1..mini_25 in ms. Energy in MJ (battery holds 4 MJ).
                 speed_trap_kmh: the game only reports each car's fastest trap pass, so
                 a lap has it only when it set a new fastest pass for that car.
                 position_start/_end: race position at the start and end of the lap.
                 ahead_min_s: closest time gap to a car ahead on track during the lap.
                 traffic_pct: share of the lap within 1.5 s of a car ahead on track
                 (slipstream or dirty air); near 0 = clean air. Compare clean laps.
                 safety_car: safety car / VSC / formation lap during the lap.
                 warnings, track_limit_warnings: warnings given during the lap.
                 flashback: a flashback rewound into the lap.
                 yellow_flag / blue_flag: the car was shown a yellow flag (danger,
                 lift) or a blue flag (being lapped) during the lap.
                 wear_added_*/wear_end_*: tyre wear per wheel added in the lap and at
                 its end; tyre_damage_end_*, blisters_end_*: at the end of the lap
                 (every car).
                 Per wheel (rl, rr, fl, fr; your laps only, from the full-rate frames):
                 tyre surface / inner (carcass) temperature average and peak, average
                 pressure, peak brake temperature, highest wheelspin and deepest lock
                 (slip ratio %), share of the lap beyond 10 % slip; lowest front and
                 rear ride height; share of the lap with a wheel on a kerb / off track.
                 Other drivers' fastest laps have the kerbs and brake temperatures too,
                 but no slip, ride height or balance (only your car sends it). Their tyre
                 temperatures and pressures are empty when the game sent fixed stand-in
                 values all lap, as it does for AI cars (e.g. 90 C on softs).
                 Slip only counts above 30 km/h (at a standing start it reads 300 %).
                 balance_deg: mean front-minus-rear slip angle while cornering (> 1 G);
                 above 0 = understeer, below 0 = oversteer. understeer_pct /
                 oversteer_pct: share of cornering beyond 1 deg either way.
                 side_slip_max_deg: the car's largest slide angle.
                 setup_*: your setup at the end of that lap (empty for other drivers).
frames.csv       Your laps at the game's full UDP rate (set it to 60 Hz in the game's
                 telemetry settings): every frame, about one every 1.5 m at 300 km/h,
                 so braking points are exact. Same channels as samples.csv plus
                 session_time_s, clutch, g_vert, ERS counters (deployed_lap_j,
                 harvested_lap_j, ice_kw, mguk_kw) and per wheel (rl, rr, fl, fr):
                 slip ratio % and angle (deg), tyre surface and inner temperature (C),
                 pressure (psi), brake temperature (C), suspension travel (mm), load
                 (N) and the surface under it (kerbs = rumble strip), plus front and
                 rear ride height (mm). Kept for your latest 40 laps and your best.
                 Also brake bias, fuel mix, traction control, ABS, pit limiter and the
                 flag shown, and the car's balance: balance_deg (front minus rear slip
                 angle; > 0 understeer, < 0 oversteer), side_slip_deg (how much the car
                 slides), yaw_rate_deg_s, wheel_angle_deg (steered front wheels), roll and
                 pitch, and per wheel speed, lateral/longitudinal force and camber.
field_frames.csv Every other driver's fastest lap at full rate, same columns after a
                 driver column. Their extended-motion columns (slip, suspension, load,
                 ride height, balance, forces) are empty: only your car sends them.
corners.csv      The corners, found on your fastest lap (from where it slows by at least
                 15 km/h), and how each lap took each one: braking point (brake > 10 %),
                 lift point (throttle < 90 %), peak brake, apex, minimum speed and gear,
                 back on the throttle, exit speed, time through the corner, time over the
                 corner's stretch (half the straights either side; they add up to the lap
                 time), its gap to your fastest lap, and the balance on entry, at the
                 apex and on exit (your laps only).
corner_summary.csv
                 Each corner over your timed laps: its stretch, the best time and the lap
                 that set it, and how consistent you were (mean and standard deviation of
                 the stretch time, braking point and minimum speed). The last row is the
                 theoretical best lap (sum of the best stretches).
samples.csv      Every sample of every lap above, about one every 4 m.
                 throttle/brake 0..1, steer -1 (left) .. +1 (right), g_lon < 0 = braking,
                 ers_j = battery charge in joules, ers_mode = deploy mode,
                 slip_*_pct = mean wheel slip per axle (your laps only; positive =
                 wheelspin, negative = locking).
                 position = race position; gap_ahead_ms = race interval to the car one
                 place ahead (timing, 0 for the leader); ahead_m / ahead_s = distance
                 and time to the car physically ahead on track (any car, also in
                 practice and qualifying; within ~1.5 s = slipstream or dirty air).
                 x, y, z = world position in metres (y is up) for comparing lines.
                 overtake = 2026 overtake mode for this lap (the game's "overtake
                 active"): it only changes at the detection point, earned there within
                 1 s of the car ahead and kept for the lap, so it is not the moment the
                 extra energy is used; always on in qualifying and practice.
                 aero_mode 0 corner, 1 straight.
speed_traps.csv  Each driver's fastest speed-trap pass this session and its lap.
energy_segments.csv
                 Your laps and other drivers' fastest, split into the 25 mini sectors: time, energy deployed and
                 harvested (kJ, from the game's counters, so both can happen in one
                 stretch), the share in Boost and with overtake mode earned for the lap
                 (see samples.csv), and the lift-and-
                 coast distance (neither pedal above 5 % at > 80 km/h) with what it
                 harvested. Shows where energy is won and spent on the lap.
lift_and_coast.csv
                 Every stretch of at least 10 m off the throttle and not yet braking on
                 your laps and other drivers' fastest: where, how long, speed in and out, energy harvested, and
                 whether it ended on the brake (lift before a braking point) or back on
                 the throttle. Compare the same corner across laps to see whether
                 lifting gains energy or only costs time.
ers_actions.csv  Every switch of Boost and deploy mode, and overtake mode earned / lost
                 at the detection point (your laps and other drivers' fastest), to
                 the frame: where on the lap, when, and the battery charge (MJ).
field_laps.csv   Every lap of every car this session as the game timed it (not just
                 their best): lap time, sectors, which were valid, whether it is the
                 car's best, and the tyre stint, compound and laps on that set. Compare
                 your race pace with theirs, lap by lap.
                 fuel_kg_est: fuel on board at the lap's start, estimated for every car
                 from your own fuel loads (same race distance). fuel_corrected_ms: the
                 lap time with an empty tank, at 0.03 s per kg (a rule of thumb; the game
                 doesn't publish its figure). clean: counts as race pace (valid, not lap
                 1, not an in- or out-lap, within 7 % of the stint's median).
stint_pace.csv   Every car's stints over their clean laps: mean, fuel-corrected and best
                 lap time, tyre degradation (deg_ms_per_lap: how much slower each lap on
                 the set got, from the fuel-corrected times; deg_r2 near 1 = steady wear)
                 and lap_time_sd_ms (consistency). Needs 3 clean laps for a trend.
tyre_stints.csv  Every car's strategy: one row per tyre stint with compound, first and
                 last lap and length (running = still on that set; end_lap is then the
                 last completed lap).
classification.csv
                 The final result once the session has ended: position, laps, grid and
                 places gained, points, pit stops, result and reason, best lap, race
                 time (s, without and with penalties) and the stints, e.g. "M 1-14, H 15-30".
events.csv       Everything race control reported, in order: session time, what
                 happened (group: safety car, penalty, overtake, collision, flashback,
                 ...), the cars involved, where the car and you were on your laps, and
                 the details: penalty kind and infringement (track_limits = true for
                 corner cutting / running wide), seconds, safety car type and phase,
                 collision severity, the time a flashback went back to (value), trap
                 speed. Explains slow laps: SC/VSC, warnings, contact, flashbacks.
lap_changes.csv  Every setting changed and flag shown during a lap: brake bias, fuel
                 mix, traction control, ABS, pit limiter and the flag shown to the car
                 (none / green / blue / yellow), with where and when, before and after.
pit_stops.csv    Every car's pit stops: lap, time from pit entry to exit (pit_lane_ms),
                 time stopped in the box (stationary_ms; 0 = drive-through), tyres
                 before and after, age of the old set, and whether it served a penalty.
damage.csv       Every car's damage as it happened: when, where on the lap, the part
                 (wings, floor, diffuser, sidepod, gearbox, engine, tyres, brakes, DRS/ERS
                 faults, engine failures) and the damage before and after, %. A part is
                 logged once it moved 2 points, so a hit is one row and slow wear a few.
conditions.csv   How the session's conditions changed: a row whenever the weather, track
                 or air temperature, the chance of rain, the safety car or the yellow
                 flags changed, with the yellow zones in metres of the lap and where you
                 were at the time.
field_tyre_sets.csv
                 Every car's tyre sets as the game last reported them: compound, wear,
                 laps left, whether available and fitted. Shows what the others still
                 have for the rest of the race.
tyre_sets.csv    Your tyre sets for the weekend (when the game sent them):
                 wear, laps left, lap time against the fitted set.

Other drivers' telemetry is empty (zeros) when they keep it private.
`;
