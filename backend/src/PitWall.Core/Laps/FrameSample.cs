namespace PitWall.Core.Laps;

/// <summary>One value per wheel.</summary>
public readonly record struct Wheel4(float RL, float RR, float FL, float FR)
{
    public static Wheel4 From(ReadOnlySpan<float> v) => new(v[0], v[1], v[2], v[3]);

    public static Wheel4 From(ReadOnlySpan<byte> v) => new(v[0], v[1], v[2], v[3]);

    public static Wheel4 From(ReadOnlySpan<ushort> v) => new(v[0], v[1], v[2], v[3]);

    public float Front => (FL + FR) / 2;
    public float Rear => (RL + RR) / 2;

    /// <summary>In the packets' order: RL, RR, FL, FR.</summary>
    public float this[int i] => i switch { 0 => RL, 1 => RR, 2 => FL, 3 => FR, _ => throw new ArgumentOutOfRangeException(nameof(i)) };
}

/// <summary>
/// Everything about the player's car in one game frame (up to 60 a second, as set in
/// the game's UDP rate). Kept unthinned for the player's laps and exported; the
/// dashboard itself uses the lighter <see cref="Sample"/> trace. Floats keep a lap
/// of 60 Hz frames near 1 MB.
/// </summary>
public readonly record struct FrameSample
{
    /// <summary>Session time, s.</summary>
    public float SessionTime { get; init; }
    /// <summary>Lap distance, m.</summary>
    public float D { get; init; }
    /// <summary>Lap time, ms.</summary>
    public float T { get; init; }
    public float Speed { get; init; }
    public float Throttle { get; init; }
    public float Brake { get; init; }
    public float Steer { get; init; }
    public byte Clutch { get; init; }
    public sbyte Gear { get; init; }
    public ushort Rpm { get; init; }
    public float GLat { get; init; }
    public float GLon { get; init; }
    public float GVert { get; init; }
    public float X { get; init; }
    public float Y { get; init; }
    public float Z { get; init; }

    // Traffic
    public byte Pos { get; init; }
    public int GapMs { get; init; }
    /// <summary>NaN when no car is ahead on track.</summary>
    public float AheadM { get; init; }

    // Energy
    /// <summary>ERS store, J.</summary>
    public float Ers { get; init; }
    public byte ErsMode { get; init; }
    /// <summary>Energy deployed and harvested (MGU-K + MGU-H) so far this lap, J, as the game counts it.</summary>
    public float DeployedLapJ { get; init; }
    public float HarvestedLapJ { get; init; }
    public float IceKw { get; init; }
    /// <summary>MGU-K power, kW; negative while harvesting.</summary>
    public float MgukKw { get; init; }
    /// <summary>
    /// 2026 overtake mode for this lap: the game's "overtake active" flag. It changes only
    /// at the detection point (earned there within 1 s of the car ahead, kept for the
    /// lap) and is always on in qualifying and practice.
    /// </summary>
    public bool Overtake { get; init; }
    /// <summary>The game's "overtake available" flag, sent next to <see cref="Overtake"/>.</summary>
    public bool OvertakeAvailable { get; init; }
    /// <summary>Active aero: 0 corner mode, 1 straight mode.</summary>
    public byte Aero { get; init; }

    // Settings you change while driving, and the flag you are shown
    /// <summary>Front brake bias, %.</summary>
    public byte BrakeBias { get; init; }
    /// <summary>0 lean, 1 standard, 2 rich, 3 max.</summary>
    public byte FuelMix { get; init; }
    /// <summary>0 off, 1 medium, 2 full.</summary>
    public byte TractionControl { get; init; }
    public bool Abs { get; init; }
    public bool PitLimiter { get; init; }
    /// <summary>-1 unknown, 0 none, 1 green, 2 blue, 3 yellow.</summary>
    public sbyte Flag { get; init; }

    // Per wheel
    /// <summary>Slip ratio, %; positive = wheelspin, negative = locking.</summary>
    public Wheel4 Slip { get; init; }
    /// <summary>Slip angle, degrees.</summary>
    public Wheel4 SlipAngle { get; init; }
    /// <summary>Tyre surface and carcass (inner) temperature, °C.</summary>
    public Wheel4 TyreSurface { get; init; }
    public Wheel4 TyreInner { get; init; }
    /// <summary>PSI.</summary>
    public Wheel4 TyrePressure { get; init; }
    /// <summary>°C.</summary>
    public Wheel4 BrakeTemp { get; init; }
    /// <summary>Suspension position as the game reports it (millimetres of travel).</summary>
    public Wheel4 Suspension { get; init; }
    /// <summary>Vertical load, N.</summary>
    public Wheel4 Load { get; init; }
    /// <summary>Surface under each wheel (0 tarmac, 1 rumble strip, 7 grass, ...).</summary>
    public Wheel4 Surface { get; init; }

    /// <summary>Front and rear plank height above the road, mm.</summary>
    public float RideFront { get; init; }
    public float RideRear { get; init; }

    // Car balance (extended motion, your car only)
    /// <summary>Wheel speed, km/h.</summary>
    public Wheel4 WheelSpeed { get; init; }
    /// <summary>Lateral and longitudinal tyre force, N.</summary>
    public Wheel4 LatForce { get; init; }
    public Wheel4 LongForce { get; init; }
    /// <summary>Camber, degrees.</summary>
    public Wheel4 Camber { get; init; }
    /// <summary>
    /// Angle between where the car points and where it travels, degrees (from its own
    /// velocity: sideways over forwards). Large in a slide.
    /// </summary>
    public float SideSlip { get; init; }
    /// <summary>How fast the car rotates about its vertical axis, degrees per second.</summary>
    public float YawRate { get; init; }
    /// <summary>Steered angle of the front wheels, degrees.</summary>
    public float WheelAngle { get; init; }
    /// <summary>Roll of the front and rear axle and the chassis pitch, degrees.</summary>
    public float RollFront { get; init; }
    public float RollRear { get; init; }
    public float Pitch { get; init; }

    /// <summary>
    /// Front minus rear slip angle (mean of each axle's absolute slip angle), degrees:
    /// above zero the front slides more (understeer), below zero the rear (oversteer).
    /// Only meaningful while cornering.
    /// </summary>
    public float Balance => (MathF.Abs(SlipAngle.FL) + MathF.Abs(SlipAngle.FR)) / 2 - (MathF.Abs(SlipAngle.RL) + MathF.Abs(SlipAngle.RR)) / 2;
}
