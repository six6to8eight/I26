# The new flight model

I26 change, not in the original. The original game flies every aircraft (object class 9: the helicopters, the
Phantom, the hot-air balloon and the UFO) with one helicopter model, `HeliStep.Fly`. The new flight model gives a
**human's** aircraft a model of its own. For now it covers the **Phantom** only; the helicopters, the UFO and the
balloon will get theirs later, each in its own way, and until then fly the original's model with the setting on or off.
The AI's aircraft, and any aircraft once it is shot down, fly the original's model unchanged. A network melee's bots are
players, so a bot's Phantom flies the new model too, flown by `BotPilot` ("Bots in the Phantom").

| | |
|---|---|
| Setting | Play Options' **Flight Model**: Original (the default) or New (shell.cfg `[port] flight_model = new \| original`), from the next mission start. A network game's is the host's: GAME OPTIONS' **NEW FLIGHT MODEL** (`host_flight_model`, off by default), i26-server's with `--new-flight-model`; the game's command line takes `--new-flight-model` / `--original-flight-model` for a single-player start and a listen host |
| Switch | `SessionOptions.PilotFlight` → `SimWorld.PilotFlight`; online `SessionOptions.Networked(JoinAccept.FlightModel)` on the server and every client |
| Code | `src/I76.Sim/Vehicles/PilotFlight.cs`, the whole model. The hooks: `HeliStep.Frame` (dispatch, `PilotFlight.Flies`), `HeliState` (state), `SimSession.PilotControls` (inputs), `Combat.IsLive`/`Hot` (radar), `SimDriver.PilotLift` (keys) |
| Tests | `tests/I76.Sim.Tests/PilotFlightTests.cs`, `EnhancedFlightTests.cs`; online `tests/I76.Net.Tests/GameplayTests.cs` |
| Craft | Picked by engsnd.dat row (`PilotFlight.KindOf`): 41 is the Phantom; every other class-9 body flies the original's model |

Everything new about the Phantom follows the setting (`EnhancedFlightInput.NewPhantom` in the game, `PilotFlight.Flown`
in the simulation): the flight model, Enhanced Flight, the F-4E cockpit and its sight and mirrors, the jet's sound, the
afterburner and countermeasure effects, the carpet bombing, and the horn. With Original nothing about the Phantom or any
other aircraft differs from the original game: every aircraft flies `HeliStep.Fly`, the Phantom has the original's
in-car view and rotor loop, and its horn sounds.

