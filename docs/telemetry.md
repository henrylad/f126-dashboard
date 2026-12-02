# Where the telemetry comes from and where it goes

This is the map of every channel the dashboard records: which packet of the game it
comes from, where the server reads it, where it is kept, and in which file and column of
the session export it ends up. It also lists what the game sends that isn't what it
seems, so a strange number in an export can be traced back.

The reference for the packets is the official *F1 25 2026 Season Pack UDP specification*
(v1.1): `packetFormat` 2026, 29-byte header, little-endian, packed, up to 24 cars. Every
packet struct in `backend/src/PitWall.Telemetry/Packets/` matches it byte for byte, and
`PacketCodecTests` checks every packet's size against it.

## The path of a packet

```mermaid
flowchart LR
  game[Game, UDP 20777] --> src["UdpPacketSource<br/>(thread of its own)"]
  src --> rec["RollingRecorder<br/>recordings/auto/*.f1rec.gz"]
  src --> hub["TelemetryHub.Ingest<br/>(logs a failing packet, carries on)"]
  hub --> agg["TelemetryAggregator<br/>keeps the latest packet of each kind"]
  agg -- "each game frame" --> frame["GameFrame: CarRow + FrameSample per car"]
  frame --> laps["LapTracker → LapArchive<br/>laps, samples, full-rate frames"]
  agg -- "30 Hz" --> snap["Snapshot (live tick)"]
  snap --> ws["WebSocket /ws"]
  laps --> ws
  agg --> field["SessionField<br/>GET /api/session/field"]
  laps --> csv["frames.csv, field_frames.csv,<br/>corners.csv, corner_summary.csv"]
  ws --> dash["Dashboard (LapView)"]
  dash --> zip["Export session (ZIP)<br/>frontend/src/lib/sessionExport.ts"]
  field --> zip
  csv --> zip
```

1. **Receive** (`Server/Ingestion/PacketSources.cs`). A dedicated thread does a blocking
   receive into one reused buffer. A socket error is logged and receiving goes on.
2. **Record** (`Server/Recording/RecordingFile.cs`). Every live packet is also written,
   compressed, to `recordings/auto/`. The latest sessions are kept there, up to 3 GB, and
   `--replay` plays one back. `--no-auto-record` turns this off.
3. **Fold in** (`Core/Live/TelemetryAggregator.cs`, `Ingest`). The aggregator keeps the
   latest packet of each kind. Logs (events, damage, pit stops, conditions) grow as
   packets arrive.
   - A packet with session id 0 is ignored.
   - A new session id moves the old session's field to the "ended" list.
   - If the game comes back to that id, the session carries on where it left off.

   A packet that throws is logged (`IngestFailed`) and skipped. It used to stop the server.
4. **Frames** (`TelemetryAggregator.Frame`). When a packet with a newer
   `overallFrameIdentifier` arrives, the previous game frame is complete. It becomes one
   `CarRow` and one `FrameSample` per car, plus a `Flashback` flag if the game sent a
   FLBK event during that frame.
5. **Laps** (`Core/Laps/LapTracker.cs`, `LapArchive.cs`, `MiniSectorTimer.cs`,
   `LapSummary.cs`, `LapDetail.cs`). Every car is recorded frame by frame. When a lap ends
   it is archived with a thinned trace (`Sample`, about every 4 m), stats, mini sectors
   and, for laps that are kept, the full-rate frames (`FrameSample`).
6. **Live** (`Server/Realtime/TelemetryHub.cs`). A `Snapshot` goes to the dashboards 30
   times a second, together with lap deltas. Parts that haven't changed since the last
   tick (session, events, setup, tyre sets) are left out of the tick.
7. **Export**. The dashboard builds most files itself from what it holds, and fetches the
   rest from the server by session id. Each missing part is listed in the README's
   *Export notes*.

### Where things are kept

