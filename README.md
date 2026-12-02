# Pit Wall — F1 25 · 2026 Season telemetry dashboard

## Quick start

You need [Git](https://git-scm.com/) and [Docker](https://www.docker.com/products/docker-desktop/)
(Docker Desktop on Windows and macOS). The same commands work in Windows cmd, PowerShell and
a Linux or macOS terminal.

```bash
git clone https://github.com/henrylad/pitwall-dashboard.git
cd pitwall-dashboard
docker compose up -d
```

This pulls the published image (`ghcr.io/henrylad/pitwall-dashboard`). To build it from your
own checkout instead, use `docker compose up -d --build`.

1. Open **<http://localhost:5173>** (from another device: `http://<this PC's IP>:5173`).
2. In F1 25 go to **Settings → Telemetry Settings** and set *UDP Telemetry* **On**,
   *UDP Format* **2026**, *UDP Send Rate* **60 Hz**, *UDP IP Address* to this PC's LAN IP
   and *UDP Port* **20777** ([all settings](#game-settings)).
3. Drive. The dashboard fills in as soon as the first packets arrive.

| | |
|---|---|
| Update | `git pull`, `docker compose pull` then `docker compose up -d` |
| Stop | `docker compose down` |
| No game? Simulated race | `docker compose down` then `docker compose run --rm --service-ports pitwall --sim` (Ctrl+C to stop) |
| Logs | `docker compose logs -f` |

Your laps are kept in `./data`, recordings in `./recordings`. To run it without Docker, see
[Run it](#run-it).

## About

A live pit-wall dashboard for **EA F1 25 with the 2026 Season Pack** ("F1 26"). It turns the
game's UDP telemetry into what a driver needs to get faster: where a lap loses time, how the
battery was deployed, and everything the car reports, including the new 2026 **active aero**
and **overtake mode**.

The UDP parser is written from scratch (`backend/src/PitWall.Telemetry`) for
`packetFormat 2026`; every packet layout is checked against the published byte sizes.

![Telemetry tab](docs/telemetry.png)

## What's in it

- **Live**: timing tower, track map with mini sectors and an energy map, lap trace against
  your best lap with a live delta, cockpit, energy and aero, tyres, damage and an event feed.
- **Telemetry**: your car only, every channel. Rolling traces of speed, pedals, steering,
  gear and RPM, battery, deploy/harvest flow by ERS mode, ICE and MGU-K power, G-forces, ride
  height and wheel slip. Also an energy breakdown with the per-lap harvest limit, a G-G
  diagram, per-wheel slip, loads and suspension, tyres and brakes, your tyre sets for the
  weekend, power-unit wear, race control and the car setup. Your best lap can be drawn dashed
  under the live traces, and any time window exports as CSV.
- **Lap analysis**: compare any of your laps with each other, with other drivers' fastest
  laps and with your fastest laps on the track from earlier sessions; it leads with the loss
  zones (where, how much, and why) and zooms every chart to them. The **racing line** of each
  lap is drawn from above, and zoomed into a corner it says how far inside or outside the
  reference each lap was at the apex. The lap table flags laps that don't compare fairly
  (traffic, safety car, track-limit warnings, flashbacks). Compared laps export as CSV (every
  sample, including steering, RPM, G-forces, wheel slip, position, gaps and world position),
  and so does the lap table.
  **Export session (ZIP)** downloads everything from the current session in one click, with a
  README describing each column:
  - every lap with all samples, sectors and mini sectors, stats, speed traps and the setup it
    was driven with, plus how clean it was (traffic, positions, safety car, yellow and blue
    flags, warnings) and each tyre's wear, damage and blistering;
  - **your laps at the game's full rate** (`frames.csv`, every frame at 60 Hz) with every
    wheel: slip, tyre surface and carcass temperatures, pressures, brake temperatures,
    suspension, loads, forces, camber, surface (kerbs) and ride height; your settings and
    the flag shown; and the **car's balance** (front vs rear slip angle, sideslip, yaw
    rate), with an understeer/oversteer summary per lap;
  - **every other driver's fastest lap at full rate** too (`field_frames.csv`);
  - **every corner**, found automatically: braking point, minimum speed, exit speed,
    time and balance for every lap, your best and consistency per corner, and the
    theoretical best lap;
  - energy per mini sector, every lift-and-coast stretch, every Boost / overtake switch,
    and every setting you changed (brake bias, fuel mix, TC, ABS) with where;
  - **every lap of every car** with their tyre stints, fuel-corrected race pace and tyre
    degradation per stint, pit stops (lane and stationary time), damage as it happened,
    their tyre sets, the final classification, and every race-control event (safety car,
    VSC, penalties, track-limit warnings, overtakes, collisions, flashbacks) with where it
    happened;
  - how the conditions changed over the session (weather, temperatures, rain, yellow-flag
    zones), your assists and the session rules, your tyre sets.
- A **lap library**: every clean timed lap is kept in a SQLite file (`data/pitwall.db`), so
  the next session on the same track can be measured against your all-time best.
- An **analysis prompt** for Claude ([docs/analysis-prompt.md](docs/analysis-prompt.md)):
  attach a CSV export and it tells you where on the lap you lose time and what to change.
- A **simulator** that emits real 2026-format packets, so everything runs without the game,
  and **record / replay** of raw sessions.

| Live | Lap analysis |
|---|---|
| ![Live tab](docs/live.png) | ![Lap analysis tab](docs/laps.png) |

## Run it

Development runs the .NET server and the Vite dev server side by side:

```bash
cd backend/src/PitWall.Server
dotnet run --launch-profile sim    # simulated 22-car race, no game needed
dotnet run --launch-profile live   # live: listens for the game on UDP 20777

cd frontend
npm install
npm run dev                        # dashboard, proxies /ws to the server on :5080
```

Open <http://localhost:5173>. Point the dev server at another backend with
`PITWALL_API=http://host:port npm run dev`.

Production is the Docker image below: the server serves the built dashboard itself.

### Docker

```bash
docker compose up -d                                          # live telemetry
docker compose run --rm --service-ports pitwall --sim         # simulator
docker compose run --rm --service-ports pitwall --record recordings/race.f1rec
```

Each version tag (`v1.2.0`) publishes the image to the GitHub Container Registry as
`ghcr.io/henrylad/pitwall-dashboard`, tagged `1.2.0`, `1.2` and `latest`
(.github/workflows/docker-publish.yml). Compose uses `latest`; pin a version by changing
`image:` in compose.yaml. `docker compose up -d --build` builds from the checkout instead.

The container runs on its own `pitwall` bridge network and publishes the dashboard on
`5173/tcp` and the telemetry port on `20777/udp`. Point the game at **your PC's LAN IP**
(not the container's IP). Change the host ports with `PITWALL_HTTP_PORT` / `PITWALL_UDP_PORT`,
e.g. `PITWALL_HTTP_PORT=8080 docker compose up -d`. Recordings land in `./recordings`, and
your lap library in `./data`.

The server also keeps your latest game sessions on its own in `./recordings/auto`
(compressed, about 3 GB at most, oldest dropped first). If a session comes out wrong,
replay it with `--replay recordings/auto/<file>.f1rec.gz` to see what happened.
`--no-auto-record` turns this off.

### Game settings

In F1 25: **Settings → Telemetry Settings**

| Setting | Value |
|---|---|
| UDP Telemetry | On |
| UDP Format | **2026** (older saves default to 2025 — the dashboard warns you) |
| UDP IP Address | IP of the machine running this dashboard |
| UDP Port | 20777 |
| UDP Send Rate | **60 Hz** (your car is recorded at every frame; 60 Hz is about one sample every 1.5 m at 300 km/h) |
| Your Telemetry | Public (needed to see other cars' ERS/tyres online) |

If the game runs on another machine (PS5, Xbox, a Windows PC) open the port — on Fedora:

```bash
sudo firewall-cmd --add-port=20777/udp            # until reboot
sudo firewall-cmd --permanent --add-port=20777/udp # permanently
```

### Options

```bash
dotnet run -- --record session.f1rec   # save raw packets while driving
dotnet run -- --replay session.f1rec   # replay them later (loops); .f1rec.gz works too
dotnet run -- --no-auto-record         # don't keep the latest sessions in recordings/auto
dotnet run -- --udp-port 20778 --port 8080
dotnet run -- --data laps.db           # where the lap library lives (default data/pitwall.db)
dotnet run -- --no-save-laps           # don't keep laps from this run
dotnet run -- --sim --save-laps        # the simulator keeps none unless asked
```

The simulator never writes to the lap library by default, so its laps can't mix with
your real ones.

The session export also uses endpoints you can call yourself, each taking `?session=<uid>`
for the session before the current one:

| Endpoint | What |
|---|---|
| `GET /api/session/field` | every car's laps, stints, pit stops, damage, tyre sets, the conditions, settings, result and event log (JSON) |
| `GET /api/session/frames.csv` | your laps at full rate |
| `GET /api/session/field_frames.csv` | every other driver's fastest lap at full rate |
| `GET /api/session/corners.csv`, `corner_summary.csv` | every lap through every corner; each corner's best, consistency and the theoretical best |
| `GET /api/session/previous` | the previous session's laps, for exporting it |

Full-rate frames are kept in memory for your latest 40 laps plus your best, and for each
other driver's fastest lap (about 2 MB per lap at 60 Hz).

**Where every channel comes from** (packet and field), where the server keeps it, which
export column it lands in, and what the game sends that isn't what it seems:
[docs/telemetry.md](docs/telemetry.md).

## Layout

```
backend/src/PitWall.Telemetry   2026 packet layouts + little-endian codec
backend/src/PitWall.Core        folds packets into a Snapshot; lap archive, mini sectors
backend/src/PitWall.Simulator   synthetic race that emits real 2026 binary packets
backend/src/PitWall.Server      UDP / sim / replay → WebSocket (30 Hz), lap library, export API, serves the dashboard
backend/tests                   packet sizes vs the spec, round-trips, lap tracking
frontend/                       React dashboard (Vite)
```

`dotnet test` (in `backend/`) checks every packet size against the spec, round-trips fields,
runs a simulated race end to end and exercises the lap library.
`npm test` (in `frontend/`) covers the lap maths, loss zones, energy states, the telemetry
buffer and CSV export; `npm run typecheck` checks the rest.

## Known unknowns

- The 2026 format sends G-forces as int16 in thousandths of a G (spec v1.1); that's
  `GForceScale` in `backend/src/PitWall.Telemetry/PacketFormat.cs`.
- ERS percentage assumes a 4 MJ store (`ERS_MAX_J` in `frontend/src/api/types.ts`).
- Extended motion (packet 13), car setups (packet 5) and tyre sets (packet 12) follow the
  published layouts but haven't been checked against a real capture yet. Suspension travel
  and velocity are shown in the game's own units.
- The final classification (packet 8) follows the 2026 layout of a reference parser (46 bytes
  per car, 24 cars) and hasn't been checked against a real capture yet.
- Fuel-corrected lap times use 0.03 s per kg, a rule of thumb; the game doesn't publish its
  figure. Other cars' fuel loads are estimated from yours.
- The distance to the car ahead on track is measured along lap distance, so a car in the pit
  lane right next to the track never counts, and cars side by side read as 0 m apart. Beyond
  1 km it is left empty (for the leader the nearest car "ahead" is the back of the field).
- What the game sends that isn't what it seems:
  - **Overtake mode** (`overtake`) only changes at the detection point: it's earned there
    and kept for the lap, not the moment the extra energy is used. It's always on in
    qualifying.
  - **AI cars' tyre temperatures and pressures** are fixed stand-in values, so they are
    left out.
  - **Negative gaps**: right after a pass the gap to the car ahead wraps round (65520 ms),
    which reads as 0.
  - **Lap numbers in qualifying** repeat through the garage, so a repeat is labelled `L2b`.

  See [docs/telemetry.md](docs/telemetry.md).

## License

[MIT](LICENSE)

## Disclaimer

An unofficial fan project. Not affiliated with, endorsed or sponsored by Electronic Arts,
Codemasters, Formula One or any team. F1 and related marks belong to their owners. Team names
and colours are used only to identify cars in the game's own telemetry.
