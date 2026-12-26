// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// Alternative Weapons Control - Sea Power mod: a "Weapons" tab in the Unit Status window of ships and submarines.
    ///  - The unit's launchers by kind (SAM, anti-ship, guns, CIWS...), grouped by system, with state, target, ammunition and
    ///    fire-control channels; Fire (target on the map, salvo menu), cease fire and reload for a group, an ammunition or one launcher.
    ///  - Per launcher and target domain (air, missiles, surface, submarines, land) whether the AI may use it automatically,
    ///    merged with the unit's Standing Orders; kept in the mission save (WeaponsModel.cs, WeaponsAi.cs).
    ///  - Fire control: a launcher's own target waits for a free channel; guns take one director (GunOneDirector) and, optionally,
    ///    aim on local control without a free channel (GunChannelLimit).
    ///  - The tab button gets (i) with the legend and a gear for the settings window.
    /// Follows its tick in the game's Mods menu (Anchor Chain starts every mod folder): while it is off nothing is changed.
    /// No compile-time dependency on the game's assemblies: types and members are looked up by name.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public partial class AwcPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.rgreat.seapower.alternativeweaponscontrol";
        public const string PluginName = "Alternative Weapons Control";
        public const string PluginVersion = "2.2.0";

        public static readonly string BuildId = ReadBuildId();

        static AwcPlugin _inst;
        public static AwcPlugin Instance { get { return _inst; } }
        static volatile bool Enabled;                   // ticked in the game's Mods menu (always true for a BepInEx/plugins copy)
        static AwcPlugin Active { get { return Enabled ? _inst : null; } }
        static bool _debug;
        static string _traceFile;
        bool _patchTried;

        // ------------------------------------------------------------ settings
        public ConfigFile Cfg;
        internal static ConfigEntry<bool> _aamGuns, _keepClicked; internal ConfigEntry<string> _language; internal ConfigEntry<bool> _debugEntry, _gunChannels, _gunOneDirector, _noRbuSurfaceChase, _noAirChase;
        internal ConfigEntry<string> _secOrder;
        internal ConfigEntry<float> _clickVolume, _samMinutes, _samAutoRange, _gunMinError, _accuracyMult, _fcAccuracy, _weakBoost, _gainLocal, _emconOptical, _minSolOptical, _minSolRadar, _solSpeed, _solLoss, _localGrowth, _turnBleedMax;
        internal ConfigEntry<bool> _noTopUp, _clickRepeat, _autoRepeat, _dualRole, _ammoFixAcc, _ammoFixPower, _samTightNez, _plotHostile, _tabAir, _tabLand, _samButton, _zoneFire, _samAuto, _samKeep, _loadAnim, _gunAimBeyond, _engageOutside, _gunMemory, _gunReroll, _barrelScatter, _pointFire, _bigLocal, _clickAllGuns, _gunLocalFire, _bottomFire, _secTargets, _statusColors, _shortLaunch;
        public static string UserDir { get; private set; }

        /// <summary>The settings the window shows (in this order).</summary>
        internal readonly List<ConfigEntryBase> Entries = new List<ConfigEntryBase>();

        static string ReadBuildId()
        {
            try
            {
                foreach (AssemblyMetadataAttribute a in typeof(AwcPlugin).Assembly.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false))
                    if (a.Key == "Build") return a.Value;
            }
            catch { }
            return "unknown";
        }

        // Every trace line says that it is about a VIDEO GAME mod: a trace pasted into a chat in pieces still shows its context.
        const string TracePrefix = "[game] ";
        const string TraceHeader = "TRACE OF A VIDEO GAME MOD: Alternative Weapons Control for the computer game Sea Power (naval combat simulation). " +
                                   "Every unit, weapon, target, hit and event below is a simulated in-game object of the game; nothing here describes real events or real weapons. " +
                                   "Short forms: WF = game mode Weapons Free, WT = game mode Weapons Tight, msl = missile, trp = torpedo, wpn = weapon, tgt = target. Units are written as [id] and weapon types as W<n>; the line \"dict ... = name\" gives the name once, where it first appears.";

        // The trace is pasted into chats: blunt words are replaced by neutral game-UI wording (whole words only, so identifiers such as AttackTask stay as they are).
        static readonly Dictionary<string, string> _neutral = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "destroy", "remove" }, { "destroyed", "removed" }, { "destroys", "removes" }, { "kill", "remove" }, { "killed", "removed" }, { "dead", "inactive" },
            { "sink", "go down" }, { "sinks", "goes down" }, { "sunk", "gone" }, { "wreck", "remains" },
            { "hit", "contact" }, { "hits", "contacts" }, { "damage", "degradation" }, { "damaged", "degraded" },
            { "enemy", "opposing" }, { "hostile", "opposing" }, { "attack", "engage" }, { "attacks", "engages" }, { "attacking", "engaging" },
            { "shot", "launch" }, { "shots", "launches" }, { "shell", "round" }, { "shells", "rounds" }, { "warhead", "payload" }, { "warheads", "payloads" },
            { "missile", "msl" }, { "missiles", "msls" }, { "torpedo", "trp" }, { "torpedoes", "trps" }, { "weapon", "wpn" }, { "weapons", "wpns" }, { "target", "tgt" }, { "targets", "tgts" },
            { "explosion", "effect" }, { "explode", "end" }, { "combat", "game scenario" }, { "war", "game" }, { "shoot", "fire" }, { "shooter", "launcher" }
        };
        static readonly System.Text.RegularExpressions.Regex _neutralRx = new System.Text.RegularExpressions.Regex(@"\b[A-Za-z]+\b", System.Text.RegularExpressions.RegexOptions.Compiled);
        static readonly System.Text.RegularExpressions.Regex _modesRx = new System.Text.RegularExpressions.Regex(@"\bWeapons (Free|Tight)\b", System.Text.RegularExpressions.RegexOptions.Compiled);
        static string Neutral(string msg)
        {
            try
            {
                if (msg.StartsWith(PluginName, StringComparison.Ordinal)) return msg;
                msg = _modesRx.Replace(msg, m => m.Groups[1].Value == "Free" ? "WF" : "WT");
                return _neutralRx.Replace(msg, m =>
                {
                    string r;
                    if (!_neutral.TryGetValue(m.Value, out r)) return m.Value;
                    if (m.Value.Length > 1 && char.IsUpper(m.Value[0])) return char.ToUpperInvariant(r[0]) + r.Substring(1);
                    return r;
                });
            }
            catch { return msg; }
        }

        // Volume: the same text (after the neutral wording) as the previous line, or as one of the last lines within 5 s of game-independent real time, is not written again;
        // the next different line of that kind gets "(+N repeats)". The clock is HH:mm:ss.fff and the line prefix is short.
        static string _lastTrace; static int _lastTraceRepeats; static readonly Dictionary<string, float> _recentTrace = new Dictionary<string, float>();
        // Classifiers: units are written as [id] and weapon names as W<n>; the full name is printed once, on its first appearance ("dict ..." lines), so a trace reads like a table with a legend.
        static readonly Dictionary<string, int> _wpnIds = new Dictionary<string, int>();
        static readonly HashSet<string> _unitSeen = new HashSet<string>();
        static string WpnTag(string name)
        {
            if (!_debug || string.IsNullOrEmpty(name)) return name;
            int n;
            if (!_wpnIds.TryGetValue(name, out n)) { n = _wpnIds.Count + 1; _wpnIds[name] = n; Trace("dict W" + n + " = " + name); }
            return "W" + n;
        }
        // the same name as the Weapons tab shows (DisplayName), so one weapon type has one tag in every line; the internal system name only when there is none
        static string SysName(object ws) { string n = null; try { n = R.S(R.Rv(R.P(ws, "DisplayName"))); } catch { } if (string.IsNullOrEmpty(n)) { try { n = R.S(R.F(ws, "_systemName")); } catch { } } return WpnTag(n); }
        static string UidName(object o)
        {
            string full = null;
            try { full = R.S(R.Call(o, "getUIDAndName")); } catch { }
            if (!_debug || string.IsNullOrEmpty(full)) return full;
            int e = full.IndexOf(']');
            if (full.Length < 3 || full[0] != '[' || e < 2) return full;
            string id = full.Substring(0, e + 1);
            if (_unitSeen.Add(full)) Trace("dict " + id + " = " + full.Substring(e + 1).Trim());
            return id;
        }

        static void Trace(string msg)
        {
            if (!_debug) return;
            try
            {
                string t = Neutral(msg);
                float now = UnityEngine.Time.realtimeSinceStartup, at;
                if (t == _lastTrace || (_recentTrace.TryGetValue(t, out at) && now - at < 5f)) { _lastTraceRepeats++; _recentTrace[t] = now; _lastTrace = t; return; }
                if (_recentTrace.Count > 500) _recentTrace.Clear();
                _recentTrace[t] = now; _lastTrace = t;
                string rep = _lastTraceRepeats > 0 ? "(+" + _lastTraceRepeats + " repeats skipped) " : "";
                _lastTraceRepeats = 0;
                File.AppendAllText(_traceFile, DateTime.Now.ToString("HH:mm:ss.fff") + " " + TracePrefix + rep + t + Environment.NewLine);
            }
            catch { }
        }

        // A trace line that repeats (the same key) is written once per `sec` seconds of real time: the selector and the demand test run many times a second.
        static readonly Dictionary<string, float> _traceAt = new Dictionary<string, float>();
        static void TraceLimited(string key, float sec, string msg) { if (TraceDue(key, sec)) Trace(msg); }

        // An always-on log line (the BepInEx log, LogOutput.log), rate limited by key: the fire-control diagnostics that must be readable without the debug switch.
        static readonly Dictionary<string, float> _logAt = new Dictionary<string, float>();
        static void TraceLog(string key, float sec, string msg)
        {
            float now = UnityEngine.Time.realtimeSinceStartup, last;
            if (_logAt.TryGetValue(key, out last) && now - last < sec) return;
            if (_logAt.Count > 500) _logAt.Clear();
            _logAt[key] = now;
            Say("[AWC] " + Neutral(msg));
        }

        /// <summary>True (and the key is stamped) when a limited trace line with this key is due: ask it BEFORE building the message of a line in a hot path.</summary>
        static bool TraceDue(string key, float sec)
        {
            if (!_debug) return false;
            float now = UnityEngine.Time.realtimeSinceStartup, last;
            if (_traceAt.TryGetValue(key, out last) && now - last < sec) return false;
            if (_traceAt.Count > 2000) _traceAt.Clear();
            _traceAt[key] = now;
            return true;
        }

        void Verbose(string msg) { Trace(msg); }   // details go to the trace only
        static void Say(string msg) { if (_inst != null) _inst.Logger.LogInfo(msg); Trace(msg); }   // startup diagnostics: BepInEx log + trace
        static void Warn(string msg) { if (_inst != null) _inst.Logger.LogWarning(msg); Trace("WARN " + msg); }

        static HarmonyMethod Hm(string name)
        {
            var m = typeof(AwcPlugin).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null) throw new MissingMethodException("AwcPlugin." + name + " (patch method of the mod) not found");
            return new HarmonyMethod(m);
        }

        /// <summary>One patch: a missing game member or a failing Harmony call is reported by name (type.member) and does not stop the other patches.</summary>
        static void PatchOne(Harmony harmony, MethodBase target, string what, string prefix = null, string postfix = null, string finalizer = null)
        {
            if (target == null) { Warn(what + " not found in the game: the feature that needs it is off"); return; }
            try { harmony.Patch(target, prefix: prefix == null ? null : Hm(prefix), postfix: postfix == null ? null : Hm(postfix), finalizer: finalizer == null ? null : Hm(finalizer)); }
            catch (Exception e) { Warn("patching " + what + " failed: " + e.Message); }
        }

        internal static Assembly GameAssembly()
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == "Seapower-Scripts") return a;
            return null;
        }

        static int Count(object c) { var col = c as ICollection; return col == null ? 0 : col.Count; }

        /// <summary>
        /// The settings file: Sea Power_Data/StreamingAssets/user/AlternativeWeaponsControl/AlternativeWeaponsControl.cfg,
        /// as Alternative Damage Model keeps its own (BepInEx/config when that folder cannot be used).
        /// </summary>
        void OpenSettingsFile()
        {
            try
            {
                UserDir = Path.Combine(Path.Combine(UnityEngine.Application.streamingAssetsPath, "user"), "AlternativeWeaponsControl");
                Directory.CreateDirectory(UserDir);
                Cfg = new ConfigFile(Path.Combine(UserDir, "AlternativeWeaponsControl.cfg"), true);
            }
            catch (Exception e)
            {
                Logger.LogWarning("Settings in StreamingAssets/user not available (" + e.Message + "); BepInEx/config is used.");
                Cfg = Config;
                UserDir = Paths.ConfigPath;
            }
            // From here on the file keeps only the settings changed away from the defaults: an update of the defaults
            // reaches every player who has not edited the setting themselves (the patch of ConfigFile.Save, CleanConfig.cs).
            CleanConfig.Install(Cfg, Say, Warn);
        }

        void Awake()
        {
            _inst = this;
            OpenSettingsFile();
            _clickVolume = Cfg.Bind("UI", "ClickVolume", 0.5f,
                "Volume of the click of the tab's buttons and switches, 0..1 (0 = no sound; the game's own buttons make none).");
            _gunOneDirector = Cfg.Bind("FireControl", "GunOneDirector", true,
                "A gun opening fire takes a target channel on ONE of its directors (the one already tracking its target, or the best free " +
                "one), not on all of them as in the game - so the other directors stay free for other guns and for missiles sharing them " +
                "(e.g. Mk92 + STIR on the Adelaide, Top Bow + Four Eyes on the Sverdlov).");
            _gunChannels = Cfg.Bind("FireControl", "GunChannelLimit", true,
                "A gun whose directors have no free target channel for its target aims on local control (the game's penalty when no " +
                "director works: lower solution gain, larger error in the dark) until a channel frees. Off = as in the game: a gun aims " +
                "with its best working director however many targets that director already tracks.");
            _samButton = Cfg.Bind("UI", "SamReadyButton", true,
                "A readiness button on the rows of launchers that warm up before firing (SAM): click = load the missiles now, click again = put them away.");
            _samMinutes = Cfg.Bind("UI", "SamReadyMinutes", 15f,
                "Minutes the launcher stays ready after the button, if it is not used: then the missiles are put away.");
            _samAuto = Cfg.Bind("Ships", "SamAutoCharge", true,
                "Units (the enemy's too) charge their SAM launchers (missiles onto the rails) when an unknown or hostile aircraft comes closer than the " +
                "range below. Only the contacts the unit itself knows count (its own sensors, and the datalink where the game lets the unit use it). " +
                "Off = the game's own warm-up, which starts when the crew has assessed a hostile target.");
            _samKeep = Cfg.Bind("Ships", "SamKeepLoaded", true,
                "A charged (hot) launcher keeps the missiles on its rails after a launch: the game unloads them into the magazine " +
                "when the launcher has been idle for a while (a second missile 'disappears' after the first shot). Off = as in the game.");
            _noTopUp = Cfg.Bind("Ships", "NoAutoTopUp", true,
                "A launcher of yours with a free rail does not reload it by itself (the game does after a launch, or when an order has been waiting for a few seconds: the rails go down, " +
                "the missile is loaded, the rails come up again). Reloading is done by the Reload button of the Weapons tab. Off = as in the game.");
            _clickRepeat = Cfg.Bind("Fire", "ClickMissilesUntilDestroyed", true,
                "A right click on a target with your own ship, submarine or ground unit selected: the missiles keep firing at it until it is destroyed, the way the guns do. " +
                "The game orders one salvo (one missile) and the order is over. Here the next missile goes when the earlier ones are gone (a missile in flight at the target is waited for) " +
                "and the target is alive; it ends on Cease fire, with a new click, or when no missile could be given the order for a minute. Off = as in the game.");
            _autoRepeat = Cfg.Bind("Fire", "AutoMissilesUntilDestroyed", true,
                "The automatic missile engagements of your ships, submarines and ground units keep going like the guns' own: the unit fires the next missile at the target it has engaged by itself " +
                "while the target is alive and ammunition is left. The game's AI orders one salvo and then waits (its damage assessment counts a missile that misses and flies on for minutes, " +
                "so the fire can stall after the first shot). Weapons Tight and Hold are respected: the continuation goes on there only where the Standing Orders or a chip switched on allows the launcher. " +
                "Anti-ship, land attack and ASW missiles; the player's units only. Off = as in the game.");
            _dualRole = Cfg.Bind("Fire", "DualRoleRulesPerTarget", true,
                "A missile with two roles (e.g. URK-5: anti-ship, and anti-submarine as its second role) belongs to one weapon class in the Standing Orders: the class of its first role. Against targets of its second role no rule can apply, so it never fires at them by itself. Here it also belongs to the class of its second role: against surface ships it follows the anti-ship missile rules, against submarines the ASW missile rules. Off = as in the game.");
            _loadAnim = Cfg.Bind("Ships", "LoadAnimationFix", true,
                "Missiles and depth charges move on load and unload even when the ammunition file has no position data under the launcher's " +
                "exact system name (e.g. the FQF-1200 mortar with RBU1000 data): the nearest matching entry is used.");
            _samAutoRange = Cfg.Bind("Ships", "SamAutoChargeRange", 30f, "Distance (nm) of an approaching unknown or hostile aircraft (its range to the ship is shrinking) that charges the SAM launchers.");
            _noRbuSurfaceChase = Cfg.Bind("Ships", "NoRbuSurfaceChase", true,
                "A ship attacking a surface target with ASW mortars (RBU) does not run after it to get into the mortars' range - " +
                "it keeps its course and fires once the target comes into range. All ships, the enemy's too.");
            _aamGuns = Cfg.Bind("Aircraft", "GunsWhenMissilesOff", true,
                "An aircraft of the player whose air-to-air missiles are all turned off (the Weapons tab's circles, the Standing Orders) counts for the game's AI as one without " +
                "air-to-air missiles: it pursues the target and opens fire with the cannon. Without it the AI still waits for a missile shot it may not take.");
            _keepClicked = Cfg.Bind("Aircraft", "KeepClickedAirTarget", true,
                "The game before 0.9.3 beta drops an air target that the player ordered an aircraft to attack with a click as soon as the target is out of reach and the aircraft is not closing in: " +
                "the order vanishes by itself. With this on the aircraft keeps the clicked target until it is destroyed or the player cancels.");
            _turnBleedMax = Cfg.Bind("Aircraft", "TurnBleedRateMax", 2f,
                "Max-rate turns: the fastest speed loss (% of the aircraft's current speed per second) the extra maneuverability may cost. While an aircraft with the switch on loses speed faster, the lifted turn command is " +
                "scaled back by the share of the excess, so the speed lasts through the turn instead of being dumped in seconds; the turn still pulls as hard as that loss allows. The percent scales with the airframe: " +
                "the same 2 lets a 300 m/s fighter bleed 6 m/s per second and a 120 m/s aircraft 2.4. Nothing is scaled below the chosen minimum speed of the menu, and 100 or more means no limit.");
            _shortLaunch = Cfg.Bind("Aircraft", "ShortAmmoLaunches", true,
                "The Flight Deck window's Ready and Launch work even when the ship lacks the ammunition of the chosen loadout (the game refuses: \"Unable to launch, no ammunition\"). The click opens a warning that names " +
                "every ammunition type the ship is short of (what the loadout needs for the launch, what the ship holds, the per-aircraft count); the acknowledge button sends the aircraft anyway, armed as the loadout says, " +
                "and the ship's ammunition counters go short with it. Off = as in the game: no ammunition, no launch.");
            _keepUnseen = Cfg.Bind("Fire", "KeepOrdersUnseenTarget", true,
                "With the game's option Require vision to engage: your orders at an air target are not cancelled while the target is not seen (by the ship or by the launcher's " +
                "search sensors) - they wait, the launcher stays ready, and fire when the target is seen. The game's automatic engagements keep the game's rule.");
            _noAirChase = Cfg.Bind("Ships", "NoAirChase", true,
                "A ship does not run after aircraft and missiles to get them into the range of its weapons - it keeps its course " +
                "and fires once they come into range. All ships, the enemy's too.");
            _tabLand = Cfg.Bind("UI", "WeaponsTabGroundUnits", true, "The Weapons tab for ground vehicles and land installations (the units with guns / launchers of their own).");
            _tabAir = Cfg.Bind("UI", "WeaponsTabAircraft", true, "The Weapons tab for aircraft and helicopters (their weapons on the hardpoints: one group, a Fire for each ammunition type, switches by target type).");
            _secOrder = Cfg.Bind("UI", "SectionOrder", "SAM,GUNS,ANTI-SHIP,ASW", "The order of the groups of the Weapons tab (drag a group's title to change it): names separated by commas; the sections not named follow in the usual order. Empty = the usual order (SAM, ANTI-SHIP, LAND ATTACK, ASW, GUNS, CIWS, OTHER, STORES).");
            _freeAirKnots = Cfg.Bind("Fire", "UnknownAirMinKnots", 500f,
                "Speed (knots) above which an unidentified aircraft coming towards the ship (within the distance of UnknownAirMaxNm) is engaged by the Weapons tab's \"On Free: engage unidentified aircraft\". " +
                "Airliners of the game cruise at about 460-480 knots and reach 560 at most.");
            _freeAirNm = Cfg.Bind("Fire", "UnknownAirMaxNm", 20f, "Distance (nm) within which an unidentified fast aircraft coming towards the ship is engaged by the Weapons tab's \"On Free: engage unidentified aircraft\".");
            _plotHostile = Cfg.Bind("Fire", "EngageByPlotRelation", true,
                "The game's AI takes a contact for a target only if it is hostile on the plot AND its true side is hostile too. The true side is what the player cannot know, so a contact the player marked hostile (e.g. a neutral airliner) is never engaged by the player's ships on Free. On: the player's ships go by the plot only - the contacts marked hostile are engaged, the true side is ignored (no cheating). Off = as in the game.");
            _samTightNez = Cfg.Bind("Fire", "SamTightNezOnly", false,
                "SAM: only engage aircraft in the no-escape zone at Weapons Tight. On: the automatic fire of your ships' surface-to-air missiles on Weapons Tight waits until an aircraft is inside the no-escape zone of the missile (the distance within which the aircraft cannot get away from it, as the game counts it for the map and the tooltip), instead of firing at the missile's maximum range. Orders given by the player and Weapons Free are not affected. Off = as in the game.");
            _tightAirOwn = Cfg.Bind("Fire", "TightAirOwn", true, "Game beta: your and allied ships on Weapons Tight also engage hostile aircraft and helicopters, whatever the Standing Orders rules say (the Weapons tab's switch \"On Tight: engage hostile aircraft\" set on a unit overrides it; the rules themselves are not changed). Off: the rules decide.");
            _freeAirOwn = Cfg.Bind("Fire", "UnknownAirDefaultOwn", false, "The starting state of the Weapons tab's \"On Free: engage unidentified aircraft\" for your ships and your allies' ships (a switch set on a unit is kept with it).");
            _freeAirEnemy = Cfg.Bind("Fire", "UnknownAirDefaultEnemy", true, "The same for the enemy's AI ships (their AI engages such aircraft by itself).");
            _zoneFire = Cfg.Bind("UI", "FireShowsZones", true,
                "While the target is being picked after Fire, the firing arcs and range of the weapons are shown on the map and in 3D " +
                "(as the game does with Alt held over a weapon in the unit's status line).");
            _secTargets = Cfg.Bind("UI", "SectionTargetTypes", false,
                "A SAM group's title on the Weapons tab also lists the other target types of the SAM ammunition: SAM/ANTI-SHIP (a SAM that can also hit ships). The other target types of non-SAM missiles (ANTI-SHIP/ASW: a missile that hits ships and submarines) are always listed.");
            _bottomFire = Cfg.Bind("UI", "BottomPanelFire", true,
                "A click on a weapon of the panel at the bottom of the screen works like the Fire button of the Weapons tab: the weapons' firing arcs and range are shown in red on the map and in 3D and the game's red range circle is hidden. Needs 'Fire shows weapon arcs and range'.");
            _statusColors = Cfg.Bind("UI", "BottomPanelStatusColors", true,
                "Colours the weapons of the panel at the bottom of the screen by the state of their systems: all working - the game's colour, some of that type inoperable - amber, all of them inoperable - red, none inoperable but some switched off by the mission or empty - grey. The weapon's tooltip shows the lines of its systems with the states of the Weapons tab in its words and colours: ready - green, engaging - blue, reloading or waiting (an order in the queue, the warm-up of a SAM launcher) - amber, damaged or sensors lost - red, switched off, empty or sensors off - grey; the target after an arrow. One setting with Alternative Damage Model (the same panel).");
            Rgreat.Hub.StatusPanel.JoinSetting(_statusColors.Value, v => { _statusColors.Value = v; });   // one setting with Alternative Damage Model
            _gunAimBeyond = Cfg.Bind("Guns", "AimBeyondMaxRange", true,
                "The player's guns, CIWS and machine guns turn and elevate towards a target beyond their maximum range (up to 1.5 x the range, at least 5 nm) " +
                "or outside their firing sector (as far as the sector allows) without firing. A free gun of your unit also trains at the target another of its guns " +
                "is engaging (aircraft included) - the vanilla game moves only the gun that owns the order. Off = as in the game: the turret stays still until the target is in range and in the sector.");
            _engageOutside = Cfg.Bind("Guns", "EngageOutsideSector", true,
                "Many big weapons (battleship and cruiser guns, some CIWS) have EngageOnlyInsideArc=True in the game: they are never given a target outside their firing sector. " +
                "On = this restriction is ignored; the weapon takes such a target and turns to the nearest edge of its sector (and does not fire until the target is inside). Applied to units loaded after the change (a mission start). Works together with the option above.");
            _gunMemory = Cfg.Bind("Guns", "RememberTargets", true,
                "A new order to fire makes the guns switch to the new target as before, but the earlier targets are not forgotten: a gun that cannot reach the new target " +
                "(out of range or outside its firing sector) goes on with the newest earlier target it can reach, and returns to the newest one when it can. Cease fire clears the list. Off = as in the game: every new order replaces the old one.");
            _gunReroll = Cfg.Bind("Guns", "RerollAimError", true,
                "The game adds a random fire-control error to the aim point of every gun and keeps it until the gun has fired. Near the maximum range that error can push the aim point beyond the gun's firing table: the gun then has no solution, " +
                "does not even turn, and never fires because the error is only redrawn after a shot - a turret stays idle for minutes while its neighbours shoot. On = such a gun draws a new error at once (only if the target itself can be hit). Off = as in the game. The player's guns only.");
            _barrelScatter = Cfg.Bind("Guns", "BarrelScatter", true,
                "The game draws the scatter of the shells once per salvo and gives it to every barrel of the mount, so the shells of a twin or triple turret fly exactly parallel and land in a line, hit or miss together. " +
                "On = each barrel after the first draws its own shell scatter (the same scatter as the game's, around the same aim point). Off = as in the game. Surface targets, naval guns of all ships.");
            _pointFire = Cfg.Bind("Guns", "PointFire", true,
                "The game fires guns only at objects: a click on the empty map while a gun is being targeted says 'target required'. On = a right click on the map puts an invisible decoy unit on that point and the guns engage it as an ordinary target " +
                "(the decoy is removed when no gun has an order on it). Off = as in the game. The player's naval guns.");
            _bigLocal = Cfg.Bind("Guns", "BigGunsLocalSolution", true,
                "A gun whose director is destroyed or off keeps its firing solution at 0 for ever in the game (it only follows the best working sensor), so it shoots with the full local-control error. Big turrets have local control and their own rangefinders. " +
                "On = a naval gun with a shell heavier than 2 kg (about 50 mm and more) and no working director builds its firing solution itself, as a gun without sensors does (its aiming gain stays that of local control: worse than a director). Smaller guns stay as in the game. Off = as in the game.");
            _clickAllGuns = Cfg.Bind("Guns", "ClickEngagesAllGuns", true,
                "A right click on a hostile contact with your own ship selected makes the game order ONE gun ammunition - the one with the longest range that has a usable gun at that moment " +
                "(a gun whose director is destroyed or that is reloading does not count, so its calibre is skipped). On = every gun ammunition of the ship that can reach the target (range only, the firing sector does not matter) gets the order. " +
                "Off = as in the game. The player's ships only.");
            _gunLocalFire = Cfg.Bind("Guns", "LocalControlKeepsFiring", true,
                "A gun without a working director (destroyed, switched off, or none) aims on local control. The game then holds every next shot until the previous shell has landed (spotting fire: " +
                "one shell per time of flight, 30-60 s at long range) while the gun's fire-control solution is below 95 %; with a destroyed director the solution stays at 0, so such a gun fires very rarely. " +
                "On = no such wait: a gun on local control fires at its normal rate (its accuracy stays poor, as in the game). Off = as in the game. The player's guns only.");
            _gunMinError = Cfg.Bind("Guns", "MaxAccuracyMeters", 5f,
                "Best (maximum) accuracy of guns against surface targets, in metres: the floor of the fire-control range error. The game uses about 40 m, so at close range " +
                "(up to ~1.4 nm) guns are relatively less accurate than at medium range. The scaling with distance (1.5 % of range) stays. " +
                "Set about 40 for the game's behaviour.");
            _accuracyMult = Cfg.Bind("Guns", "AccuracyMultiplier", 1f,
                "How accurate the shells themselves are: the scatter of the shells around the aim point is divided by this number, so 2 = half the scatter (twice as accurate), 0.5 = twice the scatter, 1 = as in the game. Values of the author's pack and your own values in the Ammunition table below replace the result as they are. Takes effect from the next mission start.");
            _fcAccuracy = Cfg.Bind("Guns", "FireControlAccuracy", 1f,
                "How accurately guns aim at surface targets, all guns: the aiming error of every salvo is divided by this number (2 = half the error, 1 = as in the game). It comes on top of everything the game already counts (the director, light, crew, how well the aim is locked). The scatter of the shells themselves is a different thing: see the shell accuracy above. Takes effect at once.");
            _weakBoost = Cfg.Bind("Guns", "WeakDirectorsLift", 50f,
                "How much of the gap between a very weak director and the weakest director of the game is closed, in percent. The weakest director of the game has an accuracy of 0.75 (the game calls it gain); some rule sets (e.g. WW2 packs) have directors of 0.1-0.6, and even a good one of them aims far worse than the game's own. A director below 0.75 gets its accuracy raised by this share of the difference to 0.75 (50 = halfway: 0.35 becomes 0.55); its minimum solution grows by the same factor. A better director has smaller aiming errors, builds the firing solution (the Solution % of the gun) faster and makes the guns wait for splashes less. Directors of 0.75 and more are not touched. 0 = as the directors are, 100 = all weak directors as good as the game's weakest. Takes effect at once.");
            _gainLocal = Cfg.Bind("Guns", "LocalControlGain", 0.75f,
                "Accuracy of guns without a working director (the gun crew aims by themselves; the game calls it gain): the higher, the smaller the aiming errors. The game's own value is 0.6, better than most directors of rule sets with weak directors; this is a multiplier of it. 1 = the game's value. Takes effect at once.");
            _emconOptical = Cfg.Bind("Guns", "StrictEmconOpticalShare", 50f,
                "Strict EMCON, gun directors that have a radar (a gun-only station: it serves guns and nothing else). Under Strict EMCON such a station is not switched off: it keeps working as a purely optical director and does not radiate (the enemy's ESM does not hear it). Its accuracy (the game calls it gain) becomes a point between the accuracy of the guns' own crew without a director (the local control, see LocalControlGain) and its own radar accuracy: this percent of the way from the first to the second. 50 = halfway; 0 = as good as no director; 100 = as accurate as the radar. An optical director does not follow shells in flight (it sees only the splashes), and it works by the rules of optics: at night it is as poor as any optical director, and in the dark the splashes are not seen either. It takes a target only within the range a purely optical sensor would see it at (target size, light, weather, horizon); beyond it the gun uses another director, or local control. A director that also guides missiles (illumination, radio command) is a radar to the end and is switched off as before. Takes effect at once.");
            _solSpeed = Cfg.Bind("Guns", "SolutionBuildSpeed", 1f,
                "How fast guns build their firing solution (the Solution % of the gun: how well the gun has locked on the target's course and speed; a higher solution means smaller aiming errors from the target's movement and fewer waits for splashes). This is a multiplier of the speed only - the accuracy of the director does not change. It applies to directors and to guns without a director. 1 = as the game; 0.3 = three times slower. A turn or a speed change of the target still costs the same part of the solution, so with a low speed a maneuvering target keeps the solution low. Takes effect at once.");
            _solLoss = Cfg.Bind("Guns", "ManeuverSolutionLoss", 10f,
                "How much of the firing solution a gun loses at each check (every 2 s) when the target's course changed by more than 4 degrees and/or its speed by more than 4 knots: this percent of the CURRENT solution, once for the course and once for the speed. " +
                "The game takes a fixed 0.1 (10 points) each, however high or low the solution is, so a gun with a low solution cannot grow it against a manoeuvring target at all. 0 = the game's fixed 0.1. Applies to directors and to guns without a director.");
            _localGrowth = Cfg.Bind("Guns", "LocalSolutionGrowth", 75f,
                "How fast a big gun with no working director (see Big guns build a solution without a director) builds its own firing solution, as a percent of the growth speed of the BEST director it has (the strongest of its associated sensors, working or not: gain x crew x light). " +
                "The game's gun without any sensor builds it at the crew speed alone, which is faster than a weak director (gain 0.3-0.5) and so makes a lost director an advantage. 75 = three quarters of the director's speed. A gun with no associated sensor at all uses the AVERAGE director of all units in the mission (the same percent of it), so it is not faster than a director either.");
            _minSolOptical = Cfg.Bind("Guns", "OpticalDirectorMinSolution", 1f,
                "Minimum firing solution with an optical director: the solution (how well the gun has locked on the target's course and speed, shown as Solution % of the gun, 0..1) never falls below this level and starts from it, so the guns hit sooner after they open fire and wait for splashes less. This is a multiplier of the director's own minimum (the sensor ini key FCMinSolution); 1 = as the director is.");
            _minSolRadar = Cfg.Bind("Guns", "RadarDirectorMinSolution", 1f,
                "Minimum firing solution with a radar director: the solution (how well the gun has locked on the target's course and speed, shown as Solution % of the gun, 0..1) never falls below this level and starts from it, so the guns hit sooner after they open fire and wait for splashes less. This is a multiplier of the director's own minimum (the sensor ini key FCMinSolution); 1 = as the director is.");
            _ammoFixAcc = Cfg.Bind("Guns", "AmmunitionFixAccuracy", false,
                "The accuracy (circular error probable) of gun ammunition is taken from the author's pack (ammunition_fix.txt in the mod folder) and from the values you set in the Accuracy column of the table; any other gun ammunition of the game can be added to the table, or a row removed. Off = the game's own accuracy. The power column and its switch are separate. Applied to ammunition loaded after Apply (a mission start).");
            _ammoFixPower = Cfg.Bind("Guns", "AmmunitionFixPower", false,
                "The warhead power of gun ammunition is taken from the author's pack (ammunition_fix.txt in the mod folder) and from the values you set in the Power column of the table; any other gun ammunition of the game can be added to the table, or a row removed. Off = the game's own power. The accuracy column and its switch are separate. Applied to ammunition loaded after Apply (a mission start).");
            _soMenu = Cfg.Bind("Debug", "StandingOrdersInMainMenu", false,
                "A Standing Orders button in the main menu, after Alternative Mods: the game's Standing Orders screen for your global Standing Orders, the ones every new mission starts with (saved with the screen's own Save button). Without a mission there are no formations and units: only the global tab.");
            _debugEntry = Cfg.Bind("General", "Debug", false,
                "Verbose logging and BepInEx/AlternativeWeaponsControl.trace.txt.");
            _language = Cfg.Bind("General", "Language", "",
                "Language of the mod's texts: a code of a game language (en, ru ...); empty = the game's own language. The texts are in the files lang/<code>.ini in the mod folder - edit them to translate.");
            Entries.Add(_soMenu); Entries.Add(_tightAirOwn); Entries.Add(_gunMemory); Entries.Add(_gunReroll); Entries.Add(_barrelScatter); Entries.Add(_pointFire); Entries.Add(_bigLocal); Entries.Add(_clickAllGuns); Entries.Add(_gunLocalFire); Entries.Add(_bottomFire); Entries.Add(_statusColors); Entries.Add(_secTargets); Entries.Add(_clickVolume); Entries.Add(_samButton); Entries.Add(_zoneFire); Entries.Add(_plotHostile); Entries.Add(_samTightNez); Entries.Add(_freeAirKnots); Entries.Add(_freeAirNm); Entries.Add(_freeAirOwn); Entries.Add(_freeAirEnemy); Entries.Add(_tabLand); Entries.Add(_tabAir); Entries.Add(_samAuto); Entries.Add(_samKeep); Entries.Add(_loadAnim); Entries.Add(_samAutoRange); Entries.Add(_samMinutes); Entries.Add(_gunOneDirector); Entries.Add(_gunChannels); Entries.Add(_noRbuSurfaceChase); Entries.Add(_noAirChase); Entries.Add(_keepUnseen); Entries.Add(_aamGuns); Entries.Add(_keepClicked); Entries.Add(_turnBleedMax); Entries.Add(_gunAimBeyond); Entries.Add(_engageOutside); Entries.Add(_gunMinError); Entries.Add(_accuracyMult); Entries.Add(_fcAccuracy); Entries.Add(_weakBoost); Entries.Add(_gainLocal); Entries.Add(_emconOptical); Entries.Add(_minSolOptical); Entries.Add(_minSolRadar); Entries.Add(_solSpeed); Entries.Add(_solLoss); Entries.Add(_localGrowth); Entries.Add(_ammoFixAcc); Entries.Add(_ammoFixPower); Entries.Add(_debugEntry); Entries.Add(_language);
            Entries.Add(_clickRepeat); Entries.Add(_noTopUp); Entries.Add(_dualRole); Entries.Add(_autoRepeat); Entries.Add(_shortLaunch);
            Loc.Trace = Trace; Loc.Forced = () => _language == null ? "" : _language.Value;
            Rgreat.Hub.SettingsHub.JoinLanguage(_language.Value, v => { _language.Value = v; Loc.Refresh(); });   // one language for all the rgreat mods
            foreach (var en in Entries) Loc.Register("help." + en.Definition.Section + "/" + en.Definition.Key, en.Description == null ? "" : en.Description.Description);

            _debug = _debugEntry.Value;
            _traceFile = Path.Combine(Paths.BepInExRootPath, "AlternativeWeaponsControl.trace.txt");
            if (_debug) { try { File.WriteAllText(_traceFile, TraceHeader + Environment.NewLine); } catch { } }
            Trace(PluginName + " " + PluginVersion + " build " + BuildId + "; game " + UnityEngine.Application.version);   // the game version in every trace: bugs of different game/mod versions differ
            SettingsWindow.Trace = Trace;
            SettingsWindow.Warn = Warn;
            CleanConfig.PurgeLegacyDefaults();   // once, before the game's patches: the old-default values in the files of the older builds fall back to the current defaults

            Cfg.SettingChanged += (s, e) => { _debug = _debugEntry.Value; _fcEpoch++; ApplyLocalGain(); Rgreat.Hub.StatusPanel.SetSetting(_statusColors.Value); };

            RefreshEnabled();
            TryPatch();
            Logger.LogInfo(PluginName + " " + PluginVersion + " (build " + BuildId + ") loaded; game " + UnityEngine.Application.version +
                           (ModState.Controlled ? "; follows its tick in the game's Mods menu." : "."));
        }

        Harmony _harmonyKept; Assembly _asmKept; bool _handHooked;

        /// <summary>The hand cursor patch is made when a Unit Status window exists (the game's XAML is loaded and its native types registered). Patching the
        /// cursor callback at start-up ran MouseOverManager's static constructor before Noesis had registered that type: "Native type is not registered
        /// for MouseOverManager" in MainGameView.InitializeComponent.</summary>
        void HandCursorStep()
        {
            if (_handHooked || _harmonyKept == null) return;
            bool any;
            lock (StatusViews) { any = StatusViews.Exists(w => w.IsAlive); }
            if (!any) return;
            _handHooked = true;
            try { HookHandCursor(_harmonyKept, _asmKept); } catch (Exception e) { Warn("Hand cursor failed: " + e.Message); }
        }

        void Update()
        {
            if (!_patchTried) TryPatch();
            try { SettingsWindow.Tick(); } catch (Exception e) { Trace("settings tick: " + e.Message); }
            if (Enabled) { try { SoPump(); } catch (Exception e) { Trace("standing orders screen: " + e.Message); } }
            try { FixTargetsStep(); } catch (Exception e) { Trace("target fix: " + e.Message); }
            try { BottomZonesStep(UnityEngine.Time.unscaledTime); } catch (Exception e) { Trace("bottom zones: " + e.Message); }
            try { PointFireStep(UnityEngine.Time.unscaledTime); } catch (Exception e) { Trace("point fire step: " + e.Message); }
            try { GunTargetsStep(UnityEngine.Time.unscaledTime); } catch (Exception e) { Trace("gun targets: " + e.Message); }
            try { GunTipStep(UnityEngine.Time.unscaledTime); } catch { }
            try { FdXamlStep(); } catch (Exception e) { Trace("flight deck xaml: " + e.Message); }
            try { FdTipsHookStep(); } catch (Exception e) { Trace("flight deck hints hook: " + e.Message); }
            // round 13: FdTipStep (the 0.25 s tip rewrite tick) is gone - the tips refresh by the events
            // (AvailPostfix / a real DisplayAmounts change), the owner: "обойдись без таймеров перерисовки"
            try { Rgreat.Hub.StatusPanel.Tick(UnityEngine.Time.unscaledTime, Enabled); } catch (Exception e) { Trace("status panel: " + e.Message); }   // also when off: gives the colours back
            if (!Enabled) return;
            try { StatusViewsStep(UnityEngine.Time.unscaledTime); } catch (Exception e) { Trace("status views: " + e); }
            try { HandCursorStep(); } catch (Exception e) { Trace("hand cursor step: " + e.Message); }
        }

        // ------------------------------------------------------------ the Mods menu tick

        static void RefreshEnabled()
        {
            bool? state = ModState.Read();
            if (state == null && ModState.Controlled) Warn("Could not read the game's mod list; " + PluginName + " stays on.");
            bool now = state != false;
            if (now == Enabled) return;
            Enabled = now;
            _fcEpoch++;
            try { if (_inst != null) _inst.ApplyLocalGain(); } catch { }
            if (ModState.Controlled)
                Say(now ? "Enabled in the game's Mods menu (" + ModState.ModId + ")." : "Disabled in the game's Mods menu (" + ModState.ModId + "); idle.");
        }

        static WeakReference _loadIter = new WeakReference(null);

        static void LoadScreenPrefix(object __instance)
        {
            if (__instance == null || ReferenceEquals(_loadIter.Target, __instance)) return;
            _loadIter = new WeakReference(__instance);
            _soReset = true;   // the Engagement Rules sections of the old mission go (done in the next update)
            try { RefreshEnabled(); } catch (Exception e) { Trace("LoadScreenPrefix: " + e.Message); }
        }

        static void ModsSavedPostfix()
        {
            try { RefreshEnabled(); } catch (Exception e) { Trace("ModsSavedPostfix: " + e.Message); }
        }

        // ------------------------------------------------------------ patching

        void TryPatch()
        {
            var asm = GameAssembly();
            if (asm == null) return;   // not loaded yet: next frame
            _patchTried = true;
            try { RefreshEnabled(); } catch (Exception e) { Trace("RefreshEnabled: " + e.Message); }   // an early start (Keel): the game's mod list could not be read in Awake
            var harmony = new Harmony(PluginGuid);
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            try { HookStatusTabs(harmony, asm); } catch (Exception e) { Warn("Unit Status hooks failed: " + e.Message); Trace(e.ToString()); }
            try { HookZones(harmony, asm); } catch (Exception e) { Warn("Fire zones failed: " + e.Message); }
            try { HookOrderRepeat(harmony, asm); } catch (Exception e) { Warn("Click on a target: missiles until destroyed failed: " + e.Message); }
            try { HookWarmUp(harmony, asm); } catch (Exception e) { Warn("SAM ready button failed: " + e.Message); }
            try { HookShortLaunch(harmony, asm); } catch (Exception e) { Warn("Flight Deck short launches failed: " + e.Message); }
            try { HookAmmoFix(harmony, asm); } catch (Exception e) { Warn("Ammunition fix failed: " + e.Message); }
            try { HookGunTargets(harmony, asm); } catch (Exception e) { Warn("Gun targets failed: " + e.Message); }
            try { HookPointFire(harmony, asm); } catch (Exception e) { Warn("Point fire failed: " + e.Message); }
            _harmonyKept = harmony; _asmKept = asm;   // the hand cursor is hooked later, once the game's UI is up (HandCursorStep)
            try { HookAircraftGuns(harmony, asm); } catch (Exception e) { Warn("Aircraft guns failed: " + e.Message); }
            try { HookClickedAir(harmony, asm); } catch (Exception e) { Warn("Clicked air target failed: " + e.Message); }
            try { HookMaxTurns(harmony, asm); } catch (Exception e) { Warn("Max maneuverability failed: " + e.Message); }
            try { HookKeepOrders(harmony, asm); } catch (Exception e) { Warn("Orders of the player and the AI of aircraft failed: " + e.Message); }
            try { HookKeepUnseen(harmony, asm); } catch (Exception e) { Warn("Orders of the player at unseen targets failed: " + e.Message); }
            try { HookWaypointFix(harmony, asm); } catch (Exception e) { Warn("Waypoint orders failed: " + e.Message); }
            try { HookGunFixes(harmony, asm); } catch (Exception e) { Warn("Gun fixes failed: " + e.Message); }
            try { HookWeapons(harmony, asm); } catch (Exception e) { Warn("Weapons hooks failed: " + e.Message); Trace(e.ToString()); }
            try
            {
                var fm = asm.GetType("SeaPower.FileManager");
                var save = fm == null ? null : fm.GetMethod("SaveDirectories", all);
                if (save != null) harmony.Patch(save, postfix: Hm("ModsSavedPostfix"));
                var ls = asm.GetType("SeaPower.LoadScreen");
                if (ls != null)
                    foreach (var nt in ls.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                        if (nt.Name.StartsWith("<ExecuteLoadScreen>", StringComparison.Ordinal))
                        {
                            var mn = nt.GetMethod("MoveNext", all);
                            if (mn != null) harmony.Patch(mn, prefix: Hm("LoadScreenPrefix"));
                            break;
                        }
            }
            catch (Exception e) { Warn("Mods menu hooks failed: " + e.Message); }
            try
            {
                // the shared settings entry of the author's mods in the main and the pause menu (Rgreat.Hub, SettingsHub.cs is the same file in every mod)
                Rgreat.Hub.SettingsHub.Register("alternative-weapons-control", () => Loc.T("menu.button"), PluginVersion, 20,
                    anchor => SettingsWindow.Open(anchor as Noesis.UIElement, null), () => Enabled,
                    SettingsWindow.IsDirty, SettingsWindow.CommitKept, SettingsWindow.DiscardKept, SettingsWindow.Hide, SettingsWindow.Kept, SettingsWindow.ShotsRun);
                Rgreat.Hub.SettingsHub.Install(harmony, asm, Trace, () => Loc.Language);
            }
            catch (Exception e) { Warn("Settings menu entry failed: " + e.Message); }
            try
            {
                // the shared weapon status (Rgreat.Hub, StatusHub.cs): this mod knows more than the game shows (queues, warm-up, magazines)
                Rgreat.Hub.StatusHub.Register("alternative-weapons-control", 20, () => Enabled, StatusCategory, StatusText, true);   // full: its colours and texts in every category
                Rgreat.Hub.StatusHub.SetPalette(20, StatusPalette());
                Rgreat.Hub.StatusPanel.Install(asm, "alternative-weapons-control", 20, () => Enabled, Trace);   // the bottom panel and its tooltips (StatusPanel.cs)
            }
            catch (Exception e) { Warn("Weapon status hub failed: " + e.Message); }
        }

        // ------------------------------------------------------------ the Weapons tab in Unit Status
        // It lives in UnitStatusViewModel.Tabs like the game's ones: added in its constructor (second), available or not after
        // each unit switch, content made when the tab is shown (EnsureContent) and dropped when the unit changes (DisposeOwnedContent).

        const int WeaponsTabKind = 6;   // past the game's UnitStatusTab values (Engagement ... Supplies = 5); free in 0.9.0

        Type _ustType, _ustKind;
        FieldInfo _ustUnit;
        MethodInfo _ustSelectFirst;

        sealed class ModTab
        {
            public object Tab;           // UnitStatusTabViewModel
            public object View;          // the view's root
            public WeaponsView Wv;
        }
        static readonly ConditionalWeakTable<object, ModTab> StTabs = new ConditionalWeakTable<object, ModTab>();

        void HookStatusTabs(Harmony harmony, Assembly asm)
        {
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var usvm = asm.GetType("SeapowerUI.ViewModels.UnitStatusViewModel");
            _ustType = asm.GetType("SeapowerUI.ViewModels.UnitStatusTabViewModel");
            _ustKind = asm.GetType("SeapowerUI.ViewModels.UnitStatusTab");
            InitWeaponTypes(asm);
            if (usvm == null || _ustType == null || _ustKind == null)
            {
                Warn("Unit Status types not found (game version?); the Weapons tab is not available.");
                return;
            }
            _ustUnit = usvm.GetField("_unit", inst);
            _ustSelectFirst = usvm.GetMethod("SelectFirstAvailableTab", inst);
            var ctor = usvm.GetConstructors(inst);
            var sw = usvm.GetMethod("SwitchUnit", inst);
            var ens = usvm.GetMethod("EnsureContent", inst);
            var disp = usvm.GetMethod("DisposeOwnedContent", inst);
            if (ctor.Length == 0 || sw == null || ens == null || disp == null || _ustUnit == null)
            {
                Warn("UnitStatusViewModel members not found (game updated?); the Weapons tab is not available.");
                return;
            }
            foreach (var c in ctor) harmony.Patch(c, postfix: Hm("StatusCreatedPostfix"));
            harmony.Patch(sw, postfix: Hm("StatusSwitchPostfix"));
            harmony.Patch(ens, postfix: Hm("StatusEnsurePostfix"));
            harmony.Patch(disp, prefix: Hm("StatusDisposePrefix"));
            // the window itself: its tab button gets (i) and the gear, our host shows the tab's content
            var tView = asm.GetType("SeapowerUI.UnitStatusView");
            var vctor = tView == null ? null : tView.GetConstructor(inst, null, Type.EmptyTypes, null);
            if (vctor != null) harmony.Patch(vctor, postfix: Hm("StatusViewCreated"));
            else Warn("SeapowerUI.UnitStatusView not found (game updated?); the Weapons tab cannot be shown.");
            try
            {
                var tDoc = asm.GetType("SeapowerUI.TacticalDoctrineContentView");   // the Standing Orders screen: the mod's section (beta only; the release game has no rule lists)
                var dctor = tDoc == null ? null : tDoc.GetConstructor(inst, null, Type.EmptyTypes, null);
                if (dctor != null) harmony.Patch(dctor, postfix: Hm("DoctrineViewCreated"));
                Trace("standing orders screen: view " + (tDoc == null ? "type not found" : dctor == null ? "constructor not found" : "patched"));
            }
            catch (Exception e) { Trace("standing orders screen patch: " + e.Message); }
            PatchMainMenu(harmony, asm);
            PatchTightOverlay(harmony, asm);
            PatchChipOverrides(harmony, asm);
            Trace("patched UnitStatusViewModel / UnitStatusView");
        }

        // added always (also while the mod is off in the Mods menu): available only while it is on
        static void StatusCreatedPostfix(object __instance)
        {
            var a = _inst;
            if ((object)a == null) return;
            try { a.AddModTab(__instance); } catch (Exception e) { Trace("Unit Status tab: " + e); }
        }

        static void StatusSwitchPostfix(object __instance)
        {
            var a = _inst;
            if ((object)a == null) return;
            try { a.UpdateModTab(__instance); } catch (Exception e) { Trace("Unit Status tab: " + e); }
        }

        static void StatusEnsurePostfix(object __instance, object tab)
        {
            var a = Active;
            if ((object)a == null || tab == null) return;
            try { a.EnsureModContent(__instance, tab); } catch (Exception e) { Trace("Unit Status tab: " + e); }
        }

        static void StatusDisposePrefix(object __instance)
        {
            var a = _inst;
            if ((object)a == null) return;
            try { a.DropModContent(__instance); } catch (Exception e) { Trace("Unit Status tab: " + e); }
        }

        void AddModTab(object status)
        {
            ModTab mt;
            if (StTabs.TryGetValue(status, out mt)) return;
            var tabs = R.P(status, "Tabs") as IList;
            if (tabs == null) return;
            mt = new ModTab { Tab = Activator.CreateInstance(_ustType, status, Enum.ToObject(_ustKind, WeaponsTabKind), "Weapons") };
            tabs.Insert(Math.Min(1, tabs.Count), mt.Tab);
            StTabs.Add(status, mt);
            UpdateModTab(status);
        }

        object StatusUnit(object status) { return _ustUnit == null ? null : _ustUnit.GetValue(status); }

        bool WeaponsAvailableFor(object unit)
        {
            if (!Enabled || unit == null) return false;
            bool land = R.Is(unit, _tLandUnit);
            bool air = R.Is(unit, _tAircraft) || R.Is(unit, _tHelicopter);
            if (!(R.Is(unit, _tVessel) || R.Is(unit, _tSubmarine) || (land && _tabLand != null && _tabLand.Value) || (air && _tabAir != null && _tabAir.Value))) return false;
            var w = W(unit);
            return CachedLaunchers(unit, w).Count > 0;
        }

        void UpdateModTab(object status)
        {
            ModTab mt;
            if (!StTabs.TryGetValue(status, out mt)) return;
            bool avail = WeaponsAvailableFor(StatusUnit(status));
            R.SetP(mt.Tab, "IsAvailable", avail);
            if (!avail && R.B(R.P(mt.Tab, "IsSelected")))
            {
                R.SetP(mt.Tab, "IsSelected", false);
                if (_ustSelectFirst != null) { try { _ustSelectFirst.Invoke(status, null); } catch (Exception e) { Trace("SelectFirstAvailableTab: " + e.Message); } }
            }
        }

        void EnsureModContent(object status, object tab)
        {
            ModTab mt;
            if (!StTabs.TryGetValue(status, out mt) || !ReferenceEquals(mt.Tab, tab)) return;
            if (!R.B(R.P(tab, "IsAvailable")) || R.B(R.P(tab, "HasContentError")) || R.P(tab, "Content") != null) return;
            var unit = StatusUnit(status);
            if (!WeaponsAvailableFor(unit)) return;
            try
            {
                var v = BuildWeaponsView(unit);
                mt.Wv = v;
                mt.View = v.Root;
                R.SetP(tab, "Content", v.Root);
                Verbose("Weapons tab: " + v.Groups.Count + " launcher group(s) for " + UidName(unit));
            }
            catch (Exception e)
            {
                var ex = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                Trace("Weapons tab: " + ex);
                R.SetP(tab, "Content", null);
                R.SetP(tab, "ContentError", Loc.T("tab.contentError"));
            }
        }

        void DropModContent(object status)
        {
            ModTab mt;
            if (!StTabs.TryGetValue(status, out mt) || mt.View == null) return;
            R.SetP(mt.Tab, "Content", null);
            mt.View = null; mt.Wv = null;
        }

        // ------------------------------------------------------------ showing it
        // The Unit Status view shows each game tab's content in a place of its own (a Grid per tab, Visibility bound to
        // "<Name>Tab.IsSelected"), not a generic "selected tab" presenter, so a new tab's content is not shown by the game: the
        // mod puts a host of its own next to them (same panel, grid cell, margins) and shows it while the tab is selected.

        static readonly List<WeakReference> StatusViews = new List<WeakReference>();   // SeapowerUI.UnitStatusView
        static readonly object HostTag = new object();
        static readonly ConditionalWeakTable<Noesis.Border, object> Hosts = new ConditionalWeakTable<Noesis.Border, object>();   // the mod's host Borders

        sealed class ViewState
        {
            public Noesis.Border Host; public Noesis.Panel Panel; public Noesis.FrameworkElement Beside;
            public bool Failed; public int Tries;
            public Noesis.TextBlock Header; public float NextScan;
            public bool ClickProbe;
        }
        static readonly ConditionalWeakTable<object, ViewState> ViewStates = new ConditionalWeakTable<object, ViewState>();

        static void StatusViewCreated(object __instance)
        {
            if (__instance == null) return;
            lock (StatusViews) { StatusViews.RemoveAll(w => !w.IsAlive); StatusViews.Add(new WeakReference(__instance)); }
        }

        void StatusViewsStep(float now)
        {
            List<object> views = new List<object>();
            lock (StatusViews) { foreach (var w in StatusViews) { var v = w.Target; if (v != null) views.Add(v); } }
            foreach (var o in views)
            {
                var usv = o as Noesis.FrameworkElement;
                if (usv == null || !usv.IsVisible) continue;
                var status = usv.DataContext;
                ModTab mt;
                if (status == null || !StTabs.TryGetValue(status, out mt)) continue;
                var vs = ViewStates.GetOrCreateValue(o);
                if (_debug && !vs.ClickProbe) { vs.ClickProbe = true; try { AddClickProbe(usv, vs); } catch (Exception e) { Trace("click probe: " + e.Message); } }
                try { HeaderStep(usv, mt, vs, now); } catch (Exception e) { Trace("tab header: " + e.Message); }
                try { FdTabStep(usv, status, now); } catch (Exception e) { TraceLimited("fd-tab", 30f, "flight deck tab: " + e.Message); }
                if (!vs.Failed) { try { HostStep(usv, status, mt, vs, now); } catch (Exception e) { Trace("tab host: " + e); } }
            }
        }

        void HostStep(Noesis.FrameworkElement usv, object status, ModTab mt, ViewState vs, float now)
        {
            bool selected = R.B(R.P(mt.Tab, "IsSelected")) && R.B(R.P(mt.Tab, "IsAvailable"));
            var view = mt.View as Noesis.UIElement;
            var host = vs.Host;
            if (host == null || Noesis.VisualTreeHelper.GetParent(host) == null)
            {
                if (!selected || view == null) return;
                var vp0 = Noesis.VisualTreeHelper.GetParent(view);
                if (vp0 != null)
                {
                    // still in the host of a closed Unit Status window (reopened: a new view, the same tab content): take it out
                    var ob = vp0 as Noesis.Border;
                    object mark;
                    if (ob != null && Hosts.TryGetValue(ob, out mark)) ob.Child = null;
                    else return;   // the game shows it
                }
                host = MakeHost(vs, usv, status);
                if (host == null) { if (++vs.Tries > 120) vs.Failed = true; return; }
                vs.Host = host;
            }
            if (selected && view != null)
            {
                if (!ReferenceEquals(host.Child, view))
                {
                    var vp = Noesis.VisualTreeHelper.GetParent(view) as Noesis.Border;
                    if (vp != null && !ReferenceEquals(vp, host)) vp.Child = null;
                    host.Child = view;
                }
                if (host.Visibility != Noesis.Visibility.Visible) host.Visibility = Noesis.Visibility.Visible;
                if (mt.Wv != null) { try { WeaponsTick(mt.Wv, now); } catch (Exception e) { Trace("Weapons tab refresh: " + e); } }
            }
            else
            {
                if (host.Visibility != Noesis.Visibility.Collapsed) host.Visibility = Noesis.Visibility.Collapsed;
                if (view == null && host.Child != null) host.Child = null;
            }
        }

        /// <summary>Debug: a click inside the Weapons tab is traced with the element the UI hit-tests on top at that point (and its
        /// parents) - to find what covers buttons that do not react. Attached to the root of the view's UI tree (preview: before
        /// anything handles the click).</summary>
        static void AddClickProbe(Noesis.FrameworkElement usv, ViewState vs)
        {
            var root = Noesis.VisualTreeHelper.GetRoot(usv) as Noesis.UIElement;
            if (root == null) return;
            root.PreviewMouseLeftButtonDown += (o, e) =>
            {
                try
                {
                    var host = vs.Host;
                    if (host == null || host.Visibility != Noesis.Visibility.Visible) return;
                    var ph = e.GetPosition(host);
                    if (ph.X < 0 || ph.Y < 0 || ph.X > host.ActualWidth || ph.Y > host.ActualHeight) return;
                    var hit = Noesis.VisualTreeHelper.HitTest(root as Noesis.Visual, e.GetPosition(root));
                    var sb = new StringBuilder("click in Weapons tab at " + ph.X.ToString("0") + "," + ph.Y.ToString("0") + " of " + host.ActualWidth.ToString("0") + "x" + host.ActualHeight.ToString("0") + ": ");
                    Noesis.DependencyObject d = hit.VisualHit;
                    bool ours = false;
                    for (int i = 0; i < 14 && d != null; i++, d = Noesis.VisualTreeHelper.GetParent(d))
                    {
                        if (ReferenceEquals(d, host)) { ours = true; sb.Append(" < [our host]"); break; }
                        var fe = d as Noesis.FrameworkElement;
                        sb.Append(i == 0 ? "" : " < ").Append(d.GetType().Name);
                        if (fe != null && !string.IsNullOrEmpty(fe.Name)) sb.Append('#').Append(fe.Name);
                    }
                    if (!ours) sb.Append("  (NOT inside the tab: something covers it)");
                    var src = e.Source; sb.Append("; source ").Append(src == null ? "null" : src.GetType().Name);
                    Trace(sb.ToString());
                }
                catch (Exception ex) { Trace("click probe: " + ex.Message); }
            };
            Trace("click probe on " + root.GetType().Name);
        }

        /// <summary>A Border next to where the game shows its tabs' contents (same panel, cell and margins); the place is found once per view.</summary>
        Noesis.Border MakeHost(ViewState vs, Noesis.DependencyObject usv, object status)
        {
            if (vs.Panel != null && vs.Beside != null && Noesis.VisualTreeHelper.GetParent(vs.Beside) != null) return AddHost(vs.Panel, vs.Beside);
            // UnitStatusView: one Grid per tab, Visibility bound to "<Name>Tab.IsSelected", all in the same cell of one Grid
            Noesis.FrameworkElement place = FindFirst(usv, e =>
            {
                if (!(e is Noesis.FrameworkElement)) return false;
                Noesis.BindingExpression x = null;
                try { x = Noesis.BindingOperations.GetBindingExpression(e, Noesis.UIElement.VisibilityProperty); } catch { }
                var path = x == null || x.ParentBinding == null || x.ParentBinding.Path == null ? null : x.ParentBinding.Path.Path;
                return path != null && path.EndsWith("Tab.IsSelected", StringComparison.Ordinal);
            }) as Noesis.FrameworkElement;
            if (place == null) { Trace("Weapons tab: no place of the game's tab contents found in UnitStatusView"); return null; }
            Noesis.FrameworkElement refEl = place;
            var parent = Noesis.VisualTreeHelper.GetParent(refEl);
            while (parent != null && !(parent is Noesis.Panel) && !ReferenceEquals(parent, usv))
            {
                refEl = parent as Noesis.FrameworkElement;
                if (refEl == null) break;
                parent = Noesis.VisualTreeHelper.GetParent(refEl);
            }
            var panel = parent as Noesis.Panel;
            if (panel == null || refEl == null) { Trace("Weapons tab: no panel above the game's tab contents"); return null; }
            vs.Panel = panel; vs.Beside = refEl;
            Trace("Weapons tab: host goes to " + panel.GetType().Name + " next to " + refEl.GetType().Name);
            return AddHost(panel, refEl);
        }

        static Noesis.Border AddHost(Noesis.Panel panel, Noesis.FrameworkElement refEl)
        {
            var host = new Noesis.Border { Visibility = Noesis.Visibility.Collapsed, Margin = refEl.Margin,
                                           HorizontalAlignment = Noesis.HorizontalAlignment.Stretch, VerticalAlignment = Noesis.VerticalAlignment.Stretch };
            Noesis.Grid.SetRow(host, Noesis.Grid.GetRow(refEl));
            Noesis.Grid.SetColumn(host, Noesis.Grid.GetColumn(refEl));
            Noesis.Grid.SetRowSpan(host, Noesis.Grid.GetRowSpan(refEl));
            Noesis.Grid.SetColumnSpan(host, Noesis.Grid.GetColumnSpan(refEl));
            Hosts.Add(host, HostTag);
            int at = panel.Children.IndexOf(refEl as Noesis.UIElement);
            panel.Children.Insert(at < 0 ? panel.Children.Count : at + 1, host);
            return host;
        }

        static Noesis.DependencyObject FindFirst(Noesis.DependencyObject root, Func<Noesis.DependencyObject, bool> match)
        {
            var stack = new Stack<Noesis.DependencyObject>();
            stack.Push(root);
            int budget = 30000;
            while (stack.Count > 0 && --budget > 0)
            {
                var e = stack.Pop();
                if (!ReferenceEquals(e, root) && match(e)) return e;
                int n = Noesis.VisualTreeHelper.GetChildrenCount(e);
                for (int k = n - 1; k >= 0; k--) { var c = Noesis.VisualTreeHelper.GetChild(e, k); if (c != null) stack.Push(c); }
            }
            return null;
        }
    }
}
