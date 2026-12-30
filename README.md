# Pro Dashboard for GT7 1.0.4

*This dashboard was created with Claude Code (Opus 5.6).*

A free dashboard for Gran Turismo 7 that runs in SimHub on a wide second screen (2560 x 720). It keeps your personal best for every car and track, shows a live delta from the first lap on, and learns the best shift point of each car while you drive.

It comes as a dashboard plus a small SimHub plugin. English or German, metric or imperial units.

![Page A](screenshots/page-a-metric.png)

*Page A, the main page. All screenshots show sample values.*

## What you need

- A PC with SimHub (built and tested with version 9.13.11) and Gran Turismo 7 on a PlayStation in the same network
- A screen for the dashboard. It is drawn for 2560 x 720. SimHub can scale it, but on other shapes there will be black bars.
- A touchscreen is handy but not required. Every tap can also be put on a wheel button.

## Installation

![Setup](screenshots/setup.png)

1. Close SimHub, including its icon next to the clock.
2. Start **GT7-Pro-Dashboard-Setup.exe**, choose language and units, and click Install.
3. Start SimHub and enable the plugin **GT7 Pro Dashboard** when SimHub asks.
4. Select Gran Turismo 7 in SimHub and enter the IP address of your PlayStation.
5. Open the dashboard **GT7 Pro Dashboard** on the screen of your choice.

The setup is not signed, so Windows may show a warning. Choose "More info" and then "Run anyway", or build it yourself: the full source code is included. The setup downloads nothing and sends nothing.

To change the language or the units later, run the setup again. Your best laps, car lists and idle picture are kept, and an earlier version is backed up first.

## Page A: everything at a glance

- **Rev band** across the full width. The red part starts at the shift point.
- **Lap and grid position**
- **Lap list** with personal best, session best and the last three laps. Laps through the pits are marked "Pit".
- **Delta and estimated lap time** against your personal best or your session best
- **Gear, speed, and speed difference** to the reference lap at the same place on the track
- **Current lap time, engine rpm, recommended gear ("Best") and shift point ("Shift at")**
- **Throttle and brake**
- **Tyre temperatures** with colours, plus a warning for each wheel when it spins (purple) or locks (pink)
- **TCS and ASM lamps**
- **G-force** with direction and strength
- **Fuel**: level, use per lap, range in laps, and whether it is enough to finish
- **Boost, suggested pit lap, fuel used on the last lap and time of day on the track**

## Page B: map and delta

![Page B](screenshots/page-b-imperial.png)

*Page B with imperial units.*

- Track map drawn from your own lap, with your position
- Large delta with a bar (full width = 2 seconds in each direction)
- Current lap, estimate, personal best, session best and the last two laps
- **Fastest car of the class**: your own fastest lap on this track with any car of the same class, and which car it was
- Fuel, range, tyres and time of day on the track

## Taps and options

| Tap or action | What it does | SimHub action |
|---|---|---|
| Tap anywhere | Switches between page A and page B | TogglePage |
| Tap the delta field (page A) | Delta against personal best or session best | ToggleDelta |
| Tap the gear twice quickly | Guest mode on or off | ToggleGuest |
| Tap "BoP off" / "BoP on" | Separate shift points for driving with Balance of Performance | ToggleBop |

To use a wheel button, map it in SimHub to the action **GT7_ProDashboard.** followed by the name in the last column.

### Guest mode

![Shift flash and guest mode](screenshots/shift-flash-and-guest-mode.png)

*The blue shift flash, and the red G for guest mode at the bottom left.*

Somebody else wants to drive? Tap the gear twice. A red **G** appears at the bottom left. Laps driven like this count for the session, but they never change your personal best.

### Shift flash

A blue frame, the rev band and the gear field flash when it is time to shift. The flash starts before the shift point, so that you have time to react: about 0.45 seconds earlier for cars that are best revved to the end, 0.12 seconds for the others. The plugin times how fast each gear revs up for this. Until the shift point of a car is known, the flash follows GT7's own shift light and the field shows "Learning" with a percentage.

### BoP button

