using PitWall.Server.Export;

namespace PitWall.Server.Tests;

/// <summary>The same cases as frontend/src/lib/driverLabels.test.ts: both sides must label laps alike.</summary>
public class DriverLabelsTests
{
    private static DriverLabels Of(params string[] names) =>
        new(names.Select((n, i) => (i, n)).ToDictionary(p => p.i, p => p.n), playerIdx: 0);

    [Fact]
    public void Labels_other_drivers_laps_by_their_code_and_yours_by_lap_alone()
    {
        var d = Of("VERSTAPPEN", "ALONSO", "NORRIS");

        Assert.Equal("L7", d.LapLabel(0, 7));
        Assert.Equal("ALO L5", d.LapLabel(1, 5));
        Assert.Equal("NOR L12", d.LapLabel(2, 12));
        Assert.Equal("ALONSO", d.NameOf(1));
    }

    [Fact]
    public void Uses_the_full_name_where_codes_clash()
    {
        // Without names from the game every car is "Car n", and every code is "CAR".
        var d = Of("VERSTAPPEN", "Car 2", "Car 3", "HAMILTON", "HAMANN");

        Assert.Equal("Car 2 L27", d.LapLabel(1, 27));
        Assert.Equal("Car 3 L27", d.LapLabel(2, 27));
        Assert.Equal("HAMILTON L4", d.LapLabel(3, 4));
        Assert.Equal("HAMANN L4", d.LapLabel(4, 4));
    }

    [Fact]
    public void Adds_the_car_number_where_names_clash()
    {
        var d = Of("Player", "Player", "Player", "NORRIS");

        Assert.Equal("Player #2 L3", d.LapLabel(1, 3));
        Assert.Equal("Player #3 L3", d.LapLabel(2, 3));
        Assert.Equal("NOR L3", d.LapLabel(3, 3));
    }

    [Fact]
    public void Cars_known_by_no_name_still_get_labels_of_their_own()
    {
        var d = new DriverLabels(new Dictionary<int, string> { [0] = "VERSTAPPEN", [3] = "NORRIS" }, 0, cars: [5, 7, 3]);

        Assert.Equal(("Car 6 L6", "Car 8 L6", "NOR L6"), (d.LapLabel(5, 6), d.LapLabel(7, 6), d.LapLabel(3, 6)));
        Assert.Equal("Car 6", d.NameOf(5));
    }

    [Fact]
    public void Codes_match_the_dashboards()
    {
        Assert.Equal("PÉR", DriverLabels.Code("Pérez"));
        Assert.Equal("ODO", DriverLabels.Code("O'Donnell"));
        Assert.Equal("SSAN", DriverLabels.Code("ßanne"));
        Assert.Equal("", DriverLabels.Code("42"));
        Assert.Equal("Car 9", new DriverLabels(new Dictionary<int, string>(), 0).NameOf(8));
    }

    private static PitWall.Core.Laps.Lap Lap(int id, int number) => new()
    {
        Id = id, CarIdx = 0, Number = number, Kind = PitWall.Core.Laps.LapKind.Timed, TimeMs = 90_000,
        Sectors = [null, null, null], Samples = [], Minis = [], Stats = new PitWall.Core.Laps.LapStats(),
    };

    [Fact]
    public void Your_laps_with_a_repeated_number_get_a_letter()
    {
        // Qualifying: the game kept lap 2 through the garage, twice.
        var labels = DriverLabels.YourLapLabels([Lap(1, 1), Lap(2, 2), Lap(3, 2), Lap(4, 2), Lap(5, 3)]);

        Assert.Equal(["L1", "L2", "L2b", "L2c", "L3"], labels.OrderBy(l => l.Key).Select(l => l.Value));
    }
}