| What | Rate / size | Where | Lives until |
|---|---|---|---|
| Live snapshot (`Snapshot`) | 30 Hz | server memory, WebSocket ticks | replaced every tick |
| Lap trace (`Sample`) | about one every 4 m | every archived lap | the session is replaced |
| Full-rate frames (`FrameSample`) | every game frame (set the game to 60 Hz) | your latest 40 laps plus your best; each other driver's fastest lap | the session is replaced |
| Lap stats (`Lap`, `LapStats`, `LapWheelStats`) | per lap | every archived lap | the session is replaced |
| Whole field (`SessionField`) | per packet | `GET /api/session/field` | the current session plus the last 3 that ended |
| Lap history per session | – | the lap tracker keeps the last 3 sessions with laps | the 4th session with laps |
| Timed laps | per lap | `data/pitwall.db` (SQLite) | kept |
| Raw packets | everything | `recordings/auto/*.f1rec.gz` | the newest 3 GB |

Everything except the lap library and the recordings lives in memory. A restart of the
server (or of its container) loses the session. The dashboard keeps what it already
had, but the export then lacks the server's files, and the export notes say so.

## Packets

| Id | Packet | Rate | Used for |
|---|---|---|---|
| 0 | Motion | send rate | world position, G-forces (int16, in thousandths of a G) |
| 1 | Session | 2 Hz | track, length, session type, weather, temperatures, safety car (3 = formation lap), sector starts, aero and DRS zones, forecast, assists and rules |
| 2 | LapData | send rate | lap number, lap distance, timer, last lap, sector times, gaps, position, pit and driver status, warnings, speed trap |
| 3 | Event | on event | event feed and log; FLBK marks a flashback for the lap tracker |
| 4 | Participants | 5 s | names, teams, race numbers |
| 5 | CarSetups | 2 Hz | your setup (other cars only in some modes) |
| 6 | CarTelemetry | send rate | speed, pedals, steering, gear, RPM, tyre and brake temperatures, pressures, surface |
| 7 | CarStatus | send rate | ERS store, deploy mode, per-lap ERS counters, ICE / MGU-K power, fuel, compound, tyre age, brake bias, fuel mix, TC, ABS, pit limiter, flag |
| 8 | FinalClassification | end | result |
| 9 | LobbyInfo | – | not used |
| 10 | CarDamage | 10 Hz | tyre wear, damage, blistering, parts |
| 11 | SessionHistory | one car per packet, round robin | every car's lap and sector times, tyre stints |
| 12 | TyreSets | one car per packet | tyre sets of the weekend |
| 13 | MotionEx | send rate, **your car only** | wheel slip and slip angle, suspension, loads, forces, ride height, yaw, roll, pitch |
| 14 | TimeTrial | – | not used |
| 15 | LapPositions | – | decoded, not used |
| 16 | CarTelemetry2 (2026) | send rate | active aero mode, overtake available / active |

Another online player's car is all zeros in the restricted fields (ERS, tyres, fuel) when
they keep their telemetry private.

## Channels

