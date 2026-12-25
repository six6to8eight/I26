using System.Numerics;
using I76.Formats.Vfs;
using I76.Sim.Math;
using I76.Sim.Session;
using I76.Sim.Trip;
using I76.Sim.Vehicles;
using I76.Sim.Weapons;
using Xunit;

namespace I76.Sim.Tests;

/// <summary>
/// The Phantom at its top speed never flies into its own 7.62s (150 m/s, none of the shooter's speed added): straight,
/// turning hard, weaving, climbing, diving and random stick at every tick rate. At the old 150 m/s top speed the same
/// patterns took thousands of hits, the first ones from 134 m/s down.
/// </summary>
public class PhantomOwnRoundsTests
{
    private static string? NitroDir =>
        Environment.GetEnvironmentVariable("I76_NITRO_INSTALL") is { Length: > 0 } d && Directory.Exists(d) ? d : null;

    private sealed class Flat : I76.Sim.Terrain.IGround
    {
        public (float Height, Vector3 Normal) Query(double x, double y, double z) => (0, Vector3.UnitY);
        public int SurfaceId(double x, double z) => 0;
        public I76.Sim.Terrain.Surface Surface(int id) => new(2f, 0.03f, 0, 0, 0);
    }

    private sealed class Sink : IDamageSink { public void Apply(object victim, DamagePacket p, Vector3 hitLocal) { } }

    [Fact]
    public void AtTopSpeedThePhantomNeverMeetsItsOwnMachineGunRounds()
    {
        if (NitroDir is not { } dir) return;
        var vfs = new AssetVfs(new GameInstall(dir));
        var db = PartsDatabase.Build(vfs);
        var car = TripCar.FromVcf(vfs.Read("vuphant1.vcf"), n => VehicleFactory.EngineCompId(vfs, n));
        var model = new ChassisModel(car, db, vfs, nitro: true, hidden: true);
        foreach (var mt in model.Mounts().Where(x => x.Type == 7 && !ChassisRules.TurretMount(model.Inv.Slots[x.Slot])))
            model.Fit(mt.Slot, db.ByStem("gmheavy.gdf")!);
        const string name = "zphantom762.vcf";
        AssetVfs.Addon[name] = model.VariantFile();
        // controls by 20 Hz frame number: (steer, climb)
        var patterns = new List<Func<int, (float, sbyte)>>
        {
            _ => (0, 0), _ => (-1, 0), _ => (0, 1), _ => (-1, 1),
            f => (0, (sbyte)(f < 100 ? 1 : -1)),
            f => (f < 240 ? 0 : (f / 10) % 2 == 0 ? 1 : -1, (sbyte)(f < 240 ? 1 : -1)),
        };
        foreach (var sw in new[] { 5, 10, 20, 40 }) patterns.Add(f => ((f / sw) % 2 == 0 ? 1 : -1, 0));
        var rng = new Random(5);
        for (int k = 0; k < 20; k++)
        {
            var seq = Enumerable.Range(0, 30).Select(_ => ((float)(rng.Next(3) - 1), (sbyte)(rng.Next(3) - 1))).ToArray();
            int seg = 2 + rng.Next(20);
            patterns.Add(f => seq[(f / seg) % seq.Length]);
        }
        try
        {
            foreach (var rate in SimRate.Offered)
            {
                float dt = rate.TickSeconds;
                int shots = 0, hits = 0;
                foreach (var ctl in patterns)
                {
                    var world = new SimWorld(new Flat(), new I76.Sim.Rng.CrtRand(1));
                    var me = VehicleFactory.Create(vfs, name);
                    me.Heli ??= new HeliState();
                    me.Pos = new Double3(0, 40, 0);
                    me.Flags = VehicleFlags.EngineOn;
                    me.Heli.Height = 40;
                    me.Heli.Air = PilotFlight.PlaneMaxSpeed;
                    me.Vel = new Vector3(0, 0, PilotFlight.PlaneMaxSpeed);
                    world.Vehicles.Add(me); world.Player = me;
                    var c = new Combat(world, _ => null) { Damage = new Sink() };
                    var a = me.Armory!;
                    var keys = new bool[5];
                    for (int i = 0; i < a.Weapons.Count && i < 5; i++) keys[i] = a.Weapons[i].Def.Class == 2;
                    for (int t = 0; t < (int)(24f / dt); t++)
                    {
                        var (steer, lift) = ctl((int)(t * dt * 20.08f));
                        me.Steer = steer; me.Heli.Lift = lift; me.Throttle = 0;   // no throttle: the commanded airspeed stays at the top
                        HeliStep.Frame(me, world.Ground, rate.FrameDelta(t), true, null, pilot: true);
                        a.PlayerTriggers(false, keys);
                        c.Frame(dt);
                        shots += c.Events.OfType<ShotFired>().Count(e => e.Shooter == me);
                        hits += c.Events.OfType<Impact>().Count(i => i.Victim == me);
                        c.Events.Clear();
                    }
                }
                Assert.True(shots > 10000, $"{shots} shots at {rate.Label} Hz");
                Assert.True(hits == 0, $"{hits} of its own rounds hit the Phantom at {rate.Label} Hz");
            }
        }
        finally { AssetVfs.Addon.TryRemove(name, out _); }
    }
}
