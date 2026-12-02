using System.Globalization;
using PitWall.Telemetry;
using PitWall.Telemetry.Packets;

namespace PitWall.Core.Live;

/// <summary>
/// Folds decoded packets into one live picture of the session. The game sends each
/// kind of packet independently, so this keeps the latest of each and combines them
/// on demand. Not thread-safe: callers serialise access.
/// </summary>
public sealed class TelemetryAggregator(TelemetrySource source, TimeProvider time)
{
    /// <summary>ERS store capacity used for percentages (4 MJ).</summary>
    public const double ErsMaxJ = 4_000_000;

    private const int DefaultMaxRpm = 13_000;

    private readonly EventFeed _feed = new();
    private readonly EventLog _log = new();
    private readonly DamageLog _damageLog = new();
    private readonly PitStopLog _pitStops = new();
    private readonly ConditionsLog _conditions = new();
    private readonly int[] _bestLapMs = new int[PacketFormat.MaxCars];
    private readonly SessionHistoryPacket?[] _history = new SessionHistoryPacket?[PacketFormat.MaxCars];
    private readonly TyreSetsPacket?[] _fieldTyreSets = new TyreSetsPacket?[PacketFormat.MaxCars];
    private readonly Queue<long> _packetTimes = new();

    private ulong _sessionUid;
    private PacketHeader? _header;
    private SessionPacket? _session;
    private ParticipantsPacket? _participants;
    /// <summary>Driver names decoded from <see cref="_participants"/>, filled in as they are asked for.</summary>
    private readonly string?[] _names = new string?[PacketFormat.MaxCars];
    private MotionPacket? _motion;
    private LapDataPacket? _lap;
    private CarTelemetryPacket? _telemetry;
    private CarStatusPacket? _status;
    private CarDamagePacket? _damage;
    private CarTelemetry2Packet? _telemetry2;
    private MotionExPacket? _motionEx;
    private CarSetupsPacket? _setups;
    private TyreSetsPacket? _tyreSets;
    private FinalClassificationPacket? _classification;
    /// <summary>
    /// Built from the kept packets when first asked for, and dropped when a new packet
    /// replaces them: frames and snapshots ask far more often than these packets arrive.
    /// </summary>
    private SessionInfo? _sessionInfo;
    private (int Idx, SetupInfo Setup)? _playerSetup;
    private TyreSetsInfo? _playerTyreSets;
    /// <summary>The feed as last sent, kept until an event changes it.</summary>
    private FeedEvent[]? _feedEvents;
    private long? _lastPacketAt;
    private uint? _frame;
    private int? _wrongFormat;
    /// <summary>A flashback was reported since the last frame was handed out.</summary>
    private bool _flashback;
    private static readonly EventCode FlashbackCode = EventCode.From("FLBK");

    public TelemetrySource Source => source;

    /// <summary>The session id of the packets being folded in; 0 before the first.</summary>
    public ulong SessionUid => _sessionUid;

    /// <summary>Every event of the current session, oldest first.</summary>
    public IReadOnlyList<LoggedEvent> EventLog => _log.Events;

    /// <summary>Sessions that ended (a packet with a new session id arrived) are kept this long for the export.</summary>
    public const int FinishedSessionsKept = 3;

    private readonly List<SessionField> _finished = [];

    /// <summary>The current session's field: every car's laps and stints, the result and the events.</summary>
    public SessionField Field() =>
        new(_sessionUid.ToString(CultureInfo.InvariantCulture), SessionHistory(), Classification(), [.. _log.Events])
        {
            Damage = [.. _damageLog.Events],
            PitStops = [.. _pitStops.Stops],
            Conditions = [.. _conditions.Samples],
            Settings = _session is { } ss ? BuildSettings(ss) : null,
            TyreSets = [.. Enumerable.Range(0, PacketFormat.MaxCars)
                .Where(i => _fieldTyreSets[i] is not null)
                .Select(i => new CarTyreSets(i, BuildTyreSets(_fieldTyreSets[i]!.Value)))],
        };

    /// <summary>
    /// The field of the session with this id: the current one, or one that ended
    /// recently. When a session ends the game moves on to a new session id (menus, the
    /// next session) before anyone has exported the old one.
    /// </summary>
    public SessionField? Field(string sessionUid)
    {
        var kept = _finished.Find(f => f.SessionUid == sessionUid);
        if (sessionUid != _sessionUid.ToString(CultureInfo.InvariantCulture)) return kept;
        // The game came back to a session after a detour: what was kept and what came since.
        return kept is null ? Field() : kept.Then(Field());
    }