Column names are as in the export: `samples.csv` (the dashboard's 4 m trace),
`frames.csv` (full rate, from the server) and `laps.csv`. "Car" is `CarRow` (every car,
`TelemetryAggregator.BuildCarRows`); "frame" is `FrameSample` (`TelemetryAggregator.BuildDetail`).

### Timing and laps

| Channel | Packet → field | Kept as | Export | Notes |
|---|---|---|---|---|
| Lap number | 2 `currentLapNum` | car `Lap` | `lap_number`; label `lap` | In qualifying the game keeps the number through the garage, so numbers repeat; repeats are labelled `L2b`, `L2c`, … (see *Laps* below) |
| Lap distance | 2 `lapDistance` | car `LapDistance`, frame `D` | `distance_m` | Negative before the line on some out-laps (not recorded) |
| Lap timer | 2 `currentLapTimeInMS` | car `CurrentLapMs`, frame `T` | `time_ms` | Held at 0 in the garage and on an out-lap from the garage |
| Lap time | 2 `lastLapTimeInMS` | `Lap.TimeMs` | `lap_time_ms` | The game's time when the lap number went up at the line; otherwise the timer when the lap ended |
| Sectors | own interpolation at the session's sector starts; else 2 `sector1/2TimeMs` | `Lap.Sectors` | `s1_ms`..`s3_ms` | The game's times fill in where the samples don't cover a sector (standing start behind the line). s3 = lap time − s1 − s2 |
| Mini sectors | interpolated crossings of 25 equal stretches | `Lap.Minis` | `mini_1_ms`..`mini_25_ms` | Need a lap start at the line (mini 1) and the next lap (mini 25) |
| Lap valid | 2 `currentLapInvalid` | lap kind | `kind` = invalid | |
| Pit / driver status | 2 `pitStatus`, `driverStatus` | lap kind | `kind` = out / in / pit | 0 garage, 1 flying, 2 in-lap, 3 out-lap, 4 on track |
| Warnings | 2 `totalWarnings`, `cornerCuttingWarnings` | difference over the lap | `warnings`, `track_limit_warnings` | |
| Speed trap | 2 `speedTrapFastestSpeed`, `…Lap` | car | `speed_trap_kmh` (laps), `speed_traps.csv` | The game only keeps each car's fastest pass |
| Every car's laps | 11 SessionHistory | `SessionField.History` | `field_laps.csv`, `stint_pace.csv`, `tyre_stints.csv` | The game's own times, every lap of every car |

### Position and gaps

| Channel | Packet → field | Kept as | Export | Notes |
|---|---|---|---|---|
| Position | 2 `carPosition` | car `Position`, frame `Pos` | `position` | |
| Gap to the car one place ahead | 2 `deltaToCarInFront` (ms part + minutes part) | car `IntervalMs`, frame `GapMs` | `gap_ahead_ms` | Right after two cars swap places the game writes a small negative gap into the unsigned ms part (65520 = −16 ms); it reads as 0 |
| Gap to the leader | 2 `deltaToRaceLeader` | car `GapToLeaderMs` | live only | Same wrap as above |
| Car ahead on track | 2 `lapDistance` of every car on track (not in the pits) | car `AheadM`, frame `AheadM` | `ahead_m` | Measured along lap distance, any car (also lapped ones). Empty beyond 1000 m: for the leader the nearest car "ahead" would be the back of the field |
| Time to it | `ahead_m` / speed | `LapSummary.AheadSeconds` | `ahead_s`, `ahead_min_s`, `traffic_pct` | Empty below 50 km/h. Traffic = share of the lap within 1.5 s |

### Inputs and car

| Channel | Packet → field | Export | Notes |
|---|---|---|---|
| Speed | 6 `speed` | `speed_kmh` | |
| Throttle, brake | 6 `throttle`, `brake` | `throttle`, `brake` (0..1) | |
| Steering | 6 `steer` | `steer` (−1 left .. +1 right) | |
| Clutch | 6 `clutch` | `clutch` (frames) | |
| Gear, RPM | 6 `gear`, `engineRPM` | `gear`, `rpm` | |
| G-forces | 0 `gForceLateral/Longitudinal/Vertical` ÷ 1000 | `g_lat`, `g_lon` (< 0 = braking), `g_vert` (frames) | int16 in the 2026 format |
| World position | 0 `worldPosition` | `x`, `y` (up), `z` | |
| Brake bias, fuel mix, TC, ABS, pit limiter | 7 | frames; changes in `lap_changes.csv` | |
| Flag shown | 7 `vehicleFIAFlags` | frames `flag`; laps `yellow_flag`, `blue_flag` | |
| Fuel | 7 `fuelInTank` | laps `fuel_used_kg` | |

### Energy (ERS) and 2026 modes

| Channel | Packet → field | Export | Notes |
|---|---|---|---|
| Battery | 7 `ersStoreEnergy` | `ers_j`; laps `battery_start_mj`, `battery_end_mj` | 4 MJ store |
| Deploy mode | 7 `ersDeployMode` | `ers_mode` (none / medium / hotlap / boost) | Mode 3 is **Boost**; it is not 2026 overtake mode |
| Deployed / harvested this lap | 7 `ersDeployedThisLap`, `ersHarvestedThisLapMGUK` + `MGUH` | frames `deployed_lap_j`, `harvested_lap_j`; laps `deployed_mj`, `harvested_mj`; `energy_segments.csv` | The game's counters. Laps recorded by frame total them, so laps.csv and energy_segments.csv agree. Harvesting levels off at the game's per-lap limit (about 7 MJ) |
| ICE / MGU-K power | 7 `enginePowerICE`, `enginePowerMGUK` | frames `ice_kw`, `mguk_kw` | MGU-K negative while harvesting |
| Active aero | 16 `activeAeroMode` | `aero_mode` (0 corner, 1 straight) | |
| Overtake mode | 16 `overtakeActive` | `overtake`; switches in `ers_actions.csv` ("overtake earned / lost") | Changes only at the detection point: earned there within 1 s of the car ahead and kept for the lap. **Not** the moment extra energy is used. Always on in qualifying and practice |
| Overtake available | 16 `overtakeAvailable` | frames `overtake_available` | Exported next to it so the two can be compared |

### Tyres and brakes

| Channel | Packet → field | Export | Notes |
|---|---|---|---|
| Surface / inner temperature | 6 `tyresSurfaceTemperature`, `tyresInnerTemperature` | frames `tyre_surface_*_c`, `tyre_inner_*_c`; laps `tyre_surface_avg/max_*`, `tyre_inner_avg/max_*` | For AI cars the game sends fixed stand-ins (soft 90/90, medium 100/95, hard 105/100 °C); a lap where they never move leaves the lap columns empty |
| Pressure | 6 `tyresPressure` | frames, laps `tyre_pressure_avg_*_psi` | AI cars: fixed 21.9 rear / 23.3 front psi, left out like the temperatures |
| Brake temperature | 6 `brakesTemperature` | frames, laps `brake_temp_max_*_c` | |
| Surface under each wheel | 6 `surfaceType` | frames `surface_*`; laps `kerb_pct`, `off_track_pct` | |
| Wear, damage, blistering | 10 `tyresWear`, `tyresDamage`, `tyreBlisters` | laps `wear_added_*`, `wear_end_*`, `tyre_damage_end_*`, `blisters_end_*` | |
| Compound, tyre age | 7 `visualTyreCompound`, `tyresAgeLaps` | laps `compound`, `tyre_age_laps` | |
| Tyre sets | 12 | `tyre_sets.csv` (yours), `field_tyre_sets.csv` | |

### Your car only (extended motion, packet 13)

The game sends extended motion for your car alone, so these are empty on other drivers' laps.

| Channel | Field | Export |
|---|---|---|
| Wheel slip ratio | `wheelSlipRatio` × 100 | frames `slip_*_pct`; samples `slip_front_pct`, `slip_rear_pct`; laps `spin_max_*`, `lock_max_*`, `slip_over_10pct_*` (only counted above 30 km/h: at a standing start it reads 300 %) |
| Slip angle | `wheelSlipAngle` | frames `slip_angle_*_deg` |
| Balance | front minus rear mean slip angle | frames `balance_deg`; laps `balance_deg`, `understeer_pct`, `oversteer_pct` |
| Side slip, yaw rate | `localVelocity`, `angularVelocityY` | frames `side_slip_deg`, `yaw_rate_deg_s`; laps `side_slip_max_deg` |
| Suspension, loads, forces, camber, wheel speed | `suspensionPosition`, `wheelVertForce`, `wheelLat/LongForce`, `wheelCamber`, `wheelSpeed` | frames |
| Ride height | `front/rearAeroHeight` × 1000 | frames `ride_height_*_mm`; laps `ride_height_*_min_mm` |
| Steered angle, roll, pitch | `frontWheelsAngle`, `front/rearRollAngle`, `chassisPitch` | frames |

### Session, setup, events

| What | Packet | Export |
|---|---|---|
| Track, session type, weather, temperatures, pit limit, sector starts | 1 | `session.csv` |
| Assists and rules | 1 | `session.csv` `setting_*` (needs the server's field data) |
| Conditions over time (weather, rain, safety car, yellow zones) | 1 | `conditions.csv` |
| Your setup | 5 | `session.csv` `current_setup_*`; laps `setup_*` |
| Race control | 3 | `events.csv`; live feed |
| Pit stops | 2 (pit status, lane and stop timers) | `pit_stops.csv` |
| Damage as it happened | 10 | `damage.csv` |
| Result | 8 | `classification.csv` |

## Laps

How the lap tracker cuts the stream into laps (`Core/Laps/LapRules.cs`, `LapArchive.Record`):

- **A lap starts** when any of these happens:
  - the lap number changes;
  - the car crosses the line with the same lap number, and the timer either restarted
    (after a pit stop) or was held at zero (an out-lap from the garage; not on the
    formation lap);
  - the car drives into the garage. The short stretch from the pit-lane line into the
    garage isn't kept.
- **A car first seen** right on the line with its timer just started counts from the line.
  Seen anywhere else, its first lap is `partial`.
- **Kind**, checked in this order: `out`, `in`, `pit` if that status was seen once the lap
  had run a moment, then `partial` if the start wasn't seen. Then `invalid` if the game
  invalidated the lap, if there was a flashback, if it ended without the lap number
  going up, or if it started more than 200 m in. Otherwise `timed`.
- **Flashback**: recording by frame, a lap counts as one only when the game reports a
  flashback (FLBK). A jump back along the lap drops the samples past the new position.
- **Session end**: your lap in progress is kept, as `partial`.
- **Labels**: your laps are `L<n>`, and a repeated number gets a letter (`L2b`). Other
  drivers' laps are `<code> L<n>` (`ALO L5`). All files of an export use the same
  labels, so they join on driver and lap.
- **Kept**:
  - every lap of yours (up to 150);
  - full-rate frames for your latest 40 laps and your best;
  - each other driver's fastest timed lap, with its frames.

## Export files

| File | Built by | From | Left out when |
|---|---|---|---|
| `README.txt` | dashboard | – | never; ends with *Export notes* when files are missing |
| `session.csv` | dashboard | snapshot, setup; `setting_*` from `/field` | never (`setting_*` rows need `/field`) |
| `laps.csv`, `samples.csv` | dashboard | lap history and deltas | never |
| `speed_traps.csv` | dashboard | snapshot | never |
| `energy_segments.csv`, `lift_and_coast.csv`, `ers_actions.csv`, `lap_changes.csv` | dashboard | laps recorded by frame | no lap has them |
| `frames.csv` | server | your laps' full-rate frames | none kept (e.g. after a server restart) |
| `field_frames.csv` | server | other drivers' fastest laps' frames | none kept |
| `corners.csv`, `corner_summary.csv` | server | the laps' frames | no timed lap to find corners on |
| `field_laps.csv`, `stint_pace.csv`, `tyre_stints.csv` | dashboard | `/field` history | no history |
| `pit_stops.csv`, `damage.csv`, `conditions.csv`, `field_tyre_sets.csv`, `classification.csv`, `events.csv` | dashboard | `/field` | nothing of the kind, or no `/field` |
| `tyre_sets.csv` | dashboard | snapshot | the game hasn't sent your tyre sets |

The server parts are asked for with `?session=<uid>`, so they are that session's or
empty. Each is kept on its own: a missing `/field` no longer drops `frames.csv`.

## When an export looks wrong

1. Read the *Export notes* at the end of its `README.txt`.
2. Look at the server log:
   - `Session A -> B` lines show every session-id switch;
   - `A telemetry packet failed` shows a fault the server survived;
   - `Export asked for session …` shows a request for a session the server no longer has.
3. Replay the session from `recordings/auto/` with `--replay <file>`, then export again
   or debug it.