**The horn key.** With the new flight model a Phantom has no horn: the key never sounds (yours, another player's, the AI's
or a dead pilot's stuck horn), and in your own Phantom it does nothing: Phantom Controls change only in Play Options.

## Controls

| Input | Default key | Use |
|---|---|---|
| Throttle / brake | ↑ / ↓ | commanded airspeed; on the ground, roll and brake |
| Steer | ← / → | bank to turn; on the ground, the nosewheel |
| E-brake held | Space | the maneuvers (below); on the ground, the drag chute |
| Shift Up held | `.` | climb |
| Shift Down held | `,` | descend |
| Ignition | S | land and power down; on the ground, start or stop the engine |

Shift Up and Shift Down send a held state (`CarButtons.Climb` / `Descend`) only while the player's car is a Phantom on
the new flight model. A car's gear shifts are unchanged.

A Phantom parked on the ground with its engine off (`PilotFlight.Parked`) is **off the radar**, and turrets and seekers
ignore it, the same as a car with its engine off. Its engine loop stops through the existing engine-on flag.

## Phantom (fixed wing)

Its numbers follow a real F-4's handling, scaled for play: the top speed is far under the real one (its own rounds, below),
and the low end sits 15-25% under the real one's (stall ~150 mph, lift-off ~180 mph).

- **On the ground:** full throttle pushes 4 m/s² against rolling drag (0.3 m/s²) and aero drag (0.00014·v²); brake
  adds the wheel brakes (4 m/s²); the e-brake held streams the **drag chute** (0.0008·v², strong at speed, fading
  as it slows). It can roll only forward.
- **Steering on the wheels** (`PilotFlight.GroundTurnRate`, after T.O. 1F-4E-1): the steer sets the nosewheel (eased over
  about a third of a second, `HeliState.Side` on the wheels), and the heading turns only as the jet rolls: rate = ground
  speed / radius, so standing still it cannot turn. The radius is the larger of the nosewheel's geometry (6.6 m wheelbase /
  tan of its angle; its reach is 70° to 12 kt, as the F-4's nose gear steering, narrowing to 10° by 70 kt and 3° from
  rotate, where the manual has the rudder alone tracking the runway) and the side load the gear takes (speed² over 0.25 g to
  30 kt, 0.14 g at 70 kt, 0.07 g from rotate; the manual's taxi turn is 75 ft at 12–13 kt, ~0.18 g, and it warns against
  nose gear steering above taxi speed). The heading turns at most 15°/s. Measured at full steer: a crawl pivots about
  the inner main wheel (as the manual's locked brake), 12 kt turns ~25 m, 39 kt ~6°/s, 70 kt ~2.2°/s, rotate ~0.7°/s (the side-load limits above).
- **Engine off and start:** with the engine off it neither rolls nor turns. The key starts it, and the start takes 8 s
  (a real J79 takes ~30 s to idle): the engine-driven hydraulics come up first, so the nosewheel answers the steer after 3 s (the jet turning once it rolls);
  the thrust eases in over the last 2 s. The countdown rides in `HeliState.Thrust`, which the plane otherwise never uses.
- **Take-off:** from 60 m/s (134 mph) on, holding Climb pulls the nose up and it lifts off: about **525 m and 17 s** at
  full throttle with Climb held. Without the pull it keeps rolling, up to 75 m/s (the tyres' limit); pulled up slower,
  nothing happens. Only on flat ground: a normal within ~14° of vertical, and no more than 1.5 m of height change over
  10 m ahead and behind. On a slope it keeps rolling, held at the rotate speed, and cannot lift. It climbs to 30 m.
- **Bumps (I26):** the wheels keep a vertical speed, as a car's: a crest or a bump throws it up (at most 8 m/s) and it
  comes down under gravity, the struts giving back 35% of a landing's closing speed over 1.5 m/s. It steers only with
  the wheels down and cannot rotate in a hop. A gentle grade is followed without hopping. Coming down faster than
  9 m/s (a fall of about 4 m), or meeting a rise at more than 25 m/s, is a crash.
- **Knocks (I26):** on the wheels a contact closing slower than 5 m/s (about 11 mph) is lived through: it stops
  against it, is set 0.4 m back off it and loses up to 35% of its pool (scaled by the closing speed); at 0 HP it is
  shot down. Faster, or in the air, a contact is fatal as for every helicopter-class body (`PilotFlight.ContactKills`).
- **Ledges:** a drop of more than 4 m under the wheels (a cliff) takes it into the flight model with the speed it
  has; smaller drops are hops. Under the 52 m/s floor, or falling steeper than its 35° dive, it has no lift and falls,
  the throttle still adding speed; once it has the floor's airspeed at a flyable angle it flies again, held off the
  ground by the sink limit below. A slow roll off a cliff falls and dies; one at 40 m/s or so flies out of a high
  one; a 3 m ledge taken slowly lands on its wheels, a 6 m one noses in.
- **In the air:** throttle and brake slew the commanded airspeed (20 m/s per second) between the **floor, 52 m/s
  (116 mph)**, and the **top speed, 130 m/s (291 mph)**, both on the whole airspeed along the path, climb and dive
  included; the engine pulls toward it at 6 m/s² (5 m/s² back). The top speed keeps it from flying into its own
  machine-gun rounds (150 m/s, none of the shooter's speed added); at 150 it caught them once the 1 s shooter exclusion
  ran out. It can never hover or stall: the floor holds.
- **G:** the load it can pull is min(7.5 g, (airspeed / 47 m/s)²): about 1.2 g at the floor, 3.5 g at 90 m/s, 7.5 g
  near the top. The steer banks it to its share of the steepest bank that load allows (82° at 7.5 g) and it turns as
  a level turn at that load (g·tan(bank)/v): about 32°/s at the top, a few degrees a second at the floor. Hard turns
  bleed 0.5 m/s² per g over 1.
- **Pitch and height:** it holds a height above the ground ahead (3 s look-ahead). Climb and Descend move that height
  at 25 m/s, up to 600 m. The climb rate follows it within the G left after the turn's (at least 0.3 g, so a slow
  approach can still flare) and a 2 g push, at most a 30° climb and a 35° dive, eased toward the wanted climb (2/s) so
  the nose does not jump as a hard bank changes the G left to pull with; it never sinks faster than half its pull could
  round out above the ground. Climbing costs airspeed and diving
  gains it (g·sin of the path angle), within the floor and the top. Lowering the height all the way to 0 is the
  approach: the sink eases off with height, to a 1.5 m/s flare.
- **Landing roll:** from the 52 m/s touchdown with the throttle back, about **300 m** on the brakes, less with
  the chute as well; faster touchdowns need more.
- **Touchdown:** flat ground, sinking slower than 6 m/s on a path no steeper than about 8° and banked less than 20° lands it; anything else is a crash.
  Once it has stopped, the key switches the engine off (off the radar) and on again. The key does nothing in the air.

### Phantom maneuvers (the e-brake in the air)

The e-brake (Z) in the air starts a maneuver, picked by what is held with it; a 3 s cooldown follows each (1 s after the
speed brake). On the ground the e-brake is the drag chute.

| Held with Z | Maneuver | What it does |
|---|---|---|
| Climb | **Immelmann** | half a loop up, then a half roll upright: heading reversed, a few hundred metres higher |
| Descend | **Split-S** | a half roll inverted, then half a loop down at 9 g, throttled back (at most 115 m/s): heading reversed, about 350 m lower. Too low and it flies into the ground |
| Left / right | **Barrel roll** | a full roll that way in 1.6 s, jinking 30 m sideways and rising a little, heading kept |
| Throttle forward | **Loop** | a full loop of 300 m radius (about 9-10 g at the bottom), back where it began |
| Throttle back | **Speed brake** | held: slows 16 m/s² down to the 52 m/s floor, nose riding up; the guns stay free |
| Nothing | **Flares** | a burst of flares: for 2 s heat-seekers find it cold and radar missiles on it let go |

The aerobatics (roll, Immelmann, split-S, loop) light the afterburner: the airspeed builds at 12 m/s² toward **165 m/s
(369 mph)**, above the normal 130 m/s top. The guns are held through them and until the extra speed is shed (12 m/s²
afterwards), so it can never fly into its own rounds (`PilotFlight.HoldFire`, checked in `SimSession.Triggers`). Touching
the ground mid-maneuver is a crash. State: `HeliState.Move`, `MoveT`, `MovePitch`, `MoveRoll`, `MoveR`, `MoveDir`,
`MoveCool`, `FlareT` (snapshot version 30).

**The show** (`JetFx`, visual only). Its strength is the burner: full in the aerobatics, a dull core at cruise, out on
the speed brake. The flames come out of `vuphantm`'s two nozzle discs, which sit under the tail 3.8 m ahead of its tip.
The two looks differ:
- **Modern:** per nozzle, a white-blue core with shock diamonds inside a noisy orange plume, its length following the
  burner. The nozzle rims heat up and cool slowly, heat haze trails behind them, and an orange glow lights the tail.
  Wingtip vapour trails appear in the aerobatics, hard pulls and the speed brake: one unbroken ribbon per tip (`WingTrail`),
  a fine bright thread at the tip that widens, softens, tears up along the flow and fades over 1.6 s, tapering in and out
  with how hard the pull is. Past 130 m/s a vapour cone forms: one unbroken
  sheet streaked along the flow. It starts snug round the fuselage at the intakes, melts into the airframe where it
  meets it, flares over the wings and ends in a crisp edge at their trailing edge, its rim at the wingtips. The flares throw white-hot
  sparks and smoke trails.
- **1997:** simple shapes. A flat, opaque, six-sided flame per nozzle in three colour bands, its length stepped at
  15 Hz, the same cone as eight plain, evenly translucent white sides, and wingtip trails as flat, even-width
  translucent white bands that fade over 1 s (both looks' trails start at the model's wingtip vertices). No dithering, lights, particles or screen
  effects.

**The cockpit** (`PhantomCockpit`, game/Scripts/Sim). The install's detail-5 model for `vuphantm.vdf` holds only a
car's panel and gunsight marker quads (UP51RTC1, WEP3, ...), about 3.5 m behind the eye at VLOC 40 (0.01, 1.74, 6.01),
so the in-car view showed the bare world. When the player's Phantom has no interior part of more than four faces, Main
builds one in code about an eye of its own, game (0, 1.80, 5.50), under the exterior's front canopy (bow z 5.81, top y 2.12,
sills y 1.53–1.59). The jet's own body stays drawn in the in-car view (`CarNode.BodyInCockpit`), cut away within 1 m of
the eye (object.gdshaderinc `eye_hole`). The 1997 look draws it all in flat facets with the light baked in, the modern look lit.

The layout follows the F-4E front cockpit (T.O. 1F-4E-1's main panel diagram), in our own drawing:
- **The head:** the cars' straight-ahead pose looks 13° up, which in the jet showed little but the glareshield's top; the
  Phantom's looks 3° down (`Cockpit.JetAhead`; the centre mirror and the panel's top rows both in view), so the gunsight sits above the view's centre and the panel below it, and the
  down glance looks 24° down onto the lower panel and the knees (`JetDown`). The other glances are the cars'. The free
  look (mouse or look stick) reaches 88° up, over the head (the ground, flying inverted), and 45° down (`FreeLook.JetMaxUp`,
  `JetMaxDown`); looking back past 100° the head leans out and up toward that side (15 cm, 10 cm by 140°), so the wing
  shows over the sill (it lies 144–160° aft, 6–12° down).
- **Above the panel** (no glareshield, so the top gauges stay in view): the AN/ASG-26 optical sight unit with its combining glass on the line of sight; the angle-of-attack
  indexer to its left (green slow, amber on speed at 17.8–20.3 units, red fast; lit rolling on the wheels and in the air under
  80 m/s); the SHOOT lights on the left post's foot; the standby compass on the right.
- **The canopy frame:** slim flat channels lying on the glass, as the F-4's: the windscreen's aft arch (6.4 cm wide, a tall,
  round-shouldered bow 0.84 m across at the sills); the flat front panel's frame, one loop like an upside-down teardrop on the
  sloping windscreen (narrow at the bottom round the sight unit, the combining glass standing in it, its sides flaring out to
  their widest near the top, then rounding over into the arch), one member with the foot rail along the glareshield, which it
  turns into through a rounded corner (the F-4's windshield is one framed assembly: two acrylic side panels and a laminated glass
  centre panel); the sill rails and the rear bow; no joint
  blocks. The head sway (the original's, from the car's acceleration) is held as it is through a maneuver and the overspeed
  shed after one, so the look stays where it was. Decks run from the sills out to the
  fuselage's edge and behind the seat, where the jet's own body is not drawn round the eye. The nose stays out of sight from the seat, as in the real jet: its top is 16° (and more) below the eye
  ahead, under the windscreen's foot at 13°.
- **The canopy arch:** three rear-view mirrors (the manual: "three rear view mirrors installed on the front cockpit canopy
  arch"): broad convex mirrors with round ends lying flush along the arch's inside, close together in its upper half (the
  centre one at its top, one each side), each rolled along it and turned a little toward the eye. The arch stands 10 cm
  further forward and 2 cm lower than the exterior's bow (hidden round the eye in any case), so the rest view takes in all
  three over the panel. Each has its own camera at its glass, looking the way its convex glass shows (the sides back along
  the fuselage, ~18° out, the centre straight back), 40° across, with
  the glass's own up and right, so the world in a rolled mirror stays level as in a real one, only cropped askew; flipped; the
  jet's own body and paint show in them. Rear Mirror High draws them at 640 pixels across in either look (the 1997 look
  keeps hard texels), Low coarser. Graphic Detail's Rear Mirror off hides them; the 1997 look draws them small,
  every other frame.
