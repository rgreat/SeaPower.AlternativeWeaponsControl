// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// Localization. All the mod's texts are in the table below (key, English text); the translations are plain text files
    /// "lang/&lt;code&gt;.ini" in the mod folder, one for each language of the game (the list is the game's own: config.ini [Languages]):
    ///     key = text        (";" starts a comment line; \n in a text is a line break; {0}, {1} are filled in by the mod)
    /// The language is the game's (Options → Language), or [General] Language in the .cfg when it is set. A text missing from the
    /// file is English. The mod creates the files that are missing (the English texts to translate); in an existing file it
    /// appends the keys added later (after "; --- new ---"); it never changes the lines the player has edited.
    /// The settings window's help texts (the .cfg descriptions) are in the files as "help.Section/Key".
    /// </summary>
    static class Loc
    {
        public static Action<string> Trace = s => { };

        static readonly List<string> Keys = new List<string>();
        static readonly Dictionary<string, string> En = new Dictionary<string, string>(StringComparer.Ordinal);
        static Dictionary<string, string> _tr = new Dictionary<string, string>(StringComparer.Ordinal);
        static string _lang = "en", _forced = "";
        static int _checkedAt = -1;
        static bool _filesDone;

        /// <summary>Language from the .cfg ("" = the game's).</summary>
        public static Func<string> Forced = () => "";

        static void D(string key, string en) { Keys.Add(key); En[key] = en; }

        static Loc()
        {
            // ---- the "Weapons" tab
            D("tab.weapons", "WEAPONS");
            D("tab.state", "STATE");
            D("tab.ammo", "AMMO");
            D("tab.fire", "FIRE");
            D("status.free", "Free"); D("status.tight", "Tight"); D("status.hold", "Hold");
            D("status.freeWarn", "Free: Standing Orders do not allow auto fire for {0}.");
            D("status.holdWarn", "Hold: Standing Orders (Always) keep auto fire for {0}.");
            D("tab.onFree", "On Free: engage unidentified aircraft");
            D("tab.onFreeTip", "Ships on Free also engage aircraft that:\n- are not identified yet;\n- are faster than {0} kn;\n- are closer than {1} nm;\n- come towards the ship (within 45° of the bearing to it).\nKeep in mind: war crimes have no statute of limitations.");
            D("tab.expandAll", "Expand all"); D("tab.collapseAll", "Collapse all");
            D("tab.noWeapons", "No weapons.");
            D("tab.dragOrder", "Drag to change the order of the groups");
            D("tab.fireTip", "Click: pick the target on the map. Arrow: salvo and launch options.");
            D("tab.autoAgainst", "Automatic use against {0}");
            D("tab.domClickTip", "Click: every weapon of the unit against these targets at once, on (off when any of them is on) at the current weapons status. Right click: all of them back to the Standing Orders.");
            D("tab.contentError", "The weapons could not be shown for the selected unit.");
            D("tab.gearTip", "Alternative Weapons Control settings");
            D("dom.0", "AIR"); D("dom.1", "MSL"); D("dom.2", "SUR"); D("dom.3", "SUB"); D("dom.4", "LND");
            D("domLong.0", "aircraft and helicopters"); D("domLong.1", "missiles, torpedoes and other weapons");
            D("domLong.2", "surface ships"); D("domLong.3", "submarines"); D("domLong.4", "land targets");
            D("domName.0", "aircraft"); D("domName.1", "missiles"); D("domName.2", "surface ships"); D("domName.3", "submarines"); D("domName.4", "land");
            D("section.0", "SAM"); D("section.1", "ANTI-SHIP"); D("section.2", "LAND ATTACK"); D("section.3", "ASW");
            D("section.4", "GUNS"); D("section.5", "CIWS"); D("section.6", "OTHER"); D("section.7", "STORES");
            D("noun.turret", "turret"); D("noun.turrets", "turrets"); D("noun.mount", "mount"); D("noun.mounts", "mounts");
            D("noun.launcher", "launcher"); D("noun.launchers", "launchers");
            D("count.format", "{0} {1}");
            D("loc.fore", "fore"); D("loc.aft", "aft"); D("loc.port", "port"); D("loc.starboard", "starboard");
            // ---- status
            D("cat.ready", "ready"); D("cat.engaging", "engaging"); D("cat.reload", "reload"); D("cat.damaged", "damaged");
            D("cat.off", "off"); D("cat.waiting", "waiting"); D("cat.sensorsOff", "sensors off"); D("cat.sensorBad", "sensor inoperable");
            D("st.queued", "Queued"); D("st.waitFcr", "Waiting for FCR channel"); D("st.reloading", "Reloading: {0}");
            D("st.localControl", "Local control"); D("st.railsEmpty", "Rails empty"); D("st.empty", "Empty"); D("st.sensorsLost", "Sensor inoperable"); D("st.assessing", "Assessing {0}%"); D("st.waitSensor", "Waiting for sensor"); D("st.tooClose", "Target too close"); D("tip.tooClose", "Nearest target allowed by the Standing Orders: {0} nm; minimum launch range: {1} nm. No launch at it; the ship does not open the range by itself."); D("st.loading", "Loading rails"); D("st.unloading", "Unloading rails"); D("st.unloadPause", "Unloading: {0}");
            D("target.track", "Track {0} ({1})"); D("target.unknown", "unknown"); D("pointfire.log", "Engage position {0} with {1}, roger out.");
            // ---- buttons and tips
            D("btn.fire", "Fire");
            D("btn.salvoTip", "Salvo and launch options");
            D("btn.cease", "Cease fire");
            D("btn.reload", "Reload from the magazine");
            D("btn.nothingToReload", "{0} (nothing to reload now)");
            D("tip.weaponType", "Weapon type");
            D("stock.rail", "On launcher {0}/{1}");
            D("guid.IRHoming", "IR");
            D("guid.SemiActiveRadarHoming", "SARH");
            D("guid.ActiveRadarHoming", "ARH");
            D("guid.AntiRadiationHoming", "ARM");
            D("guid.LaserHoming", "LGH");
            D("guid.TVHoming", "TV");
            D("guid.ActiveSonarHoming", "ASH");
            D("guid.PassiveSonarHoming", "PSH");
            D("guid.WakeHoming", "WH");
            D("guid.ActivePassiveSonarHoming", "APSH");
            D("guid.HomeOnJam", "HOJ");
            D("ammo.activeTip", "Active ammunition: the Fire buttons of the launchers below fire it. Click to choose.");
            D("tip.refWeapon", "Reference of the weapon");
            D("tip.refDirector", "Reference of the director");
            D("tip.switchesGroup", "{0}\n(switches the whole group)");
            D("tip.switchesSection", "{0}\n(this target type on all the group's launchers - also for their other ammunition of it)");
            D("tip.reloadCurrent", "{0}\n(reloads the ammunition the launcher holds ready)");
            // ---- SAM readiness button
            D("sam.away", "Missiles away. Click: load the missiles onto the rails");
            D("sam.loading", "Loading the missiles onto the rails... Click: cancel");
            D("sam.railsLoaded", "Rails loaded: {0} of {1}. ");
            D("sam.ready", "Ready. ");
            D("sam.putAwayIn", "The missiles are put away {0} after the last use. ");
            D("sam.putAway", "Click: put the missiles away");
            // ---- flight deck (launches without full ammunition)
            D("lbl.Aircraft/ShortAmmoLaunches", "Flight Deck: launch without full ammunition");
            D("fd.warnHeader", "Not enough ammunition");
            D("fd.warnBody", "Launch of {0} x {1}: the ship holds less ammunition than the loadout needs:");
            D("fd.warnLine", "{0}: need {1}, on board {2} ({3} per aircraft)");
            D("fd.warnPoints", "General ammunition: need {0}, on board {1}");
            D("fd.warnProceed", "Launch anyway");
            D("fd.tipLine", "{0}: on board {1} / {2}, {3} per aircraft");
            D("fd.tipPoints", "General ammunition: {0} / {1}");
            D("fd.stockLine", "{0}: on board {1} / {2}");
            D("fd.tipNone", "No accounted ammunition in this loadout.");
            D("fd.tipGeneralLine", "{0}: up to {1} ({2} pts apiece)");
            D("fd.tipGeneralFree", "{0}: free");
            D("fd.inStorage", "left in storage");
            D("fd.prepTime", "Preparation Time:");
            D("fd.combatRadius", "Combat Radius:");
            // ---- characteristics
            D("spec.upTo", "up to "); D("spec.nm", " nm"); D("spec.kt", " kt"); D("spec.pwr", "pwr ");
            D("spec.guidance", "Guidance: {0}"); D("spec.range", "Range, nm: {0}");
            D("spec.speed", "Max speed, kt: {0}"); D("spec.warhead", "Warhead power: {0}");
            D("spec.ms", " m/s");
            D("spec.speedGun", "Muzzle velocity: {0} m/s");
            D("spec.accShort", "Accuracy: {0} m");   // the shell's own accuracy, the last characteristic of the line
            D("spec.acc", "Circular error probable: at the maximum range, half the shells land within this radius. The value shown is the one in effect (the mod's ammunition table can change it). The director's aiming error is separate, in the gun's hint.");
            D("gt.radar", "Aims with the radar director: {0}"); D("gt.optical", "Aims with the optical director: {0}");
            D("gt.trimmed", "Aims with the director {0}: radar off (Strict EMCON), optical mode"); D("dir.optical", "on, radar off: optical mode");
            D("gt.dir", "Director: solution gain {0}, minimum solution {1}%"); D("gt.tracks", ", tracks shell splashes");
            D("gt.local", "Local control (the gun has no director)"); D("gt.localNoDir", "Local control (no working director)"); D("gt.localGain", "Local control solution gain {0}");
            D("gt.solution", "Firing solution {0}%"); D("gt.waits", "waits for the splashes of the last salvo");
            D("gt.bestSol", "the errors below are given for a full (100%) solution");
            D("gt.errAt", "Aiming error (1 sigma) at {0} km: "); D("gt.errRef", "Aiming error at {0} km, motionless target: ");
            D("gt.err", "range {0} m, bearing {1} m"); D("gt.errPred", ", target movement {0} m"); D("gt.errStab", ", own ship motion {0} m");
            D("gt.scatter", "Shell scatter at this range: along {0} m, across {1} m");
            D("gt.note", "Better director and a higher solution give a smaller error; darkness hurts optical aiming. Mod multipliers are included.");
            D("spec.grade", "grade {0}"); D("spec.gain", "solution gain {0}");
            // ---- fire-control channels, directors
            D("chan.tracked", "T {0}/{1}"); D("chan.guided", " · W {0}/{1}"); D("chan.wires", "Wires {0}/{1}");
            D("chan.wiresTip", "Wire-guided torpedoes on the wire: in use / at a time.");
            D("chan.head", "Fire-control channels of the directors:");
            D("chan.damaged", " (damaged)"); D("chan.off", " (off)");
            D("chan.targets", ": targets {0}/{1}"); D("chan.guidedWeapons", ", guided weapons {0}/{1}");
            D("chan.foot", "\nT: targets tracked at a time; W: guided weapons in flight at a time.");
            D("dir.title", "FIRE-CONTROL DIRECTORS");
            D("dir.foot", "T: targets tracked at a time · W: guided weapons in flight at a time");
            D("dir.damaged", "damaged"); D("dir.on", "on"); D("dir.off", "off");
            D("dir.targets", "Targets {0}/{1}"); D("dir.guided", " · guided weapons {0}/{1}");
            // ---- chip tips
            D("chip.thisLauncher", "this launcher");
            D("chip.allOf", "all {0} {1}");
            D("chip2.head", "{0} ({1}), {2}, at Weapons {3}: {4}.");
            D("chip2.auto", "automatic fire");
            D("chip2.off", "no automatic fire");
            D("chip2.rules", "Standing Orders: {0}");
            D("chip2.allow", "allow it");
            D("chip2.forbid", "do not allow it");
            D("chip2.legacyHold", "(a chip turned on works at Weapons Hold too: the crew then fires by itself)");
            D("chip2.ov", "Your override for Weapons {0} (differs from the Standing Orders).");
            D("chip2.clickOn", "Click: automatic fire on at Weapons {0}.");
            D("chip2.clickOff", "Click: automatic fire off at Weapons {0}.");
            D("chip2.cycleRel", "Left click: automatic fire -> self-defence -> off -> automatic fire, and so on (self-defence: fires only at the unit's threats and attackers). Right click: back to the Standing Orders.");
            D("chip2.rulesSd", "Standing Orders: self-defence only (the launchers answer the unit's threats and attackers; release: at Weapons Tight, beta: the cells with the shield).");
            D("chip2.rmb", "Right click: back to the Standing Orders.");
            D("chip2.mixed", "{0} ({1}), at Weapons {2}: the launchers differ:");
            D("chip2.rulesYes", "orders: yes");
            D("chip2.rulesNo", "orders: no");
            D("chip2.yours", "your override");
            D("chip2.clickGroup", "Click: all off when any fires automatically, otherwise all on (at the current weapons status).");
            D("chip2.clickGroupRel", "Click: all to self-defence when any fires automatically, then all off, otherwise all on (at the current weapons status).");
            D("chip.orderItem", "{0}: No");
            D("tab.onTight", "On Tight: engage hostile aircraft");
            D("tab.onTightTip", "Ships on Weapons Tight also engage hostile aircraft and helicopters.\nThe mod's own switch on top of the Standing Orders rules: the rules themselves are not changed. Click: set it on this ship; right click: back to the option (Settings, Fire).");
            D("tab.onTightOver", "\nAmber: set on this ship; it overrides the option.");
            D("tab.onTightPart", "\nAmber: only some of the weapons engage aircraft on Weapons Tight (the Standing Orders say so). Click: all of them.");
            D("tab.emcon", "Strict EMCON");
            D("tab.emconTip", "Turns the radars of this unit off, and none can be turned on, even to engage a target. Radar directors that serve only guns keep working as silent optical directors.");
            D("tab.maxTurns", "Max-rate turns"); D("tab.maxTurnsTip", "The aircraft turns with all the load factor it has, from the chosen minimum speed up (the arrow), and banks as steeply as the turn needs. Where the game's Standing Orders carry the aircraft turn modes, they are set to Max rate while the switch is on. Press again to return what the unit had before.");
            D("tab.gTip", "Current load factor of the aircraft: + pulls up, - pushes down (G).");
            D("tab.turnsLvl0", "Limit: minimum speed {0} kt");
            D("tab.turnsLvl1", "Low: minimum speed {0} kt");
            D("tab.turnsLvl2", "Optimal: minimum speed {0} kt");
            D("tab.turnsLvl3", "High: minimum speed {0} kt");
            D("tab.turnsLvlTip", "Minimum speed for the extra maneuverability. Under it the aircraft turns as the game turns it by default (no speed loss).");


            D("tip.offline", "{0}: the system cannot be controlled."); D("st.searchLost", "Search sensor inoperable: {0}");
            D("chip.rules", "Standing Orders rules applied:"); D("chip.rulesNone", "no rule covers some of the weapons: {0}"); D("chip.rulesMore", "... and {0} more");
                                    D("so.title", "Standing Orders"); D("so.weapons", "WEAPONS"); D("so.none", "No weapons to show.");
            D("so.scope.0", "Taskforce"); D("so.scope.1", "Formation"); D("so.scope.2", "Unit");
            D("so.lvl.0", "Off"); D("so.lvl.1", "Free"); D("so.lvl.2", "Tight"); D("so.lvl.3", "Hold");
            D("so.changes", "Changes only"); D("so.everything", "Everything");
            D("so.available", "Available");
            D("so.absent", "not in this mission");
            D("so.modOn", "on"); D("so.modOff", "off");
            D("rule.layerOn", "Mod: {0} - on ({1}).");
            D("rule.layerOff", "Mod: {0} - off ({1}): on Tight only rules saying Always fire at aircraft.");
            D("rule.layerUnit", "set on this ship");
            D("rule.layerOption", "option");
            D("so.ruleNo1", "Rule {0} of the Standing Orders list.");
            D("so.ruleNos", "Rules {0} of the Standing Orders list.");
            D("so.ruleNo", "rule #{0}");
            D("so.ruleNone", "No rule of the list: no automatic fire (Never)."); D("so.ruleCannot", "This weapon class never fires at such targets by itself (only by order).");
            D("so.flagTip.all", "Units with this weapon:");
            D("so.flagTip.more", "and {0} more");
            D("so.viewTip.0", "Changes only: every rule set in this tab, also for weapons that are not in the present units (for example from another mission).");
            D("so.viewTip.1", "Available: all the weapons of the present units, set or not.");
            D("so.viewTip.2", "Everything: all the weapons of the present units and the rules of this tab for weapons that are not in them.");
                        D("so.hintShift", "Shift + click on the title of this section opens the table in a window of its own.");
            D("so.hintClick", "Left click: the window with all the variants of the cell - the levels, and the same levels in self-defence. Right click: reset to default. A circle in a group line sets all its ammunition types at once; the arrow opens the single types. A click on a domain heading ({8}) opens the window for the whole column, the arrow of the heading folds and unfolds its target categories, right click resets the whole column to the default.");
            D("so.lvlDesc.0", "{0}: the weapon does not fire by itself.");
            D("so.lvlDesc.1", "{1}: the weapon fires by itself only while its weapon status is {1}.");
            D("so.lvlDesc.2", "{2}: the weapon fires by itself while its weapon status is {2} or {1}.");
            D("so.lvlDesc.3", "{3}: the weapon fires by itself at any weapon status, even on {4}.");
            D("so.tipFor", "{0} against: {1}");
            D("so.tipSet", "Set in this tab.");
            D("so.tipAbove", "Not set in this tab: the level of the tab above applies.");
            D("so.tipRules", "Not set in any tab: the Standing Orders rules decide.");
            D("so.tipMixed", "Mixed - this circle covers several different settings:");
            D("so.tipMixedClick", "Left click: the window with all the variants, for all of them.\nRight click resets all of them to default.");
            D("so.tipClick", "Left click: the window with all the variants - the levels, and the same levels in self-defence.\nRight click: reset to default.");
            D("so.sdTag", "SD");
            D("so.sdDesc", "Self-defence: fires only at the unit's threats and attackers - the weapons in flight at it, an identified hostile attacking it right now; the ordinary contacts of the domain stay untouched.");
            D("so.srcSet", "set in this tab");
            D("so.srcAbove", "from the level above");
            D("so.srcRules", "by the rules of the game");
            D("so.more", "and {0} more");
            D("so.weaponsTip", "Weapon groups and their ammunition types. A click on a group opens its single types.");
            D("dom.tip.0", "Air targets: large, medium and small aircraft and helicopters.");
            D("dom.tip.1", "Weapons in flight: incoming anti-ship missiles and all other incoming weapons.");
            D("dom.tip.2", "Surface targets: ships and surfaced submarines.");
            D("dom.tip.3", "Submerged submarines and other underwater contacts (biologics).");
            D("dom.tip.4", "Land units.");
            D("tgt.0", "Large aircraft: aircraft marked as large or very large in the unit data, and heavy bombers.");
            D("tgt.1", "Medium aircraft: bombers, maritime patrol, AEW, ASW and transport aircraft that are not large.");
            D("tgt.2", "Small aircraft: all other aircraft (fighters, attack aircraft and so on).");
            D("tgt.3", "Helicopters: every helicopter.");
            D("tgt.4", "Incoming anti-ship missiles: a missile in flight whose main or secondary target type is anti-ship (ASuW). Includes SAMs that can also hit ships (SAM/ASuW).");
            D("tgt.5", "Other incoming weapons: every other weapon in flight - missiles without an anti-ship mode (pure anti-air, land-attack), torpedoes, bombs, rockets.");
            D("tgt.6", "Ships: surface ships and boats.");
            D("tgt.7", "Surfaced submarines: submarines that are not submerged.");
            D("so.hint", "Levels are the game's own settings for automatic engagement: how readily a weapon fires by itself. {0}: never. {1}: only while the weapon status is {1}. {2}: while the status is {2} or {1}. {3}: at any weapon status, even on {4}. A level is a rule of this tab: ammunition type x target category.");
            D("so.hintSd", "The shield is the self-defence modifier of a level (the picker window's right column): the level answers only the unit's threats and attackers. It is the game's own rule condition (only targets aiming at the unit) - the game enforces it itself, saves it with the doctrine and shows it in its rule list.");
            D("so.pk.title", "Set rules for {0}");
            D("so.pk.levels", "Fire at will");
            D("so.pk.sdHead", "Self-defence");
            D("so.pk.sdRow", "{0} - Self-defence");
            D("so.pk.sdTip", "Only the unit's threats and attackers - the weapons in flight at it, a hostile attacking it right now; the ordinary contacts stay untouched.");
            D("so.pk.headPlain", "Automatic fire by the weapon status: the weapon engages by itself any contact of the target category the rules allow.");
            D("so.pk.headSd", "The same levels with the shield: the weapon fires by itself only at the unit's threats and attackers - the ordinary contacts of the domain stay untouched.");
            D("so.pk.colWho", "all weapons");
            D("so.pk.colTip", "Click: set the fire rules of the whole column at once - every weapon of the tab against this domain. Right click: the whole column back to the default, as a right click on a chip does for one cell.");
            D("so.pk.colTip1", "Click: set the fire rules of the whole column at once - every weapon of the tab against this domain. Right click: the whole column back to the default, as a right click on a chip does for one cell.");
            D("so.pk.catTip", "Click: set the fire rules of the whole column at once - every weapon of the tab against this target category. Right click: the column back to the default, as a right click on a chip does for one cell.");
            D("so.pk.triTip", "Fold / unfold the domain's target categories.");
            D("so.pk.def", "Default");
            D("so.pk.apply", "Click: set it and close.");
            D("so.presets", "Presets:");
            D("so.presetDefault", "Default");
            D("so.presetDefaultBuiltIn", "built-in values");
            D("so.presetDefaultSaved", "saved over by you");
            D("so.presetHint", "Click: the presets. Choose one to apply it to this tab; the menu also saves the current settings into the shown preset, adds a new one, renames and deletes. \"{0}\" is always there: it cannot be renamed, deleting it brings back its built-in values. Presets are files next to the mod's settings.");
            D("so.presetSaveTo", "Save the current settings into \"{0}\"");
            D("so.presetNew", "Save as a new preset...");
            D("so.presetRename", "Rename \"{0}\"...");
            D("so.presetDelete", "Delete \"{0}\"");
            D("so.presetReset", "Back to the built-in values of \"{0}\"");
            D("so.presetSure", "Yes, sure");
            D("so.presetNameNew", "Name of the new preset (it gets the current settings of the table).");
            D("so.presetNameRename", "New name of the preset.");
            D("so.presetNameKeys", "Enter: OK, Esc: cancel.");
            D("so.presetNameBad", "This name cannot be used: it is empty, taken, or has characters a file name cannot have (\\ / : * ? \" < > |).");
            D("so.domTab", "Firing units: this table has the weapons of the units of this kind only, and what you set here is a rule for these firing units only.");
            D("lbl.Fire/UncoveredWeapons", "Weapons that no Standing Orders rule covers");
            D("pick.holdfire", "Hold Fire"); D("pick.autofree", "Auto-fire on Free"); D("pick.autotight", "Auto-fire on Tight"); D("pick.autohold", "Auto-fire on Hold");
            // ---- legend
            D("legend.dom", "AIR · MSL · SUR · SUB · LND - may the AI use the launcher by itself against aircraft, missiles and torpedoes, surface ships, submarines, land targets:");
            D("legend.chip", "Inner dot: what the launchers do at the unit's current weapons status - automatic fire (green), self-defence only (yellow, fires at the unit's threats and attackers) or nothing (empty), by the Standing Orders or by your override. Ring: green by the Standing Orders, grey off, yellow their self-defence (release: at Weapons Tight; beta: the cells with the shield), orange your override (self-defence included).");
            D("legend.ruleOn", "automatic, as the Standing Orders say");
            D("legend.ruleOff", "no automatic fire, as the Standing Orders say");
            D("legend.ruleSd", "self-defence by the Standing Orders (release: at Weapons Tight; beta: the cells with the shield): the launchers answer the unit's threats and attackers without your click");
            D("legend.sd", "self-defence only, your override - the launchers fire at the unit's threats and attackers, the other contacts stay untouched (a click sets it; right click returns to the Standing Orders)");
            D("legend.ovOn", "your override: automatic although the Standing Orders do not allow it");
            D("legend.ovOff", "your override: off although the Standing Orders allow it");
            D("legend.click", "Click: automatic fire -> self-defence -> off -> automatic fire (an override for the current weapons status only; it ends by itself when the Standing Orders come to say the same). Right click: back to the Standing Orders.");
            D("legend.clickBeta", "Click: automatic fire -> off -> automatic fire (an override for the current weapons status only; it ends by itself when the Standing Orders come to say the same). Right click: back to the Standing Orders.");


            D("legend.mixed", "mixed in the group");
            D("legend.manual", "Manual fire is never restricted. The switches are kept in the mission save.");
            D("legend.state", "State:");
            D("legend.ready", "ready");
            D("legend.engaging", "engaging - and its target (Track N)");
            D("legend.waiting", "reloading; sensors offline (none of its directors is on); waiting - queued behind the launcher's own target, or for a fire-control channel");
            D("legend.damaged", "damaged");
            D("legend.empty", "off / empty");
            D("legend.local", "At a weapon's name while it fires: the director aiming it (blue), or \"Local control\" (orange) - no working director, less accurate.");
            D("legend.fire", "Fire: pick the target on the map (on a launcher's row - that launcher fires); ▾ salvo and launch options; ■ cease fire; ↻ reload.");
            D("legend.channels", "T 2/6 · W 5/12: fire-control channels of the group's directors - targets tracked / guided weapons in flight at a time; amber when none is free. Point at it: the directors, with their reference.");
            D("legend.ammo", "AMMO: left / at the start (loaded and in the magazines).");
            // ---- settings window
            D("set.title", "Alternative Weapons Control - Settings");
            D("set.hint", "Point at a setting to see what it does.");
            D("set.cancel", "Cancel"); D("set.apply", "Apply"); D("set.ok", "OK");
            D("set.changed", "● changed, not applied yet   ↺ = back to the default");
            D("set.clean", "↺ = back to the default");
            D("set.search", "Search...");
            D("set.nothing", "Nothing found.");
            D("set.revertTab", "Take back the edits of this tab that are not applied yet");
            D("set.revertGroup", "Take back the edits of this group that are not applied yet");
            D("set.default", "default: {0}"); D("set.on", "on"); D("set.off", "off");
            D("set.gameOff", "game: off");
            D("set.gameVal", "game: {0}");
            D("set.gameVaried", "game: varied");
                        D("lang.default", "Default"); D("lang.caption", "Language");
            D("set.resetTip", "Back to the default");
            D("set.resizeTip", "Drag to resize");
            D("tabs.panel", "Weapons panel"); D("tabs.engagement", "Engagement"); D("tabs.ai", "Fixes"); D("tabs.guns", "Guns"); D("sub.targeting", "Targeting"); D("sub.accuracy", "Accuracy");
            D("tabs.debug", "Debug");             D("grp.panel", "Panel"); D("grp.samButton", "SAM readiness button"); D("grp.sam", "SAM"); D("grp.orders", "Orders");
            D("grp.fireControl", "Fire control"); D("grp.ships", "Ships"); D("grp.fighters", "Fighters"); D("grp.flightDeck", "Flight Deck"); D("grp.global", "Global"); D("grp.directors", "Directors"); D("grp.ammoFix", "Ammunition");
            D("grp.tightAir", "On Tight: engage hostile aircraft"); D("lbl.Fire/TightAirOwn", "On Tight by default: your and allied ships");
            D("grp.freeAir", "On Free: unidentified aircraft"); D("grp.targeting", "Target selection"); D("grp.diagnostics", "Diagnostics");             D("lbl.UI/ClickVolume", "Click sound volume");
            D("unit.UI/ClickVolume", "0..1 · 0 = no sound");
            D("lbl.UI/SamReadyButton", "SAM readiness button");
            D("lbl.UI/SamReadyMinutes", "SAM readiness limit");
            D("unit.UI/SamReadyMinutes", "1..60");
            D("lbl.UI/WeaponsTabGroundUnits", "Weapons tab for ground units");
            D("lbl.UI/WeaponsTabAircraft", "Weapons tab for aircraft and helicopters");
            D("lbl.UI/FireShowsZones", "Fire shows weapon arcs and range");
            D("lbl.UI/BottomPanelFire", "Bottom panel weapons act as Fire");
            D("lbl.UI/BottomPanelStatusColors", "Weapon status colours on the bottom panel");
            D("lbl.UI/SectionTargetTypes", "SAM group title lists other target types");
            D("lbl.FireControl/GunOneDirector", "Guns take one director");
            D("lbl.FireControl/GunChannelLimit", "Guns without a free channel: local control");
            D("lbl.Ships/SamAutoCharge", "Charge SAMs when aircraft approach");
            D("lbl.Ships/SamKeepLoaded", "Keep SAM missiles on the rails while hot");
            D("lbl.Ships/NoAutoTopUp", "No automatic reload of partly loaded rails");
            D("lbl.Fire/ClickMissilesUntilDestroyed", "Click on a target: missiles until destroyed");
            D("lbl.Fire/DualRoleRulesPerTarget", "Dual-role missiles: rules per target");
            D("lbl.Ships/LoadAnimationFix", "Load / unload animation fix");
            D("lbl.Ships/SamAutoChargeRange", "Aircraft distance to charge");
            D("lbl.Fire/EngageByPlotRelation", "Disable AI cheating"); D("lbl.Fire/SamTightNezOnly", "On Tight: fire only in no-escape zone"); D("lbl.Fire/UnknownAirMinKnots", "Engage unidentified aircraft faster than"); D("unit.Fire/UnknownAirMinKnots", "kn");
            D("lbl.Fire/UnknownAirMaxNm", "Engage unidentified aircraft closer than"); D("lbl.Fire/UnknownAirDefaultOwn", "On Free by default: your and allied ships");
            D("lbl.Fire/UnknownAirDefaultEnemy", "On Free by default: enemy AI ships");
            D("lbl.Ships/NoRbuSurfaceChase", "No chasing surface targets with ASW mortars");
            D("lbl.Ships/NoAirChase", "No chasing air targets"); D("lbl.Fire/KeepOrdersUnseenTarget", "Orders wait for an unseen target");
            D("lbl.Aircraft/GunsWhenMissilesOff", "Fighters: guns when missiles are off");
            D("lbl.Aircraft/KeepClickedAirTarget", "Fighters: keep a clicked air target");
            D("lbl.Aircraft/TurnBleedRateMax", "Max-rate turns: fastest speed loss");
            D("lbl.Guns/AimBeyondMaxRange", "Aim guns at targets beyond max range");
            D("lbl.Guns/EngageOutsideSector", "Engage targets outside the firing sector");
            D("lbl.Guns/RememberTargets", "Remember earlier targets");
            D("lbl.Guns/RerollAimError", "Unstick guns at long range");
            D("lbl.Guns/BigGunsLocalSolution", "Big guns build a solution without a director");
            D("lbl.Guns/PointFire", "Fire at a point of the map");
            D("lbl.Guns/BarrelScatter", "Scatter for every barrel of a turret");
            D("lbl.Guns/ClickEngagesAllGuns", "Click on a target: all guns");
            D("lbl.Guns/LocalControlKeepsFiring", "Local control: no spotting wait");
            D("lbl.Guns/MaxAccuracyMeters", "Maximum accuracy");
            D("unit.Guns/MaxAccuracyMeters", "m");
            D("lbl.Guns/AccuracyMultiplier", "Shell accuracy");
            D("lbl.Guns/FireControlAccuracy", "Aiming accuracy");
            D("unit.Guns/FireControlAccuracy", "x");
            D("unit.Guns/AccuracyMultiplier", "x");
            D("lbl.Guns/WeakDirectorsLift", "Weak directors boost");
            D("unit.Guns/WeakDirectorsLift", "%");
            D("lbl.Guns/StrictEmconOpticalShare", "Gun radar director on Strict EMCON: share of radar accuracy");
            D("unit.Guns/StrictEmconOpticalShare", "%");
            D("lbl.Guns/LocalControlGain", "Solution quality without a director");
            D("unit.Guns/LocalControlGain", "x");
            D("lbl.Guns/OpticalDirectorMinSolution", "Solution quality with optical directors");
            D("unit.Guns/OpticalDirectorMinSolution", "x");
            D("lbl.Guns/SolutionBuildSpeed", "Firing solution build speed"); D("unit.Guns/SolutionBuildSpeed", "x");
            D("lbl.Guns/LocalSolutionGrowth", "Solution build speed without a director"); D("unit.Guns/LocalSolutionGrowth", "%");
            D("lbl.Guns/ManeuverSolutionLoss", "Solution lost when the target manoeuvres"); D("unit.Guns/ManeuverSolutionLoss", "%");
            D("lbl.Guns/RadarDirectorMinSolution", "Solution quality with radar directors");
            D("unit.Guns/RadarDirectorMinSolution", "x");
            D("lbl.Guns/AmmunitionFixAccuracy", "Custom accuracy");
            D("lbl.Guns/AmmunitionFixPower", "Custom power");
            D("lbl.General/Debug", "Debug trace");
            D("lbl.Debug/StandingOrdersInMainMenu", "Standing Orders in the main menu");
            D("lbl.Debug/ScreenshotTabs", "Screenshot all tabs now"); D("btn.run", "Run");
            D("lbl.General/Language", "Language of the texts (empty = the game's)");
            D("unit.General/Language", "code, e.g. en, ru");
            D("menu.button", "Weapons Control");
            D("grp.aiming", "Aiming"); D("grp.gunTargets", "Targets");
            D("grp.ammoList", "Gun ammunition");
            D("ammo.note", "Accuracy: circular error probable, the radius in metres at maximum range within which shells land (smaller = more accurate). Power: warhead power. The values of the game are shown beside the fields; the arrow puts them back. ✕ removes a row from the table; the list below the table adds any other gun ammunition of the game. Applied to ammunition loaded after Apply (a mission start).");
            D("preset.title", "Directors preset"); D("preset.base", "Base"); D("preset.advanced", "Advanced"); D("preset.ww2", "WW2 Mod"); D("preset.custom", "custom values");
            D("preset.note", "Fills the director settings below (not the shell accuracy). Base: the game as it is. Advanced: weak directors made more accurate, guns without a director a little worse - fits the game and rule sets with weak directors. WW2 Mod: for the WW2 pack (weak directors): weak directors lifted a tenth of the way to the game's weakest director, guns without a director worse than directors, the firing solution builds at half speed. Apply to keep.");
            D("ammo.resetAll", "All to game values");
            D("ammo.restorePack", "All to mod values");
            D("ammo.colName", "Ammunition");
            D("ammo.add", "Add ammunition:");
            D("ammo.more", "...and {0} more: type to narrow the list");
            D("ammo.none", "No more gun ammunition.");
            D("ammo.removeTip", "Remove from the table (the game's values apply again)");
            D("ammo.colCep", "Accuracy (CEP), m");
            D("ammo.colPower", "Warhead power");
            D("ammo.sortName", "Sort: name");
            D("ammo.sortPower", "Sort: power");
            D("unit.x", "x"); D("unit.nm", "nm");
        }

        // ------------------------------------------------------------ access

        /// <summary>The text of a key in the current language (English when it is not translated).</summary>
        public static string T(string key)
        {
            Check();
            string v;
            if (_tr.TryGetValue(key, out v) && v.Length > 0) return v;
            return En.TryGetValue(key, out v) ? v : key;
        }

        /// <summary>The text with {0}, {1} ... filled in.</summary>
        public static string F(string key, params object[] a)
        {
            var s = T(key);
            try { return string.Format(CultureInfo.InvariantCulture, s, a); }
            catch { try { return string.Format(CultureInfo.InvariantCulture, En.ContainsKey(key) ? En[key] : key, a); } catch { return s; } }
        }

        /// <summary>The translation of a key if there is one, else the given (English) text; for texts that are not in the table (.cfg descriptions).</summary>
        public static string Or(string key, string fallback)
        {
            Check();
            string v;
            return _tr.TryGetValue(key, out v) && v.Length > 0 ? v : fallback;
        }

        /// <summary>Texts known only at run time (the .cfg descriptions): put in the table so that the files get them.</summary>
        public static void Register(string key, string en)
        {
            if (string.IsNullOrEmpty(key) || En.ContainsKey(key)) return;
            Keys.Add(key); En[key] = en ?? "";
            _filesDone = false;
        }

        public static string Language { get { Check(); return _lang; } }

        /// <summary>The language setting changed: the next text is read in the new language.</summary>
        public static void Refresh() { _checkedAt = -1; }

        /// <summary>Counts the loads of the texts: a text built from them is still the same while it does not change (the tab's tooltips).</summary>
        public static int Epoch;

        static bool _checking;

        static void Check()
        {
            if (_checking) return;
            int now = Environment.TickCount;
            if (_checkedAt >= 0 && now - _checkedAt < 1500 && _filesDone) return;
            _checking = true;
            try
            {
                _checkedAt = now;
                string forced = "";
                try { forced = (Forced() ?? "").Trim(); } catch { }
                string lang = forced.Length > 0 ? forced : GameLanguage();
                if (lang != _lang || _tr.Count == 0 && !_filesDone || forced != _forced)
                {
                    _lang = lang; _forced = forced;
                    _tr = Load(lang); Epoch++;
                }
                if (!_filesDone) { _filesDone = true; try { MakeFiles(); } catch (Exception e) { Trace("lang files: " + e.Message); } _tr = Load(_lang); Epoch++; }
            }
            catch (Exception e) { Trace("Loc: " + e.Message); }
            finally { _checking = false; }
        }

        // ------------------------------------------------------------ the game's language

        static Type _tHandler, _tSingleton;

        static string GameLanguage()
        {
            try
            {
                var asm = AwcPlugin.GameAssembly();
                if (asm == null) return _lang;
                if (_tHandler == null) { _tHandler = asm.GetType("SeaPower.LanguageResourceHandler"); _tSingleton = asm.GetType("SeaPower.Singleton`1"); }
                var inst = _tSingleton.MakeGenericType(_tHandler).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public).GetValue(null, null);
                if (inst == null) return _lang;
                var l = _tHandler.GetProperty("Language").GetValue(inst, null) as string;
                return string.IsNullOrEmpty(l) ? "en" : l;
            }
            catch { return _lang; }
        }

        /// <summary>The languages of the game: its config.ini [Languages] (code → name); English alone when it cannot be read.</summary>
        public static List<KeyValuePair<string, string>> GameLanguages()
        {
            var res = new List<KeyValuePair<string, string>>();
            try
            {
                var asm = AwcPlugin.GameAssembly();
                var utils = asm == null ? null : asm.GetType("SeaPower.Utils");
                MethodInfo open = null;
                if (utils != null)
                    foreach (var m in utils.GetMethods(BindingFlags.Static | BindingFlags.Public))
                    {
                        var p = m.GetParameters();
                        if (m.Name == "openIniFile" && p.Length == 4 && p[0].ParameterType == typeof(string) && p[1].ParameterType == typeof(string)) { open = m; break; }
                    }
                if (open != null)
                {
                    var ini = open.Invoke(null, new object[] { "", "/config.ini", false, false });
                    var d = ini == null ? null : ini.GetType().GetMethod("GetSectionKeyValues", new[] { typeof(string) }).Invoke(ini, new object[] { "Languages" }) as Dictionary<string, string>;
                    if (d != null)
                        foreach (var kv in d)
                            if (!string.IsNullOrEmpty(kv.Key) && !string.IsNullOrEmpty(kv.Value)) res.Add(new KeyValuePair<string, string>(kv.Key, kv.Value));
                }
            }
            catch (Exception e) { Trace("game languages: " + e.Message); }
            if (res.Count == 0) res.Add(new KeyValuePair<string, string>("en", "English"));
            return res;
        }

        // ------------------------------------------------------------ files

        static string _dir;

        public static string Dir
        {
            get
            {
                if (_dir == null)
                {
                    string p = "";
                    try { p = Path.GetDirectoryName(typeof(Loc).Assembly.Location) ?? ""; } catch { }
                    _dir = Path.Combine(p, "lang");
                }
                return _dir;
            }
        }

        static string Esc(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n"); }

        static string Unesc(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length) { char n = s[++i]; sb.Append(n == 'n' ? '\n' : n == 't' ? '\t' : n); }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static Dictionary<string, string> Load(string lang)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(lang) || lang.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) return d;
            var path = Path.Combine(Dir, lang + ".ini");
            try
            {
                if (!File.Exists(path)) return d;
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    var line = raw.TrimEnd('\r');
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    d[line.Substring(0, eq).Trim()] = Unesc(line.Substring(eq + 1).Trim());
                }
            }
            catch (Exception e) { Trace("lang " + lang + ": " + e.Message); }
            return d;
        }

        static void MakeFiles()
        {
            Directory.CreateDirectory(Dir);
            foreach (var l in GameLanguages()) Sync(l.Key, l.Value);
            Sync("en", "English");
            if (_lang != "en" && !File.Exists(Path.Combine(Dir, _lang + ".ini"))) Sync(_lang, _lang);
        }

        /// <summary>Creates the language file, or appends the keys it lacks.</summary>
        static void Sync(string code, string name)
        {
            if (code.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) return;
            var path = Path.Combine(Dir, code + ".ini");
            if (!File.Exists(path))
            {
                var sb = new StringBuilder();
                sb.AppendLine("; Alternative Weapons Control - texts, " + name + " (" + code + ")");
                sb.AppendLine("; key = text. Edit the text after '='. A line with no translation can stay English or be deleted.");
                sb.AppendLine("; \\n = line break; {0}, {1} ... are filled in by the mod - keep them.");
                sb.AppendLine("; The file is used when the game's language is '" + code + "' (or [General] Language in the .cfg).");
                sb.AppendLine();
                foreach (var k in Keys) sb.AppendLine(k + " = " + Esc(En[k]));
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                return;
            }
            var have = Load(code);
            var add = new StringBuilder();
            foreach (var k in Keys)
                if (!have.ContainsKey(k) && !HasKeyLine(path, k)) add.AppendLine(k + " = " + Esc(En[k]));
            if (add.Length > 0)
                File.AppendAllText(path, Environment.NewLine + "; --- new ---" + Environment.NewLine + add, new UTF8Encoding(false));
        }

        static HashSet<string> _lineCache; static string _lineCachePath;

        static bool HasKeyLine(string path, string key)
        {
            if (_lineCachePath != path)
            {
                _lineCachePath = path; _lineCache = new HashSet<string>(StringComparer.Ordinal);
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    var t = raw.TrimStart(';', '#', ' ');
                    int eq = t.IndexOf('=');
                    if (eq > 0) _lineCache.Add(t.Substring(0, eq).Trim());
                }
            }
            return _lineCache.Contains(key);
        }
    }
}
