using PitWall.Core.Live;
using PitWall.Telemetry;
using PitWall.Telemetry.Packets;

namespace PitWall.Core.Tests;

/// <summary>Aggregator behaviour the simulator does not exercise, driven by hand-built packets.</summary>
public class AggregatorTests
{
    private static PacketHeader Header(PacketId id, uint frame = 1, ulong session = 7) => new()
    {
        PacketFormat = PacketFormat.Version,
        PacketId = id,
        SessionUid = session,
        SessionTime = frame / 60f,
        FrameIdentifier = frame,
        OverallFrameIdentifier = frame,
        PlayerCarIndex = 1,
    };

    [Fact]
    public void Lists_the_final_classification_in_finishing_order()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        var packet = new FinalClassificationPacket { Header = Header(PacketId.FinalClassification), NumCars = 3 };
        packet.Cars[0] = new FinalClassificationData { Position = 2, NumLaps = 30, GridPosition = 1, Points = 18, ResultStatus = 3, ResultReason = 2, BestLapTimeInMs = 90_100, TotalRaceTime = 2750.5 };
        packet.Cars[1] = new FinalClassificationData { Position = 1, NumLaps = 30, GridPosition = 3, Points = 25, NumPitStops = 1, ResultStatus = 3, BestLapTimeInMs = 89_900, NumTyreStints = 2 };
        packet.Cars[1].TyreStintsVisual[0] = 17;
        packet.Cars[1].TyreStintsEndLaps[0] = 14;
        packet.Cars[1].TyreStintsVisual[1] = 18;
        packet.Cars[1].TyreStintsEndLaps[1] = 30;
        packet.Cars[2] = new FinalClassificationData { Position = 3, NumLaps = 12, ResultStatus = 4, ResultReason = 8 };

        state.Ingest(PacketCodec.Encode(packet));
        var rows = state.Classification();