    /// <summary>Folds in one packet.</summary>
    /// <returns>
    /// When this packet is the first of a new game frame, every car as the frame before
    /// it ended (all of that frame's packets applied); otherwise null.
    /// </returns>
    public GameFrame? Ingest(ReadOnlySpan<byte> data)
    {
        if (data.Length < PacketCodec.HeaderSize) return null;
        // Each packet is read straight into the field that keeps it: hundreds arrive a second.
        var status = PacketCodec.Peek(data, out var header);

        var now = NowMs();
        _lastPacketAt = now;
        _packetTimes.Enqueue(now);

        if (status == DecodeStatus.WrongFormat) _wrongFormat = header.PacketFormat;
        if (status != DecodeStatus.Ok) return null;

        _wrongFormat = null;
        // Not a session (the game between sessions): it must not end the one being recorded.
        if (header.SessionUid == 0) return null;
        if (header.SessionUid != _sessionUid) Reset(header.SessionUid);
        // The overall frame identifier never goes back, not even after a flashback.
        GameFrame? completed = null;
        if (_frame is { } last && header.OverallFrameIdentifier > last) completed = Frame();
        if (_frame is null || header.OverallFrameIdentifier > _frame) _frame = header.OverallFrameIdentifier;
        _header = header;

        switch (header.PacketId)
        {
            case PacketId.Session:
                _session = PacketCodec.Read<SessionPacket>(data);
                _sessionInfo = null;
                _conditions.Add(header.SessionTime, In(in _session), PlaceOf(header.PlayerCarIndex));
                break;
            case PacketId.Participants:
                _participants = PacketCodec.Read<ParticipantsPacket>(data);
                Array.Clear(_names);
                break;
            case PacketId.Motion: _motion = PacketCodec.Read<MotionPacket>(data); break;
            case PacketId.LapData:
                _lap = PacketCodec.Read<LapDataPacket>(data);
                _pitStops.Add(header.SessionTime, In(in _lap), TyresOf);
                break;
            case PacketId.CarTelemetry: _telemetry = PacketCodec.Read<CarTelemetryPacket>(data); break;
            case PacketId.CarStatus: _status = PacketCodec.Read<CarStatusPacket>(data); break;
            case PacketId.CarDamage:
                _damage = PacketCodec.Read<CarDamagePacket>(data);
                _damageLog.Add(header.SessionTime, In(in _damage), PlaceOf);
                break;
            case PacketId.CarTelemetry2: _telemetry2 = PacketCodec.Read<CarTelemetry2Packet>(data); break;
            case PacketId.ExtendedMotion: _motionEx = PacketCodec.Read<MotionExPacket>(data); break;
            case PacketId.CarSetups:
                _setups = PacketCodec.Read<CarSetupsPacket>(data);
                _playerSetup = null;
                break;
            case PacketId.TyreSets:
            {
                var p = PacketCodec.Read<TyreSetsPacket>(data);
                if (p.CarIdx < PacketFormat.MaxCars) _fieldTyreSets[p.CarIdx] = p;
                if (p.CarIdx == header.PlayerCarIndex)
                {
                    _tyreSets = p;
                    _playerTyreSets = null;
                }
                break;
            }
            case PacketId.SessionHistory: OnSessionHistory(PacketCodec.Read<SessionHistoryPacket>(data)); break;
            case PacketId.FinalClassification: _classification = PacketCodec.Read<FinalClassificationPacket>(data); break;
            case PacketId.Event:
            {
                var p = PacketCodec.Read<EventPacket>(data);
                _feed.Add(header.SessionTime, p, DriverName);
                _feedEvents = null;
                _log.Add(header.SessionTime, p, header.PlayerCarIndex, DriverName, PlaceOf);
                if (p.Code == FlashbackCode) _flashback = true;
                break;
            }
        }
        return completed;
    }

    /// <summary>
    /// A kept packet by reference, so reading one car out of it doesn't copy the whole
    /// packet (a kilobyte or more); all zeros when the packet hasn't arrived.
    /// </summary>
    private static ref readonly T In<T>(ref readonly T? packet) where T : struct => ref Nullable.GetValueRefOrDefaultRef(in packet);

    public Snapshot Snapshot()
    {
        var now = NowMs();
        while (_packetTimes.TryPeek(out var t) && now - t >= 1000) _packetTimes.Dequeue();

        return new Snapshot
        {
            Source = source,
            LastPacketAgoMs = now - _lastPacketAt,
            PacketsPerSec = _packetTimes.Count,
            WrongFormat = _wrongFormat,
            GameVersion = _header is { } h ? $"{h.GameMajorVersion}.{h.GameMinorVersion:00}" : "",
            SessionTime = _header?.SessionTime ?? 0,
            Session = SessionInfoNow(),
            Cars = BuildCarRows(),
            Player = BuildPlayerDetail(),
            Events = _feedEvents ??= [.. _feed.Events],
        };
    }

    /// <summary>
    /// Every car as of the latest packets: its row (with the field around it) and its
    /// full detail, plus the session and your setup. Extended motion (per-wheel slip,
    /// suspension, balance) exists for your car only. Null until the session, lap data
    /// and telemetry have arrived.
    /// </summary>
    public GameFrame? Frame()
    {
        if (_header is not { } header || SessionInfoNow() is not { } session || _telemetry is null) return null;
        var rows = BuildCarRows();
        if (rows.Count == 0) return null;
        var i = header.PlayerCarIndex;
        var setup = PlayerSetup(i);
        var flashback = _flashback;
        _flashback = false;
        return new GameFrame(session, [.. rows.Select(r => new CarFrame(r, BuildDetail(header, r)))], setup, flashback);
    }

