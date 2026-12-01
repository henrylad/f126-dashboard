using PitWall.Telemetry;
using PitWall.Telemetry.Packets;

namespace PitWall.Core.Live;

/// <summary>A part of a car got more damaged (or a fault appeared or cleared).</summary>
/// <param name="T">Session time, s.</param>
/// <param name="Part">E.g. "front left wing", "floor", "tyre FL", "ers fault".</param>
/// <param name="From">Damage before, % (faults: 0 or 100).</param>
public sealed record DamageEvent(double T, int CarIdx, CarPlace? Place, string Part, int From, int To);

/// <summary>
/// Every car's damage over the session, from the damage packet. Damage builds up in
/// small steps as well as in hits, so a part is logged once it has changed by
/// <see cref="Step"/> points since it was last logged: one hit is one entry, slow
/// wear a few. Faults are logged whenever they change. Tyre wear is in the laps.
/// </summary>
public sealed class DamageLog
{
    public const int Step = 2;
    public const int MaxEvents = 20_000;

    // Per wheel, RL, RR, FL, FR; spelled out so a damage packet builds no strings.
    private static readonly string[] TyreParts = ["tyre RL", "tyre RR", "tyre FL", "tyre FR"];
    private static readonly string[] BrakeParts = ["brake RL", "brake RR", "brake FL", "brake FR"];

    private readonly List<DamageEvent> _events = [];
    /// <summary>The last logged value per car and part.</summary>
    private readonly Dictionary<(int Car, string Part), int> _logged = [];

    public IReadOnlyList<DamageEvent> Events => _events;

    public void Clear()
    {
        _events.Clear();
        _logged.Clear();
    }

    public void Add(double sessionTime, in CarDamagePacket packet, Func<int, CarPlace?> placeOf)
    {
        for (var i = 0; i < PacketFormat.MaxCars; i++)
        {
            ref readonly var d = ref packet.Cars[i];
            void Part(string part, int value, int step = Step)
            {
                var key = (i, part);
                // The first packet only sets the baseline: a car may start the session damaged.
                if (!_logged.TryGetValue(key, out var last)) { _logged[key] = value; return; }
                if (Math.Abs(value - last) < step || _events.Count >= MaxEvents) return;
                _events.Add(new DamageEvent(sessionTime, i, placeOf(i), part, last, value));
                _logged[key] = value;
            }
            Part("front left wing", d.FrontLeftWingDamage);
            Part("front right wing", d.FrontRightWingDamage);
            Part("rear wing", d.RearWingDamage);
            Part("floor", d.FloorDamage);
            Part("diffuser", d.DiffuserDamage);
            Part("sidepod", d.SidepodDamage);
            Part("gearbox", d.GearBoxDamage);
            Part("engine", d.EngineDamage);
            for (var w = 0; w < 4; w++) Part(TyreParts[w], d.TyresDamage[w]);
            for (var w = 0; w < 4; w++) Part(BrakeParts[w], d.BrakesDamage[w]);
            Part("drs fault", d.DrsFault ? 100 : 0, 1);
            Part("ers fault", d.ErsFault ? 100 : 0, 1);
            Part("engine blown", d.EngineBlown ? 100 : 0, 1);
            Part("engine seized", d.EngineSeized ? 100 : 0, 1);
        }
    }
}
