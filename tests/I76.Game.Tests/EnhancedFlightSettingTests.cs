using I76.Game.Shell;
using Xunit;

namespace I76.Game.Tests;

/// <summary>Play Options' Phantom Controls and its rows (docs/pilot-flight.md): Standard by default, assists on, an older file's Enhanced Flight kept.</summary>
public class EnhancedFlightSettingTests
{
    [Fact]
    public void ANewPlayerHasItOffWithTheAssistsOn()
    {
        var s = new ShellSettings();
        Assert.False(s.EnhancedFlight);
        Assert.False(s.FlightInvert);
        Assert.True(s.FlightAssists);
    }

    [Theory]
    [InlineData(13, true, true, false, false, false, true)]    // from before the keys: the defaults, whatever is there
    [InlineData(14, null, null, null, false, false, true)]     // keys missing: the defaults
    [InlineData(14, true, true, false, true, true, false)]
    [InlineData(15, false, false, true, false, false, true)]
    public void AFileKeepsItsChoice(int version, bool? on, bool? invert, bool? assists, bool wantOn, bool wantInvert, bool wantAssists) =>
        Assert.Equal((wantOn, wantInvert, wantAssists), ShellSettings.FlightFrom(version, on, invert, assists));

    [Fact]
    public void SaveWritesTheVersionThatReadsItBack() => Assert.Equal((true, true, false), ShellSettings.FlightFrom(ShellSettings.Version, true, true, false));

    /// <summary>Play Options' Flight Model and the host's: Original by default and for a file without the keys; only New turns it on.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("new", true)]
    [InlineData("original", false)]
    [InlineData("Original ", false)]
    [InlineData("nonsense", false)]
    [InlineData(" New ", true)]
    public void TheFlightModelIsOriginalUnlessTheFileSaysNew(string? stored, bool want) => Assert.Equal(want, ShellSettings.FlightModelFrom(stored));

    [Fact]
    public void ANewPlayerAndANewHostFlyTheOriginalModel()
    {
        var s = new ShellSettings();
        Assert.False(s.FlightModel);
        Assert.False(s.HostFlightModel);
        Assert.False(new NetLaunch(4).FlightModel);
    }

    /// <summary>Everything new about the Phantom (cockpit, sound, no horn) follows the flight model; the other aircraft are never touched.</summary>
    [Fact]
    public void OnlyTheNewFlightModelChangesThePhantom()
    {
        var phantom = new I76.Sim.Vehicles.Vehicle { Heli = new I76.Sim.Vehicles.HeliState(), EngineNumber = 41, ObjectClass = 9 };
        var heli = new I76.Sim.Vehicles.Vehicle { Heli = new I76.Sim.Vehicles.HeliState(), EngineNumber = 20, ObjectClass = 9 };
        bool was = EnhancedFlightInput.FlightModel;
        try
        {
            EnhancedFlightInput.FlightModel = true;
            Assert.True(EnhancedFlightInput.NewPhantom(phantom));
            Assert.False(EnhancedFlightInput.NewPhantom(heli));
            EnhancedFlightInput.FlightModel = false;
            Assert.False(EnhancedFlightInput.NewPhantom(phantom));
        }
        finally { EnhancedFlightInput.FlightModel = was; }
    }

    [Fact]
    public void TheyArePlayOptionsRows()
    {
        Assert.Contains("Flight Model", PlayOptionsScreen.PortRows);
        Assert.Contains("Phantom Controls", PlayOptionsScreen.PortRows);
        Assert.Contains("Swap Flight Sticks", PlayOptionsScreen.PortRows);
        Assert.Contains("Flight Invert Pitch", PlayOptionsScreen.PortRows);
        Assert.Contains("Flight Assists", PlayOptionsScreen.PortRows);
        // the old on/off row is gone: one row names the three
        Assert.DoesNotContain("Enhanced Flight", PlayOptionsScreen.PortRows);
        // together, Phantom Controls first, as the list shows them
        int at = System.Array.IndexOf(PlayOptionsScreen.PortRows, PlayOptionsScreen.PhantomControlsRow);
        Assert.Equal([PlayOptionsScreen.FlightSwapRow, PlayOptionsScreen.FlightInvertRow, PlayOptionsScreen.FlightAssistsRow], PlayOptionsScreen.PortRows[(at + 1)..(at + 4)]);
    }

    /// <summary>
    /// Phantom Controls (Standard / Enhanced / Dual Stick): a new player's is Standard; [port] flight_controls names it; a file without
    /// it (an older one) takes it from Enhanced Flight's on/off.
    /// </summary>
    [Theory]
    [InlineData(null, false, I76.Formats.Input.PhantomControls.Standard)]
    [InlineData(null, true, I76.Formats.Input.PhantomControls.Enhanced)]
    [InlineData("standard", true, I76.Formats.Input.PhantomControls.Standard)]
    [InlineData("enhanced", false, I76.Formats.Input.PhantomControls.Enhanced)]
    [InlineData("dualstick", false, I76.Formats.Input.PhantomControls.DualStick)]
    [InlineData("junk", true, I76.Formats.Input.PhantomControls.Enhanced)]
    public void PhantomControlsComeFromTheirKeyOrTheOldOnOff(string? stored, bool legacyOn, I76.Formats.Input.PhantomControls want) =>
        Assert.Equal(want, ShellSettings.ControlsFrom(stored, legacyOn));

    [Fact]
    public void ANewPlayerHasStandardControlsAndTheSticksUnswapped()
    {
        var s = new ShellSettings();
        Assert.Equal(I76.Formats.Input.PhantomControls.Standard, s.FlightControls);
        Assert.False(s.FlightSwapSticks);
        s.FlightControls = I76.Formats.Input.PhantomControls.DualStick;
        Assert.True(s.EnhancedFlight);   // what older builds read as on
    }
}