    private Laps.FrameSample BuildDetail(PacketHeader header, CarRow car)
    {
        var i = car.Idx;
        // Absent packets read as all zeros.
        ref readonly var tel = ref In(in _telemetry).Cars[i];
        ref readonly var st = ref In(in _status).Cars[i];
        ref readonly var t2 = ref In(in _telemetry2).Cars[i];
        ref readonly var motion = ref In(in _motion).Cars[i];
        var detail = new Laps.FrameSample
        {
            SessionTime = header.SessionTime,
            D = (float)car.LapDistance,
            T = (float)car.CurrentLapMs,
            Speed = tel.Speed,
            Throttle = tel.Throttle,
            Brake = tel.Brake,
            Steer = tel.Steer,
            Clutch = tel.Clutch,
            Gear = tel.Gear,
            Rpm = tel.EngineRpm,
            GLat = motion.GForceLateral / PacketFormat.GForceScale,
            GLon = motion.GForceLongitudinal / PacketFormat.GForceScale,
            GVert = motion.GForceVertical / PacketFormat.GForceScale,
            X = motion.WorldPositionX,
            Y = motion.WorldPositionY,
            Z = motion.WorldPositionZ,
            Pos = (byte)car.Position,
            GapMs = car.IntervalMs,
            AheadM = car.AheadM is { } a ? (float)a : float.NaN,
            Ers = st.ErsStoreEnergy,
            ErsMode = st.ErsDeployMode,
            DeployedLapJ = st.ErsDeployedThisLap,
            HarvestedLapJ = st.ErsHarvestedThisLapMguk + st.ErsHarvestedThisLapMguh,
            IceKw = st.EnginePowerIce / 1000,
            MgukKw = st.EnginePowerMguk / 1000,
            Overtake = t2.OvertakeActive,
            OvertakeAvailable = t2.OvertakeAvailable,
            Aero = t2.ActiveAeroMode,
            BrakeBias = st.FrontBrakeBias,
            FuelMix = st.FuelMix,
            TractionControl = st.TractionControl,
            Abs = st.AntiLockBrakes != 0,
            PitLimiter = st.PitLimiterStatus,
            Flag = _status is null ? (sbyte)0 : st.VehicleFiaFlags,
            TyreSurface = Laps.Wheel4.From(tel.TyresSurfaceTemperature),
            TyreInner = Laps.Wheel4.From(tel.TyresInnerTemperature),
            TyrePressure = Laps.Wheel4.From(tel.TyresPressure),
            BrakeTemp = Laps.Wheel4.From(tel.BrakesTemperature),
            Surface = Laps.Wheel4.From(tel.SurfaceType),
        };
        if (car.IsPlayer && _motionEx.HasValue)
        {
            ref readonly var m = ref In(in _motionEx);
            var slip = Laps.Wheel4.From(m.WheelSlipRatio);
            var angle = Laps.Wheel4.From(m.WheelSlipAngle);
            detail = detail with
            {
                Slip = new(slip.RL * 100, slip.RR * 100, slip.FL * 100, slip.FR * 100),
                SlipAngle = new(Deg(angle.RL), Deg(angle.RR), Deg(angle.FL), Deg(angle.FR)),
                Suspension = Laps.Wheel4.From(m.SuspensionPosition),
                Load = Laps.Wheel4.From(m.WheelVertForce),
                RideFront = m.FrontAeroHeight * 1000,
                RideRear = m.RearAeroHeight * 1000,
                WheelSpeed = Scaled(Laps.Wheel4.From(m.WheelSpeed), 3.6f),
                LatForce = Laps.Wheel4.From(m.WheelLatForce),
                LongForce = Laps.Wheel4.From(m.WheelLongForce),
                Camber = Scaled(Laps.Wheel4.From(m.WheelCamber), 180 / MathF.PI),
                // Car frame: x right, z forward. Standing still there is no direction of travel.
                SideSlip = MathF.Abs(m.LocalVelocityZ) < 1 ? 0 : Deg(MathF.Atan2(m.LocalVelocityX, m.LocalVelocityZ)),
                YawRate = Deg(m.AngularVelocityY),
                WheelAngle = Deg(m.FrontWheelsAngle),
                RollFront = Deg(m.FrontRollAngle),
                RollRear = Deg(m.RearRollAngle),
                Pitch = Deg(m.ChassisPitch),
            };
        }
        return detail;

        static float Deg(float rad) => rad * (180 / MathF.PI);
        static Laps.Wheel4 Scaled(Laps.Wheel4 w, float k) => new(w.RL * k, w.RR * k, w.FL * k, w.FR * k);
    }

    private long NowMs() => time.GetUtcNow().ToUnixTimeMilliseconds();

    private void Reset(ulong uid)
    {
        // Keep what the ending session recorded; sessions with nothing in them (menus) aren't worth a slot.
        if (_session is not null || _log.Events.Count > 0 || Array.Exists(_history, h => h is not null))
        {
            // A session the game has left before (A → B → A → B) keeps one entry that grows.
            var field = Field();
            var kept = _finished.FindIndex(f => f.SessionUid == field.SessionUid);
            if (kept >= 0)
            {
                field = _finished[kept].Then(field);
                _finished.RemoveAt(kept);
            }
            _finished.Add(field);
            if (_finished.Count > FinishedSessionsKept) _finished.RemoveAt(0);
        }
        _sessionUid = uid;
        _frame = null;
        _flashback = false;
        _session = null;
        _sessionInfo = null;
        _participants = null;
        _motion = null;
        _lap = null;
        _telemetry = null;
        _status = null;
        _damage = null;
        _telemetry2 = null;
        _motionEx = null;
        _setups = null;
        _playerSetup = null;
        _tyreSets = null;
        _playerTyreSets = null;
        _classification = null;
        Array.Clear(_bestLapMs);
        Array.Clear(_history);
        Array.Clear(_fieldTyreSets);
        _feed.Clear();
        _feedEvents = null;
        _log.Clear();
        _damageLog.Clear();
        _pitStops.Clear();
        _conditions.Clear();
        Array.Clear(_names);
    }

    private void OnSessionHistory(in SessionHistoryPacket p)
    {
        if (p.CarIdx >= PacketFormat.MaxCars) return;
        _history[p.CarIdx] = p;
        var bestLapNum = p.BestLapTimeLapNum;
        _bestLapMs[p.CarIdx] = bestLapNum is > 0 and <= 100 ? (int)p.Laps[bestLapNum - 1].LapTimeInMs : 0;
    }

