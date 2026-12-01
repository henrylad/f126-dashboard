import type { Lap, MiniSector, Sample } from '../laps/lapMath.ts';

// Snapshot the server broadcasts to the dashboard over WebSocket.

export type Wheels<T> = [T, T, T, T]; // [RL, RR, FL, FR]

export interface Zone { start: number; end: number } // lap fractions 0..1

export interface SessionInfo {
  uid: string;
  trackId: number;
  trackLength: number;
  totalLaps: number;
  sessionType: number;
  timeLeft: number;
  weather: number;
  trackTemp: number;
  airTemp: number;
  safetyCar: number;
  pitSpeedLimit: number;
  marshalZones: { start: number; flag: number }[];
  aeroZonesFull: Zone[];
  aeroZonesPartial: Zone[];
  drsZones: Zone[];
  sector2Start: number;
  sector3Start: number;
  pitWindowIdeal: number;
  pitWindowLatest: number;
  rejoinPosition: number;
  forecast: { offset: number; weather: number; rain: number; trackTemp: number }[];
}

export interface CarRow {
  idx: number;
  position: number;
  name: string;
  raceNumber: number;
  teamId: number;
  isPlayer: boolean;
  lap: number;
  lapDistance: number;
  sector: number;
  lastLapMs: number;
  bestLapMs: number;
  currentLapMs: number;
  currentLapInvalid: boolean;
  gapToLeaderMs: number;
  intervalMs: number;
  pitStatus: number;
  numPitStops: number;
  penaltiesSec: number;
  /** Flag shown to the car: -1 unknown, 0 none, 1 green, 2 blue, 3 yellow. */
  fiaFlag: number;
  totalWarnings: number;
  /** Track-limit warnings so far. */
  cornerCuttingWarnings: number;
  driverStatus: number;
  resultStatus: number;
  compound: number;
  tyreAge: number;
  /** World position, metres; y is up. */
  x: number;
  y: number;
  z: number;
  /** Metres to the nearest car ahead on track; null in the pits or alone on track. */
  aheadM: number | null;
  aeroMode: number;
  overtakeActive: boolean;
  ersPct: number;
  // Per-car telemetry, used to record every driver's laps. Zero for online
  // players whose telemetry is restricted.
  speed: number;
  throttle: number;
  brake: number;
  gear: number;
  ersStoreJ: number;
  ersDeployMode: number;
  fuelKg: number;
  tyreWearAvg: number;
  /** Per wheel: tyre wear, damage and blistering, %; empty before the damage packet. */
  tyreWear: number[];
  tyreDamage: number[];
  tyreBlisters: number[];
  steer: number;
  rpm: number;
  gLat: number;
  gLon: number;
  /** Mean slip ratio per axle in %; only for the player. */
  slipFront: number | null;
  slipRear: number | null;
  /** Fastest speed-trap pass this session, km/h; 0 before the first. */
  speedTrapKmh: number;
  /** Its lap; 255 before the first. */
  speedTrapLap: number;
}

export interface PlayerDetail {
  idx: number;
  speed: number;
  throttle: number;
  brake: number;
  steer: number;
  clutch: number;
  gear: number;
  suggestedGear: number;
  rpm: number;
  maxRpm: number;
  idleRpm: number;
  maxGears: number;
  revLightsPct: number;
  engineTemp: number;
  brakesTemp: Wheels<number>;
  tyresSurface: Wheels<number>;
  tyresInner: Wheels<number>;
  tyresPressure: Wheels<number>;
  tyresWear: Wheels<number>;
  tyresDamage: Wheels<number>;
  tyreBlisters: Wheels<number>;
  brakesDamage: Wheels<number>;
  /** Surface under each wheel (see SURFACES). */
  surfaceType: Wheels<number>;
  damage: {
    frontLeftWing: number; frontRightWing: number; rearWing: number; floor: number;
    diffuser: number; sidepod: number; gearbox: number; engine: number;
    ice: number; mguk: number; mguh: number; es: number; ce: number; tc: number;
    drsFault: boolean; ersFault: boolean; engineBlown: boolean; engineSeized: boolean;
  };
  fuelKg: number;
  fuelCapacityKg: number;
  fuelLaps: number;
  fuelMix: number;
  brakeBias: number;
  /** 0 off, 1 medium, 2 full */
  tractionControl: number;
  abs: boolean;
  /** -1 invalid, 0 none, 1 green, 2 blue, 3 yellow */
  fiaFlag: number;
  drs: boolean;
  drsAllowed: boolean;
  drsActivationDistance: number;
  ersStoreJ: number;
  ersDeployMode: number;
  ersDeployedLapJ: number;
  ersHarvestedLapJ: number;
  ersHarvestedMgukLapJ: number;
  ersHarvestedMguhLapJ: number;
  ersHarvestLimitLapJ: number;
  powerIceW: number;
  powerMgukW: number;
  pitLimiter: boolean;
  compound: number;
  visualCompound: number;
  tyreAge: number;
  aeroMode: number;
  aeroAvailable: boolean;
  aeroActivationDistance: number;
  overtakeAvailable: boolean;
  overtakeActive: boolean;
  overtakeActivationDistance: number;
  regs2026: boolean;
  wrongWay: boolean;
  gLat: number;
  gLon: number;
  gVert: number;
  /** Radians. */
  yaw: number;
  pitch: number;
  roll: number;
  lapDistance: number;
  currentLapMs: number;
  lap: number;
  sector1Ms: number;
  sector2Ms: number;
  speedTrapKmh: number;
  race: LapInfo;
  /** Extended motion; null until the game sends it. */
  chassis: ChassisInfo | null;
  /** Car setup; null until the game sends it. */
  setup: SetupInfo | null;
  /** The weekend's tyre sets; null until the game sends them. */
  tyreSets: TyreSetsInfo | null;
}

