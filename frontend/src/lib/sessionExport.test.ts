import { describe, expect, it } from 'vitest';
import type { CarRow, PlayerDetail, SessionField, SetupInfo, Snapshot } from '../api/types.ts';
import { LapView } from '../laps/lapView.ts';
import type { LapWheelStats } from '../laps/lapMath.ts';
import { lap, sample } from '../laps/testLaps.ts';
import { fetchPreviousSessionExport, fetchSessionExport, sessionExport } from './sessionExport.ts';
import { unzip } from './testZip.ts';

const setup = { frontWing: 28, rearWing: 24, brakeBias: 55, tyresPressure: [21.2, 21.2, 23.1, 23.1] } as unknown as SetupInfo;

const w4 = (a: number, b: number, c: number, d: number): [number, number, number, number] => [a, b, c, d];

function fixture() {
  const samples = [
    { ...sample(0, 0, 180), pos: 3, gapMs: 850, aheadM: 25, x: 10.5, y: 2, z: -40.25, ot: true, aero: 1 },
    sample(1000, 82_700),
  ];
  const wheels = {
    surfaceAvg: [95, 96, 101, 103], surfaceMax: [104, 105, 110, 115], innerAvg: [100, 100, 104, 104], innerMax: [102, 102, 107, 108],
    pressureAvg: [22.1, 22.1, 24.3, 24.4], brakeMax: [640, 650, 910, 905], spinMax: [21.5, 8, 0.4, 0.3], lockMax: [2, 2, 14, 3],
    slipPct: [3.2, 0.4, 0.8, 0], rideFrontMin: 6.5, rideRearMin: 31, kerbPct: 4.2, offTrackPct: 0.3,
    balanceDeg: 0.8, understeerPct: 41, oversteerPct: 6.5, sideSlipMaxDeg: 4.2,
  } as LapWheelStats;
  const energy = [
    { index: 1, fromM: 0, toM: 218.8, timeMs: 3000, deployedJ: 120_000, harvestedJ: 0, boostPct: 100, overtakePct: 0, coastM: 0, coastHarvestJ: 0 },
    { index: 2, fromM: 218.8, toM: 437.6, timeMs: 3100, deployedJ: 10_000, harvestedJ: 150_000, boostPct: 0, overtakePct: 0, coastM: 42.5, coastHarvestJ: 30_000 },
  ];
  const coasts = [{ fromM: 1210, toM: 1262.5, ms: 640, entryKmh: 302, exitKmh: 291, harvestedJ: 48_000, intoBraking: true }];
  const ersActions = [{ d: 4210.5, t: 61_250, what: 'overtake earned', ersJ: 2_150_000 }];
  const changes = [{ d: 1250, t: 18_000, what: 'brake bias', from: '56', to: '54' }];
  const mine = { ...lap(4, 82_700, [3000, 3100], 'timed', samples), setup, wheels, energy, coasts, ersActions, changes, stats: { ...lap(4, 0, []).stats, speedTrapKmh: 331.5, posStart: 3, posEnd: 2, aheadMinS: 0.42, trafficPct: 37.5, safetyCar: 2, warnings: 1, trackLimitWarnings: 1, flashback: false,
    yellowFlag: true, blueFlag: false, wearAddedPct: w4(2.1, 2.2, 1.6, 1.7), wearEndPct: w4(12, 12.5, 9, 9.4), tyreDamageEnd: w4(3, 3, 1, 1), blistersEnd: w4(0, 4, 0, 0) } };
  const theirs = { ...lap(9, 82_200, []), carIdx: 3, coasts: [{ fromM: 1205, toM: 1250, ms: 560, entryKmh: 305, exitKmh: 294, harvestedJ: 40_000, intoBraking: true }] };
  const store = new LapView();
  store.loadHistory({
    sessionUid: 's1', playerIdx: 0, playerBestLapId: 4, laps: [mine], driverBests: [theirs], outline: [], minis: [], lastMinis: [], current: [], savedLaps: [],
  });
  const cars = [
    { idx: 0, name: 'VERSTAPPEN', teamId: 478, isPlayer: true, speedTrapKmh: 331.5, speedTrapLap: 4 },
    { idx: 3, name: 'NORRIS', teamId: 484, isPlayer: false, speedTrapKmh: 334, speedTrapLap: 9 },
  ] as CarRow[];
  const player = { idx: 0, setup, speedTrapKmh: 331.5, race: { position: 2, speedTrapLap: 4 }, tyreSets: null } as unknown as PlayerDetail;
  const snap = {
    source: 'sim', gameVersion: '1.25', sessionTime: 400, cars, player, events: [],
    session: { uid: 's1', trackId: 42, trackLength: 5470, sessionType: 15, totalLaps: 30, weather: 1, trackTemp: 41, airTemp: 28 },
  } as unknown as Snapshot;
  const hl = (n: number, timeMs: number, valid = true) => ({ lap: n, timeMs, s1Ms: 27_000, s2Ms: 30_000, s3Ms: timeMs - 57_000, valid, s1Valid: valid, s2Valid: true, s3Valid: true });
  const field: SessionField = {
    sessionUid: 's1',
    history: [
      { carIdx: 0, driver: 'VERSTAPPEN', teamId: 478, isPlayer: true, bestLap: 2, laps: [hl(1, 84_000), hl(2, 82_700), hl(3, 83_100)],
        stints: [{ endLap: 2, actualCompound: 17, visualCompound: 17 }, { endLap: null, actualCompound: 18, visualCompound: 18 }] },
      { carIdx: 3, driver: 'NORRIS', teamId: 484, isPlayer: false, bestLap: 1, laps: [hl(1, 82_200), hl(2, 82_900, false)],
        stints: [{ endLap: null, actualCompound: 16, visualCompound: 16 }] },
    ],
    conditions: [
      { t: 0, weather: 1, trackTemp: 41, airTemp: 28, rainPct: 0, safetyCar: 0, yellowZones: [], playerPlace: null },
      { t: 640.5, weather: 1, trackTemp: 40, airTemp: 28, rainPct: 10, safetyCar: 0, yellowZones: [{ start: 0.4, end: 0.5 }], playerPlace: { lap: 8, lapDistance: 1500 } },
    ],
    settings: { tractionControlAssist: 1, absAssist: 0, gearboxAssist: 1, aiDifficulty: 95 },
    tyreSets: [{ carIdx: 3, sets: { fittedIdx: 0, sets: [
      { actualCompound: 17, visualCompound: 17, wear: 34, available: true, recommendedSession: 15, lifeSpan: 9, usableLife: 22, lapDeltaMs: 0, fitted: true },
      { actualCompound: 18, visualCompound: 18, wear: 0, available: true, recommendedSession: 15, lifeSpan: 30, usableLife: 30, lapDeltaMs: 420, fitted: false },
    ] } }],
    damage: [
      { t: 431.2, carIdx: 0, place: { lap: 5, lapDistance: 2004.5 }, part: 'front left wing', from: 0, to: 35 },
    ],
    pitStops: [
      { t: 1210.5, carIdx: 3, lap: 14, laneMs: 21_400, stationaryMs: 2_350, compoundBefore: 17, compoundAfter: 18, tyreAgeBefore: 14, servedPenalty: false },
      { t: 2400, carIdx: 3, lap: 27, laneMs: 26_900, stationaryMs: 7_400, compoundBefore: 18, compoundAfter: 16, tyreAgeBefore: 13, servedPenalty: true },
    ],
    classification: [
      { carIdx: 3, driver: 'NORRIS', teamId: 484, isPlayer: false, position: 1, laps: 30, grid: 2, points: 25, pitStops: 1, resultStatus: 3, resultReason: 2,
        bestLapMs: 82_200, totalRaceTimeS: 2_501.25, penaltiesS: 5, penalties: 1,
        stints: [{ endLap: 14, actualCompound: 17, visualCompound: 17 }, { endLap: 30, actualCompound: 18, visualCompound: 18 }] },
      { carIdx: 0, driver: 'VERSTAPPEN', teamId: 478, isPlayer: true, position: 2, laps: 30, grid: 1, points: 18, pitStops: 1, resultStatus: 3, resultReason: 2,
        bestLapMs: 82_700, totalRaceTimeS: 2_507.5, penaltiesS: 0, penalties: 0, stints: [] },
    ],
    events: [
      { t: 412.5, code: 'PENA', text: 'Warning — VERSTAPPEN: Corner cutting gained time', vehicle: 0, other: null, place: { lap: 5, lapDistance: 1180.4 },
        playerPlace: { lap: 5, lapDistance: 1180.4 }, kind: 'Warning', reason: 'Corner cutting gained time', value: null, lap: 5, placesGained: 0, trackLimits: true },
      { t: 430, code: 'OVTK', text: 'NORRIS passes VERSTAPPEN', vehicle: 3, other: 0, place: { lap: 5, lapDistance: 2010 },
        playerPlace: { lap: 5, lapDistance: 2002 }, kind: null, reason: null, value: null, lap: null, placesGained: null, trackLimits: null },
      { t: 500, code: 'SCAR', text: 'Virtual Safety Car deployed', vehicle: null, other: null, place: { lap: 6, lapDistance: 300 },
        playerPlace: { lap: 6, lapDistance: 300 }, kind: 'Virtual Safety Car', reason: 'deployed', value: null, lap: null, placesGained: null, trackLimits: null },
    ],
  };
  return { snap, store, field };
}