    /// <summary>Every lap and tyre stint of each car the game has reported, in car order.</summary>
    public IReadOnlyList<CarHistory> SessionHistory()
    {
        var playerIdx = _header?.PlayerCarIndex ?? 255;
        var result = new List<CarHistory>();
        for (var i = 0; i < PacketFormat.MaxCars; i++)
        {
            if (!_history[i].HasValue) continue;
            ref readonly var h = ref In(in _history[i]);
            var laps = new List<HistoryLap>(h.NumLaps);
            for (var k = 0; k < Math.Min((int)h.NumLaps, 100); k++)
            {
                var l = h.Laps[k];
                // The current lap is listed with no time yet.
                if (l.LapTimeInMs == 0 && k == h.NumLaps - 1) continue;
                laps.Add(new HistoryLap(k + 1, (int)l.LapTimeInMs,
                    l.Sector1TimeMinutesPart * 60_000 + l.Sector1TimeMsPart,
                    l.Sector2TimeMinutesPart * 60_000 + l.Sector2TimeMsPart,
                    l.Sector3TimeMinutesPart * 60_000 + l.Sector3TimeMsPart,
                    (l.LapValidBitFlags & 0x01) != 0, (l.LapValidBitFlags & 0x02) != 0,
                    (l.LapValidBitFlags & 0x04) != 0, (l.LapValidBitFlags & 0x08) != 0));
            }
            var stints = new List<TyreStint>(h.NumTyreStints);
            for (var k = 0; k < Math.Min((int)h.NumTyreStints, 8); k++)
            {
                var st = h.TyreStints[k];
                stints.Add(new TyreStint(st.EndLap == 255 ? null : st.EndLap, st.TyreActualCompound, st.TyreVisualCompound));
            }
            result.Add(new CarHistory(i, DriverName(i), TeamOf(i), i == playerIdx, h.BestLapTimeLapNum, laps, stints));
        }
        return result;
    }

    /// <summary>The final result in finishing order; empty until the session has ended.</summary>
    public IReadOnlyList<ClassificationRow> Classification()
    {
        if (!_classification.HasValue) return [];
        ref readonly var c = ref In(in _classification);
        var playerIdx = _header?.PlayerCarIndex ?? 255;
        var rows = new List<ClassificationRow>(c.NumCars);
        for (var i = 0; i < Math.Min((int)c.NumCars, PacketFormat.MaxCars); i++)
        {
            ref readonly var r = ref c.Cars[i];
            if (r.Position == 0) continue;
            var stints = new List<TyreStint>(r.NumTyreStints);
            for (var k = 0; k < Math.Min((int)r.NumTyreStints, 8); k++)
                stints.Add(new TyreStint(r.TyreStintsEndLaps[k], r.TyreStintsActual[k], r.TyreStintsVisual[k]));
            rows.Add(new ClassificationRow
            {
                CarIdx = i,
                Driver = DriverName(i),
                TeamId = TeamOf(i),
                IsPlayer = i == playerIdx,
                Position = r.Position,
                Laps = r.NumLaps,
                Grid = r.GridPosition,
                Points = r.Points,
                PitStops = r.NumPitStops,
                ResultStatus = r.ResultStatus,
                ResultReason = r.ResultReason,
                BestLapMs = (int)r.BestLapTimeInMs,
                TotalRaceTimeS = r.TotalRaceTime,
                PenaltiesS = r.PenaltiesTime,
                Penalties = r.NumPenalties,
                Stints = stints,
            });
        }
        return [.. rows.OrderBy(r => r.Position)];
    }

    /// <summary>A car's driver name from the participants packet, or "Car n" before it arrived.</summary>
    public string DriverName(int idx)
    {
        if (idx is < 0 or >= PacketFormat.MaxCars) return $"Car {idx + 1}";
        // Asked for every car in every frame, so each name is decoded once per participants packet.
        if (_names[idx] is { } known) return known;
        var name = _participants.HasValue ? In(in _participants).Cars[idx].Name.ToString() : "";
        return _names[idx] = name.Length > 0 ? name : $"Car {idx + 1}";
    }

    /// <summary>A car's team from the participants packet, or -1 before it arrived.</summary>
    private int TeamOf(int idx) => idx < PacketFormat.MaxCars && _participants.HasValue ? In(in _participants).Cars[idx].TeamId : -1;

    private static SessionSettings BuildSettings(in SessionPacket s) => new()
    {
        SteeringAssist = s.SteeringAssist,
        BrakingAssist = s.BrakingAssist,
        GearboxAssist = s.GearboxAssist,
        AbsAssist = s.AntiLockBrakesAssist,
        TractionControlAssist = s.TractionControlAssist,
        PitAssist = s.PitAssist,
        PitReleaseAssist = s.PitReleaseAssist,
        ErsAssist = s.ErsAssist,
        DynamicRacingLine = s.DynamicRacingLine,
        DynamicRacingLineType = s.DynamicRacingLineType,
        AiDifficulty = s.AiDifficulty,
        ForecastAccuracy = s.ForecastAccuracy,
        GameMode = s.GameMode,
        RuleSet = s.RuleSet,
        EqualCarPerformance = s.EqualCarPerformance,
        RecoveryMode = s.RecoveryMode,
        FlashbackLimit = s.FlashbackLimit,
        SurfaceType = s.SurfaceType,
        LowFuelMode = s.LowFuelMode,
        RaceStarts = s.RaceStarts,
        TyreTemperature = s.TyreTemperature,
        PitLaneTyreSim = s.PitLaneTyreSim,
        CarDamage = s.CarDamage,
        CarDamageRate = s.CarDamageRate,
        Collisions = s.Collisions,
        CornerCuttingStringency = s.CornerCuttingStringency,
        ParcFermeRules = s.ParcFermeRules,
        SafetyCarSetting = s.SafetyCar,
        RedFlags = s.RedFlags,
        SafetyCarPeriods = s.NumSafetyCarPeriods,
        VirtualSafetyCarPeriods = s.NumVirtualSafetyCarPeriods,
        RedFlagPeriods = s.NumRedFlagPeriods,
    };