        Assert.Equal([1, 0, 2], rows.Select(r => r.CarIdx));
        Assert.True(rows[0].IsPlayer);
        Assert.Equal((25, 1, 3), (rows[0].Points, rows[0].PitStops, rows[0].Grid));
        Assert.Equal([(14, 17), (30, 18)], rows[0].Stints.Select(s => (s.EndLap!.Value, s.VisualCompound)));
        Assert.Equal(2750.5, rows[1].TotalRaceTimeS);
        Assert.Equal((4, 8), (rows[2].ResultStatus, rows[2].ResultReason));
    }

    private static TelemetryAggregator WithCars(params (float Distance, byte Pit)[] cars)
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        state.Ingest(PacketCodec.Encode(new SessionPacket { Header = Header(PacketId.Session), TrackLength = 5000 }));
        var laps = new LapDataPacket { Header = Header(PacketId.LapData) };
        for (var i = 0; i < cars.Length; i++)
            laps.Cars[i] = new LapData { CarPosition = (byte)(i + 1), ResultStatus = 2, DriverStatus = 4, LapDistance = cars[i].Distance, PitStatus = cars[i].Pit, CurrentLapNum = 3 };
        state.Ingest(PacketCodec.Encode(laps));
        return state;
    }

    [Fact]
    public void Measures_the_distance_to_the_car_ahead_on_track_across_the_line()
    {
        var cars = WithCars((4950, 0), (120, 0), (900, 0)).Snapshot().Cars;

        Assert.Equal(170, cars[0].AheadM);   // crosses the line to the car at 120 m
        Assert.Equal(780, cars[1].AheadM);
        // The leader's nearest car "ahead" is the back of the field, 4050 m on: that's no traffic.
        Assert.Null(cars[2].AheadM);
    }

    [Fact]
    public void A_gap_the_game_wraps_below_zero_after_a_pass_reads_as_side_by_side()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        state.Ingest(PacketCodec.Encode(new SessionPacket { Header = Header(PacketId.Session), TrackLength = 5000 }));
        var laps = new LapDataPacket { Header = Header(PacketId.LapData) };
        laps.Cars[0] = new LapData { CarPosition = 1, ResultStatus = 2, DriverStatus = 4, LapDistance = 1000, CurrentLapNum = 3 };
        // 65520 = −16 ms: the cars just swapped places.
        laps.Cars[1] = new LapData { CarPosition = 2, ResultStatus = 2, DriverStatus = 4, LapDistance = 999, CurrentLapNum = 3, DeltaToCarInFrontMsPart = 65_520 };
        laps.Cars[2] = new LapData { CarPosition = 3, ResultStatus = 2, DriverStatus = 4, LapDistance = 500, CurrentLapNum = 3,
            DeltaToCarInFrontMsPart = 4_250, DeltaToCarInFrontMinutesPart = 1 };
        state.Ingest(PacketCodec.Encode(laps));

        var cars = state.Snapshot().Cars;
        Assert.Equal(0, cars[1].IntervalMs);
        Assert.Equal(64_250, cars[2].IntervalMs);
    }

    [Fact]
    public void Ignores_cars_in_the_pits()
    {
        var cars = WithCars((1000, 0), (1050, 1), (1800, 0)).Snapshot().Cars;

        Assert.Equal(800, cars[0].AheadM);
        Assert.Null(cars[1].AheadM);
    }

    [Fact]
    public void Keeps_a_finished_sessions_field_after_the_game_moves_on()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        state.Ingest(PacketCodec.Encode(new SessionPacket { Header = Header(PacketId.Session), TrackLength = 5000 }));
        state.Ingest(PacketCodec.Encode(new EventPacket { Header = Header(PacketId.Event), Code = EventCode.From("CHQF") }));
        var result = new FinalClassificationPacket { Header = Header(PacketId.FinalClassification), NumCars = 1 };
        result.Cars[0] = new FinalClassificationData { Position = 1, NumLaps = 12 };
        state.Ingest(PacketCodec.Encode(result));

        // Back in the menus: the game sends packets with a new session id.
        state.Ingest(PacketCodec.Encode(new EventPacket { Header = Header(PacketId.Event, session: 8), Code = EventCode.From("SSTA") }));

        Assert.Null(state.Snapshot().Session);
        var ended = state.Field("7");
        Assert.NotNull(ended);
        Assert.Equal("CHQF", Assert.Single(ended.Events).Code);
        Assert.Equal(12, Assert.Single(ended.Classification).Laps);
        Assert.Equal("SSTA", Assert.Single(state.Field("8")!.Events).Code);
        Assert.Null(state.Field("99"));
    }

    [Fact]
    public void A_session_the_game_comes_back_to_keeps_what_it_had()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        state.Ingest(PacketCodec.Encode(new SessionPacket { Header = Header(PacketId.Session), TrackLength = 5000 }));
        state.Ingest(PacketCodec.Encode(new EventPacket { Header = Header(PacketId.Event), Code = EventCode.From("SSTA") }));
        var history = new SessionHistoryPacket { Header = Header(PacketId.SessionHistory), CarIdx = 3, NumLaps = 1 };
        history.Laps[0] = new LapHistoryData { LapTimeInMs = 90_000 };
        state.Ingest(PacketCodec.Encode(history));

        // A detour to another session id and back (A → B → A), then again (→ B → A).
        for (var round = 0; round < 2; round++)
        {
            state.Ingest(PacketCodec.Encode(new EventPacket { Header = Header(PacketId.Event, frame: 2, session: 8), Code = EventCode.From("SSTA") }));
            state.Ingest(PacketCodec.Encode(new EventPacket { Header = Header(PacketId.Event, frame: 3), Code = EventCode.From("FTLP") }));
        }

        var field = state.Field("7")!;
        Assert.Equal(["SSTA", "FTLP", "FTLP"], field.Events.Select(e => e.Code));
        Assert.Equal(90_000, Assert.Single(field.History).Laps.Single().TimeMs);
        Assert.NotNull(field.Settings);
        // Each session keeps one entry, however often the game switched between them.
        Assert.NotNull(state.Field("8"));
    }

    [Fact]
    public void Packets_without_a_session_id_dont_end_the_session()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        state.Ingest(PacketCodec.Encode(new SessionPacket { Header = Header(PacketId.Session), TrackLength = 5000 }));
        state.Ingest(PacketCodec.Encode(new EventPacket { Header = Header(PacketId.Event), Code = EventCode.From("SSTA") }));

        state.Ingest(PacketCodec.Encode(new EventPacket { Header = Header(PacketId.Event, frame: 2, session: 0), Code = EventCode.From("BUTN") }));

        Assert.Equal("7", state.Snapshot().Session?.Uid);
        Assert.Equal("SSTA", Assert.Single(state.Field("7")!.Events).Code);
    }

    [Fact]
    public void Keeps_only_the_last_few_finished_sessions()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        for (ulong uid = 1; uid <= TelemetryAggregator.FinishedSessionsKept + 2; uid++)
            state.Ingest(PacketCodec.Encode(new EventPacket { Header = Header(PacketId.Event, session: uid), Code = EventCode.From("SSTA") }));

        Assert.Null(state.Field("1"));
        Assert.NotNull(state.Field("2"));
    }

    [Fact]
    public void Logs_damage_when_it_happens_not_every_point_of_wear()
    {
        var state = WithCars((1200, 0), (3000, 0));
        CarDamagePacket Damage(byte wing, byte gearbox, bool ersFault = false)
        {
            var p = new CarDamagePacket { Header = Header(PacketId.CarDamage) };
            p.Cars[1].FrontLeftWingDamage = wing;
            p.Cars[1].GearBoxDamage = gearbox;
            p.Cars[1].ErsFault = ersFault;
            return p;
        }

        state.Ingest(PacketCodec.Encode(Damage(0, 10)));  // baseline: the car starts with a worn gearbox
        state.Ingest(PacketCodec.Encode(Damage(0, 11)));  // one point of wear: not yet
        state.Ingest(PacketCodec.Encode(Damage(35, 12))); // a hit, and the gearbox has now worn 2 points
        state.Ingest(PacketCodec.Encode(Damage(35, 12, ersFault: true)));

        var damage = state.Field().Damage;
        Assert.Equal([("front left wing", 0, 35), ("gearbox", 10, 12), ("ers fault", 0, 100)], damage.Select(d => (d.Part, d.From, d.To)));
        Assert.All(damage, d => Assert.Equal(1, d.CarIdx));
        Assert.Equal(new CarPlace(3, 3000), damage[0].Place);
    }

    [Fact]
    public void Logs_a_pit_stop_with_its_times_and_tyres()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        void Status(byte compound, byte age)
        {
            var p = new CarStatusPacket { Header = Header(PacketId.CarStatus) };
            p.Cars[2].VisualTyreCompound = compound;
            p.Cars[2].TyresAgeLaps = age;
            state.Ingest(PacketCodec.Encode(p));
        }
        void Lap(uint frame, bool inLane, ushort laneMs = 0, ushort stopMs = 0)
        {
            var p = new LapDataPacket { Header = Header(PacketId.LapData, frame) };
            p.Cars[2] = new LapData { CarPosition = 3, ResultStatus = 2, CurrentLapNum = 15, PitLaneTimerActive = inLane, PitLaneTimeInLaneInMs = laneMs, PitStopTimerInMs = stopMs };
            state.Ingest(PacketCodec.Encode(p));
        }

        Status(17, 14);
        Lap(1, inLane: false);
        Lap(60, inLane: true, 500);
        Lap(600, inLane: true, 9_000, 2_350);  // stopped in the box
        Status(18, 0);                           // new hards
        Lap(1200, inLane: true, 21_400, 2_350);
        Lap(1230, inLane: false);                // pit exit

        var stop = Assert.Single(state.Field().PitStops);
        Assert.Equal((2, 15, 21_400, 2_350), (stop.CarIdx, stop.Lap, stop.LaneMs, stop.StationaryMs));
        Assert.Equal((17, 18, 14), (stop.CompoundBefore, stop.CompoundAfter, stop.TyreAgeBefore));
        Assert.Equal(1, stop.T, 2);
        Assert.False(stop.ServedPenalty);
    }

    [Fact]
    public void Keeps_every_cars_tyre_sets()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        foreach (byte car in new byte[] { 1, 4 })
        {
            var p = new TyreSetsPacket { Header = Header(PacketId.TyreSets), CarIdx = car, FittedIdx = 0 };
            p.Sets[0] = new TyreSetData { ActualTyreCompound = 17, VisualTyreCompound = 17, Wear = (byte)(car * 5), Fitted = true, Available = true };
            p.Sets[1] = new TyreSetData { ActualTyreCompound = 18, VisualTyreCompound = 18, Available = true };
            state.Ingest(PacketCodec.Encode(p));
        }

        var sets = state.Field().TyreSets;

        Assert.Equal([1, 4], sets.Select(s => s.CarIdx));
        Assert.Equal(20, sets[1].Sets.Sets[0].Wear);
        Assert.Equal(2, sets[0].Sets.Sets.Count);
    }

    [Fact]
    public void Logs_how_the_conditions_change()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        void Session(uint frame, sbyte trackTemp, sbyte yellowZone = -1, byte safetyCar = 0)
        {
            var p = new SessionPacket { Header = Header(PacketId.Session, frame), TrackLength = 5000, Weather = 1, TrackTemperature = trackTemp, AirTemperature = 25, SafetyCarStatus = safetyCar, NumMarshalZones = 3 };
            p.MarshalZones[0] = new MarshalZone { ZoneStart = 0 };
            p.MarshalZones[1] = new MarshalZone { ZoneStart = 0.4f, ZoneFlag = (sbyte)(yellowZone == 1 ? 3 : 0) };
            p.MarshalZones[2] = new MarshalZone { ZoneStart = 0.7f };
            state.Ingest(PacketCodec.Encode(p));
        }

        Session(1, 40);
        Session(30, 40);                // nothing changed
        Session(60, 41);                // track warms up
        Session(90, 41, yellowZone: 1); // yellow in the middle of the lap
        Session(120, 41, safetyCar: 2); // VSC, yellow gone

        var c = state.Field().Conditions;
        Assert.Equal([40, 41, 41, 41], c.Select(x => x.TrackTemp));
        Assert.Equal(new Zone(0.4, 0.7), Assert.Single(c[2].YellowZones));
        Assert.Equal(2, c[3].SafetyCar);
        Assert.Empty(c[3].YellowZones);
        Assert.Equal(1.5, c[2].T, 3);
    }

    [Fact]
    public void Reports_the_sessions_assists_and_rules()
    {
        var state = new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System);
        Assert.Null(state.Field().Settings);

        state.Ingest(PacketCodec.Encode(new SessionPacket
        {
            Header = Header(PacketId.Session), TrackLength = 5000, TractionControlAssist = 1, AntiLockBrakesAssist = 1,
            GearboxAssist = 1, DynamicRacingLine = 1, AiDifficulty = 95, NumSafetyCarPeriods = 2,
        }));

        var settings = state.Field().Settings!;
        Assert.Equal((1, 1, 1, 1, 95, 2), (settings.TractionControlAssist, settings.AbsAssist, settings.GearboxAssist,
            settings.DynamicRacingLine, settings.AiDifficulty, settings.SafetyCarPeriods));
    }

    [Fact]
    public void Has_no_classification_before_the_session_ends() =>
        Assert.Empty(new TelemetryAggregator(TelemetrySource.Udp, TimeProvider.System).Classification());
}