const rows = (csv: string) => {
  const [head, ...rest] = csv.trim().split('\n').map((l) => l.split(','));
  return rest.map((r) => Object.fromEntries(head.map((h, i) => [h, r[i]])));
};

describe('sessionExport', () => {
  const { snap, store, field } = fixture();
  const out = sessionExport(snap, store, new Date('2026-11-27T10:00:00Z'), field);
  const files = unzip(out.data);

  it('names the file after the track and time', () => {
    expect(out.name).toBe('pitwall-madrid-2026-11-27_10-00.zip');
  });

  it('contains the session, laps, samples and speed traps with a README', () => {
    expect(Object.keys(files)).toEqual(['README.txt', 'session.csv', 'laps.csv', 'samples.csv', 'speed_traps.csv', 'energy_segments.csv', 'lift_and_coast.csv', 'ers_actions.csv', 'lap_changes.csv', 'field_laps.csv', 'stint_pace.csv', 'tyre_stints.csv', 'pit_stops.csv', 'damage.csv', 'conditions.csv', 'field_tyre_sets.csv', 'classification.csv', 'events.csv']);
  });

  it('writes the session facts and the current setup', () => {
    const facts = Object.fromEntries(rows(files['session.csv']).map((r) => [r.key, r.value]));
    expect(facts).toMatchObject({ track: 'Madrid', session_type: 'Race', player: 'VERSTAPPEN', current_setup_brake_bias_pct: '55', your_laps: '1' });
  });

  it('writes one row per lap with minis, speed trap and that lap\'s setup', () => {
    const [mine, theirs] = rows(files['laps.csv']);
    expect(mine).toMatchObject({ group: 'yours', driver: 'VERSTAPPEN', lap: 'L4', mini_1_ms: '3000', speed_trap_kmh: '331.5', setup_front_wing: '28', setup_tyre_pressure_fl_psi: '23.1' });
    expect(theirs).toMatchObject({ group: 'driver best', driver: 'NORRIS', lap: 'NOR L9', setup_front_wing: '' });
  });

  it("names and labels other drivers' laps apart even when the game sent no names", () => {
    const f = fixture();
    // Two unnamed cars ("Car n", code CAR) and one that has left the snapshot but is in the session history.
    const nameless = [lap(1, 81_000, []), lap(2, 81_500, []), lap(3, 82_000, [])].map((l, k) => ({ ...l, id: 50 + k, carIdx: [5, 7, 3][k], lap: 6 }));
    f.store.loadHistory({ sessionUid: 's1', playerIdx: 0, playerBestLapId: 4, laps: f.store.laps, driverBests: nameless, outline: [], minis: [], lastMinis: [], current: [], savedLaps: [] });
    const snap = { ...f.snap, cars: f.snap.cars.filter((c) => c.idx === 0) };
    const theirs = rows(unzip(sessionExport(snap, f.store, new Date(), f.field).data)['laps.csv']).filter((r) => r.group === 'driver best');

    expect(theirs.map((r) => [r.driver, r.lap])).toEqual([['Car 6', 'Car 6 L6'], ['Car 8', 'Car 8 L6'], ['NORRIS', 'NOR L6']]);
  });

  it('says how clean each lap was', () => {
    const [mine, theirs] = rows(files['laps.csv']);
    expect(mine).toMatchObject({ position_start: '3', position_end: '2', positions_gained: '1', ahead_min_s: '0.42', traffic_pct: '37.5',
      safety_car: 'virtual safety car', warnings: '1', track_limit_warnings: '1', flashback: 'false' });
    expect(theirs).toMatchObject({ position_start: '', traffic_pct: '', safety_car: '' });
  });

  it('summarises every wheel of your laps', () => {
    const [mine, theirs] = rows(files['laps.csv']);
    expect(mine).toMatchObject({ tyre_surface_avg_fr_c: '103', spin_max_rl_pct: '21.5', lock_max_fl_pct: '14', brake_temp_max_fl_c: '910',
      tyre_pressure_avg_fl_psi: '24.3', ride_height_front_min_mm: '6.5', kerb_pct: '4.2', off_track_pct: '0.3' });
    expect(theirs).toMatchObject({ tyre_surface_avg_fr_c: '', kerb_pct: '' });
  });

  it('writes flags, tyre wear and balance per lap', () => {
    const [mine, theirs] = rows(files['laps.csv']);
    expect(mine).toMatchObject({ yellow_flag: 'true', blue_flag: 'false', wear_added_rl_pct: '2.1', wear_end_fr_pct: '9.4', blisters_end_rr_pct: '4',
      balance_deg: '0.8', understeer_pct: '41', oversteer_pct: '6.5', side_slip_max_deg: '4.2' });
    expect(theirs).toMatchObject({ wear_added_rl_pct: '', balance_deg: '' });
  });

  it('writes every sample of every lap', () => {
    expect(rows(files['samples.csv'])).toHaveLength(4);
  });

  it('writes the traffic, world position and 2026 modes of each sample', () => {
    const [first, second] = rows(files['samples.csv']);
    // 25 m at 180 km/h (50 m/s) is half a second.
    expect(first).toMatchObject({ position: '3', gap_ahead_ms: '850', ahead_m: '25', ahead_s: '0.5', x: '10.5', y: '2', z: '-40.25', overtake: 'true', aero_mode: '1' });
    // Laps recorded before these channels leave them empty.
    expect(second).toMatchObject({ position: '', gap_ahead_ms: '', ahead_m: '', x: '', overtake: '' });
  });

  it('splits the energy of your laps into mini sectors', () => {
    const [first, second] = rows(files['energy_segments.csv']);
    expect(first).toMatchObject({ lap: 'L4', segment: '1', to_m: '218.8', deployed_kj: '120', net_kj: '-120', boost_pct: '100' });
    expect(second).toMatchObject({ harvested_kj: '150', net_kj: '140', coast_m: '42.5', coast_harvested_kj: '30' });
  });

  it('lists the lift-and-coast stretches of your laps', () => {
    expect(rows(files['lift_and_coast.csv'])).toEqual([{
      driver: 'VERSTAPPEN', lap: 'L4', lap_number: '4', kind: 'timed', lap_time_ms: '82700', from_m: '1210', to_m: '1262.5', length_m: '52.5', time_ms: '640',
      entry_kmh: '302', exit_kmh: '291', harvested_kj: '48', ends_on: 'brake',
    }, {
      driver: 'NORRIS', lap: 'NOR L9', lap_number: '9', kind: 'timed', lap_time_ms: '82200', from_m: '1205', to_m: '1250', length_m: '45', time_ms: '560',
      entry_kmh: '305', exit_kmh: '294', harvested_kj: '40', ends_on: 'brake',
    }]);
  });

  it('lists the settings you changed and the flags you saw', () => {
    expect(rows(files['lap_changes.csv'])).toEqual([
      { driver: 'VERSTAPPEN', lap: 'L4', lap_number: '4', kind: 'timed', lap_time_ms: '82700', distance_m: '1250', time_ms: '18000', what: 'brake bias', from: '56', to: '54' },
    ]);
  });

  it('writes the lists of your laps recorded by frame even when nothing happened', () => {
    const { snap: s2, store: st2 } = fixture();
    st2.laps = st2.laps.map((l) => ({ ...l, coasts: [], ersActions: [] }));
    const out = unzip(sessionExport(s2, st2).data);
    expect(rows(out['lift_and_coast.csv']).map((r) => r.driver)).toEqual(['NORRIS']);
    expect(out['ers_actions.csv'].trim().split('\n')).toHaveLength(1);
  });

  it('lists where you switched Boost and overtake mode', () => {
    expect(rows(files['ers_actions.csv'])).toEqual([
      { driver: 'VERSTAPPEN', lap: 'L4', lap_number: '4', kind: 'timed', lap_time_ms: '82700', distance_m: '4210.5', time_ms: '61250', action: 'overtake earned', battery_mj: '2.15' },
    ]);
  });

  it('writes every lap of every car with the tyres it was driven on', () => {
    const laps = rows(files['field_laps.csv']);
    expect(laps).toHaveLength(5);
    expect(laps[1]).toMatchObject({ driver: 'VERSTAPPEN', team: 'Red Bull Racing', lap: '2', lap_time_ms: '82700', s3_ms: '25700', is_best: 'true', stint: '1', compound: 'medium', laps_on_set: '2' });
    expect(laps[2]).toMatchObject({ lap: '3', stint: '2', compound: 'hard', actual_compound: 'C3', laps_on_set: '1' });
    expect(laps[4]).toMatchObject({ driver: 'NORRIS', lap: '2', valid: 'false', is_best: 'false', compound: 'soft' });
  });

  it('marks clean laps and writes each stint\'s pace', () => {
    const laps = rows(files['field_laps.csv']);
    // Lap 1 is never race pace; your lap 2 is the in-lap and lap 3 the out-lap of your stop;
    // NORRIS' lap 2 is invalid. Only NORRIS' lap 2 would otherwise count.
    expect(laps.map((r) => [r.driver, r.lap, r.clean])).toEqual([
      ['VERSTAPPEN', '1', 'false'], ['VERSTAPPEN', '2', 'false'], ['VERSTAPPEN', '3', 'false'], ['NORRIS', '1', 'false'], ['NORRIS', '2', 'false'],
    ]);
    // Without two of your laps with a fuel load there is no fuel estimate.
    expect(laps[1].fuel_corrected_ms).toBe('');
    const pace = rows(files['stint_pace.csv']);
    expect(pace.map((r) => [r.driver, r.stint, r.compound, r.clean_laps, r.running])).toEqual([
      ['VERSTAPPEN', '1', 'medium', '0', 'false'], ['VERSTAPPEN', '2', 'hard', '0', 'true'], ['NORRIS', '1', 'soft', '0', 'true'],
    ]);
  });

  it('writes each car\'s strategy stint by stint', () => {
    expect(rows(files['tyre_stints.csv']).map((r) => [r.driver, r.stint, r.compound, r.start_lap, r.end_lap, r.laps, r.running])).toEqual([
      ['VERSTAPPEN', '1', 'medium', '1', '2', '2', 'false'],
      ['VERSTAPPEN', '2', 'hard', '3', '3', '1', 'true'],
      ['NORRIS', '1', 'soft', '1', '2', '2', 'true'],
    ]);
  });

  it('writes the final classification with each car\'s stints', () => {
    const [first, second] = rows(files['classification.csv'].replace('"M 1-14, H 15-30"', 'M 1-14; H 15-30'));
    expect(first).toMatchObject({ position: '1', driver: 'NORRIS', positions_gained: '1', result: 'finished', race_time_s: '2501.25',
      race_time_with_penalties_s: '2506.25', stints: 'M 1-14; H 15-30' });
    expect(second).toMatchObject({ driver: 'VERSTAPPEN', is_player: 'true', positions_gained: '-1', points: '18' });
  });

  it('writes every event with where it happened', () => {
    const [warning, overtake, vsc] = rows(files['events.csv'].replace(/"[^"]*"/g, (q) => q.replace(/,/g, ';')));
    expect(warning).toMatchObject({ code: 'PENA', group: 'penalty', driver: 'VERSTAPPEN', lap: '5', lap_distance_m: '1180.4', kind: 'Warning', track_limits: 'true', penalty_lap: '5' });
    expect(overtake).toMatchObject({ group: 'overtake', driver: 'NORRIS', other_driver: 'VERSTAPPEN', your_lap_distance_m: '2002', track_limits: '' });
    expect(vsc).toMatchObject({ group: 'safety car', driver: '', kind: 'Virtual Safety Car', reason: 'deployed' });
  });

  it('writes every car\'s pit stops', () => {
    expect(rows(files['pit_stops.csv']).map((r) => [r.driver, r.team, r.stop, r.lap, r.pit_lane_ms, r.stationary_ms, r.compound_before, r.compound_after, r.served_penalty]))
      .toEqual([
        ['NORRIS', 'McLaren', '1', '14', '21400', '2350', 'medium', 'hard', 'false'],
        ['NORRIS', 'McLaren', '2', '27', '26900', '7400', 'hard', 'soft', 'true'],
      ]);
  });

  it('writes every car\'s damage as it happened', () => {
    expect(rows(files['damage.csv'])).toEqual([{ session_time_s: '431.2', driver: 'VERSTAPPEN', team: 'Red Bull Racing', car_idx: '0', is_player: 'true',
      lap: '5', lap_distance_m: '2004.5', part: 'front left wing', from_pct: '0', to_pct: '35' }]);
  });

  it('writes how the conditions changed and the session\'s assists', () => {
    const [, later] = rows(files['conditions.csv']);
    expect(later).toMatchObject({ session_time_s: '640.5', weather: 'light cloud', track_temp_c: '40', rain_pct: '10', yellow_flag_zones: '2188-2735 m', your_lap: '8' });
    const facts = Object.fromEntries(rows(files['session.csv']).map((r) => [r.key, r.value]));
    expect(facts).toMatchObject({ setting_traction_control_assist: 'medium', setting_abs_assist: 'off', setting_gearbox_assist: 'manual', setting_ai_difficulty: '95' });
  });

  it('writes every car\'s tyre sets', () => {
    expect(rows(files['field_tyre_sets.csv']).map((r) => [r.driver, r.set, r.compound, r.wear_pct, r.laps_left, r.fitted])).toEqual([
      ['NORRIS', '1', 'medium', '34', '9', 'true'],
      ['NORRIS', '2', 'hard', '0', '30', 'false'],
    ]);
  });

  it('leaves out the field files without the server\'s field data', () => {
    const { snap: s2, store: st2 } = fixture();
    expect(Object.keys(unzip(sessionExport(s2, st2).data))).not.toContain('field_laps.csv');
  });

  it('adds your full-rate frames when the server sent any', () => {
    const { snap: s2, store: st2 } = fixture();
    const frames = 'lap,distance_m\nL4,0.5\nL4,1.9\n';
    expect(unzip(sessionExport(s2, st2, new Date(), null, { 'frames.csv': frames }).data)['frames.csv']).toBe(frames);
    expect(Object.keys(unzip(sessionExport(s2, st2, new Date(), null, { 'frames.csv': 'lap,distance_m\n' }).data))).not.toContain('frames.csv');
  });

  it('ranks the speed traps', () => {
    expect(rows(files['speed_traps.csv']).map((r) => [r.rank, r.driver, r.lap])).toEqual([['1', 'NORRIS', '9'], ['2', 'VERSTAPPEN', '4']]);
  });
});

describe('fetchSessionExport', () => {
  const reply = (body: unknown, ok = true) => Promise.resolve({ ok, json: () => Promise.resolve(body), text: () => Promise.resolve(body) } as Response);

  it('fetches the field data and frames of the session from the server', async () => {
    const { snap, store, field } = fixture();
    const asked: string[] = [];
    const get = ((url: string) => { asked.push(url); return reply(url.includes('/field?') ? field : 'lap\nL4\n'); }) as typeof fetch;
    const files = unzip((await fetchSessionExport(snap, store, get)).data);
    expect(Object.keys(files)).toContain('field_laps.csv');
    expect(files['frames.csv']).toBe('lap\nL4\n');
    expect(asked).toEqual(['/api/session/field?session=s1', '/api/session/frames.csv?session=s1', '/api/session/field_frames.csv?session=s1',
      '/api/session/corners.csv?session=s1', '/api/session/corner_summary.csv?session=s1']);
    expect(files['corners.csv']).toBe('lap\nL4\n');
  });

  it('still exports when the server cannot help, and says what is missing', async () => {
    const { snap, store } = fixture();
    const down = (() => Promise.reject(new Error('offline'))) as typeof fetch;
    const files = unzip((await fetchSessionExport(snap, store, down)).data);
    expect(Object.keys(files)).toContain('laps.csv');
    expect(files['README.txt']).toContain('Export notes');
    expect(files['README.txt']).toContain('frames.csv: the server could not be reached for it.');
    expect(files['README.txt']).toContain('no data on the whole field for session s1');
  });

  it('keeps the frames the server sent even when its field data is missing or for another session', async () => {
    const { snap, store, field } = fixture();
    // The frames are asked for by session, so what comes back is this session's.
    const noField = ((url: string) => (url.includes('/field?') ? reply(null, false) : reply('lap\nL4\n'))) as typeof fetch;
    const files = unzip((await fetchSessionExport(snap, store, noField)).data);
    expect(files['frames.csv']).toBe('lap\nL4\n');
    expect(Object.keys(files)).not.toContain('field_laps.csv');
    const other = ((url: string) => reply(url.includes('/field?') ? { ...field, sessionUid: 'other' } : 'lap\nL4\n')) as typeof fetch;
    const again = unzip((await fetchSessionExport(snap, store, other)).data);
    expect(Object.keys(again)).not.toContain('field_laps.csv');
    expect(again['frames.csv']).toBe('lap\nL4\n');
    expect(again['README.txt']).toContain('for another session (other)');
  });
});

describe('fetchPreviousSessionExport', () => {
  const reply = (body: unknown, ok = true) => Promise.resolve({ ok, json: () => Promise.resolve(body), text: () => Promise.resolve(body) } as Response);

  it('exports the previous session from what the server still holds', async () => {
    const { snap, store, field } = fixture();
    const laps = { sessionUid: 's1', playerIdx: 0, playerBestLapId: store.bestLap?.id ?? null, laps: store.laps, driverBests: store.driverBests(),
      outline: [], minis: [], lastMinis: [], current: [], savedLaps: [] };
    const asked: string[] = [];
    const get = ((url: string) => {
      asked.push(url);
      return reply(url.endsWith('/previous') ? { laps, held: snap } : url.includes('/field?') ? field : 'lap\nL4\n');
    }) as typeof fetch;

    const out = await fetchPreviousSessionExport(get, new Date('2026-11-27T10:00:00Z'));

    expect(out!.name).toBe('pitwall-madrid-2026-11-27_10-00.zip');
    const files = unzip(out!.data);
    expect(rows(files['laps.csv']).map((r) => r.lap)).toEqual(['L4', 'NOR L9']);
    expect(files['frames.csv']).toBe('lap\nL4\n');
    expect(asked).toContain('/api/session/frames.csv?session=s1');
  });

  it('gives nothing once the server no longer has it', async () => {
    expect(await fetchPreviousSessionExport((() => reply(null, false)) as typeof fetch)).toBeNull();
  });
});