- **The panel:** the radar scope at the top centre in a shallow frame, no sun hood (the dash's radar picture, a sweeping trace before its
  first sweep); the ADI under it (an ARU-11-style ball, grey sky over black earth, with a bank scale and the fixed aircraft) and
  the HSI under that (a compass card with N E S W); airspeed (knots, 0–400) left of the ADI with the angle-of-attack indicator
  (units, `PhantomGauges.Aoa`) and the accelerometer above it; the altimeter (world y in feet) right of the ADI with the
  vertical velocity indicator under it; the fuel quantity (cosmetic, 12 000 lb burnt by the rpm, never below 1 500) and the
  engine stack (two tachometers, exhaust gas temperatures and fuel flows, from the spool and the airspeed) at the right edge;
  right of the scope the MASTER CAUTION (flashing under 30% health or on PULL UP), the two FIRE lights (under 15%) and the
  caution lamps GUNS (`HoldFire`), FLARE (`Flaring`), A/B (an aerobatic maneuver or over 130 m/s) and ENG (engine off).
  Low left, where the F-4's missile and station panels sit, the cars' live weapons panel (zbk_); the specials (zbks_) at the
  top left; a ten-segment HULL bar (`HeliState.HealthPercent`) between them. Every dial is labelled.
- **The knees:** the landing gear handle low left (down on the wheels, up in flight), the drag chute's T-handle on the left
  console (no emergency brake handle low right: it hid the engine gauges); the throttles on the left console; the stick leans with steer and pitch.

