using PitWall.Telemetry;
using PitWall.Telemetry.Packets;

namespace PitWall.Core.Live;

/// <summary>One trip down the pit lane.</summary>
/// <param name="T">Session time the car entered the pit lane, s.</param>
/// <param name="Lap">The car's lap when it entered.</param>
/// <param name="LaneMs">Time from pit entry to pit exit.</param>
/// <param name="StationaryMs">Time stopped in the box; 0 for a drive-through.</param>
/// <param name="CompoundBefore">Visual compound before and after (16 soft, 17 medium, 18 hard, 7 inter, 8 wet).</param>
/// <param name="TyreAgeBefore">Laps on the old set when the car came in.</param>
/// <param name="ServedPenalty">The stop was used to serve a penalty.</param>
public sealed record PitStop(
    double T, int CarIdx, int Lap, int LaneMs, int StationaryMs,
    int CompoundBefore, int CompoundAfter, int TyreAgeBefore, bool ServedPenalty);

/// <summary>Every car's pit stops, from the pit-lane timers in the lap data.</summary>
public sealed class PitStopLog
{
    private sealed class Visit(double t, int lap, int compound, int tyreAge)
    {
        public readonly double T = t;
        public readonly int Lap = lap, Compound = compound, TyreAge = tyreAge;
        public int LaneMs, StationaryMs;
        public bool Penalty;
    }

    private readonly List<PitStop> _stops = [];
    private readonly Visit?[] _visits = new Visit?[PacketFormat.MaxCars];

    public IReadOnlyList<PitStop> Stops => _stops;

    public void Clear()
    {
        _stops.Clear();
        Array.Clear(_visits);
    }

    /// <param name="tyresOf">A car's current visual compound and tyre age.</param>
    public void Add(double sessionTime, in LapDataPacket packet, Func<int, (int Compound, int Age)> tyresOf)
    {
        for (var i = 0; i < PacketFormat.MaxCars; i++)
        {
            ref readonly var l = ref packet.Cars[i];
            var visit = _visits[i];
            if (l.PitLaneTimerActive)
            {
                if (visit is null)
                {
                    var (compound, age) = tyresOf(i);
                    _visits[i] = visit = new Visit(sessionTime, l.CurrentLapNum, compound, age);
                }
                visit.LaneMs = Math.Max(visit.LaneMs, l.PitLaneTimeInLaneInMs);
                visit.StationaryMs = Math.Max(visit.StationaryMs, l.PitStopTimerInMs);
                visit.Penalty |= l.PitStopShouldServePen;
            }
            else if (visit is not null)
            {
                _stops.Add(new PitStop(visit.T, i, visit.Lap, visit.LaneMs, visit.StationaryMs,
                    visit.Compound, tyresOf(i).Compound, visit.TyreAge, visit.Penalty));
                _visits[i] = null;
            }
        }
    }
}