    private (int Compound, int Age) TyresOf(int idx)
    {
        if (idx >= PacketFormat.MaxCars || !_status.HasValue) return (0, 0);
        ref readonly var st = ref In(in _status).Cars[idx];
        return (st.VisualTyreCompound, st.TyresAgeLaps);
    }

    private CarPlace? PlaceOf(int idx)
    {
        if (idx >= PacketFormat.MaxCars || !_lap.HasValue) return null;
        ref readonly var l = ref In(in _lap).Cars[idx];
        return new CarPlace(l.CurrentLapNum, Math.Round(l.LapDistance, 1));
    }

    private SessionInfo? SessionInfoNow() => _sessionInfo ??= BuildSessionInfo();

    /// <summary>The setup of the player's car (index <paramref name="i"/>); null before the setups packet.</summary>
    private SetupInfo? PlayerSetup(int i)
    {
        if (i >= PacketFormat.MaxCars || !_setups.HasValue) return null;
        ref readonly var setups = ref In(in _setups);
        if (_playerSetup is { } known && known.Idx == i) return known.Setup;
        var setup = BuildSetup(setups.Cars[i], setups.NextFrontWingValue);
        _playerSetup = (i, setup);
        return setup;
    }

    private SessionInfo? BuildSessionInfo()
    {
        if (!_session.HasValue) return null;
        ref readonly var s = ref In(in _session);
        var sessionType = s.SessionType;

        return new SessionInfo
        {
            Uid = _sessionUid.ToString(CultureInfo.InvariantCulture),
            TrackId = s.TrackId,
            TrackLength = s.TrackLength,
            TotalLaps = s.TotalLaps,
            SessionType = s.SessionType,
            TimeLeft = s.SessionTimeLeft,
            Weather = s.Weather,
            TrackTemp = s.TrackTemperature,
            AirTemp = s.AirTemperature,
            SafetyCar = s.SafetyCarStatus,
            PitSpeedLimit = s.PitSpeedLimit,
            MarshalZones = Take<MarshalZone, MarshalZoneInfo>(s.MarshalZones, s.NumMarshalZones, z => new MarshalZoneInfo(z.ZoneStart, z.ZoneFlag)),
            AeroZonesFull = Take<TrackZone, Zone>(s.ActiveAeroZonesFull, s.NumActiveAeroZonesFull, ToZone),
            AeroZonesPartial = Take<TrackZone, Zone>(s.ActiveAeroZonesPartial, s.NumActiveAeroZonesPartial, ToZone),
            DrsZones = Take<TrackZone, Zone>(s.DrsZones, s.NumDrsZones, ToZone),
            Sector2Start = s.Sector2LapDistanceStart,
            Sector3Start = s.Sector3LapDistanceStart,
            PitWindowIdeal = s.PitStopWindowIdealLap,
            PitWindowLatest = s.PitStopWindowLatestLap,
            RejoinPosition = s.PitStopRejoinPosition,
            Forecast = [.. Take<WeatherForecastSample, WeatherForecastSample>(s.WeatherForecastSamples, s.NumWeatherForecastSamples, f => f)
                .Where(f => f.SessionType == sessionType)
                .Take(6)
                .Select(f => new ForecastInfo(f.TimeOffset, f.Weather, f.RainPercentage, f.TrackTemperature))],
        };

        static Zone ToZone(TrackZone z) => new(z.ZoneStart, z.ZoneEnd);
    }

    /// <summary>The first <paramref name="count"/> entries of a fixed array, mapped.</summary>
    private static List<TOut> Take<TIn, TOut>(ReadOnlySpan<TIn> items, int count, Func<TIn, TOut> map)
    {
        var result = new List<TOut>(Math.Min(count, items.Length));
        foreach (var item in items[..Math.Min(count, items.Length)]) result.Add(map(item));
        return result;
    }