**The sight** (`PhantomSight`, game/Scripts/Ui; presentation only). Play Options' **Phantom Sight** (shell.cfg [port]
`phantom_sight_modern`, Period by default):
- **Period:** the ASG-26 LCOSS's red reticle (after the F-4E manual and the Heatblur manual's pictures of it), drawn only on
  the combining glass, collimated (it stays on the world as the head moves) and soft, as projected light is (each stroke a
  faint halo, a softer body and a core): a 2-mil pipper in a 25-mil circle of four arcs, inside a 50-mil circle; fixed index
  tabs (squares at 3 and 9 o'clock, a small triangle at 12); the roll tabs turning round the circle with the bank (a triangle
  pointing in, and a square a quarter turn either side); range ticks at 1, 2, 4 and 5 o'clock. With a radar lock the range
  bar runs inside the circle from 6 o'clock up the right: with a gun or rocket 1 000 ft at 6 o'clock and 1 000 ft more an hour
  (6 667 ft at most), otherwise 3 000 ft an hour (20 000 ft), a tab at its end. The combining glass is the F-4's eight-sided
  pane (clipped corners, wider than tall), faintly tinted, in a slim rail on the sight unit. The reticle moves as the real
  sight's gyro lets it, eased over about a fifth of a second in the jet's own frame (the raw solution stepped each sim tick and
  shook with every bump). With a gun or rocket selected the pipper leads the target: the rounds fly at their own speed with their
  own drop and none of the jet's, as the sim flies them, and the pipper is set back against the target's motion over the time of
  flight, so a target on the pipper is a hit. With no target it shows where the rounds will be at 600 m. With a missile it is
  caged on the boresight. The SHOOT lights come on in range (85% of the reach for guns, 90% for missiles) with the target in the
  ring (guns) or within 12° (heat) or 20° (radar) of the nose.
- **Modern:** green over the whole view: the pipper on the gun line, a box on the radar target with its range in thousands
  of feet, a diamond where it will be when the rounds arrive (put the pipper on it), a horizon line, the airspeed, height,
  heading and G.
- **The missile tone** (`MissileTone`, made here): with a heat-seeker selected, a low hiss searching, a growl while the radar
  target is hot (engine on, no flares) within 20° of the nose and in reach, a steady high note within 4°.

## Enhanced flight (arcade)