export interface TyreSetsInfo {
  fittedIdx: number;
  sets: TyreSet[];
}

export interface TyreSet {
  actualCompound: number;
  visualCompound: number;
  /** % */
  wear: number;
  available: boolean;
  recommendedSession: number;
  /** Laps left in the set. */
  lifeSpan: number;
  /** Recommended maximum laps for the compound. */
  usableLife: number;
  /** Lap time difference to the fitted set. */
  lapDeltaMs: number;
  fitted: boolean;
}

export interface LapInfo {
  position: number;
  gridPosition: number;
  lastLapMs: number;
  sector: number;
  currentLapInvalid: boolean;
  totalDistance: number;
  gapAheadMs: number;
  gapLeaderMs: number;
  safetyCarDelta: number;
  penaltiesSec: number;
  totalWarnings: number;
  cornerCuttingWarnings: number;
  unservedDriveThroughs: number;
  unservedStopGos: number;
  pitStatus: number;
  numPitStops: number;
  pitLaneTimerActive: boolean;
  pitLaneTimeMs: number;
  pitStopTimerMs: number;
  servePenaltyAtStop: boolean;
  driverStatus: number;
  resultStatus: number;
  /** 255 when there is no speed-trap pass yet. */
  speedTrapLap: number;
}

/** Packet 13. Wheel arrays are [RL, RR, FL, FR]. */
export interface ChassisInfo {
  suspensionPosition: Wheels<number>;
  suspensionVelocity: Wheels<number>;
  suspensionAcceleration: Wheels<number>;
  /** m/s */
  wheelSpeed: Wheels<number>;
  wheelSlipRatio: Wheels<number>;
  /** rad */
  wheelSlipAngle: Wheels<number>;
  /** N */
  wheelLatForce: Wheels<number>;
  wheelLongForce: Wheels<number>;
  wheelVertForce: Wheels<number>;
  /** rad */
  wheelCamber: Wheels<number>;
  wheelCamberGain: Wheels<number>;
  /** m */
  heightOfCog: number;
  /** [x right, y up, z forward] m/s */
  localVelocity: [number, number, number];
  /** rad/s */
  angularVelocity: [number, number, number];
  angularAcceleration: [number, number, number];
  /** rad */
  frontWheelsAngle: number;
  /** m */
  frontAeroHeight: number;
  rearAeroHeight: number;
  /** rad */
  frontRollAngle: number;
  rearRollAngle: number;
  chassisYaw: number;
  chassisPitch: number;
}

/** Packet 5. */
export interface SetupInfo {
  frontWing: number;
  rearWing: number;
  onThrottle: number;
  offThrottle: number;
  frontCamber: number;
  rearCamber: number;
  frontToe: number;
  rearToe: number;
  frontSuspension: number;
  rearSuspension: number;
  frontAntiRollBar: number;
  rearAntiRollBar: number;
  frontRideHeight: number;
  rearRideHeight: number;
  brakePressure: number;
  brakeBias: number;
  engineBraking: number;
  tyresPressure: Wheels<number>;
  ballast: number;
  fuelLoad: number;
  nextFrontWing: number;
}

export interface FeedEvent {
  t: number; // session time
  code: string;
  text: string;
}

export type Source = 'udp' | 'sim' | 'replay';

export interface Snapshot {
  source: Source;
  lastPacketAgoMs: number | null;
  packetsPerSec: number;
  wrongFormat: number | null; // packetFormat seen when it is not 2026
  gameVersion: string;
  sessionTime: number;
  session: SessionInfo | null;
  cars: CarRow[];
  player: PlayerDetail | null;
  events: FeedEvent[];
}

export const ERS_MAX_J = 4_000_000;

// --- Lap history (PitWall.Core.Laps), sent alongside the snapshot ---

export interface OutlinePoint { x: number; z: number }
export interface OutlinePatch { i: number; x: number; z: number }