    private List<CarRow> BuildCarRows()
    {
        if (!_lap.HasValue) return [];
        ref readonly var laps = ref In(in _lap);
        var playerIdx = _header?.PlayerCarIndex ?? 0;
        var rows = new List<CarRow>(PacketFormat.MaxCars);
        var hasDamage = _damage.HasValue;
        var playerSlip = _motionEx.HasValue;
        Span<double> ahead = stackalloc double[PacketFormat.MaxCars];
        AheadOnTrack(laps, _session.HasValue ? In(in _session).TrackLength : 0, ahead);

        for (var i = 0; i < PacketFormat.MaxCars; i++)
        {
            ref readonly var l = ref laps.Cars[i];
            // resultStatus 0 = invalid, 1 = inactive
            if (l.ResultStatus < 2 || l.CarPosition == 0) continue;

            // Packets that haven't arrived read as all zeros, which is also what every row defaults to.
            ref readonly var participant = ref In(in _participants).Cars[i];
            ref readonly var status = ref In(in _status).Cars[i];
            ref readonly var motion = ref In(in _motion).Cars[i];
            ref readonly var tel2 = ref In(in _telemetry2).Cars[i];
            ref readonly var tel = ref In(in _telemetry).Cars[i];
            ref readonly var damage = ref In(in _damage).Cars[i];
            ref readonly var mx = ref In(in _motionEx);

            rows.Add(new CarRow
            {
                Idx = i,
                Position = l.CarPosition,
                Name = DriverName(i),
                RaceNumber = participant.RaceNumber,
                TeamId = TeamOf(i),
                IsPlayer = i == playerIdx,
                Lap = l.CurrentLapNum,
                LapDistance = l.LapDistance,
                Sector = l.Sector,
                LastLapMs = l.LastLapTimeInMs,
                Sector1Ms = l.Sector1TimeMs,
                Sector2Ms = l.Sector2TimeMs,
                BestLapMs = _bestLapMs[i],
                CurrentLapMs = l.CurrentLapTimeInMs,
                CurrentLapInvalid = l.CurrentLapInvalid,
                GapToLeaderMs = l.DeltaToRaceLeaderMs,
                IntervalMs = l.DeltaToCarInFrontMs,
                PitStatus = l.PitStatus,
                NumPitStops = l.NumPitStops,
                PenaltiesSec = l.Penalties,
                FiaFlag = status.VehicleFiaFlags,
                TotalWarnings = l.TotalWarnings,
                CornerCuttingWarnings = l.CornerCuttingWarnings,
                DriverStatus = l.DriverStatus,
                ResultStatus = l.ResultStatus,
                Compound = status.VisualTyreCompound,
                TyreAge = status.TyresAgeLaps,
                X = motion.WorldPositionX,
                Y = motion.WorldPositionY,
                Z = motion.WorldPositionZ,
                AeroMode = tel2.ActiveAeroMode,
                OvertakeActive = tel2.OvertakeActive,
                ErsPct = Math.Min(100, status.ErsStoreEnergy / ErsMaxJ * 100),
                Speed = tel.Speed,
                Throttle = tel.Throttle,
                Brake = tel.Brake,
                Gear = tel.Gear,
                ErsStoreJ = status.ErsStoreEnergy,
                ErsDeployMode = status.ErsDeployMode,
                FuelKg = status.FuelInTank,
                TyreWearAvg = hasDamage ? Average(damage.TyresWear) : 0,
                TyreWear = hasDamage ? ToDoubles(damage.TyresWear) : [],
                TyreDamage = hasDamage ? ToInts(damage.TyresDamage) : [],
                TyreBlisters = hasDamage ? ToInts(damage.TyreBlisters) : [],
                Steer = tel.Steer,
                Rpm = tel.EngineRpm,
                GLat = motion.GForceLateral / PacketFormat.GForceScale,
                GLon = motion.GForceLongitudinal / PacketFormat.GForceScale,
                // Wheel arrays are RL, RR, FL, FR.
                SlipFront = i == playerIdx && playerSlip ? (mx.WheelSlipRatio[2] + mx.WheelSlipRatio[3]) / 2 * 100 : null,
                SlipRear = i == playerIdx && playerSlip ? (mx.WheelSlipRatio[0] + mx.WheelSlipRatio[1]) / 2 * 100 : null,
                SpeedTrapKmh = l.SpeedTrapFastestSpeed,
                SpeedTrapLap = l.SpeedTrapFastestLap,
                AheadM = double.IsNaN(ahead[i]) ? null : Math.Round(ahead[i], 1),
            });
        }
        // By position, ties in car order.
        rows.Sort(static (a, b) => a.Position != b.Position ? a.Position.CompareTo(b.Position) : a.Idx.CompareTo(b.Idx));
        return rows;
    }

    /// <summary>Further than this, the "car ahead" is no traffic: for the leader it would be the back of the field.</summary>
    public const double MaxAheadM = 1000;

    /// <summary>
    /// Each car's distance to the nearest car ahead on track, metres, by car index; NaN
    /// in the pits, off track, when no other car is on track, or when the nearest is more
    /// than <see cref="MaxAheadM"/> ahead.
    /// </summary>
    private static void AheadOnTrack(in LapDataPacket laps, double trackLength, Span<double> ahead)
    {
        ahead.Fill(double.NaN);
        if (trackLength <= 0) return;
        static bool OnTrack(in LapData l) => l.CarPosition != 0 && l.PitStatus == 0 && l.DriverStatus != 0 && l.ResultStatus == 2;
        for (var i = 0; i < PacketFormat.MaxCars; i++)
        {
            ref readonly var me = ref laps.Cars[i];
            if (!OnTrack(me)) continue;
            var best = double.NaN;
            for (var k = 0; k < PacketFormat.MaxCars; k++)
            {
                ref readonly var other = ref laps.Cars[k];
                if (k == i || !OnTrack(other)) continue;
                var d = (double)other.LapDistance - me.LapDistance;
                var gap = (d % trackLength + trackLength) % trackLength;
                if (!(gap >= best)) best = gap;
            }
            ahead[i] = best <= MaxAheadM ? best : double.NaN;
        }
    }

    private static double Average(ReadOnlySpan<float> values)
    {
        double sum = 0;
        foreach (var v in values) sum += v;
        return sum / values.Length;
    }

