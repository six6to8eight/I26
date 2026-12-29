using I76.Net;
using I76.Server;
using I76.Sim.Session;
using I76.Sim.Vehicles;
using Xunit;

namespace I76.Net.Tests;

/// <summary>What a network melee lets a player do: the ignition key, the hidden helicopters, the driver's handguns.</summary>
public class GameplayTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static void Send(MeleeHost host, Seat seat, uint t, CarInput i)
    {
        seat.Inputs.Add(new InputMessage(t, [i]));
        host.Step();
        host.TakeEvents();
    }

    /// <summary>The ignition key (S) stops a running engine at once and cranks it again, as offline.</summary>
    [Fact]
    public void TheIgnitionKeyStopsAndStartsTheEngine()
    {
        if (HostTests.InstallDir is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = "m01", Seed = 7 });
        var seat = host.Join("a", "vppirna1.vcf", 0);
        var car = seat.Player.Car;
        uint t = 1;
        for (; t <= 10; t++) Send(host, seat, t, default);
        Assert.NotEqual(0, (int)(car.Flags & VehicleFlags.EngineOn));
        Send(host, seat, t++, new CarInput { Commands = CarCommands.StartEngine });
        for (int k = 0; k < 5; k++) Send(host, seat, t++, default);
        Assert.Equal(0, (int)(car.Flags & VehicleFlags.EngineOn));
        Send(host, seat, t++, new CarInput { Commands = CarCommands.StartEngine });
        for (int k = 0; k < 200; k++) Send(host, seat, t++, default);
        Assert.NotEqual(0, (int)(car.Flags & VehicleFlags.EngineOn));
    }

    /// <summary>
    /// The host's ignition lock (#108): the key never switches a running engine off in that game, the melee's rules carry the lock,
    /// and an engine that is off (switched off before the lock, here) still cranks.
    /// </summary>
    [Fact]
    public void TheIgnitionLockRefusesTheEngineOff()
    {
        if (HostTests.InstallDir is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = "m01", Seed = 7, IgnitionStaysOn = true });
        Assert.True(host.Session.Melee!.Rules.IgnitionStaysOn);
        Assert.True(host.Session.IgnitionStaysOn);
        Assert.True(host.Info().IgnitionStaysOn);
        // a host migration's successor reads the options from the savestate's extras (JSON): the lock goes across
        var json = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<ServerOptions>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(host.Options with { Install = "" }, json), json)!.IgnitionStaysOn);
        // a co-op host's session has it too (no melee rules there)
        Assert.True(new MeleeHost(new ServerOptions { Install = install, Arena = "t01", Coop = "t01", MaxPlayers = 2, IgnitionStaysOn = true }).Session.IgnitionStaysOn);
        var seat = host.Join("a", "vppirna1.vcf", 0);
        var car = seat.Player.Car;
        uint t = 1;
        for (; t <= 10; t++) Send(host, seat, t, default);
        Assert.NotEqual(0, (int)(car.Flags & VehicleFlags.EngineOn));
        for (int k = 0; k < 3; k++)
        {
            Send(host, seat, t++, new CarInput { Commands = CarCommands.StartEngine });
            for (int j = 0; j < 5; j++) Send(host, seat, t++, default);
            Assert.NotEqual(0, (int)(car.Flags & VehicleFlags.EngineOn));
        }
        // an engine that is off still starts with the lock on
        car.Flags &= ~VehicleFlags.EngineOn;
        Send(host, seat, t++, new CarInput { Commands = CarCommands.StartEngine });
        for (int k = 0; k < 200; k++) Send(host, seat, t++, default);
        Assert.NotEqual(0, (int)(car.Flags & VehicleFlags.EngineOn));
    }

    /// <summary>The session's own flag (a co-op host's, a client mirror's from its accept) does the same without a melee's rules.</summary>
    [Fact]
    public void TheSessionsIgnitionFlagRefusesTheEngineOff()
    {
        if (HostTests.InstallDir is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = "m01", Seed = 7 });
        Assert.False(host.Session.IgnitionStaysOn);
        host.Session.IgnitionStaysOn = true;
        var seat = host.Join("a", "vppirna1.vcf", 0);
        var car = seat.Player.Car;
        uint t = 1;
        for (; t <= 10; t++) Send(host, seat, t, default);
        Send(host, seat, t++, new CarInput { Commands = CarCommands.StartEngine });
        for (int k = 0; k < 5; k++) Send(host, seat, t++, default);
        Assert.NotEqual(0, (int)(car.Flags & VehicleFlags.EngineOn));
        host.Session.IgnitionStaysOn = false;
        Send(host, seat, t++, new CarInput { Commands = CarCommands.StartEngine });
        for (int k = 0; k < 5; k++) Send(host, seat, t++, default);
        Assert.Equal(0, (int)(car.Flags & VehicleFlags.EngineOn));
    }

    /// <summary>
    /// The horn key sets the vehicle's horn flag while it is held (network games only), and the other players' snapshots carry it:
    /// that is what makes a remote car honk. It clears on release and when the car is dead.
    /// </summary>
    [Fact]
    public void TheHornKeySetsTheHonkBitTheSnapshotsCarry()
    {
        if (HostTests.InstallDir is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = "m01", Seed = 7 });
        var seat = host.Join("a", "vppirna1.vcf", 0);
        var car = seat.Player.Car;
        uint t = 1;
        for (; t <= 5; t++) Send(host, seat, t, default);
        Assert.Equal(0, (int)(car.Flags & VehicleFlags.Honking));
        Send(host, seat, t++, new CarInput { Buttons = CarButtons.Horn });
        Assert.NotEqual(0, (int)(car.Flags & VehicleFlags.Honking));
        Assert.NotEqual(0, (int)(CarState.Capture(car).Flags & VehicleFlags.Honking));
        Send(host, seat, t++, default);
        Assert.Equal(0, (int)(car.Flags & VehicleFlags.Honking));
        Assert.Equal(0x200000, (int)VehicleFlags.Honking);
    }

    /// <summary>radar_range_reset (unbound by default) puts the radar back on its long range; the wire carries it.</summary>
    [Fact]
    public void RadarRangeResetPutsTheRadarBackOnItsLongRange()
    {
        if (HostTests.InstallDir is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = "m01", Seed = 7 });
        var seat = host.Join("a", "vppirna1.vcf", 0);
        var car = seat.Player.Car;
        var combat = host.Session.Combat!;
        uint t = 1;
        for (; t <= 5; t++) Send(host, seat, t, default);
        Send(host, seat, t++, new CarInput { Commands = CarCommands.RadarRange });
        Assert.Equal(0, combat.RadarRange[car]);
        Send(host, seat, t++, new CarInput { Commands = CarCommands.RadarRangeReset });
        Assert.Equal(1, combat.RadarRange[car]);
        Assert.True((InputQueue.Commands & CarCommands.RadarRangeReset) != 0);
    }

    /// <summary>The own car's prediction stops and starts its engine with the key, at once, and hands the views its engine events.</summary>
    [Fact]
    public void ThePredictionStopsTheEngineAtOnceAndTellsTheViews()
    {
        if (HostTests.InstallDir is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = "m01", Seed = 7 });
        var seat = host.Join("a", "vppirna1.vcf", 0);
        var mirror = new ClientWorld(HostTests.Mirror("m01"), host.AcceptFor(seat));
        var client = new MeleeClient();
        var predictor = new OwnCarPredictor(mirror, client);
        uint t = 1;
        void Go(CarInput i)
        {
            seat.Inputs.Add(new InputMessage(t, [i]));
            host.Step();
            host.TakeEvents();
            predictor.Step(t, i);
            client.Inject(PredictionTests.Through(host, seat));
            predictor.Reconcile();
            t++;
        }
        for (int k = 0; k < 10; k++) Go(default);
        var events = mirror.Setup.Damage!.Events;
        events.Clear();
        Go(new CarInput { Commands = CarCommands.StartEngine });
        Assert.Contains(events, e => e is I76.Sim.Damage.EngineStopped);
        Assert.Equal(0, (int)(mirror.Own!.Vehicle.Flags & VehicleFlags.EngineOn));
        Assert.Equal(0, (int)(seat.Player.Car.Flags & VehicleFlags.EngineOn));
        events.Clear();
        Go(new CarInput { Commands = CarCommands.StartEngine });
        Assert.Contains(events, e => e is I76.Sim.Damage.IgnitionStarted);
        for (int k = 0; k < 200; k++) Go(default);
        Assert.NotEqual(0, (int)(mirror.Own.Vehicle.Flags & VehicleFlags.EngineOn));
        Assert.Equal(seat.Player.Car.Flags, mirror.Own.Vehicle.Flags);
    }

    /// <summary>
    /// The prediction of a helicopter: its flight state (the eased controls, the height it holds) rides in the own
    /// motion, so the client's car is the server's at every acked tick, with the snapshots 6 ticks late.
    /// </summary>
    [Fact]
    public void AHelicoptersPredictionIsTheServers()
    {
        if (HostTests.InstallDir is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = "m01", Seed = 7, AllowHidden = true });
        var seat = host.Join("a", "vuchuey1.vcf", 0);
        var mirror = new ClientWorld(HostTests.Mirror("m01"), host.AcceptFor(seat));
        var client = new MeleeClient();
        var predictor = new OwnCarPredictor(mirror, client);
        var late = new Queue<Snapshot>();
        for (uint t = 1; t <= 400; t++)
        {
            var input = new CarInput { Buttons = (t % 160 < 100 ? CarButtons.ThrottleUp : CarButtons.ThrottleDown) | (t % 70 < 25 ? CarButtons.SteerLeft : t % 70 < 40 ? CarButtons.SteerRight : 0) };
            seat.Inputs.Add(new InputMessage(t, [input]));
            host.Step();
            host.TakeEvents();
            predictor.Step(t, input);
            late.Enqueue(PredictionTests.Through(host, seat));
            while (late.Count > 6) { client.Inject(late.Dequeue()); predictor.Reconcile(); }
        }
        var real = seat.Player.Car;
        output.WriteLine($"{predictor.Compared} compared, {predictor.Inexact} not exact, max {predictor.MaxError:0.000} m; speed {real.Speed:0.0}, flags {real.Flags}");
        Assert.True(predictor.Compared > 380);
        Assert.Equal(0, predictor.Inexact);
        Assert.True((real.Flags & VehicleFlags.Dead) == 0 && real.Speed > 3);
    }

    /// <summary>
    /// The new flight model online (docs/pilot-flight.md "Network games"): the Phantom, flown with the climb keys, Enhanced Flight's
    /// axes and mouse aim, and its e-brake maneuver, is the server's car at every acked tick with the snapshots 6 ticks late; the
    /// server flew the new model (the inputs reached it) and its join accept told the client so.
    /// </summary>
    [Fact]
    public void APhantomFliesTheHostsFlightModelOnline()
    {
        const string car = "vuphant1.vcf", arena = "N35.RAC";
        if (Nitro is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = arena, Seed = 7, AllowHidden = true, FlightModel = true });
        Assert.True(host.Setup.World.PilotFlight);
        var seat = host.Join("a", car, 0);
        var accept = host.AcceptFor(seat);
        Assert.True(accept.FlightModel);
        var mirror = new ClientWorld(NitroMirror(arena, install), accept);
        Assert.True(mirror.Session.World.PilotFlight);
        var client = new MeleeClient();
        var predictor = new OwnCarPredictor(mirror, client);
        var late = new Queue<Snapshot>();
        bool sawLift = false, sawFree = false;
        for (uint t = 1; t <= 600; t++)
        {
            // it spawns with its engine running: a straight take-off roll (a turn on the wheels at speed met the arena's scenery),
            // the climb keys and Enhanced Flight's axes and aim on the way, then steering and a maneuver
            var input = new CarInput { Buttons = CarButtons.ThrottleUp | (t > 420 && t % 90 < 30 ? CarButtons.SteerLeft : 0) | (t is > 10 and < 60 ? CarButtons.Climb : 0) | (t is > 500 and < 530 ? CarButtons.Descend : 0) };
            if (t is > 60 and < 400)
            {
                input.Buttons |= CarButtons.Flight | CarButtons.FlightAssist | (t > 300 ? CarButtons.FlightAim : 0);
                (input.Pitch, input.Roll) = ((short)(Math.Sin(t * 0.05) * 20000), (short)(Math.Cos(t * 0.03) * 15000));
                (input.AimYaw, input.AimPitch) = (CarInput.AimUnits(t * 0.01f), CarInput.AimUnits(0.1f));
            }
            if (t is 450 or 451 or 452) input.Buttons |= CarButtons.EBrake;
            seat.Inputs.Add(new InputMessage(t, [input]));
            host.Step();
            host.TakeEvents();
            var h = seat.Player.Car.Heli!;
            sawLift |= h.Lift != 0;
            sawFree |= h.Free != 0;
            predictor.Step(t, input);
            late.Enqueue(PredictionTests.Through(host, seat));
            while (late.Count > 6) { client.Inject(late.Dequeue()); predictor.Reconcile(); }
        }
        var real = seat.Player.Car;
        output.WriteLine($"{car}: {predictor.Compared} compared, {predictor.Inexact} not exact, max {predictor.MaxError:0.000} m; speed {real.Speed:0.0}, flags {real.Flags}");
        Assert.True(real.Heli!.HasYaw, "the server did not fly the new flight model");
        Assert.True(sawLift, "the climb keys did not reach the server");
        Assert.True(sawFree, "Enhanced Flight's input did not reach the server");
        Assert.True(predictor.Compared > 580);
        Assert.Equal(0, predictor.Inexact);
    }

    /// <summary>
    /// Dual Stick (docs/pilot-flight.md "Dual Stick") online: the four axes go out as the analog throttle and steer, the pitch
    /// and roll, with <see cref="CarButtons.FlightYaw"/>; the server's input check lets the bit through and flies it, and the client's
    /// prediction is the server's at every acked tick. The normal path in the air: the throttle set and let go, a yaw at that throttle,
    /// a bank let go, a pull through the banked turn with RT firing.
    /// </summary>
    [Fact]
    public void DualStickIsFlownPredictedAndFiresOnline()
    {
        if (Nitro is not { } install) return;
        const string arena = "N35.RAC";
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = arena, Seed = 7, AllowHidden = true, FlightModel = true });
        Assert.True(host.Setup.World.PilotFlight);
        var seat = host.Join("a", "vuphant1.vcf", 0);
        var jet = seat.Player.Car;
        jet.Armory = Gun();
        // in the air at 100 m/s, 300 m over the spawn, before the first tick (N35's ground from the spawn is no runway: the take-off
        // on the sticks is EnhancedFlightTests.DualStickTakesOffOnTheThrottleStickAndAPull, on flat ground)
        var p0 = jet.Pos.ToVector3();
        var f0 = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(jet.Rot.Forward.X, 0, jet.Rot.Forward.Z));
        jet.Pos = I76.Sim.Math.Double3.From(new System.Numerics.Vector3(p0.X, p0.Y + 300f, p0.Z));
        jet.Vel = f0 * 100f;
        jet.Rot = HeliStep.Basis(System.Numerics.Vector3.UnitY, f0);
        jet.Flags = (jet.Flags & ~HeliStep.Landed) | VehicleFlags.EngineOn;
        jet.Heli!.Air = 100f;
        var mirror = new ClientWorld(NitroMirror(arena, install), host.AcceptFor(seat));
        var client = new MeleeClient();
        var predictor = new OwnCarPredictor(mirror, client);
        var late = new Queue<Snapshot>();
        bool sawYawBit = false;
        uint airborneAt = 0;
        int shots = 0, shotsInTurn = 0;
        float airSet = 0, heldAir = 0;
        for (uint t = 1; t <= 1100; t++)
        {
            var h = jet.Heli!;
            uint a = airborneAt == 0 ? 0 : t - airborneAt;   // ticks since lift-off
            float thr = 0, yaw = 0, pitch = 0, roll = 0;
            bool fire = false;
            if (airborneAt == 0) { thr = 1; pitch = jet.Vel.Length() > 58 ? 0.7f : 0; }   // roll, then rotate
            else if (a < 60) pitch = 0.4f;                    // climb away
            else if (a < 80) thr = 1;                         // set the power...
            else if (a < 160) { }                             // ...and let go
            else if (a < 220) yaw = 1;                        // yaw right at that throttle
            else if (a < 225) roll = -1;                      // bank left ~45°...
            else if (a < 260) { }                             // ...let go: held
            else if (a < 320) { pitch = 1; fire = true; }     // pull through the banked turn, firing
            if (a == 80) airSet = h!.Air;
            if (a == 159) heldAir = h!.Air;
            // the wire's signs: steer and roll + left
            var input = new CarInput
            {
                Buttons = CarButtons.Analog | CarButtons.Flight | CarButtons.FlightYaw | CarButtons.FlightAssist | (fire ? CarButtons.Fire : 0),
                Throttle = (short)(thr * 32767), Steer = (short)(-yaw * 32767), Pitch = (short)(pitch * 32767), Roll = (short)(-roll * 32767),
            };
            seat.Inputs.Add(new InputMessage(t, [input]));
            host.Step();
            if (airborneAt == 0 && (jet.Flags & HeliStep.Landed) == 0 && jet.Vel.Length() > 50) airborneAt = t;
            int n = host.TakeEvents().OfType<ShotEvent>().Count();
            shots += n;
            if (a is >= 260 and < 320) shotsInTurn += n;
            sawYawBit |= (jet.Heli!.Free & PilotFlight.FreeYaw) != 0;
            predictor.Step(t, input);
            late.Enqueue(PredictionTests.Through(host, seat));
            while (late.Count > 6) { client.Inject(late.Dequeue()); predictor.Reconcile(); }
            if (airborneAt != 0 && a >= 330) break;
        }
        output.WriteLine($"airborne at tick {airborneAt}; {predictor.Compared} compared, {predictor.Inexact} not exact, max {predictor.MaxError:0.000} m; air set {airSet:0.0}, held {heldAir:0.0}; shots {shots}, in the turn {shotsInTurn}; flags {jet.Flags}");
        Assert.True(sawYawBit, "the server's input check took FlightYaw off");
        Assert.True(airborneAt > 0, "no take-off on the throttle stick and a pull");
        Assert.True((jet.Flags & VehicleFlags.Dead) == 0, "crashed");
        Assert.True(airSet > 0 && airSet == heldAir, $"the power set {airSet} did not hold ({heldAir}) with the stick centred");
        Assert.True(shotsInTurn > 0, "RT fired nothing through the banked pull");
        Assert.Equal(0, predictor.Inexact);
    }

    /// <summary>A light gun on a hardpoint, plenty of rounds: a stock Phantom is unarmed.</summary>
    private static I76.Sim.Weapons.Armory Gun()
    {
        var w = new I76.Sim.Weapons.Weapon
        {
            Def = I76.Sim.Weapons.Armory.HandgunDef(1) with { Ammo = 500 },
            Hardpoint = new I76.Formats.Bwd2.Hardpoint("hp", 0, 1, 1, new I76.Formats.Bwd2.Transform([1, 0, 0, 0, 1, 0, 0, 0, 1], [0, 0, 4])),
            Style = 1, MountKind = 1, BaseRot = I76.Sim.Math.Rows.Identity, Hp = 300, MaxHp = 300, Damage = 900, Ammo = 500,
        };
        var a = new I76.Sim.Weapons.Armory();
        a.Weapons.Add(w); a.LoadOrder.Add(w); a.Selected = 0;
        return a;
    }

    /// <summary>
    /// A network car has its driver's .45s (the arms its cockpit model has, as the game fits them offline), and they fire
    /// the original's way: only with the cockpit view and the arm raised to its window, the fire key then working that
    /// arm's gun and not the hardpoints.
    /// </summary>
    [Theory]
    [InlineData("vppirna1.vcf", true)]
    [InlineData("vppirna1.vcf", false)]
    public void ANetworkCarFiresItsDriversHandgun(string car, bool right)
    {
        if (HostTests.InstallDir is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = "m01", Seed = 7 });
        var seat = host.Join("a", car, 0);
        var v = seat.Player.Car;
        var guns = v.Armory!.Handguns;
        output.WriteLine($"{car}: right {guns[0] is not null}, left {guns[1] is not null}");
        Assert.True(guns[0] is not null || guns[1] is not null);
        int ch = right ? 0 : 1;
        if (guns[ch] is null) return;
        var arm = right ? CarButtons.RaiseRightArm : CarButtons.RaiseLeftArm;
        uint t = 1;
        int shots = 0;
        void Run(int n, CarButtons b)
        {
            for (int k = 0; k < n; k++, t++)
            {
                seat.Inputs.Add(new InputMessage(t, [new CarInput { Buttons = b }]));
                host.Step();
                shots += host.TakeEvents().OfType<ShotEvent>().Count(e => e.Weapon == RoundState.Handgun + ch);
            }
        }
        Run(20, CarButtons.Cockpit | CarButtons.Fire);        // arms down: the hardpoints answer, not the handgun
        Assert.Equal(0, shots);
        Run(40, CarButtons.Cockpit | CarButtons.Fire | arm);  // the arm up
        Assert.True(shots > 0, "no .45 shots");
        shots = 0;
        Run(40, CarButtons.Fire | arm);                       // not in the cockpit: the arms rest down
        Assert.Equal(0, shots);
    }

    private static I76.Sim.Missions.MissionSetup NitroMirror(string arena, string nitro)
    {
        var install = new I76.Formats.Vfs.GameInstall(nitro);
        var vfs = new I76.Formats.Vfs.AssetVfs(install);
        var asm = new I76.Formats.Assembly.ModelAssembler(vfs);
        var w = new I76.Formats.Assembly.MissionWorld(vfs, asm, install.FindMission(arena)!);
        return I76.Sim.Missions.MissionSetup.Build(vfs, w, asm, melee: [], meleeRules: new I76.Sim.Missions.MeleeRules { Network = true });
    }

    private static string? Nitro =>
        Environment.GetEnvironmentVariable("I76_NITRO_INSTALL") is { Length: > 0 } e && Directory.Exists(e) ? e : null;

    /// <summary>
    /// A hidden helicopter, the balloon, the UFO and the Phantom fly in a network melee: they take off, hold their height
    /// above the ground and move (before, they were stepped as cars and spun). With the host's Flight Model on Original every
    /// one flies the original's model; on New only the Phantom's changes (<see cref="APhantomFliesTheHostsFlightModelOnline"/>),
    /// so the others fly the same either way.
    /// </summary>
    [Theory]
    [InlineData("vuchuey1.vcf", false, false)]
    [InlineData("vugcobr1.vcf", false, false)]
    [InlineData("vubalon1.vcf", true, false)]
    [InlineData("vxufo1.vcf", true, false)]
    [InlineData("vuphant1.vcf", true, false)]
    [InlineData("vuchuey1.vcf", false, true)]
    [InlineData("vubalon1.vcf", true, true)]
    [InlineData("vxufo1.vcf", true, true)]
    public void AHiddenHelicopterFliesOnline(string car, bool nitro, bool flightModel)
    {
        if ((nitro ? Nitro : HostTests.InstallDir) is not { } install) return;
        var host = new MeleeHost(new ServerOptions { Install = install, Arena = nitro ? "N35.RAC" : "m01", Seed = 7, AllowHidden = true, FlightModel = flightModel });
        var seat = host.Join("a", car, 0);
        var v = seat.Player.Car;
        Assert.Equal(car, seat.Player.CarFile);
        Assert.True(v.IsHeli);
        uint t = 1;
        for (; t <= 200; t++) Send(host, seat, t, new CarInput { Buttons = CarButtons.ThrottleUp | (t > 100 ? CarButtons.SteerLeft : 0) });
        float over = (float)v.Pos.Y - host.Setup.World.Ground.Query((float)v.Pos.X, (float)v.Pos.Y, (float)v.Pos.Z).Height;
        output.WriteLine($"{car}: {over} m up, speed {v.Speed}, flags {v.Flags}");
        Assert.True((v.Flags & VehicleFlags.Dead) == 0);
        Assert.InRange(over, 5, 80);
        Assert.True(v.Speed > 3);
        Assert.False(v.Heli!.HasYaw);   // the new model's state never set
    }

    /// <summary>
    /// #97: a helicopter that takes off from a spawn point on a slope does not meet the ground: the flight model crashes it the
    /// moment the ground ahead is above it, and it began exactly on the ground.
    /// </summary>
    [Theory]
    [InlineData("vuchuey1.vcf", false, "m01")]
    [InlineData("vuchuey1.vcf", false, "m03")]
    [InlineData("vubalon1.vcf", true, "N35.RAC")]
    [InlineData("vxufo1.vcf", true, "N35.RAC")]
    public void AHelicopterTakesOffFromEverySpawnPointAlive(string car, bool nitro, string arena)
    {
        if ((nitro ? Nitro : HostTests.InstallDir) is not { } install) return;
        var dead = new List<string>();
        int tried = 0;
        for (int seed = 1; seed <= 24; seed++)
        {
            var host = new MeleeHost(new ServerOptions { Install = install, Arena = arena, Seed = seed, AllowHidden = true });
            var seat = host.Join("a", car, 0);
            var v = seat.Player.Car;
            tried++;
            for (uint t = 1; t <= 120; t++) Send(host, seat, t, new CarInput { Buttons = CarButtons.ThrottleUp });
            if ((v.Flags & VehicleFlags.Dead) != 0) dead.Add($"seed {seed} at {v.Pos.X:0},{v.Pos.Z:0}");
        }
        Assert.True(tried > 0);
        Assert.Empty(dead);
    }
}