/** Everything the server's lap tracker knows; sent on connect and when a new session starts. */
export interface LapHistory {
  sessionUid: string;
  playerIdx: number;
  playerBestLapId: number | null;
  /** Every player lap, oldest first. */
  laps: Lap[];
  /** Other drivers' fastest laps. */
  driverBests: Lap[];
  /** One point per outline bin, null where the circuit is not known yet. */
  outline: (OutlinePoint | null)[];
  minis: (MiniSector | null)[];
  lastMinis: (MiniSector | null)[];
  /** The player's current lap so far. */
  current: Sample[];
  /** Your fastest laps on this track from earlier sessions, fastest first. */
  savedLaps: Lap[];
}

/** What changed since the previous delta. Applying one is idempotent. */
export interface LapDelta {
  playerIdx: number;
  playerBestLapId: number | null;
  minis: (MiniSector | null)[];
  lastMinis: (MiniSector | null)[];
  /** Samples of the current lap from index `from` on; replaces anything past it. */
  current: { from: number; samples: Sample[] };
  addedLaps: Lap[];
  removedLapIds: number[];
  /** Drivers whose fastest lap improved. */
  driverBests: Lap[];
  outline: OutlinePatch[];
}

// --- Session export (GET /api/session/field, PitWall.Server.Export.SessionField) ---

export interface HistoryLap {
  lap: number;
  timeMs: number;
  s1Ms: number;
  s2Ms: number;
  s3Ms: number;
  valid: boolean;
  s1Valid: boolean;
  s2Valid: boolean;
  s3Valid: boolean;
}

export interface TyreStint {
  /** Last lap on the set; null while the stint is still running. */
  endLap: number | null;
  actualCompound: number;
  visualCompound: number;
}

/** Every lap and tyre stint of one car, as the game's session history reports them. */
export interface CarHistory {
  carIdx: number;
  driver: string;
  teamId: number;
  isPlayer: boolean;
  /** Lap number of the car's best lap; 0 before it has one. */
  bestLap: number;
  laps: HistoryLap[];
  stints: TyreStint[];
}

export interface ClassificationRow {
  carIdx: number;
  driver: string;
  teamId: number;
  isPlayer: boolean;
  position: number;
  laps: number;
  grid: number;
  points: number;
  pitStops: number;
  resultStatus: number;
  resultReason: number;
  bestLapMs: number;
  /** Seconds, without penalties. */
  totalRaceTimeS: number;
  penaltiesS: number;
  penalties: number;
  stints: TyreStint[];
}

export interface CarPlace { lap: number; lapDistance: number }

export interface LoggedEvent {
  /** Session time, s. */
  t: number;
  code: string;
  text: string;
  vehicle: number | null;
  other: number | null;
  place: CarPlace | null;
  playerPlace: CarPlace | null;
  kind: string | null;
  reason: string | null;
  value: number | null;
  lap: number | null;
  placesGained: number | null;
  /** Penalties and warnings: corner cutting or running wide. */
  trackLimits: boolean | null;
}

export interface SessionField {
  sessionUid: string;
  history: CarHistory[];
  classification: ClassificationRow[];
  events: LoggedEvent[];
  damage?: DamageEvent[];
  pitStops?: PitStop[];
  tyreSets?: { carIdx: number; sets: TyreSetsInfo }[];
  conditions?: ConditionSample[];
  settings?: SessionSettings | null;
}

/** A part of a car got more damaged (or a fault appeared or cleared). */
export interface DamageEvent { t: number; carIdx: number; place: CarPlace | null; part: string; from: number; to: number }

/** One trip down the pit lane. */
export interface PitStop {
  /** Session time the car entered the pit lane, s. */
  t: number;
  carIdx: number;
  lap: number;
  laneMs: number;
  stationaryMs: number;
  compoundBefore: number;
  compoundAfter: number;
  tyreAgeBefore: number;
  servedPenalty: boolean;
}

/** The session's conditions from a moment on, until the next one. */
export interface ConditionSample {
  t: number;
  weather: number;
  trackTemp: number;
  airTemp: number;
  rainPct: number;
  safetyCar: number;
  yellowZones: Zone[];
  playerPlace: CarPlace | null;
}

/** The session's assists and rules, as the game's numbers. */
export type SessionSettings = Record<string, number>;

/** The session before the current one, as the history message announces it. */
export interface PreviousSessionInfo { sessionUid: string; trackId: number; sessionType: number; laps: number }

/** GET /api/session/previous: the previous session's laps and its last full snapshot. */
export interface PreviousSession { laps: LapHistory; held: Snapshot }

// --- WebSocket messages (PitWall.Server.Realtime.ServerMessage) ---

export type ServerMessage =
  /**
   * held: the last full snapshot of the history's session, which may have ended.
   * previous: the session before it, while it can still be exported.
   */
  | { type: 'history'; laps: LapHistory; held?: Snapshot | null; previous?: PreviousSessionInfo | null }
  /**
   * kept: parts of the snapshot left out because they haven't changed since they were
   * last sent ('session', 'events', 'player.setup', 'player.tyreSets'); use those.
   */
  | { type: 'tick'; snapshot: Snapshot; laps: LapDelta; kept?: KeptPart[] };

export type KeptPart = 'session' | 'events' | 'player.setup' | 'player.tyreSets';