    private PlayerDetail? BuildPlayerDetail()
    {
        if (_header is not { } header || header.PlayerCarIndex >= PacketFormat.MaxCars) return null;
        if (!_telemetry.HasValue) return null;
        ref readonly var telemetry = ref In(in _telemetry);

        var i = header.PlayerCarIndex;
        ref readonly var tel = ref telemetry.Cars[i];
        // Packets that haven't arrived read as all zeros.
        ref readonly var st = ref In(in _status).Cars[i];
        ref readonly var dmg = ref In(in _damage).Cars[i];
        ref readonly var t2 = ref In(in _telemetry2).Cars[i];
        ref readonly var motion = ref In(in _motion).Cars[i];
        ref readonly var l = ref In(in _lap).Cars[i];

        return new PlayerDetail
        {
            Idx = i,
            Speed = tel.Speed,
            Throttle = tel.Throttle,
            Brake = tel.Brake,
            Steer = tel.Steer,
            Clutch = tel.Clutch,
            Gear = tel.Gear,
            SuggestedGear = telemetry.SuggestedGear,
            Rpm = tel.EngineRpm,
            MaxRpm = st.MaxRpm > 0 ? st.MaxRpm : DefaultMaxRpm,
            IdleRpm = st.IdleRpm,
            MaxGears = st.MaxGears,
            RevLightsPct = tel.RevLightsPercent,
            EngineTemp = tel.EngineTemperature,
            BrakesTemp = ToInts(tel.BrakesTemperature),
            TyresSurface = ToInts(tel.TyresSurfaceTemperature),
            TyresInner = ToInts(tel.TyresInnerTemperature),
            TyresPressure = ToDoubles(tel.TyresPressure),
            TyresWear = ToDoubles(dmg.TyresWear),
            TyresDamage = ToInts(dmg.TyresDamage),
            TyreBlisters = ToInts(dmg.TyreBlisters),
            BrakesDamage = ToInts(dmg.BrakesDamage),
            SurfaceType = ToInts(tel.SurfaceType),
            Damage = new DamageInfo
            {
                FrontLeftWing = dmg.FrontLeftWingDamage,
                FrontRightWing = dmg.FrontRightWingDamage,
                RearWing = dmg.RearWingDamage,
                Floor = dmg.FloorDamage,
                Diffuser = dmg.DiffuserDamage,
                Sidepod = dmg.SidepodDamage,
                Gearbox = dmg.GearBoxDamage,
                Engine = dmg.EngineDamage,
                Ice = dmg.EngineIceWear,
                Mguk = dmg.EngineMgukWear,
                Mguh = dmg.EngineMguhWear,
                Es = dmg.EngineEsWear,
                Ce = dmg.EngineCeWear,
                Tc = dmg.EngineTcWear,
                DrsFault = dmg.DrsFault,
                ErsFault = dmg.ErsFault,
                EngineBlown = dmg.EngineBlown,
                EngineSeized = dmg.EngineSeized,
            },
            FuelKg = st.FuelInTank,
            FuelCapacityKg = st.FuelCapacity,
            FuelLaps = st.FuelRemainingLaps,
            // Standard mix until the status packet says otherwise.
            FuelMix = _status is null ? 1 : st.FuelMix,
            BrakeBias = st.FrontBrakeBias,
            TractionControl = st.TractionControl,
            Abs = st.AntiLockBrakes != 0,
            FiaFlag = _status is null ? 0 : st.VehicleFiaFlags,
            Drs = tel.Drs,
            DrsAllowed = st.DrsAllowed,
            DrsActivationDistance = st.DrsActivationDistance,
            ErsStoreJ = st.ErsStoreEnergy,
            ErsDeployMode = st.ErsDeployMode,
            ErsDeployedLapJ = st.ErsDeployedThisLap,
            ErsHarvestedLapJ = st.ErsHarvestedThisLapMguk + st.ErsHarvestedThisLapMguh,
            ErsHarvestedMgukLapJ = st.ErsHarvestedThisLapMguk,
            ErsHarvestedMguhLapJ = st.ErsHarvestedThisLapMguh,
            ErsHarvestLimitLapJ = st.ErsHarvestLimitPerLap,
            PowerIceW = st.EnginePowerIce,
            PowerMgukW = st.EnginePowerMguk,
            PitLimiter = st.PitLimiterStatus,
            Compound = st.ActualTyreCompound,
            VisualCompound = st.VisualTyreCompound,
            TyreAge = st.TyresAgeLaps,
            AeroMode = t2.ActiveAeroMode,
            AeroAvailable = t2.ActiveAeroAvailable,
            AeroActivationDistance = t2.ActiveAeroActivationDistance,
            OvertakeAvailable = t2.OvertakeAvailable,
            OvertakeActive = t2.OvertakeActive,
            OvertakeActivationDistance = t2.OvertakeActivationDistance,
            Regs2026 = t2.Regulations2026Applicable,
            WrongWay = t2.DrivingWrongWay,
            GLat = motion.GForceLateral / PacketFormat.GForceScale,
            GLon = motion.GForceLongitudinal / PacketFormat.GForceScale,
            GVert = motion.GForceVertical / PacketFormat.GForceScale,
            Yaw = motion.Yaw,
            Pitch = motion.Pitch,
            Roll = motion.Roll,
            LapDistance = l.LapDistance,
            CurrentLapMs = l.CurrentLapTimeInMs,
            Lap = l.CurrentLapNum,
            Sector1Ms = l.Sector1TimeMs,
            Sector2Ms = l.Sector2TimeMs,
            SpeedTrapKmh = l.SpeedTrapFastestSpeed,
            Race = new LapInfo
            {
                Position = l.CarPosition,
                GridPosition = l.GridPosition,
                LastLapMs = l.LastLapTimeInMs,
                Sector = l.Sector,
                CurrentLapInvalid = l.CurrentLapInvalid,
                TotalDistance = l.TotalDistance,
                GapAheadMs = l.DeltaToCarInFrontMs,
                GapLeaderMs = l.DeltaToRaceLeaderMs,
                SafetyCarDelta = l.SafetyCarDelta,
                PenaltiesSec = l.Penalties,
                TotalWarnings = l.TotalWarnings,
                CornerCuttingWarnings = l.CornerCuttingWarnings,
                UnservedDriveThroughs = l.NumUnservedDriveThroughPens,
                UnservedStopGos = l.NumUnservedStopGoPens,
                PitStatus = l.PitStatus,
                NumPitStops = l.NumPitStops,
                PitLaneTimerActive = l.PitLaneTimerActive,
                PitLaneTimeMs = l.PitLaneTimeInLaneInMs,
                PitStopTimerMs = l.PitStopTimerInMs,
                ServePenaltyAtStop = l.PitStopShouldServePen,
                DriverStatus = l.DriverStatus,
                ResultStatus = l.ResultStatus,
                SpeedTrapLap = l.SpeedTrapFastestLap,
            },
            Chassis = _motionEx.HasValue ? BuildChassis(In(in _motionEx)) : null,
            Setup = PlayerSetup(i),
            TyreSets = _playerTyreSets ??= _tyreSets.HasValue ? BuildTyreSets(In(in _tyreSets)) : null,
        };
    }

