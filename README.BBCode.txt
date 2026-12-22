Version 2.1.1.

Adds a new [b]Weapons[/b] tab in the Unit Status window of your units, and a set of combat improvements.

[b]Source code:[/b] [url=https://github.com/rgreat/SeaPower.AlternativeWeaponsControl]rgreat/SeaPower.AlternativeWeaponsControl[/url] - the mod's release repository: full source code and the released builds.

[h1]Mod require [b]RATS Keel[/b] or [b]Anchor Chain[/b][/h1]

[h1]Features[/h1]
[h3]Weapons tab in Unit Status[/h3]
[olist]
[*][b]All launchers at a glance[/b], by kind (SAM, anti-ship, land attack, ASW, guns, CIWS), launchers of the same system in one row (×N), opened to every launcher and ammunition type. Groups with several ammunition types have an ammunition selector with its own switches and Cease fire; section titles have common Fire / Stop / Reload.
State of each launcher and its current target, ammunition left, fire-control channels of the directors, links to the reference.
Drag a group title to reorder the groups.
[*][b]Ground vehicles, land installations, aircraft and helicopters[/b] get the tab too.
[*][b]Fire orders[/b] for a group, an ammunition or one launcher: pick the target on the map, salvo and launch options, cease fire, reload. A launcher given its own target fires at it and waits while it is busy or no fire-control channel is free. Kept in saved games.
[*][b]Automatic use[/b] per launcher and target domain (aircraft, missiles, surface, submarines, land) - e.g. keep the long-range SAMs for aircraft. The dot of a switch shows what the launcher does at the current Free / Tight / Hold: automatic fire (green), self-defence only (yellow) or nothing (empty); a click cycles on -> self-defence -> off -> on for this unit, a right click gives it back to the Standing Orders. Attacks no longer allowed are stopped; your own orders are never restricted. Self-defence (release game): the launcher fires at the unit's threats and attackers only - the weapons in flight at it, an aircraft heading at it within 10 nm, the ship attacking it; what vanilla Weapons Tight does, per launcher, also at Free and Hold.
[*][b]Weapons status[/b] (Free / Tight / Hold) with "On Tight: engage hostile aircraft" and "On Free: engage unidentified aircraft" (fast aircraft heading towards the ship within 20 nm) at the top of the tab.
[*][b]Strict EMCON[/b] next to Free / Tight / Hold: the unit's radars stay off, even to engage a target. Radar directors that serve only guns work as silent optical ones.
[*][b]Launcher statuses[/b] also tell "Assessing n%", "Waiting for sensor", "Sensor inoperable" and "Target too close". Guns, RBU and bombs do not show "Sensors Offline".
[*][b]Aircraft:[/b] "Max-rate turns" button (beta game only) (menu of minimum speed, G meter): tight turns with all the load factor the aircraft has.
[/olist]

[h3]Engagement Rules (beta game)[/h3]
[olist]
[*][b]A simple table in the Standing Orders screen[/b] (Global, Formation, Unit): weapon groups and their weapons against target types. One click sets Free / Tight / Always / Never for a whole group or one weapon; the game's own rules are written, the hints name the rule that decides. Cells only where the weapon can really attack the target.
[*][b]Presets[/b] in a drop-down: add, save, rename and delete your own; "Default" is always there.
[*][b]Dual-role missiles[/b] (anti-ship and ASW) follow the anti-ship rules against ships and the ASW rules against submarines.
[/olist]

[h3]SAM launchers[/h3]
[olist]
[*][b]Readiness button:[/b] load the missiles onto the rails now, or put them away (automatically after 15 minutes if unused). A hot launcher loads the next missiles by itself while they are needed.
[*][b]Reload button:[/b] unloads the rails, waits a moment, then loads them again. It is grey while the launcher is busy.
[*][b]Clear statuses:[/b] Rails empty, Loading rails, Unloading rails, a countdown of the pause after an unloading, and Empty (grey) for a launcher out of missiles.
[*][b]Auto-charge[/b] when an unknown aircraft approaches or an order needs the missile; once loading started, the missiles stay on the rails. Works for AI ships too.
[*][b]No automatic reload of partly loaded rails[/b] (beta game).
[*][b]On Tight: fire only in no-escape zone[/b] (option, off).
[/olist]

[h3]Fire and guns[/h3]
[olist]
[*][b]Fire shows the weapon's firing arcs[/b] in red on the map and in 3D while the target is being picked.
[*][b]Aim beyond maximum range:[/b] guns, CIWS and machine guns turn towards a target out of range or outside their firing sector without firing.
[*][b]Engage targets outside the firing sector[/b] (on by default): big guns that the game never gives a target outside their sector take such a target and turn to the edge of the sector.
[*][b]Remember earlier targets[/b] (on by default): a new order switches the guns to the new target, but earlier targets are kept; a gun that cannot reach the new one keeps the newest earlier target it can. Cease fire clears the list.
[*][b]Bottom panel weapons act as Fire[/b] (on by default): a click on a weapon of the bottom panel shows the red zones.
[*][b]Disable AI cheating:[/b] the game's AI engages only contacts whose true side is hostile, which you cannot know. Your ships engage the contacts you marked hostile on the plot.
[*][b]Close-range accuracy:[/b] "Guns: change maximum accuracy" - best accuracy of guns (default 5 m, the game has about 40 m).
[*][b]Ammunition pack:[/b] accuracy and warhead power of 48 gun ammunition types from the author's pack; a table in the Guns tab of the settings lets you edit or reset any of them.
[*][b]Gun fixes:[/b] "Click on a target: all guns" orders every gun that reaches the target; guns no longer idle at long range or on local control.
[*][b]Directors and accuracy[/b] (Guns tab): presets Base / Advanced / WW2 Mod, firing solution quality and speed, shell and aiming accuracy; the gun tooltip shows them.
[*][b]Ship chase options:[/b] a ship keeps its course instead of running after RBU targets or aircraft to get them into range.
[*][b]Fire at a point of the map[/b]: a right click on the empty map while a gun is being aimed.
[*][b]Right click on a target: missiles until destroyed[/b] (on): the launchers keep attacking it.
[*][b]Orders wait for an unseen target[/b] instead of being lost.
[*][b]Weapon colours on the bottom panel[/b], as in the Weapons tab.
[*][b]Scatter for every barrel of a turret[/b] (option, on): each barrel gets its own shell scatter. [b]Big guns without a director[/b] build their own firing solution (option, on).
[/olist]

[h3]Fire control (optional)[/h3]
[olist]
[*][b]Guns take one director,[/b] the best for the target, not all of them as in the game, so the others stay free for other guns and for missiles. On by default.
[*][b]Guns without a free channel aim on local control[/b] (less accurate, worse at night) until a channel frees. Off by default.
[/olist]

[h3]Settings and languages[/h3]
[olist]
[*]Settings open from the main menu and the pause menu (one shared "Alternative Mods" entry for the author's mods).
[*]Settings window in the game with tabs: Weapons panel, Engagement, Guns (Targeting, Accuracy, Directors, Ammunition), Fixes, Debug; search by names.
[*]Localized into 9 languages (en, ru, cn, de, es, fr, ko, ja, vn). Edit [b]lang/<code>.ini[/b] to change texts.
[/olist]

[h1]Compatibility[/h1]
[list]
[*]Supports Sea Power version 0.9.3 and newer.
[*]Loaders: RATS Keel or Anchor Chain.
[*]Compatible with the WW2 mod; use that mod without its optional dll.
[*]Can be switched on/off in the game's Mods menu.
[/list]
[h1]Install[/h1]
[olist]
[*]Subscribe to [url=https://steamcommunity.com/workshop/filedetails/?id=3835527459]RATS Keel[/url] or [url=https://steamcommunity.com/workshop/filedetails/?id=3380210757]Anchor Chain[/url] and follow its instructions.
[*]Subscribe to this mod.
[*]Start [b]Sea Power[/b].
[*]Enable mod in game's [b]Mod Manager[/b] and press [b]Apply[/b].
[/olist]

[h1]Usage[/h1]
[list]
[*][b]Unit Status[/b] → [b]Weapons[/b]: point at states, numbers and switches for details.
[*][b]Settings in the game:[/b] the gear next to (i) on the Weapons tab button.
[/list]