Play Options' **Phantom Controls** row picks how a human flies the Phantom under the new flight model (shell.cfg `[port]
flight_controls`):

| Phantom Controls | `flight_controls` | Flight model | Input |
|---|---|---|---|
| **Standard** (default) | `standard` | the height hold (above) | throttle, steer, the climb keys; any device |
| **Enhanced** | `enhanced` | the free flight (this section) | mouse aim, the keys or the pad's left stick for pitch and roll |
| **Dual Stick** | `dualstick` | the free flight, with a rudder and the bank held | a standard game pad's triggers (throttle, brake) and two sticks (yaw and pitch, roll; "Dual Stick" below); controller only |

The row replaces Enhanced Flight's old on/off: a file without `flight_controls` takes Enhanced from `enhanced_flight = true`
(settings version 14), and `enhanced_flight` is still written (on for Enhanced and Dual Stick) for older builds. More rows go
with it: **Swap Flight Sticks** (`flight_swap_sticks`, off; Dual Stick only), **Flight Invert Pitch** (`flight_invert`, off) and
**Flight Assists** (`flight_assists`, on). The rows are in the front end's Play Options and in the mission menu's (and its
Flight Options), and they apply from the next tick. There is no in-flight switch: the horn key (a pad's L3 in the port's preset,
easily clicked by accident) does nothing in a pilot-flown Phantom, which has no horn.

**The model (in the air).** `PilotFlight.Free` keeps a full attitude: the nose and the roof (`HeliState.Nose`, `Roof`).
So the plane can roll all the way round, fly inverted and loop.
- The velocity follows the nose, with no sideslip and no rudder.
- The airspeed works as in the height hold: the throttle slews the commanded speed between 52 and 130 m/s, the engine pulls
  toward it, and climbs trade speed for height (g·sin(path)).
- Gravity bends the path down. The wing's own 1-g lift holds the path, so with nothing held it flies straight on. When banked
  it makes a level turn, up to about 70° of bank; when inverted it pushes.
- The pitch rate is G-limited: n·g / v, with n = min(7.5, (v/47)²) × 1.3. The push is 2.6 g. The roll rate is 180°/s.

**Steering.**
- **Direct pitch and roll** override everything else while held.
- **Mouse aim** (no direct input): the plane chases a world direction. Within 20° of it, the plane flies wings near level,
  banks into the side error and pitches straight at the aim. Further off, it rolls the lift toward the aim and pulls. While a
  direct input is held the aim follows the nose, so letting go flies on straight.

**Assists (on).**
- **Auto-level:** the wings roll back level when nothing is held and the plane is not pointing near straight up or down.
- **Ground pull-up:** the path is sampled every 0.25 s for 2.5 s ahead. If it comes within 6 m of the ground, the plane
  rolls wings level, pulls at full G with full power, and the HUD flashes **PULL UP** (`HeliState.PullUp`). It does not fire
  for a gentle, wings-level approach to flat ground slower than 90 m/s, so landings get through.
- **Stall protection:** close to the floor, the engine holds 6 m/s above it.

**Assists off.** No auto-level and no pull-up.

**The stall (either way).** From 1 m/s under the floor, nose-up commands are dropped, the lift fades and the nose falls,
until the speed is back. There is no spin.

**On the ground.** Take-off works as before, with the rotate taken from the pitch held up or the mouse aim above the horizon
as well as Shift Up. The touchdown rules are the height hold's: flat ground, sink under 6 m/s, a path under about 8°, wings
within 20° of level. Anything else crashes.

**Maneuvers.** The e-brake maneuvers work as before. A held pitch picks the Immelmann (pulled) or the split-S (pushed), as
Shift Up / Down do. The maneuvers fly from wings level (entering banked levels the wings at once), and when one ends the free
flight takes over from the attitude it ended in. The flares and the speed brake are unchanged.

Turning the option off in the air hands over to the height hold at the current heading and height.

### Enhanced flight controls (keyboard and mouse)

| Input | Key | Use |
|---|---|---|
| Throttle | W / S, ↑ / ↓ (the throttle keys) | commanded airspeed up / down (on the ground: roll and brake) |
| Roll | A / D, ← / → (the steer keys) | roll left / right at 180°/s (on the ground: the nosewheel) |
| Pitch | `.` / `,` (Shift Up / Down) | nose up / down (swapped with Flight Invert Pitch) |
| Mouse | move | the aim reticle (a world direction; the plane chases it) |
| Free look | hold C or the middle mouse button | the mouse turns the view; the aim waits; letting go snaps the view back |
| E-brake | Z | maneuvers and flares, as before (with the pitch held: Immelmann / split-S) |
| Fire | the fire binding (unchanged) | as before |

The horn key does nothing in the Phantom (it has no horn); Phantom Controls change only in Play Options.

C is the poetry key's: in enhanced flight it is the free look only. The car keys W/S/A/D (and the arrows) keep their
bindings, so nothing changes for cars.

### Enhanced flight controls (pad)

| Input | Use |
|---|---|
| Left stick | pitch and roll (stick up = nose down; Flight Invert Pitch: nose up) |
| Triggers | throttle (the throttle row, as before) |
| Right stick | the view (the camera rows, as before; Camera Return brings it back) |
| Left stick click | wings level now (the Phantom has no horn) |
| E-brake (LB in the port's preset) + stick | maneuvers and flares, as before |

The bumpers keep the preset's bindings (LB is the e-brake, RB fires), so there is no bumper quick-roll; full left stick is
already 180°/s. A generic stick (no standard layout) flies on its bound rows: its steer row rolls, and the climb keys pitch.

**HUD.** In the chase view and the cockpit, both looks: a circle where the mouse aim points (only while the mouse aims),
a small cross where the nose points, and the flashing PULL UP. The **control hint**: for 5 s after what flies
the Phantom changes (first flown this way after a spawn, a Play Options change, the stick swap, the pad plugged or pulled) the
mode and its layout show near the top, e.g. "DUAL STICK" over "RT: THROTTLE  LT: BRAKE  LEFT STICK: YAW / PITCH  RIGHT STICK: ROLL",
"DUAL STICK (SWAPPED)" with the sticks the other way, or "DUAL STICK NEEDS A CONTROLLER" over Enhanced's layout when no pad
flies it (`EnhancedFlightInput.HintLines`).

**How it reaches the sim.** `EnhancedFlightInput.Apply` (game) writes `CarButtons.Flight`, `FlightAssist`, `FlightLevel`,
`FlightAim` and Dual Stick's `FlightYaw`, and `CarInput.Pitch` / `Roll` / `AimYaw` / `AimPitch`, into the tick's input. `SimSession.PilotControls`
copies them into `HeliState.Free`, `PitchIn`, `RollIn`, `AimYaw` and `AimPitch` every tick, as it does `Lift`. The aim goes
as a world heading and pitch quantized to π/32768 rad, so the sim never reads the camera. The new `CarInput` fields ride on the
wire (20 bytes, protocol 37, "Network games") and in saves ("Save state"). Enhanced Flight is part of the new flight model:
with Flight Model on Original its rows have no effect.

### Dual Stick (controller)

Phantom Controls' third choice flies the free flight on a standard game pad's triggers and two sticks, laid out as the cars
drive (the throttle and brake on the triggers, the steer on the left stick), for responsive arcade handling: small corrections and
banked turns. A first layout put the throttle on the left stick's Y with the rudder on its X (RC Mode 2); a round-gated pad stick
cannot reach full on both at once (a diagonal is 0.71 of each), where an RC transmitter's gimbal moves in a square, so full rudder
cost the power. The triggers are their own inputs.

| Input (default) | Swap Flight Sticks | Use |
|---|---|---|
| RT / LT | RT / LT | throttle and brake, as in a car: in the air a rate on the commanded airspeed (20 m/s² at full trigger; let go, the setting holds); on the wheels thrust while held and the brakes |
| Left stick X | Right stick X | rudder: yaw at up to 0.22 rad/s (~13°/s) for fine heading corrections; on the wheels the nosewheel |
| Left stick Y | Right stick Y | pitch: pulled back nose up, pushed forward nose down (Flight Invert Pitch the other way); pulled from 60 m/s on the runway it rotates |
| Right stick X | Left stick X | roll rate, up to 180°/s; let go, the roll stops that tick and the bank is held |
| Right stick Y | Left stick Y | the camera's pitch (the chase view and the cockpit's free look), as in a car |
| RB, A | RB, A | fire (the preset's fire buttons) |
| LB + a stick | LB + a stick | the e-brake maneuvers as before: the roll stick picks the barrel roll, the pitch the Immelmann or split-S, the throttle the loop or the speed brake |

Swap Flight Sticks trades the sticks whole: the roll and the camera's pitch on the left stick, yaw and pitch on the right.

**Under the original's flight model** (Flight Model off) the Phantom flies as the original's helicopter, which takes only the throttle
(thrust fore and aft) and the steer (side thrust, the nose following the travel): no pitch, roll, strafe or height to fly. Dual Stick
then flies nothing of its own: the pad keeps the car's controls (RT throttle, LT brake, left stick steer, right stick the camera), and
the control hint says so ("DUAL STICK: ORIGINAL FLIGHT MODEL", `EnhancedFlightInput.OriginalDualStick`).

**The model.** Enhanced's free flight (`PilotFlight.Free`) with `HeliState.Free`'s `FreeYaw` bit:
- the analog steer is the rudder in the air: the nose turns about the roof (the path follows it, no sideslip);
- no auto-level, even with the assists on: the bank stays where the roll left it (the ground pull-up still levels the wings);
- a **turn assist**: the heading turns toward the roof's lean at 0.12 rad/s × sin(bank) on top of the wing's level turn, so a
  bank alone starts a gentle turn (30° at 110 m/s: ~6°/s, the wing alone ~3°/s), with the path kept level;
- the pitch and roll take every input past the pad's dead zone (Enhanced ignores under 5% of either), so a nudge counts;
- pulling while banked adds the pull at once: 60° of bank at 110 m/s turns ~16°/s, pulling ~41°/s (130 m/s: ~15 and ~47°/s),
  well past the rudder's 13°/s, so banking and pulling is the way to turn hard. Slow, the G limit leaves less to add (70 m/s:
  ~22°/s banked, ~28°/s pulled).

**The sticks** (`I76.Formats.Input.DualStickFlight.Map`). The pad's radial dead zones come first (Controller Options' Left and
Right Dead Zone, `PadDeadZones`). Then both sticks are **square-gated** (`DualStickFlight.SquareGate`): the position is stretched
from the round gate out to the square an RC gimbal moves in (× length / larger axis), so a full diagonal is full on both axes, a
climbing turn full pitch and full rudder, while along an axis nothing changes. The rudder has a zone of its own across the stick
(12% of the travel), so a pull a little off the vertical leaves the heading alone, and the squared response the game's other axes
have. Pitch and roll are 30% linear and 70% squared: 10% of the stick is ~4% of the rate (~7°/s of roll), half ~33%, full the full
rate. The triggers are RT less LT, squared, as the car's throttle row reads them (both held cancel).

**No double duty.** While Dual Stick flies, the first pad's sticks and triggers are the flight's (`DualStickFlight.Route`,
`AxisControls.Update`): the throttle and steer rows (the preset's triggers and left stick X) and the camera's yaw row
(track_yaw_delta, the preset's right stick X) read nothing from them, so no flight input turns the view or works an old row. The
camera's pitch row (track_pitch_delta) keeps the roll stick's Y: its own binding, the right stick's, or with the sticks swapped the
left stick's Y read in its place. The keyboard's driving and climb keys are dropped from the flight's axes, there is no mouse aim
(the mouse is the camera's, as in a car) and no stick-click wings level. The face buttons, bumpers and D-pad keep their bindings;
the stick clicks keep theirs (L3 is the horn's, which does nothing in the Phantom; R3 the combat view).

**Controller only.** Dual Stick needs a standard game pad first in the list; a flight stick, a wheel or no pad flies as Enhanced
(and the control hint says so). The keyboard and mouse were weighed and left out: the layout's point is two self-centring
proportional sticks, a rate held while deflected and a hold the moment they are let go. A mouse has no centre (a rate from its
position needs a virtual stick that drifts and must be re-centred by hand, or a rate from its motion, which is twitchy and stops
the instant the hand pauses), and keys are on or off, so neither gives the fine nudge or the held bank this mode is for. Enhanced's
mouse aim, where the plane chases a direction, is the better keyboard-and-mouse scheme and stays the one for those players.

**Online.** The wire carries the same fields with `CarButtons.FlightYaw` set; the server's input check (`InputQueue.Buttons`) must
let it through, so a server without this change flies the client's Dual Stick inputs as Enhanced and every predicted tick misses
(`GameplayTests.DualStickIsFlownPredictedAndFiresOnline`). No new sim state: the rudder rides in the steer and the bit in
`HeliState.Free`, both saved already.


## Sound

- **Engine off, sound off.** When the Phantom's engine stops (the ignition landing, or the key on the ground), its engine
  loop winds down: about 5 s in pitch and volume, then it stops. When the engine starts, the loop
  restarts and winds up over 3 s (`CarNode.UpdateAircraftEngine`). The original stopped the loop only on its
  engine-stop event, which an aircraft never raised.
- **The Phantom's jet.** The original gives the Phantom the helicopter's rotor loop (engsnd.dat row 41: `aheli.wav`).
  `I76.Formats.Audio.JetLoop` builds a jet loop once per session from the player's own install, so no audio is added to
  the repository. The layers:
  - the medium flamethrower's burn (`wmflame`), pitched a fifth down, for the roar;
  - the desert wind (`adwind`), pitched up, for the air;
  - a synthesized 2.2 kHz turbine whine with its octave.

  It is rendered like the game's own effects: 11025 Hz, 8-bit, mono, 3 s, with a crossfaded seam. Its pitch follows the
  airspeed, from 0.8× at idle to 1.3× at top speed. This applies to every Phantom, the AI's included. Without either
  source sound, it falls back to the file's loop.

## Bots in the Phantom

A network melee's bots (`--bots-ai`, the host form's Bots) are seats whose cars are humans' to the world (`World.Humans`), so
under the new flight model a bot's Phantom flies this model too. The original's AI steers and throttles it as a helicopter
(`HeliStep.Steer` / `Throttle`) and has no climb control, so it never pulled the nose up and only rolled about on its wheels.
`BotPilot` (`src/I76.Sim/Vehicles/BotPilot.cs`) takes the controls over from the AI's after its tick, just before the jet's
step (`SimWorld.BotPilot`, set by the melee's bots' frame, `MeleeGame.FlyBotPhantom`). Only a bot's Phantom is flown; a
person's aircraft, the helicopters, the balloon and the UFO are left alone.

- **Take-off.** It presses the key to start a stopped engine and waits out the start. Then it surveys the runs from where it
  stands: its own heading and 16 compass points, each as far as 600 m in 10 m steps. A step ends a run if the ground rises
  more than 1.5 m, falls more than 3 m, slopes more than the take-off check's ~14°, crosses a cell the AI treats as impassable, or meets standing scenery (a solid
  object's sphere in a 14 m corridor; a structure's drive-on surfaces are the ground's). A turn costs 120 m of run a radian.
  It taxis round onto the best run at 8 m/s (2 m/s near an obstacle; the nose turns only as it rolls). Lined up within about
  2° on a run long enough to reach the rotate speed (planned at 3.4 m/s², with 40 m spare), it opens the throttle, holds the
  nosewheel straight from 15 m/s and holds Climb from 55 m/s, so it rotates at 60 m/s. If the run ahead turns out too short
  at speed, it brakes and surveys again. Where no run is long enough, it taxis to the end of the longest, stops 25 m short
  of it and turns to another. A bot that has no way out stays put until the bots' stuck rule (`GiveUpSeconds`) blows it up and
  respawns it somewhere else.
- **In the air.** Full throttle (the G it can pull grows with the airspeed). The e-brake is never held, so no drag chute
  and no aerobatics. Climb and Descend set the held height:
  - **Cruise:** 90 m going to a target, or with none.
  - **Gun run:** for a ground target 80–1300 m away within about 29° of the nose, the held height that points the path,
    and so the guns, at the target. The model climbs at half the error between the held height (over the ground 3 s ahead)
    and its own height, plus a lead for a climb still lagging the aim. It pulls out at 15 m.
  - **Extend:** past the target and within 1.4 km of it, it flies straight out. With the target off the nose within 700 m
    it turns away, because inside its turn (some 230 m at the top speed) it could never point at it. Beyond, the AI steers
    it back round for the next run.
  - **Flying target:** an aircraft's own height.
  - **Terrain and walls:** the highest ground in a five-ray fan (±0.9 rad about the path, 15 s ahead) plus 20 m, and the
    tops of solid objects there, because a structure's walls are not in the ground's heights (altitude.cbt's 409 m wall).
    It turns hard to the clearer side if the obstacle ahead would be too high to climb over in time: the held height rises
    at 25 m/s and the path at most 30°, and the turn starts 3 s early.
- **It never lands.** The held height never goes under 15 m, and the approach is at 0, so once airborne it fights until
  it dies.

It keeps no state of its own: each tick is decided from the jet and the ground, so a savestate (host migration) needs
nothing new and the protocol is unchanged. The AI keeps the guns: it fires when a round's predicted miss is within its
tolerance, which the run's dive provides. A stock Phantom variant is unarmed (docs/deviations.md "Phantom hardpoints"),
so give the bot seat an armed saved variant. Tests: `BotPilotTests` (made-up ground) and `NetBotTests.ABotTakesThePhantomUpAndStaysThere`
(Nitro: geomap and altitude take off and stay up for the rest of 2 minutes; N01's plateau has no run, and the jet stops
short of its edge).

## Save state (format 28)

The new flight model's state is new simulation state, so it is saved and the savestate format steps from upstream's 27 to
**28** (`SnapshotHeader.CurrentVersion`; docs/savestate.md "Format 28"). A snapshot of format 27 is refused by this build,
and this build's by an older one, as for every format step:

- `HeliState`'s I26 block (`VehicleSave`): `Yaw`, `HasYaw`, `Phase`, `Air`, `Climb`, `Lift`, the maneuver (`Move`, `MoveT`,
  `MovePitch`, `MoveRoll`, `MoveR`, `MoveDir`, `MoveCool`), `FlareT`, Enhanced Flight's (`Free`, `PitchIn`, `RollIn`,
  `AimYaw`, `AimPitch`, `Nose`, `Roof`, `HasAtt`, `PullUp`).
- Each driver's last `CarInput` keeps its four flight axes (`SessionSave`).
- The carpet bombing's sticks in progress (`Combat.Sticks`), and each round's `AirDrop` and `Boost` (`CombatSave`); a
  carpet's cluster bomb is marked as the install's Cluster Bomb rather than one of its shooter's weapons.

The flight model itself is the session's option (`SessionOptions.PilotFlight`, structural): a snapshot restores into the
session's own, as Modern Physics does, so a checkpoint retried after switching Flight Model flies the new setting.

## Network games

The host decides (GAME OPTIONS' NEW FLIGHT MODEL, i26-server's `--new-flight-model`), and the join accept carries it
(`JoinAccept.FlightModel`), so the server and every client run the same model. Protocol **37** (from upstream's 36) carries it:

- **The host's word:** `JoinAccept.FlightModel`, a byte at the accept's end.
- **Input:** `CarInput` is 20 bytes on the wire: the original's 12 and Enhanced Flight's pitch, roll and aim. The
  server's input check (`InputQueue.Check`) lets the Climb, Descend and Flight buttons through and clears the axes
  without `Flight`.
- **Prediction:** `OwnMotion`'s helicopter block carries HeliState's I26 block (`PilotState`, the fields `VehicleSave`
  keeps), so the predicted Phantom is the server's bit for bit at every acked tick
  (`GameplayTests.APhantomFliesTheHostsFlightModelOnline`).
- **Carpet bombs:** a round's cold record carries its `AirDrop`, so a client draws a falling carpet bomb falling.

Other players' aircraft are drawn from the snapshots: their attitude is the server's, but effects read from the
pilot state (the jet's afterburner and maneuvers) follow the original's rules for them.

## Tuning

Every number above is a named constant at the top of `PilotFlight`.
