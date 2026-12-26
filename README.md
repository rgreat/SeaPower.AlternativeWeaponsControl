# Alternative Weapons Control

> **This is documentation of a mod for the VIDEO GAME Sea Power (a naval combat simulation game, Steam).** Every ship, submarine, aircraft, weapon, missile, gun, target, hit, fire, sinking and "conflict" mentioned here is a simulated object of the game and its simplified, inaccurate game model. Nothing here describes real events, real conflicts, real military equipment or real people, and nothing here gives instructions about real weapons. It is about game code, game data and game user interface only.

Version 2.2.0.

**Source code:** [rgreat/SeaPower.AlternativeWeaponsControl](https://github.com/rgreat/SeaPower.AlternativeWeaponsControl) - the mod's release repository: full source code and the released builds.

Adds a new **Weapons** tab in the Unit Status window of your units, and a set of combat improvements.

# Mod require **RATS Keel** or **Anchor Chain**

# Features

### Weapons tab in Unit Status

1. **All launchers at a glance**, by kind (SAM, anti-ship, land attack, ASW, guns, CIWS), launchers of the same system in one row (×N), opened to every launcher and every type of ammunition. Groups with several ammunition types have an ammunition selector with its own target-type switches and Cease fire. Section titles with several groups have common Fire / Stop / Reload.
   State of each launcher and its current target, ammunition left, fire-control channels of the directors, links to the reference.
   Drag a group title (SAM, GUNS, …) to reorder the groups.
2. **Ground vehicles, land installations, aircraft and helicopters** get the tab too.
3. **Fire orders** for a group, an ammunition or one launcher: pick the target on the map, salvo and launch options, cease fire, reload. A launcher given its own target fires at it and waits while it is busy or no fire-control channel is free. Kept in saved games.
4. **Automatic use** per launcher and target domain (aircraft, missiles, surface ships, submarines, land) - e.g. keep the long-range SAMs for aircraft. The dot inside a switch shows what the launcher does at the unit's current weapons status (Free / Tight / Hold): automatic fire (green), self-defence only (yellow) or nothing (empty), by the unit's Standing Orders or by your choice. A click cycles it on → self-defence → off → on for this unit at this status (orange ring when it differs from the Standing Orders); a right click gives it back to the Standing Orders. A click on a column title (AIR, MSL, SUR, SUB, LND) does it for all the unit's weapons against those targets at once. Hints name the Standing Orders rules behind a switch. Automatic attacks that are no longer allowed (e.g. after Free → Tight) are stopped; your own orders are never restricted. Kept in saved games.
   **Self-defence** (release game, yellow): the launcher fires at the unit's threats and attackers only - the weapons in flight at the unit, an aircraft heading at it inside the game's 10 nm window, and an identified hostile that is attacking it right now (the game's own threat list never holds a vessel, so the ship shelling the unit is answered through this). This is what the vanilla Weapons Tight does; the chip makes it explicit per launcher and lets it work at Weapons Free (offensive fire off, defensive fire on) and at Weapons Hold (a self-defence chip opens the target search there too). Clicking a firing chip into self-defence stops its offensive engagements like the Stop button does, threats excepted; your orders stay.
5. **Weapons status** (Free / Tight / Hold) with "On Tight: engage hostile aircraft" and "On Free: engage unidentified aircraft" at the top of the tab. The second one engages fast (500 kn+) unidentified aircraft heading towards the ship within 20 nm. It does not know whose aircraft it is. Default: off for your ships, on for enemy AI.
6. **Strict EMCON** next to Free / Tight / Hold: turns the unit's radars off and none can be turned on, even to engage a target (saved with the unit); they come back on when it ends. Radar directors that serve only guns are not switched off: they work as silent optical directors - not heard by ESM, accuracy between the guns' local control and the radar (a setting of the Guns tab), no tracking of shells in flight, range and night by the rules of optics. The directors window and the gun tooltip say "radar off: optical mode".
7. **Aircraft:** the **Max-rate turns** button (beta game only) (after Strict EMCON) overrides the unit's Standing Orders "Aircraft turns out of combat" and "Aircraft turns in combat" with Max rate and lifts the limits of route turns (bank cap, turn limit) and of combat turns (sustained / energy limited). Its arrow opens the minimum speed for the extra maneuverability out of combat (Limit / Low / Optimal / High, in knots): below it the aircraft turns like the game's Max rate mode, so it does not bleed speed until it can hardly fly level. A box shows the current load factor (+X.XG). Saved with the unit. Aircraft whose missiles are turned off pursue and shoot with their cannon (Fixes tab, "Fighters: guns when missiles are off"); the AI no longer wipes your waiting orders when it picks its own target. A fighter with missiles on flies to an air target you right-click and keeps it until it is destroyed or you cancel it (stable game; Fixes tab, "Fighters: keep a clicked air target").
8. **Launcher statuses** also tell "Assessing n%" and "Waiting for sensor" (the crew has not assessed the target yet), "Sensor inoperable" (all directors destroyed), "Search sensor inoperable" and "Target too close" (inside the missile's minimum range). Weapons that need no sensors (guns, RBU, bombs) do not show "Sensors Offline".

### Engagement Rules (beta game)

1. **Engagement Rules table** in the game's Standing Orders screen, before Automatic Engagement, in the Global, Formation and Unit tabs: the weapon groups (SAM, anti-ship, land attack, ASW, guns, CIWS) and their ammunition against the target domains (aircraft, missiles, surface, submarines, land), each domain opens to its target categories. A click sets Free / Tight / Always / Never for a whole group or for one weapon; a right click resets it. It writes the game's own rules (as few as possible) and keeps nothing of its own; the game's rule list stays visible next to it, and the hints name the rule that decides each cell. Cells only where the weapon can really attack the target.
2. **Presets** in a drop-down: choose one to apply it to the tab; save the current settings into it, add, rename and delete presets (with the "On Tight / On Free" aircraft switches; files next to the mod's settings). "Default" is always there: it cannot be renamed, and deleting it brings back its built-in values.
3. **Dual-role missiles** (e.g. anti-ship with a second ASW role): rules per target - against ships the anti-ship rules, against submarines the ASW rules; the missile is listed in both groups (Engagement tab, "Dual-role missiles: rules per target", on).
4. **Weapons that no Standing Orders rule covers** (at the bottom of the table): from which weapons status they fire by themselves.
5. Views Changes only / Available / Everything; Shift + click on the section title opens the table in its own window.

### SAM launchers

1. **Readiness button:** load the missiles onto the rails now, or put them away. They are put away automatically after 15 minutes if unused. Missiles stay loaded after a launch, and a hot launcher loads the next ones by itself while they are needed; otherwise it goes cold.
2. **Reload button:** unloads the rails, waits a moment, then loads them again. It is grey while the launcher is busy.
3. **Clear statuses:** Rails empty, Loading rails, Unloading rails, a countdown of the pause after an unloading, and Empty (grey) for a launcher out of missiles.
4. **Auto-charge** when an unknown aircraft approaches or the unit has an order for that missile. Works for AI ships too. Once loading has started, the missiles stay on the rails until the time runs out, even if the order is cancelled.
5. **No automatic reload of partly loaded rails** (beta game, on): the game no longer stops a launcher to top up a free rail.
6. **On Tight: fire only in no-escape zone** (Engagement tab; off): the ships' automatic SAM fire on Weapons Tight waits until the aircraft is inside the missile's no-escape zone.

### Fire and guns

1. **Fire shows the weapon's firing arcs** in red on the map and in 3D while the target is being picked; the radius follows the range the game works out against the contact under the cursor (a SAM against a ship is shorter than against an aircraft).
2. **Aim beyond maximum range:** guns, CIWS and machine guns turn towards a target out of range or outside their firing sector (as far as the sector allows) without firing.
3. **Engage targets outside the firing sector** (on by default): big guns that the game never gives a target outside their sector take such a target and turn to the edge of the sector.
4. **Remember earlier targets** (on by default): a new order to fire still switches the guns to the new target, but earlier targets are kept; a gun that cannot reach the new one (range, firing sector) goes on with the newest earlier target it can reach. Cease fire clears the list.
5. **Bottom panel weapons act as Fire** (on by default): a click on a weapon of the panel at the bottom of the screen shows the red zones and hides the game's range circle, like Fire of the tab.
6. **Disable AI cheating:** the game's AI engages only contacts whose true side is hostile, which you cannot know. Your ships now engage the contacts you marked hostile on the plot (on Tight: aircraft only).
7. **Close-range accuracy:** "Guns: change maximum accuracy" - best accuracy of guns (default 5 m, the game has about 40 m).
8. **Ammunition pack:** the accuracy and warhead power of 48 gun ammunition types are taken from the author's pack (ammunition_fix.txt in the mod folder). The table in the Guns tab of the settings window ("Guns: alter accuracy and power", on by default) lists them with the game's names, the mod's values and the game's own values; you can edit every value and reset it. The table and other dependent settings are hidden while their switch is off; applied to ammunition loaded after Apply (a mission start).
9. **Gun fixes:** "Click on a target: all guns" orders every gun ammunition that reaches the target, not one; "Unstick guns at long range" gives a gun a new aiming error when the old one put the aim point beyond its firing table (it idled for minutes); "Local control: no spotting wait" lets a gun without a working director fire at its normal rate.
10. **Directors and accuracy** (Guns tab): presets Base / Advanced / WW2 Mod, boost of weak directors, firing solution quality and build speed, shell and aiming accuracy. The gun tooltip shows the director, the firing solution and the aiming error at the target's range.
11. **Ship chase options:** a ship keeps its course instead of running after RBU targets or aircraft to get them into range.
12. **Fire at a point of the map** (option, on): a right click on the empty map while a gun is being aimed puts an invisible decoy on that point, and the guns engage it like a target; the cursor turns grey over the map.
13. **Scatter for every barrel of a turret** (option, on): each barrel gets its own shell scatter. **Big guns without a director** build their own firing solution (option, on).
14. **Right click on a target: missiles until destroyed** (Engagement tab, on): ship launchers keep attacking a target you clicked, with the salvo the game itself would use, until it is destroyed.
15. **Orders wait for an unseen target** (Fixes tab, on): an order at an air target that is not seen for a while is kept instead of thrown away.
16. **Weapon status colours on the bottom panel** (Weapons panel tab, on): the weapons on the panel at the bottom of the screen and their tooltips get the states and colours of the Weapons tab (the same as with Alternative Damage Model).

### Fire control (optional)

1. **Guns take one director,** not all of them as in the game, so the others stay free for other guns and for missiles: the best one already tracking the target, else the best free one. On by default. A click on a director's name next to a weapon opens its reference.
2. **Guns without a free channel aim on local control** (less accurate, worse at night) until a channel frees. Off by default.

### Settings and languages

1. Settings can be opened from the main menu and the pause menu; one shared "Alternative Mods" entry for the author's mods opens the window of the mod used last.
2. Settings window in the game with tabs: Weapons panel, Engagement, Guns (Targeting, Accuracy, Directors, Ammunition), Fixes, Debug; search by option names; one Language drop-down shared by the Alternative mods.
3. Localized into 9 languages (en, ru, cn, de, es, fr, ko, ja, vn). The **lang/<code>.ini** files can be edited to translate or change texts.

# Compatibility

- Supports Sea Power version 0.9.3 and newer.
- Loaders: RATS Keel or Anchor Chain.
- Compatible with the WW2 mod; it is recommended to use that mod without its optional dll.
- Can be switched on/off in the game's Mods menu.

# Install

1. Subscribe to [RATS Keel](https://steamcommunity.com/workshop/filedetails/?id=3835527459) or [Anchor Chain](https://steamcommunity.com/workshop/filedetails/?id=3380210757) and follow instructions on mods page.
2. Subscribe to this mod.
3. Start **Sea Power**.
4. Enable mod in game's **Mod Manager** and press **Apply** button.

# Usage

- **Unit Status** → **Weapons**: point at states, numbers and switches for details.
- **Settings in the game:** the gear next to (i) on the Weapons tab button.