    private static TyreSetsInfo BuildTyreSets(in TyreSetsPacket p)
    {
        var sets = new List<TyreSetInfo>(TyreSetsPacket.MaxSets);
        foreach (var s in p.Sets)
        {
            // Unused slots are all zero.
            if (s.VisualTyreCompound == 0 && s.ActualTyreCompound == 0) continue;
            sets.Add(new TyreSetInfo(s.ActualTyreCompound, s.VisualTyreCompound, s.Wear, s.Available,
                s.RecommendedSession, s.LifeSpan, s.UsableLife, s.LapDeltaTime, s.Fitted));
        }
        return new TyreSetsInfo(p.FittedIdx, sets);
    }

    private static ChassisInfo BuildChassis(in MotionExPacket m) => new()
    {
        SuspensionPosition = ToDoubles(m.SuspensionPosition),
        SuspensionVelocity = ToDoubles(m.SuspensionVelocity),
        SuspensionAcceleration = ToDoubles(m.SuspensionAcceleration),
        WheelSpeed = ToDoubles(m.WheelSpeed),
        WheelSlipRatio = ToDoubles(m.WheelSlipRatio),
        WheelSlipAngle = ToDoubles(m.WheelSlipAngle),
        WheelLatForce = ToDoubles(m.WheelLatForce),
        WheelLongForce = ToDoubles(m.WheelLongForce),
        WheelVertForce = ToDoubles(m.WheelVertForce),
        WheelCamber = ToDoubles(m.WheelCamber),
        WheelCamberGain = ToDoubles(m.WheelCamberGain),
        HeightOfCog = m.HeightOfCogAboveGround,
        LocalVelocity = [m.LocalVelocityX, m.LocalVelocityY, m.LocalVelocityZ],
        AngularVelocity = [m.AngularVelocityX, m.AngularVelocityY, m.AngularVelocityZ],
        AngularAcceleration = [m.AngularAccelerationX, m.AngularAccelerationY, m.AngularAccelerationZ],
        FrontWheelsAngle = m.FrontWheelsAngle,
        FrontAeroHeight = m.FrontAeroHeight,
        RearAeroHeight = m.RearAeroHeight,
        FrontRollAngle = m.FrontRollAngle,
        RearRollAngle = m.RearRollAngle,
        ChassisYaw = m.ChassisYaw,
        ChassisPitch = m.ChassisPitch,
    };

    private static SetupInfo BuildSetup(in CarSetupData s, float nextFrontWing) => new()
    {
        FrontWing = s.FrontWing,
        RearWing = s.RearWing,
        OnThrottle = s.OnThrottle,
        OffThrottle = s.OffThrottle,
        FrontCamber = s.FrontCamber,
        RearCamber = s.RearCamber,
        FrontToe = s.FrontToe,
        RearToe = s.RearToe,
        FrontSuspension = s.FrontSuspension,
        RearSuspension = s.RearSuspension,
        FrontAntiRollBar = s.FrontAntiRollBar,
        RearAntiRollBar = s.RearAntiRollBar,
        FrontRideHeight = s.FrontSuspensionHeight,
        RearRideHeight = s.RearSuspensionHeight,
        BrakePressure = s.BrakePressure,
        BrakeBias = s.BrakeBias,
        EngineBraking = s.EngineBraking,
        TyresPressure = ToDoubles(s.TyresPressure),
        Ballast = s.Ballast,
        FuelLoad = s.FuelLoad,
        NextFrontWing = nextFrontWing,
    };

    private static int[] ToInts(ReadOnlySpan<byte> values)
    {
        var result = new int[values.Length];
        for (var i = 0; i < values.Length; i++) result[i] = values[i];
        return result;
    }

    private static int[] ToInts(ReadOnlySpan<ushort> values)
    {
        var result = new int[values.Length];
        for (var i = 0; i < values.Length; i++) result[i] = values[i];
        return result;
    }

    private static double[] ToDoubles(ReadOnlySpan<float> values)
    {
        var result = new double[values.Length];
        for (var i = 0; i < values.Length; i++) result[i] = values[i];
        return result;
    }
}