GT7 does not tell other programs whether BoP is active. A power limit can change the best shift point, so the plugin keeps two power curves per car. Set the button once per car, it is remembered.

### Idle screen

![Idle screen](screenshots/idle-screen.png)

When no car has been on track for 10 seconds, a picture with clock and date appears. A tap brings the dashboard back for a minute. You can replace the picture: **DashTemplates\GT7 Pro Dashboard\Idle.jpg** in the SimHub folder, 2560 x 720 pixels.

## How things are calculated

### Data from GT7

GT7 sends its telemetry over the local network, about 60 packets per second. SimHub receives it, and this plugin only reads what SimHub provides. It does not connect to the console itself and changes nothing in the game.

| Taken directly from the game | Calculated by the plugin |
|---|---|
| Position, speed, height, turn rate | Track, position on the lap, map |
| Lap counter, lap times | Personal best, session best, delta, estimate |
| Engine rpm, gear, gear ratios, rpm limits | Shift point, recommended gear |
| Speed of each wheel, throttle, brake, TCS and ASM flags | Spinning and locked wheels |
| Fuel level, tyre temperatures, boost, time of day | Fuel per lap, range, reserve, pit lap |
| Car number and class | Car name (from a list), fastest car of the class |

GT7 does **not** send gaps to other cars, weather, tyre wear, engine torque or the BoP setting. That is why you will not find gaps, weather or tyre wear here.

### Track detection

GT7 does not send the name of the track. The plugin compares the line you drive with a list of 126 layouts. A layout stays in the running as long as you are within about 22 m of its line and driving in its direction. The result is final when only one is left, usually after 500 m to 3 km. Layouts that share the same start take longer, up to the point where they split. Nothing is saved while the track is uncertain.

### Personal best, delta and estimate

- For each best lap the plugin saves time and position about every 8 metres.
- While driving, it finds the closest point of that lap to your car.
- **Estimate = your lap time so far + the time the saved lap needed from this point to the finish.** It is smoothed over about 0.4 seconds.
- **Delta = estimate - time of the saved lap.** Negative means you are faster.
- **Speed difference** = your speed minus the speed of the saved lap at the same place, averaged over 30 metres.

Once a best lap is saved, the delta works from the first lap of the next session. The session delta needs one finished lap.

If the connection drops for a moment, the plugin keeps your laps and continues. Laps with missing parts are never used as a reference line.

### Pit laps

GT7 sends no pit signal. A lap counts as a pit lap when the fuel level goes up, or when you cross the finish line much slower than on your own best lap there (below 130 km/h or 81 mph, and below 60 % of the usual speed). The lap out of the pits is marked as well. Pit laps never count as a best lap.

### Fuel

- **Use per lap** = average of up to the last five complete laps, refuelling excluded. On the first lap it is projected from the part already driven.
- **Range** = fuel level / use per lap
- **Reserve** = fuel level - remaining laps x use per lap. If it is negative, the plugin suggests the lap for your pit stop.

Fuel is shown in percent of the tank.

### Best shift point

Shifting up pays off as soon as the next gear pushes harder at the same speed. Weight and air resistance are the same in both gears at that moment, so only the engine's power curve and the gear ratios matter. GT7 does not send the power curve, so the plugin measures it:

1. It only looks at full throttle, without brake, TCS or ASM, nearly straight, and not directly after a shift.
2. From the change in speed and height over about 0.15 seconds it calculates how much energy the car gains per kilogram. That gives the power at the current rpm, collected in steps of 100 rpm.
3. The same rpm in different gears must give the same engine power. From the differences it derives the air resistance and removes it.
4. For each gear it finds the rpm from which the next gear, at its lower rpm after the shift, delivers more power than the current one.
5. The flash comes about 0.12 seconds early to allow for your reaction.

It does not matter whether slipstream or the fuel map move the whole curve up or down, because only its shape counts.

If the engine pulls right to the end, the plugin asks at most for rpm your car has really reached at full throttle, because GT7 can report a limit above the real rev limiter. The value rises when you rev higher. Once several gears have ended at the same highest rpm, the plugin takes that as the real rev limiter and keeps the shift point about 100 rpm below it.

**An example from a real drive:** in a Dodge Viper SRT GT3-R with BoP the best shift point was about 6,550 to 6,600 rpm, although the engine revs to about 7,000. At 6,900 rpm the next gear already pushed 22 to 24 % harder. A Mercedes-AMG GT3 on the same evening was best taken to the limiter for the shifts into 3rd and 4th gear.

To teach it a car quickly, use full throttle on straights and rev close to the limiter a few times in several gears. In our drives the first shift points appeared after 3 to 6 minutes. First gear takes longest or stays open. After engine tuning, delete the file of that car in the folder ShiftPoints.

### Recommended gear

The lowest gear that stays clearly below the shift point (93 %) at your current speed.

### Spinning and locked wheels

The speed of each wheel is compared with the speed of the car.

- **Spinning:** the wheel is at least 8 % faster while you are on the throttle
- **Locked:** the wheel is at least 15 % slower while you are braking

Both need at least 3 km/h (2 mph) difference in two readings in a row, and stay visible for 0.4 seconds. In corners the outer wheels run faster than the inner ones, which is allowed for. Small differences are normal: in our recorded drives the rear wheels ran up to about 7 % faster at full throttle, and braking wheels 8 to 13 % slower.

### Tyre colours

| Colour | Temperature |
|---|---|
| Blue | below 60 °C (140 °F) |
| Green | 60 to 89 °C (140 to 193 °F) |
| Orange | 90 to 99 °C (194 to 211 °F) |
| Red | 100 °C (212 °F) and above |

These limits are a general guide, not values from the game.

## Your own files

Everything is stored on your PC in **SimHub\PluginsData\GT7_ProDashboard**:

- **Laps**: best time and driven line for each car and track
- **Maps**: track maps drawn from your laps
- **ShiftPoints**: measured power curve for each car, with and without BoP
- **CarNames.csv** and **CarClasses.csv**: lists you can edit and extend
- **Tracks.json**: the track lines. This file is replaced when you update.
- **Settings.json**: language and units

## Known limits

- New cars or tracks added to GT7 after this release are not in the lists. A new car is shown as "Car" plus its number and otherwise works normally. On an unknown track no best lap is saved.
- Personal bests are not separated by tyres, tuning or BoP.
- Shift points have been checked with recorded data of three Gr.3 cars so far. Cars with a single gear have none.
- Tested with one SimHub installation only, at about 60 updates per second. With a much lower update rate the shift points cannot be learned and short wheelspin may be missed.
- Imperial units and the English version are tested with sample data, but have seen less real driving than the German metric version.

## Changes

- **1.0.4**: The shift flash comes earlier and more evenly. In 1.0.1 it could come only when the engine was already at the rev limiter, most of all in 2nd gear. The plugin now finds the real limiter of each car by itself and keeps a distance from it. Once the flash is on, it stays on until you shift or lift.
- **1.0.1**: Fixed a shift point the engine never reaches. For example, the McLaren 650S GT3 showed 8,000 rpm, but only revs to about 7,750, so the shift flash never came. Cars that reach their limiter well below the limit reported by GT7 no longer stay on "Learning".
- **1.0**: First public release.

## Uninstall

Close SimHub and delete these in the SimHub folder: **GT7_ProDashboard.dll**, **DashTemplates\GT7 Pro Dashboard** and **PluginsData\GT7_ProDashboard** (this one contains your best laps).

## Credits and licence

- Free of charge. Made by Krikiator. The code is under the MIT licence, see LICENSE.txt.
- Track lines: based on [gt7-datalogger-track-data](https://github.com/jbhoorasingh/gt7-datalogger-track-data) (CC0), partly from [gt-telemetry](https://github.com/zetetos/gt-telemetry) (MIT), plus own laps
- Car names and classes: based on [gt7info](https://github.com/ddm999/gt7info) (MIT No Attribution)
- Details and licence texts: CREDITS.txt

This is an unofficial fan project. It is not affiliated with, endorsed or sponsored by Sony Interactive Entertainment, Polyphony Digital or SimHub. Gran Turismo and all car, track and product names belong to their owners.
