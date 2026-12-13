// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The Weapons tab, the AI side: a launcher the player turned off for a target domain is not used AUTOMATICALLY against it.
    ///  - automatic = inside AI.OnUpdate / AI.OnFixedUpdate (auto attack, air defence, guns in range, cued missiles, submarine
    ///    volleys: they all pick their launchers through WeaponSelector.GetWeaponSystemsForAmmunition, so an ammunition type
    ///    with no allowed launcher is not chosen), or inside ObjectBase.HandleEngageTasks for an engage task the AI made
    ///    (_isAutoAttack); the player's own orders are never filtered;
    ///  - CIWS pick their targets themselves (WeaponSystemCIWS.AquireTarget): targets of a domain turned off are not "in the
    ///    firing arc" for that mount while it looks (WeaponSystem.targetIsInFiringArc), and a current one is dropped.
    /// The Standing Orders part is the game's own (the merged switches change the unit's orders), not filtered here.
    /// </summary>
    public partial class AwcPlugin
    {
        [ThreadStatic] static int _aiDepth;
        [ThreadStatic] static object _hetUnit;
        [ThreadStatic] static object _ciws;
        [ThreadStatic] static HashSet<Vector3> _ciwsSkip;

        void HookWeapons(Harmony harmony, Assembly asm)
        {
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            InitWeaponTypes(asm);
            int n = 0;
            Action<MethodBase, string, string, string> patch = (m, pre, post, fin) =>
            {
                if (m == null) return;
                harmony.Patch(m, prefix: pre == null ? null : Hm(pre), postfix: post == null ? null : Hm(post), finalizer: fin == null ? null : Hm(fin));
                n++;
            };
            var sensT = asm.GetType("SeaPower.SensorSystem");
            patch(sensT == null ? null : sensT.GetMethod("Enable", inst | BindingFlags.DeclaredOnly), "EmconEnablePrefix", null, null);
            var ai = asm.GetType("SeaPower.AI");
            patch(ai == null ? null : ai.GetMethod("OnUpdate", inst, null, Type.EmptyTypes, null), "AiEnter", null, "AiLeave");
            patch(ai == null ? null : ai.GetMethod("OnFixedUpdate", inst, null, Type.EmptyTypes, null), "AiEnter", null, "AiLeave");
            patch(ai == null ? null : ai.GetMethod("OnFixedUpdate", inst, null, Type.EmptyTypes, null), null, "AiTickPostfix", null);
            patch(_tObjectBase == null ? null : _tObjectBase.GetMethod("HandleEngageTasks", inst, null, Type.EmptyTypes, null), "HetEnter", null, "HetLeave");
            patch(ai == null ? null : ai.GetMethod("GetPossibleTargetsList", inst, null, Type.EmptyTypes, null), null, "FreeAirPostfix", null);
            patch(ai == null ? null : ai.GetMethod("GetPossibleTargetsList", inst, null, Type.EmptyTypes, null), null, "PlotHostilePostfix", null);
            var slae = ai == null ? null : ai.GetMethod("SelectLauncherAmmoForAutoEngage", inst | BindingFlags.DeclaredOnly);
            if (slae != null) patch(slae, null, "SelectDiag", null); else Trace("AI.SelectLauncherAmmoForAutoEngage not found: no auto select diag");
            var sel = asm.GetType("SeaPower.WeaponSelector");
            // The game's callers (AI, HandleEngageTasks) use the overload (..., List vwsList) that fills the list and returns bool (ignoreFiringArcs is a later parameter;
            // the postfix takes its arguments by name). The overload with 4 arguments just calls it: patching it too would filter twice.
            MethodInfo gw5 = null;
            if (sel != null) foreach (var m in sel.GetMethods(BindingFlags.Static | BindingFlags.Public))
                {
                    if (m.Name != "GetWeaponSystemsForAmmunition") continue;
                    var ps = m.GetParameters();
                    if (ps.Length >= 5 && m.ReturnType == typeof(bool) && ps[4].Name == "vwsList") gw5 = m;
                }
            patch(gw5, null, "SelectorPostfix5", null);
            patch(_tCiws == null ? null : _tCiws.GetMethod("AquireTarget", inst | BindingFlags.DeclaredOnly), "CiwsEnter", null, "CiwsLeave");
            var ws = asm.GetType("SeaPower.WeaponSystem");
            patch(ws == null ? null : ws.GetMethod("targetIsInFiringArc", inst, null, new[] { typeof(Vector3) }, null), null, "ArcPostfix", null);
            var ib = _tObjectBase == null ? null : _tObjectBase.Assembly.GetType("SeaPower.IniHandler");
            if (ib != null)
            {
                patch(_tObjectBase.GetMethod("SaveStateToFile", inst | BindingFlags.DeclaredOnly), null, "UnitSavePostfix", null);
                patch(_tObjectBase.GetMethod("LoadStateFromFile", inst | BindingFlags.DeclaredOnly), null, "UnitLoadPostfix", null);
            }
            var ast = asm.GetType("SeapowerUI.ViewModels.AttackingState");
            var aam = ast == null ? null : ast.GetMethod("AddAttackTask", inst);
            if (aam != null) harmony.Patch(aam, postfix: Hm("AddAttackPostfix")); else Trace("AttackingState.AddAttackTask not found: no Fire for one launcher");
            var aibc = ai == null ? null : ai.GetMethod("AutoAttackByClick", inst);
            if (aibc != null) harmony.Patch(aibc, postfix: Hm("ClickAttackPostfix")); else Trace("AI.AutoAttackByClick not found: ClickEngagesAllGuns does nothing");
            var at = asm.GetType("SeaPower.AttackTask");
            var ex = at == null ? null : at.GetMethod("OnExecute", inst | BindingFlags.DeclaredOnly);
            if (ex != null) harmony.Patch(ex, postfix: Hm("AttackExecPostfix")); else Trace("AttackTask.OnExecute not found: no Fire for one launcher");
            var eet = ws == null ? null : ws.GetMethod("EndEngageTask", inst, null, new[] { typeof(bool) }, null);
            if (eet != null) harmony.Patch(eet, prefix: Hm("EndEngagePrefix")); else Trace("WeaponSystem.EndEngageTask not found: a launcher's Fire may break off other mounts");
            _tRadar = asm.GetType("SeaPower.SensorSystemRadar");
            var gun = asm.GetType("SeaPower.WeaponSystemGun");
            var gfc = gun == null ? null : gun.GetMethod("GetFireControlSensor", inst, null, Type.EmptyTypes, null);
            var apg = gun == null ? null : gun.GetMethod("activatePreLaunchGuidance", inst | BindingFlags.DeclaredOnly);
            if (apg != null) harmony.Patch(apg, prefix: Hm("GunGuidePrefix"), postfix: Hm("GunGuidePostfix")); else Trace("WeaponSystemGun.activatePreLaunchGuidance not found: GunOneDirector does nothing");
            var endT = asm.GetType("SeaPower.WeaponSystem") == null ? null : asm.GetType("SeaPower.WeaponSystem").GetMethod("EndEngageTask", inst, null, new[] { typeof(bool) }, null);
            if (endT != null) harmony.Patch(endT, prefix: Hm("EndTaskPrefix"), postfix: Hm("EndTaskPostfix")); else Trace("WeaponSystem.EndEngageTask(bool) not found: a stopped gun still frees the directors of the other guns");
            if (gfc != null) harmony.Patch(gfc, postfix: Hm("GunFcPostfix")); else Trace("WeaponSystemGun.GetFireControlSensor not found: GunChannelLimit does nothing");
            var nsf = gun == null ? null : gun.GetMethod("NeedsSpottingFire", inst | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (nsf != null) harmony.Patch(nsf, prefix: Hm("SpotPrefix")); else Trace("WeaponSystemGun.NeedsSpottingFire not found: LocalControlKeepsFiring does nothing");
            var aut = asm.GetType("SeaPower.AlignUnitToTarget");
            var gva = aut == null ? null : aut.GetMethod("GetValidHeadingArcs", inst, null, Type.EmptyTypes, null);
            _tVesselAi = asm.GetType("SeaPower.Vessel");
            if (gva != null) harmony.Patch(gva, postfix: Hm("ChasePostfix")); else Trace("AlignUnitToTarget.GetValidHeadingArcs not found: NoRbuSurfaceChase / NoAirChase do nothing");
            // the game's "MISSING TEXT" (a key without text, read through the language dictionary's indexer or a converter) shows nothing to find the key by: show the key
            try
            {
                var dwf = asm.GetType("SeaPower.DictionaryWithFallbacks`2");
                var idx = dwf == null ? null : dwf.MakeGenericType(typeof(string), typeof(string)).GetProperty("Item");
                var getter = idx == null ? null : idx.GetGetMethod();
                if (getter != null) harmony.Patch(getter, postfix: Hm("MissingTextPostfix"));
                var itc = asm.GetType("SeapowerUI.IniToClassConverter");
                var cv = itc == null ? null : itc.GetMethod("Convert", inst | BindingFlags.DeclaredOnly);
                if (cv != null) harmony.Patch(cv, postfix: Hm("MissingTextConvPostfix"));
            }
            catch (Exception e) { Trace("missing text hook: " + e.Message); }
            if (n < 8) Logger.LogWarning("Weapons tab: " + (8 - n) + " AI / save hook(s) not found (game updated?); the launcher switches may not be applied or saved.");
            Trace("patched weapons AI / save hooks: " + n);
        }

        static void MissingTextPostfix(string key, ref string __result)
        {
            if (__result == "MISSING TEXT") __result = key ?? __result;
        }

        static void MissingTextConvPostfix(object value, ref object __result)
        {
            if (value is string && "MISSING TEXT".Equals(__result)) __result = value;
        }

        /// <summary>Strict EMCON of the unit: its radars are not turned on (by the player, the AI or a weapon that needs one).</summary>
        static bool EmconEnablePrefix(object __instance)
        {
            try
            {
                if (_tRadar == null || !_tRadar.IsInstanceOfType(__instance)) return true;
                var unit = R.F(__instance, "_baseObject");
                UnitW w;
                if (unit != null && UnitsW.TryGetValue(unit, out w) && w.StrictEmcon && !OpticalStation(__instance)) return false;   // a gun-only station stays usable: optical and silent
            }
            catch { }
            return true;
        }

        /// <summary>Strict EMCON was switched on or off: the gun-only radar stations of the unit change into optical directors (or back) at once.</summary>
        internal static void RetrimStations(object unit)
        {
            try
            {
                _trimAny = true; _fcEpoch++;
                var list = R.F(R.F(unit, "_obp"), "_sensorSystems") as IEnumerable; if (list == null) return;
                foreach (var x in list) if (x != null && OpticalStation(x)) R.Call(x, "ResolveFireControlProfile");
            }
            catch (Exception e) { Trace("strict emcon trim: " + e.Message); }
        }

        /// <summary>Strict EMCON was switched on: the radars of the unit that are on are turned off.</summary>
        static void RadarsOff(object unit)
        {
            try
            {
                var list = R.F(R.F(unit, "_obp"), "_sensorSystems") as IEnumerable;
                if (list == null || _tRadar == null) return;
                var w = W(unit); w.EmconOff.Clear();
                int i = 0;
                foreach (var x in list)
                {
                    if (x != null && _tRadar.IsInstanceOfType(x) && !OpticalStation(x) && R.B(R.Rv(R.P(x, "IsOn")))) { w.EmconOff.Add(i); R.Call(x, "Disable", false); }
                    i++;
                }
            }
            catch (Exception e) { Trace("strict emcon: " + e.Message); }
        }

        /// <summary>Strict EMCON ended: the radars it turned off are turned on again (the weapons otherwise stay "Sensors Offline").</summary>
        static void RadarsOn(object unit)
        {
            try
            {
                var w = W(unit);
                var list = R.F(R.F(unit, "_obp"), "_sensorSystems") as IList;
                if (list != null) foreach (var i in w.EmconOff) if (i >= 0 && i < list.Count && list[i] != null) R.Call(list[i], "Enable", false, false);
                w.EmconOff.Clear();
            }
            catch (Exception e) { Trace("strict emcon end: " + e.Message); }
        }

        /// <summary>Does the unit have a radar (the Strict EMCON switch is shown only then)?</summary>
        static bool HasRadar(object unit)
        {
            try
            {
                var list = R.F(R.F(unit, "_obp"), "_sensorSystems") as IEnumerable;
                if (list == null || _tRadar == null) return false;
                foreach (var x in list) if (x != null && _tRadar.IsInstanceOfType(x)) return true;
            }
            catch { }
            return false;
        }

        static void AiEnter() { _aiDepth++; }
        static void AiLeave() { if (_aiDepth > 0) _aiDepth--; }
        // ------------------------------------------------------------------ a target for one launcher
        // The Weapons tab's Fire of one launcher: until the game's target picking for that unit and ammunition ends (and 3 s
        // after), the player's new engage tasks for it are tied to that launcher (Pins); while the game hands them out
        // (HandleEngageTasks) only that launcher is offered, and others that took the same task (guns, linked launchers) drop it.
        public sealed class PendingPin { public object Unit, Ws; public List<string> Ammos; public double Since; public float EndAt = -1f; public bool Seen; }
        public static PendingPin Pending;
        sealed class PinBox { public object Ws; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, PinBox> Pins = new System.Runtime.CompilerServices.ConditionalWeakTable<object, PinBox>();

        static Func<double> _missionTime;   // the getter is bound once (this is asked every frame by every AI and launcher)
        public static double MissionTime()
        {
            try
            {
                if (_missionTime == null)
                {
                    var gt = _tObjectBase.Assembly.GetType("SeaPower.GameTime");
                    _missionTime = (Func<double>)Delegate.CreateDelegate(typeof(Func<double>), gt.GetProperty("missionElapsedTime").GetGetMethod());
                }
                return _missionTime();
            }
            catch { return 0.0; }
        }

        static object PinOf(object task) { PinBox b; return task != null && Pins.TryGetValue(task, out b) ? b.Ws : null; }

        // The player's order (AttackTask in the unit's order list) is made at the click - also while the game is paused - and
        // turns into an engage task only when it runs: the launcher is tied to the order (AttackingState.AddAttackTask postfix:
        // the newest order of the unit, while a launcher's Fire is pending) and passed on to the engage task it makes
        // (AttackTask.OnExecute postfix: the unit's newest task for that ammunition and target).
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, PinBox> OrderPins = new System.Runtime.CompilerServices.ConditionalWeakTable<object, PinBox>();

        static void AddAttackPostfix(object attacker)
        {
            if (!Enabled) return;
            var pp = Pending;
            if (pp == null || !ReferenceEquals(pp.Unit, attacker)) return;
            try
            {
                var nodes = R.Call(R.F(attacker, "_userRoot"), "GetChildNodes") as IEnumerable;
                if (nodes == null) return;
                foreach (var node in nodes)
                {
                    var task = R.V(node, "task");
                    PinBox had;
                    if (task != null && task.GetType().Name == "AttackTask" && pp.Ammos.Contains(R.S(R.P(R.V(task, "ammunitionForEngage"), "value"))) && !OrderPins.TryGetValue(task, out had))
                        OrderPins.Add(task, new PinBox { Ws = pp.Ws });
                    break;   // the order just added is the first
                }
            }
            catch (Exception e) { Trace("weapons pin order: " + e.Message); }
        }

        /// <summary>The player's order is the highest priority there is: the game gives it the priority of the target's class (a ship: 10), so the AI's tasks
        /// (1..5) stand before it in the list and may take its guns over (AI: "priority &lt; mount's priority"). Priority 0, first in the list.</summary>
        static void OrderFirst(object attackTask)
        {
            try
            {
                var unit = R.F(attackTask, "_baseObject");
                if (unit == null || !R.B(R.P(unit, "IsPlayerObject"))) return;
                var ammo = R.S(R.P(R.V(attackTask, "ammunitionForEngage"), "value"));
                var target = R.P(R.V(attackTask, "targetObject"), "value");
                if (_debug) Trace("order given: " + UName(unit) + " " + ammo + " -> " + (target == null ? "position" : UName(target)) + " (the unit's selected ammunition: " + R.S(R.F(unit, "_selectedAmmunitionForEngage")) + ", Fire pending: " + (Pending != null) + ")");
                var tasks = R.F(unit, "_currentEngageTasks") as IList;
                if (tasks == null) return;
                for (int i = tasks.Count - 1; i >= 0; i--)
                {
                    var t = tasks[i];
                    if (t == null || R.B(R.F(t, "_isAutoAttack")) || R.S(R.F(t, "_ammoId")) != ammo || (target != null && !ReferenceEquals(R.F(t, "_targetObject"), target))) continue;
                    if (target != null && PfIsDummy(target)) R.SetF(t, "_ignoreIfUndetected", true);   // a point of the map: no sensor has it as a contact, the gun would break the order off ("no longer detected")
                    if (R.I(R.F(t, "_priority")) == 0) break;
                    R.SetF(t, "_priority", 0);
                    tasks.RemoveAt(i); tasks.Insert(0, t);
                    break;
                }
            }
            catch (Exception e) { Trace("order first: " + e.Message); }
        }

        static void AttackExecPostfix(object __instance)
        {
            if (!Enabled) return;
            OrderFirst(__instance);
            PinBox b;
            if (__instance == null || !OrderPins.TryGetValue(__instance, out b)) return;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                var ammo = R.S(R.P(R.V(__instance, "ammunitionForEngage"), "value"));
                var target = R.P(R.V(__instance, "targetObject"), "value");
                var tasks = R.F(unit, "_currentEngageTasks") as IList;
                if (tasks == null) return;
                for (int i = tasks.Count - 1; i >= 0; i--)
                {
                    var t = tasks[i];
                    if (t == null || PinOf(t) != null || R.S(R.F(t, "_ammoId")) != ammo || (target != null && !ReferenceEquals(R.F(t, "_targetObject"), target))) continue;
                    Pins.Add(t, new PinBox { Ws = b.Ws });
                    PinRecs.Add(new PinRec { Task = t, Unit = unit, Ws = b.Ws, Ammo = ammo, Target = R.F(t, "_targetObject"),
                                             Loaded0 = Loaded(b.Ws, new List<string> { ammo }) });
                    break;
                }
            }
            catch (Exception e) { Trace("weapons pin task: " + e.Message); }
        }


        // The launcher a player's engage task is tied to, in the mission save. The game saves the unit's engage tasks as
        // sections <unit>EngageTask1..N - first the task of every system executing one (a task several guns took is written
        // once per gun), then the unit's list - and loads them all back into the list in that order (ObjectBase.Save /
        // LoadStateFromFile, EngageTask.CreateFromFile). The unit section gets "N:launcher index,..." (N = that section's
        // number); the tasks loaded from those sections are tied again. (Older saves: "UID:index" under the old key.)
        const string PinsKey = "AlternativeWeaponsControl_PinTasks", PinsKeyOld = "AlternativeWeaponsControl_Pins";

        static void SavePins(object unit, object ini, string sectionName)
        {
            try
            {
                var wss = R.F(R.F(unit, "_obp"), "_weaponSystems") as IList;
                if (wss == null) return;
                var sb = new System.Text.StringBuilder();
                int k = 0;
                Action<object> add = t =>
                {
                    k++;
                    var ws = PinOf(t);
                    int idx = ws == null ? -1 : wss.IndexOf(ws);
                    if (idx >= 0) sb.Append(sb.Length > 0 ? "," : "").Append(k).Append(':').Append(idx);
                };
                foreach (var ws in wss)
                {
                    var tt = R.F(ws, "_takenEngageTask");
                    if (ws != null && R.B(R.F(ws, "_executingEngageTask")) && tt != null) add(tt);
                }
                var tasks = R.F(unit, "_currentEngageTasks") as IList;
                if (tasks != null) foreach (var t in tasks) add(t);
                if (sb.Length > 0) R.Call(ini, "writeValue", sectionName, PinsKey, sb.ToString());
            }
            catch (Exception e) { Trace("weapons pins save: " + e.Message); }
        }

        /// <summary>The tasks loaded from the unit's EngageTask sections, in section order (the last N of its list).</summary>
        static List<object> LoadedTasks(object unit, object ini, string sectionName, out int sections)
        {
            sections = 0;
            while (R.B(R.Call(ini, "doesSectionExist", sectionName + "EngageTask" + (sections + 1)))) sections++;
            var res = new List<object>();
            var tasks = R.F(unit, "_currentEngageTasks") as IList;
            if (tasks == null || sections == 0 || tasks.Count < sections) return res;
            for (int i = tasks.Count - sections; i < tasks.Count; i++) res.Add(tasks[i]);
            return res;
        }

        static void LoadPins(object unit, object ini, string sectionName)
        {
            try
            {
                int sections;
                var loaded = LoadedTasks(unit, ini, sectionName, out sections);
                var wss = R.F(R.F(unit, "_obp"), "_weaponSystems") as IList;
                if (wss == null || loaded.Count == 0) return;
                FixTargets(unit, ini, sectionName, loaded);
                var s = R.Call(ini, "readValue", sectionName, PinsKey, "", false) as string;
                bool old = string.IsNullOrEmpty(s);
                if (old) s = R.Call(ini, "readValue", sectionName, PinsKeyOld, "", false) as string;
                if (string.IsNullOrEmpty(s)) return;
                int n = 0;
                foreach (var part in s.Split(','))
                {
                    var kv = part.Split(':');
                    int key, idx;
                    if (kv.Length != 2 || !int.TryParse(kv[0], out key) || !int.TryParse(kv[1], out idx) || idx < 0 || idx >= wss.Count) continue;
                    object t = null;
                    if (!old) { if (key >= 1 && key <= loaded.Count) t = loaded[key - 1]; }
                    else foreach (var x in loaded) if (x != null && PinOf(x) == null && R.I(R.F(x, "_uid")) == key) { t = x; break; }
                    if (t == null) continue;
                    Pin(t, wss[idx], unit);
                    n++;
                }
                if ((object)Active != null && n > 0) Active.Verbose("weapons: " + n + " launcher target(s) loaded for " + UidName(unit));
            }
            catch (Exception e) { Trace("weapons pins load: " + e.Message); }
        }

        static void Pin(object t, object ws, object unit)
        {
            PinBox had;
            if (Pins.TryGetValue(t, out had)) Pins.Remove(t);
            Pins.Add(t, new PinBox { Ws = ws });
            var ammo = R.S(R.F(t, "_ammoId"));
            PinRecs.RemoveAll(r => ReferenceEquals(r.Task, t));
            PinRecs.Add(new PinRec { Task = t, Unit = unit, Ws = ws, Ammo = ammo, Target = R.F(t, "_targetObject"), Loaded0 = Loaded(ws, new List<string> { ammo }) });
        }

        // The game loads a unit's engage tasks while it creates the units one by one: a target created after the unit is not
        // found yet (SceneCreator.FindObjectById), and the task is made for a position (0,0,0) instead - the target is lost.
        // The tasks whose saved target was not found are made again with it once it exists (the first frames of the mission).
        sealed class TargetFix { public object Unit, Task; public int TargetId; public float Until; }
        static readonly List<TargetFix> TargetFixes = new List<TargetFix>();

        static void FixTargets(object unit, object ini, string sectionName, List<object> loaded)
        {
            for (int k = 0; k < loaded.Count; k++)
            {
                var t = loaded[k];
                if (t == null || R.F(t, "_targetObject") != null) continue;
                var sec = sectionName + "EngageTask" + (k + 1);
                int id = -1;
                try { id = (int)R.Call(ini, "readValue", sec, "Target", -1, false); id = (int)R.Call(ini, "readValue", sec, "TargetObject", id, false); } catch { }
                if (id <= 0) continue;
                TargetFixes.Add(new TargetFix { Unit = unit, Task = t, TargetId = id, Until = UnityEngine.Time.realtimeSinceStartup + 300f });
            }
        }

        static object _sceneCreator;

        static object FindObjectById(int id)
        {
            try
            {
                if (_sceneCreator == null || _sceneCreator.Equals(null))
                {
                    var a = _tObjectBase.Assembly;
                    var sg = a.GetType("SeaPower.Singleton`1").MakeGenericType(a.GetType("SeaPower.SceneCreator"));
                    _sceneCreator = sg.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public).GetValue(null, null);
                }
                var o = R.Call(_sceneCreator, "FindObjectById", id);
                return o == null || o.Equals(null) ? null : o;
            }
            catch { return null; }
        }

        /// <summary>Each frame while some loaded task waits for its target: once the target exists, the task is made again for it
        /// (same ammunition, salvo, priority, flags, UID and creation time) in the same place of the unit's list; its launcher pin moves on.</summary>
        public static void FixTargetsStep()
        {
            if (TargetFixes.Count == 0) return;
            float now = UnityEngine.Time.realtimeSinceStartup;
            for (int i = TargetFixes.Count - 1; i >= 0; i--)
            {
                var f = TargetFixes[i];
                try
                {
                    if (now > f.Until || f.Unit == null || f.Unit.Equals(null)) { TargetFixes.RemoveAt(i); continue; }
                    var tasks = R.F(f.Unit, "_currentEngageTasks") as IList;
                    int at = tasks == null ? -1 : tasks.IndexOf(f.Task);
                    if (at < 0) { TargetFixes.RemoveAt(i); continue; }   // done / dropped meanwhile
                    var target = FindObjectById(f.TargetId);
                    if (target == null) continue;
                    var t = f.Task;
                    var nt = Activator.CreateInstance(t.GetType(), R.F(t, "_ammoId"), target, f.Unit, R.I(R.F(t, "_shotsToFire")), R.I(R.F(t, "_priority")),
                                                      R.B(R.F(t, "_isAutoAttack")), R.B(R.F(t, "_isFormationAttack")));
                    R.SetF(nt, "_uid", R.F(t, "_uid"));
                    R.SetF(nt, "_creationTime", R.F(t, "_creationTime"));
                    tasks[at] = nt;
                    var ws = PinOf(t);
                    if (ws != null) Pin(nt, ws, f.Unit);
                    PinRecs.RemoveAll(r => ReferenceEquals(r.Task, t));
                    TargetFixes.RemoveAt(i);
                    Trace("loaded task " + R.I(R.F(nt, "_uid")) + " of " + UidName(f.Unit) + ": target " + f.TargetId + " found");
                }
                catch (Exception e) { TargetFixes.RemoveAt(i); Trace("weapons target fix: " + e.Message); }
            }
        }

        // what a mount was doing before the distribution: the game hands a new task to EVERY gun with the ammunition (and CIWS,
        // linked launchers), overwriting their engagement; for a task tied to another launcher it is put back afterwards
        static readonly string[] EngageFields = { "_takenEngageTask", "_executingEngageTask", "_engageTaskPriority", "_ammoForEngage", "_isTargetObjectRequired",
                                                  "_alignmentUID", "_engageStartTime", "_engageDelay", "_targetObject", "_currentTargetPoint", "_targetPosition",
                                                  "_isAutoEngaging", "_ignoreIfUndetected", "_autoEngageTask", "_offsetVector" };
        [ThreadStatic] static Dictionary<object, object[]> _before;
        [ThreadStatic] static List<object> _pinnedIn;   // the unit's tasks tied to a launcher, at the start of the distribution

        static void HetEnter(object __instance)
        {
            if (!Enabled) return;
            _hetUnit = __instance;
            _hetPin = null;
            FixFutureTasks(__instance);
            if (_before != null) _before.Clear();
            try
            {
                var tasks = R.F(__instance, "_currentEngageTasks") as IList;
                if (tasks == null) return;
                if (_pinnedIn == null) _pinnedIn = new List<object>(); else _pinnedIn.Clear();
                foreach (var t in tasks) if (t != null && PinOf(t) != null) _pinnedIn.Add(t);
                if (_pinnedIn.Count == 0) return;
                var all = R.F(R.F(__instance, "_obp"), "_weaponSystems") as IList;
                if (all == null) return;
                if (_before == null) _before = new Dictionary<object, object[]>();
                foreach (var ws in all)
                {
                    if (ws == null) continue;
                    var vals = new object[EngageFields.Length];
                    for (int i = 0; i < vals.Length; i++) vals[i] = R.F(ws, EngageFields[i]);
                    _before[ws] = vals;
                }
            }
            catch (Exception e) { Trace("weapons pin: " + e.Message); }
        }
        // after the distribution: the game also hands an engage task to every gun / CIWS mount with the same ammunition (and to
        // linked launchers) without asking the selector - an automatic task on a mount turned off for its target is dropped again
        static void HetLeave(object __instance)
        {
            _hetUnit = null;
            _hetPin = null;
            if (!Enabled) return;
            try { RememberGunOrders(__instance); } catch (Exception e) { Trace("remember gun orders: " + e.Message); }
            OrderWatch(__instance);
            try
            {
                // other mounts that the game gave a task tied to another launcher (all guns with the ammunition, linked launchers)
                var obp = R.F(__instance, "_obp");
                var all = R.F(obp, "_weaponSystems") as IList;
                if (all != null)
                    foreach (var ws in all)
                    {
                        if (ws == null || !R.B(R.F(ws, "_executingEngageTask"))) continue;
                        var taken = R.F(ws, "_takenEngageTask");
                        var pin = PinOf(taken);
                        if (pin == null || ReferenceEquals(pin, ws)) continue;
                        object[] was;
                        if (_before != null && _before.TryGetValue(ws, out was) && !ReferenceEquals(was[0], taken) && R.B(was[1]))
                        {
                            // it was engaging something else: back to that
                            for (int i = 0; i < EngageFields.Length; i++) if (R.F(ws, EngageFields[i]) != null || was[i] != null) R.SetF(ws, EngageFields[i], was[i]);
                        }
                        else R.Call(ws, "EndEngageTask", true);
                    }
            }
            catch (Exception e) { Trace("weapons pin tasks: " + e.Message); }
            // several tied tasks handed out at once (a loaded save: all of them in the list): the game gives each gun task to
            // EVERY gun with the ammunition, so a gun that took its own task gets the next one over it and drops it here - and a
            // taken task has left the list: such a task goes back to the list and is handed out again next time
            try
            {
                if (_pinnedIn != null && _pinnedIn.Count > 0)
                {
                    var tasks = R.F(__instance, "_currentEngageTasks") as IList;
                    foreach (var t in _pinnedIn)
                    {
                        var ws = PinOf(t);
                        if (tasks == null || ws == null || tasks.Contains(t)) continue;
                        if (R.B(R.F(ws, "_executingEngageTask")) && ReferenceEquals(R.F(ws, "_takenEngageTask"), t)) continue;
                        tasks.Add(t);
                        Trace("tied task " + R.I(R.F(t, "_uid")) + " lost in the distribution: back to the list");
                    }
                }
            }
            catch (Exception e) { Trace("weapons pin requeue: " + e.Message); }
            if (_pinnedIn != null) _pinnedIn.Clear();
            if (_before != null) _before.Clear();
            UpdatePins(__instance);
            PurgeAgainstRules(__instance);
            try
            {
                UnitW w;
                if (__instance == null || !UnitsW.TryGetValue(__instance, out w) || w.OvCount == 0) return;
                CachedLaunchers(__instance, w);
                var offNow = OffNow(__instance, w);
                var sdNow = SdNow(__instance, w);
                if (offNow.Count == 0 && sdNow.Count == 0) return;
                foreach (var kv in w.IndexOf)
                {
                    int m;
                    var ws = kv.Key;
                    if (!R.B(R.F(ws, "_executingEngageTask"))) continue;
                    var task = R.F(ws, "_takenEngageTask");
                    if (task == null || !R.B(R.F(task, "_isAutoAttack"))) continue;
                    var tgt = R.F(task, "_targetObject");
                    if (tgt == null) continue;
                    int d = TargetDomain(tgt);
                    // the launcher the player turned off: the game gave its task back right after the distribution (all guns with the ammunition, linked launchers) - end it again
                    if (offNow.TryGetValue(kv.Value, out m) && (m & d) != 0) { R.Call(ws, "EndEngageTask", true); continue; }
                    // a self-defence launcher keeps a task at a threat of the unit (the weapons in flight at it, an aircraft heading at it, the ship attacking it)
                    // and loses the ordinary contacts the game handed it outside the selector
                    if (sdNow.TryGetValue(kv.Value, out m) && (m & d) != 0 && !IsThreatFor(__instance, tgt)) R.Call(ws, "EndEngageTask", true);
                }
            }
            catch (Exception e) { Trace("weapons tasks: " + e.Message); }
        }

        // ------------------------------------------------------------------ waiting for a launcher / a fire-control channel
        // A player's task tied to one launcher waits while that launcher is busy (queued: the game keeps the task) or while
        // none of its directors has a channel for the target (the launcher holds the task and waits itself) - until it
        // fires; no time limit (Cease fire drops it). Guns never wait: the game aims them without a free channel.
        // The game, finding no free mount for a player's order, breaks off other mounts' engagements for it
        // (HandleEngageTasks: guns, and launchers when the target is a missile): not for a task tied to one launcher.
        public sealed class PinRec { public object Task, Unit, Ws, Target; public string Ammo; public int Loaded0; public int Wait; }
        public static readonly List<PinRec> PinRecs = new List<PinRec>();
        [ThreadStatic] static object _hetPin;
        static Type _tRadar;

        static bool EndEngagePrefix(object __instance)
        {
            if (!Enabled) return true;
            if (_hetPin == null || _hetUnit == null || ReferenceEquals(__instance, _hetPin)) return true;
            if (!ReferenceEquals(R.F(__instance, "_baseObject"), _hetUnit)) return true;
            return false;
        }

        /// <summary>The waiting task of a launcher: 1 queued (the launcher is busy), 2 waiting for a fire-control channel; null when none.</summary>
        public static PinRec PinWait(object ws)
        {
            foreach (var r in PinRecs) if (ReferenceEquals(r.Ws, ws) && r.Wait != 0) return r;
            return null;
        }

        static readonly string[] FiringStates = { "LaunchingSalvo", "Launch", "Firing" };

        static void UpdatePins(object unit)
        {
            if (PinRecs.Count == 0) return;
            try
            {
                var tasks = R.F(unit, "_currentEngageTasks") as IList;
                for (int i = PinRecs.Count - 1; i >= 0; i--)
                {
                    var r = PinRecs[i];
                    if (!ReferenceEquals(r.Unit, unit)) continue;
                    bool inList = tasks != null && tasks.Contains(r.Task);
                    bool taken = R.B(R.F(r.Ws, "_executingEngageTask")) && ReferenceEquals(R.F(r.Ws, "_takenEngageTask"), r.Task);
                    if (!inList && !taken) { PinRecs.RemoveAt(i); continue; }
                    if (taken && (Loaded(r.Ws, new List<string> { r.Ammo }) < r.Loaded0 || Array.IndexOf(FiringStates, R.S(R.F(r.Ws, "_engageState"))) >= 0))
                    { PinRecs.RemoveAt(i); continue; }   // it fires: no longer waiting
                    r.Wait = !taken ? 1 : NoChannel(unit, r.Ws, R.F(r.Task, "_ammunition"), r.Target) ? 2 : 0;
                }
            }
            catch (Exception e) { Trace("weapons pin wait: " + e.Message); }
        }

        // ------------------------------------------------------------------ guns and fire-control channels (GunChannelLimit)
        // The game aims a gun with its best working director (FireControl.ResolveBestDirector) whether or not that director
        // took the gun's target (WeaponSystemGun.activatePreLaunchGuidance -> TryToAddTarget, once per engagement). With the
        // option: only a director holding the target counts; else the gun tries to get a channel (every call, so it picks one
        // up when it frees) and, failing, aims on local control (null: Globals._gunLocalControlGainRate, darkness factor).
        // ------------------------------------------------------------------ ships running after targets
        // A ship engaging a target out of its weapon's range turns to it and goes full ahead (AlignUnitToTarget.GetValidHeadingArcs:
        // _goingIntoFiringRange, a 4 degree arc at the target; Vessel.UpdateAlignmentSteering: rudder, telegraph 5). With the
        // options a ship does not do that for a surface target of ASW mortars (RBU) or for an air target (aircraft, helicopters,
        // missiles): no arc from that alignment, so the ship keeps its course. Turning away from a target too close and turning
        // a launcher's arc onto a target in range stay as in the game. All vessels (the enemy's too).
        static Type _tVesselAi;

        static void ChasePostfix(object __instance, ref object __result)
        {
            try
            {
                var a = Active;
                if (a == null || !Enabled || __result == null) return;
                bool rbu = a._noRbuSurfaceChase != null && a._noRbuSurfaceChase.Value, air = a._noAirChase != null && a._noAirChase.Value;
                if (!rbu && !air) return;
                if (!R.B(R.F(__instance, "_goingIntoFiringRange"))) return;
                var range = R.F(__instance, "_ammunitionRanges");
                float dist = R.Fl(R.F(__instance, "_distanceToAimpoint")), off = R.Fl(R.F(__instance, "_fireZoneMaxOffset"));
                float max = range is Vector2 ? ((Vector2)range).y : float.MaxValue;
                if (dist <= max - off) return;                              // too close: turning away stays
                var unit = R.F(__instance, "_baseObject");
                if (unit == null || _tVesselAi == null || !_tVesselAi.IsInstanceOfType(unit)) return;
                var tgt = R.F(__instance, "_targetObject");
                if (tgt == null) return;
                bool isAir = R.B(R.Call(tgt, "isAirTarget"));
                bool block = air && isAir;
                if (!block && rbu && !isAir && R.S(R.F(R.F(__instance, "_ap"), "_type")) == "RBU" && !R.B(R.Call(tgt, "isSubmerged"))) block = true;
                if (!block) return;
                R.SetF(__instance, "_goingIntoFiringRange", false);
                __result = null;
            }
            catch (Exception e) { Trace("chase: " + e.Message); }
        }

        static bool GunChannelsOn() { var a = Active; return a != null && a._gunChannels != null && a._gunChannels.Value; }

        public static bool Working(object s)
        {
            return s != null && !R.B(R.Rv(R.P(s, "Inoperable"))) && R.B(R.Rv(R.P(s, "IsOn"))) && R.B(R.P(s, "CanProduceContacts"));
        }

        public static bool Holds(object s, object target) { return target != null && R.B(R.Call(s, "IsAimedAtTarget", target)); }

        // GunOneDirector: WeaponSystemGun.activatePreLaunchGuidance takes the target on EVERY director of the gun with a free
        // channel; afterwards only one keeps it - one that held it before, else the best of the new ones (radar first, then
        // the higher _fcSolutionGainRate, as FireControl.ResolveBestDirector) - the others get their channel and state back.
        sealed class DirWas { public object S; public bool Held, Guiding, Rest; public object Tgt, Mode; }
        [ThreadStatic] static List<DirWas> _dirWas;

        /// <summary>Spotting fire: a gun whose solution is below 95 % waits for its last shell to land before the next shot. A gun without a working director never gets a solution
        /// (WeaponSystemGun: with associated sensors the solution is the best of the working ones = 0), so it fires once per time of flight. LocalControlKeepsFiring: no wait.</summary>
        static bool SpotPrefix(object __instance, ref bool __result)
        {
            var a = Active;
            if (a == null || !Enabled || a._gunLocalFire == null || !a._gunLocalFire.Value) return true;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                if (unit == null || !R.B(R.P(unit, "IsPlayerObject"))) return true;
                if (R.Call(__instance, "GetFireControlSensor") != null) return true;
                __result = false;
                return false;
            }
            catch { return true; }
        }

        static void GunGuidePrefix(object __instance, object targetObject)
        {
            if (_dirWas != null) _dirWas.Clear();
            var a = Active;
            if (a == null || a._gunOneDirector == null || !a._gunOneDirector.Value || targetObject == null) return;
            try
            {
                var sens = R.F(R.F(__instance, "_vwp"), "_associatedSensors") as IList;
                if (sens == null || sens.Count < 2) return;
                if (_dirWas == null) _dirWas = new List<DirWas>();
                foreach (var s in sens)
                {
                    if (s == null) continue;
                    var at = R.F(s, "_associatedTargets") as IList;
                    _dirWas.Add(new DirWas { S = s, Held = at != null && at.Contains(targetObject), Guiding = R.B(R.F(s, "_isGuiding")),
                                             Rest = R.B(R.F(s, "_restPositionReached")), Tgt = R.F(s, "_targetObject"), Mode = R.F(s, "_currentShootingMode") });
                }
            }
            catch (Exception e) { Trace("weapons gun director: " + e.Message); }
        }

        static void GunGuidePostfix(object targetObject)
        {
            if (_dirWas == null || _dirWas.Count == 0) return;
            try
            {
                DirWas keep = null;
                foreach (var d in _dirWas) if (d.Held) { keep = d; break; }
                var fresh = new List<DirWas>();
                foreach (var d in _dirWas)
                {
                    var at = R.F(d.S, "_associatedTargets") as IList;
                    if (!d.Held && at != null && at.Contains(targetObject)) fresh.Add(d);
                }
                if (keep == null)
                    foreach (var d in fresh)
                    {
                        if (keep == null) { keep = d; continue; }
                        bool r = R.Is(d.S, _tRadar), kr = R.Is(keep.S, _tRadar);
                        if (r != kr ? r : R.Fl(R.F(d.S, "_fcSolutionGainRate")) > R.Fl(R.F(keep.S, "_fcSolutionGainRate"))) keep = d;
                    }
                foreach (var d in fresh)
                {
                    if (d == keep) continue;
                    var at = R.F(d.S, "_associatedTargets") as IList;
                    at.Remove(targetObject);
                    R.SetF(d.S, "_isGuiding", d.Guiding);
                    R.SetF(d.S, "_restPositionReached", d.Rest);
                    R.SetF(d.S, "_targetObject", d.Tgt);
                    R.SetF(d.S, "_currentShootingMode", d.Mode);
                }
            }
            catch (Exception e) { Trace("weapons gun director: " + e.Message); }
            _dirWas.Clear();
        }

        /// <summary>The game's order of directors (FireControl.ResolveBestDirector / FireControlProfile.IsBetterDirector): a radar before an optical one, then the faster solution growth.</summary>
        static int MountIx(object ws) { try { var l = R.F(R.F(R.F(ws, "_baseObject"), "_obp"), "_weaponSystems") as IList; return l == null ? -1 : l.IndexOf(ws); } catch { return -1; } }
        static bool DirBetter(object a, object b)
        {
            if (b == null) return true;
            try { R.Call(a, "ResolveFireControlProfile"); R.Call(b, "ResolveFireControlProfile"); } catch { }
            bool ra = R.Is(a, _tRadar), rb = R.Is(b, _tRadar);
            if (ra != rb) return ra;
            return R.Fl(R.F(a, "_fcSolutionGainRate")) > R.Fl(R.F(b, "_fcSolutionGainRate"));
        }

        // GunChannelLimit: a gun aims with a director that tracks its target - the best of those that already do (another gun of the director may hold it),
        // else the best free one that takes it (before 03.12 the first in the ship's list: the Sverdlov's fore turret went to Top Bow, gain 0.75, with Four Eyes 1.5 free)
        static void GunFcPostfix(object __instance, ref object __result)
        {
            if (__result == null || !GunChannelsOn()) return;
            try
            {
                var tgt = R.F(__instance, "_targetObject");
                if (tgt == null || !(R.B(R.F(__instance, "_executingEngageTask")) || R.B(R.F(__instance, "_isAutoEngaging")))) return;
                var sens = R.F(R.F(__instance, "_vwp"), "_associatedSensors") as IList;
                if (sens == null) return;
                object held = null;
                foreach (var s in sens) if (Working(s) && Holds(s, tgt) && DirBetter(s, held)) held = s;
                if (held != null) { __result = held; return; }
                var free = new List<object>();
                foreach (var s in sens) if (Working(s)) free.Add(s);
                free.Sort((a, b) => ReferenceEquals(a, b) ? 0 : DirBetter(a, b) ? -1 : 1);
                foreach (var s in free)
                    if (R.B(R.Call(s, "TryToAddTarget", tgt)))
                    {
                        R.SetF(s, "_isGuiding", true);
                        R.SetF(s, "_restPositionReached", false);
                        R.SetF(s, "_targetObject", tgt);
                        if (_debug) TraceLimited("dirtake" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(__instance), 10f,
                            "director: " + UidName(R.F(__instance, "_baseObject")) + " " + SysName(__instance) + " #" + MountIx(__instance) + " takes " + SysName(s) + " for " + UidName(tgt) + " (gain " + R.Fl(R.F(s, "_fcSolutionGainRate")).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ")");
                        __result = s;
                        return;
                    }
                __result = null;
            }
            catch (Exception e) { Trace("weapons gun FC: " + e.Message); }
        }

        /// <summary>WeaponSystem.EndEngageTask clears _preLaunchTargetObject on EVERY radar director of the mount - also a director that another gun of the unit
        /// still aims with at the same target (the Sverdlov's two fore turrets share Top Bow 1 and Four Eyes 1): that gun lost its director and took the next one.
        /// The prefix notes such directors (player's units), the postfix gives them the target back.</summary>
        static void EndTaskPrefix(object __instance, out object[] __state)
        {
            __state = null;
            if (!Enabled || __instance == null || !_tGunExact.IsInstanceOfType(__instance)) return;
            try
            {
                var tgt = R.F(__instance, "_targetObject"); if (tgt == null) return;
                var unit = R.F(__instance, "_baseObject"); if (unit == null || !R.B(R.P(unit, "IsPlayerObject"))) return;
                var sens = R.F(R.F(__instance, "_vwp"), "_associatedSensors") as IList; if (sens == null || sens.Count == 0) return;
                var all = R.F(R.F(unit, "_obp"), "_weaponSystems") as IList; if (all == null) return;
                List<object> keep = null;
                foreach (var s in sens)
                {
                    if (s == null || !R.Is(s, _tRadar) || !ReferenceEquals(R.F(s, "_preLaunchTargetObject"), tgt)) continue;
                    foreach (var o in all)
                    {
                        if (o == null || ReferenceEquals(o, __instance) || !R.B(R.F(o, "_executingEngageTask")) || !ReferenceEquals(R.F(o, "_targetObject"), tgt)) continue;
                        var os = R.F(R.F(o, "_vwp"), "_associatedSensors") as IList;
                        if (os != null && os.Contains(s)) { (keep ?? (keep = new List<object>())).Add(s); break; }
                    }
                }
                if (keep == null) return;
                keep.Insert(0, tgt);
                __state = keep.ToArray();
            }
            catch { }
        }

        static void EndTaskPostfix(object __instance, object[] __state)
        {
            if (__state == null || __state.Length < 2) return;
            try
            {
                for (int i = 1; i < __state.Length; i++)
                    if (R.F(__state[i], "_preLaunchTargetObject") == null) R.SetF(__state[i], "_preLaunchTargetObject", __state[0]);
                if (_debug) TraceLimited("dirkeep" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(__instance), 10f,
                    "director kept: " + UidName(R.F(__instance, "_baseObject")) + " " + SysName(__instance) + " #" + MountIx(__instance) + " stopped, " + (__state.Length - 1) + " director(s) stay on " + UidName(__state[0]) + " for the other guns");
            }
            catch { }
        }

        /// <summary>The ammunition needs a director for this target and none of the launcher's directors has a channel for it.</summary>
        public static bool NoChannel(object unit, object ws, object ammo, object target)
        {
            if (target == null || ammo == null) return false;
            var wt = R.S(R.F(ws, "_weaponType"));
            if (wt == "Gun" || wt == "CIWS") return false;   // guns fire with a busy director, or on local control
            var ap = R.F(ammo, "_ap");
            if (!R.B(R.Call(unit, "DoesEngageRequiresSensor", ap, target))) return false;
            var sens = R.F(R.F(ws, "_vwp"), "_associatedSensors") as IList;
            if (sens == null || sens.Count == 0) return false;
            foreach (var s in sens)
            {
                if (s == null || R.B(R.Rv(R.P(s, "Inoperable"))) || !R.B(R.Call(s, "CanGuideAmmo", ap))) continue;
                if (!R.Is(s, _tRadar)) return false;   // sonar, optics: no channels
                if (!R.B(R.Rv(R.P(s, "IsOn"))) && !R.B(R.F(R.F(ws, "_vwp"), "_autoEnableSensor"))) continue;
                if (ReferenceEquals(R.F(s, "_preLaunchTargetObject"), target)) return false;
                if ((R.B(R.Call(s, "HasFreeTargetChannels")) || R.B(R.Call(s, "IsAimedAtTarget", target))) && R.B(R.Call(s, "HasFreeWeaponChannels"))) return false;
            }
            return true;
        }

        /// <summary>Engage tasks of the unit for this ammunition and target: all made by the AI (and at least one)?</summary>
        static bool TasksAuto(object unit, string ammoId, object target)
        {
            var tasks = R.F(unit, "_currentEngageTasks") as IList;
            if (tasks == null) return false;
            bool found = false;
            foreach (var t in tasks)
            {
                if (t == null || R.S(R.F(t, "_ammoId")) != ammoId || !ReferenceEquals(R.F(t, "_targetObject"), target)) continue;
                if (!R.B(R.F(t, "_isAutoAttack"))) return false;
                found = true;
            }
            return found;
        }

        /// <summary>Debug trace of the game's engage-ammunition selection for a unit of the player (AI.SelectLauncherAmmoForAutoEngage, the auto attack pipeline
        /// calls it with the ammunition the target can be engaged with). Shows which ammunition was offered, which was picked and at what range, so a trace
        /// with no missile orders tells WHERE the decision died: no line here = the target never reached the selection (the stand-down of ChipOverride or the
        /// target list); pick=none = the gates / the launcher usability refused everything. Trace 01:33-01:40 (build .2230): not one anti-ship missile was
        /// ordered on the whole Weapons Free and there was no way to tell why - this line is that way.</summary>
        static void SelectDiag(object __instance, object targetObject, List<string> matchingAmmo, double dist, double currentDist, ref float reactionRange, ref string ammoForEngage)
        {
            if (!_debug || targetObject == null) return;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                if (unit == null || !R.B(R.P(unit, "IsPlayerObject"))) return;
                TraceLimited("seldiag" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit) + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(targetObject), 10f,
                    "auto select: " + UidName(unit) + " -> " + UidName(targetObject) + " at Weapons " + StNames[CurSt(unit)]
                    + " dist=" + ((currentDist >= 0.0 ? currentDist : dist) * 0.036285132f).ToString("F1") + "nm"
                    + " ammo=[" + string.Join(",", matchingAmmo == null ? new List<string>() : matchingAmmo) + "]"
                    + " pick=" + (ammoForEngage == null ? "none" : ammoForEngage) + " range=" + reactionRange.ToString("F0"));
            }
            catch (Exception e) { TraceLimited("seldiag-e", 60f, "auto select diag: " + e.Message); }
        }

        /// <summary>The game selector (the list is filled in place, the result tells whether it found any launcher).</summary>
        static void SelectorPostfix5(object obj, string ammoId, object targetObject, object vwsList, ref bool __result)
        {
            var list = vwsList as IList;
            int before = list == null ? 0 : list.Count;
            SelectorCore(obj, ammoId, targetObject, list);
            if (__result && before > 0 && list != null && list.Count == 0) __result = false;   // nothing left: "no launcher", as the game itself says it
        }

        static void SelectorCore(object obj, string ammoId, object targetObject, IList list)
        {
            if (!Enabled) return;
            if (obj != null && ReferenceEquals(_hetUnit, obj)) _hetPin = null;
            if (list == null || list.Count == 0 || obj == null) return;
            if (ReferenceEquals(_hetUnit, obj))
            {
                // a player's task tied to one launcher: only that one
                try
                {
                    var tasks = R.F(obj, "_currentEngageTasks") as IList;
                    object pin = null;
                    if (tasks != null)
                        foreach (var t in tasks)
                        {
                            if (t == null || R.S(R.F(t, "_ammoId")) != ammoId || !ReferenceEquals(R.F(t, "_targetObject"), targetObject)) continue;
                            pin = PinOf(t);
                            if (pin != null) break;
                        }
                    _hetPin = pin;
                    if (pin != null)
                    {
                        if (_debug)
                        {
                            var all = R.F(R.F(obj, "_obp"), "_weaponSystems") as IList;
                            var sb = new System.Text.StringBuilder();
                            foreach (var l in list) sb.Append(all == null ? -1 : all.IndexOf(l)).Append(' ');
                            string msg = "pinned selector " + ammoId + ": launcher #" + (all == null ? -1 : all.IndexOf(pin)) + " pinned, the game offered #" + sb.ToString().Trim() + (list.Contains(pin) ? "" : " - the pinned one is NOT among them");
                            TraceLimited(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj) + msg, 10f, msg);   // the same line: once per 10 s (a change of the offer is a new line at once)
                        }
                        for (int i = list.Count - 1; i >= 0; i--) if (!ReferenceEquals(list[i], pin)) list.RemoveAt(i);
                        return;
                    }
                }
                catch (Exception e) { Trace("weapons pin selector: " + e.Message); }
            }
            if (targetObject == null) return;
            SamTightNez(obj, ammoId, targetObject, list);
            AsmFreeOnlyFilter(obj, ammoId, targetObject, list);
            ChipWindowFilter(obj, ammoId, targetObject, list);
            UnitW w;
            if (!UnitsW.TryGetValue(obj, out w) || w.OvCount == 0) return;
            try
            {
                bool auto = _aiDepth > 0 || (ReferenceEquals(_hetUnit, obj) && TasksAuto(obj, ammoId, targetObject));
                if (!auto) { if (_debug) TraceLimited("chipsel-na" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj) + ammoId, 5f, "chip selector: " + UidName(obj) + " " + ammoId + " -> " + UidName(targetObject) + ": not automatic (het=" + ReferenceEquals(_hetUnit, obj) + "), offered " + ListIdx(w, list)); return; }
                SyncDoctrine(obj, w, false);
                if (w.OvCount == 0) return;
                CachedLaunchers(obj, w);
                int d = TargetDomain(targetObject);
                if (d == 0) return;
                string offered = _debug ? ListIdx(w, list) : null;
                OvSelectorFilter(obj, w, d, list, targetObject);
                w.PurgeAgain = 0;   // the game also gives a gun task to EVERY gun with the ammunition (not via the selector): the rules check runs right after this distribution
                if (IsJoinTask(obj, ammoId, targetObject))
                    for (int i = list.Count - 1; i >= 0; i--) if (list[i] != null && R.B(R.F(list[i], "_executingEngageTask"))) list.RemoveAt(i);   // a join task is for the free mounts
                if (_debug) TraceLimited("chipsel" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj) + ammoId, 3f,
                    "chip selector: " + UidName(obj) + " " + ammoId + " -> " + UidName(targetObject) + " at " + StNames[CurSt(obj)] + ": offered " + offered + " kept " + ListIdx(w, list));
            }
            catch (Exception e) { Trace("weapons selector: " + e.Message); }
        }

        // The doctrine item "auto-use anti-ship missiles against surface targets" covers Weapons Free only: at Tight and
        // Hold an AShM mount leaves the selector's offer unless the player turned its chip on (an override) or into
        // self-defence with the target being a threat - for vessels OF THE PLAYER (IsPlayerObject, the vanilla gate's own
        // scope); the AI ships keep the vanilla behaviour, the doctrine switch does not bind them. The game offers the
        // missiles on its own (the vanilla blocked-gate answers "not blocked" while the item is on), so the offer is
        // filtered here, and the same gate is kept blocking for them in LegacyBlockedPostfix. An order of the player is
        // not touched (the same automatic-only gate as the chip filter below).
        static void AsmFreeOnlyFilter(object unit, string ammoId, object target, IList list)
        {
            if (list == null || list.Count == 0 || unit == null || target == null || ammoId == null) return;
            try
            {
                if (!_legacy) return;   // the beta game: the auto-engage rules govern, the doctrine switch does not exist there
                if (_aiDepth <= 0 && !(ReferenceEquals(_hetUnit, unit) && TasksAuto(unit, ammoId, target))) return;   // an order of the player is not held back
                if (!R.B(R.P(unit, "IsPlayerObject"))) return;   // units of the player only: ships, submarines, aircraft, ground units
                int s = CurSt(unit);
                if (s == 0 || TargetDomain(target) != DSur) return;
                object ap = null;
                try { ap = R.F(R.Call(unit, "getAmmunitionByName", ammoId), "_ap"); } catch { }
                if (ap == null || !IsAsm(ap)) return;
                UnitW w = W(unit);
                CachedLaunchers(unit, w);
                bool rsdD = s == 1 && (RuleSdDomMask(unit, w, s) & DSur) != 0;   // the rules' own Tight self-defence (2.3.0): the same threat answer as the player's sd chips
                bool sdT = (w.OvSd[s].Count > 0 || rsdD) && IsThreatFor(unit, target);   // a self-defence AShM answers the threats (the attacker, at any range) as before
                int before = list.Count;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    int idx;
                    if (list[i] != null && w.IndexOf.TryGetValue(list[i], out idx))
                    {
                        int pm = Ov(w, s, idx, DSur);
                        Launcher l2;
                        bool rsdL = pm == 0 && rsdD && w.ByIndex.TryGetValue(idx, out l2) && RulesSd(unit, l2, DSur, s);   // the rules hold this launcher in self-defence vs surface
                        if (pm > 0 || (sdT && (pm == 2 || rsdL))) continue;   // the player's chip on stays; a self-defence chip (the player's or the rules') stays for a threat
                    }
                    list.RemoveAt(i);
                }
                if (_debug && before != list.Count)
                    TraceLimited("asmfree" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit) + ammoId, 5f,
                        "asm free only: " + UidName(unit) + " " + ammoId + " -> " + UidName(target) + " at Weapons " + StNames[s] + ": offered " + before + " mount(s), kept " + list.Count + " (the AShM switch covers Weapons Free only)");
            }
            catch (Exception e) { TraceLimited("asm-free", 60f, "asm free only filter: " + e.Message); }
        }

        // The chip ON window (a click, a right-click reset, a standing-orders transition - WeaponsModel stamps ClickUntil / ClickPairs):
        // while it lasts, the unit's own engage pipeline may only use the launchers the event turned on. The pairs already on are
        // out of the offer for NEW automatic orders - the player's command changed nothing for them, so nothing of them may fire
        // because of it (the user's rule; trace 02:28 build .2322: the wake for the URK-5 lifted the stand-down, the unit's own
        // decision ran and ordered a SECOND torpedo from a tube whose chip had been on all along - the chip order itself was
        // already scoped to the rising pairs, the pipeline around it was not). An order of the player is not touched (the same
        // automatic-only gate as the filters above), so the chip order's own task and a manual click on a weapon go through; a
        // launcher already carrying an order out stays in the list - the fire that is under way is not a repeat. The window over,
        // the vanilla admission returns.
        static void ChipWindowFilter(object unit, string ammoId, object target, IList list)
        {
            if (list == null || list.Count == 0 || unit == null || target == null || ammoId == null) return;
            try
            {
                if (_aiDepth <= 0 && !(ReferenceEquals(_hetUnit, unit) && TasksAuto(unit, ammoId, target))) return;   // an order of the player is not held back
                if (!R.B(R.P(unit, "IsPlayerObject"))) return;   // units of the player only
                UnitW w;
                if (!UnitsW.TryGetValue(unit, out w)) return;
                if (MissionTime() >= w.ClickUntil) return;
                int s = CurSt(unit);
                if (w.ClickPairs[s].Count == 0) return;   // no pairs of this status in the window: nothing to scope
                int d = TargetDomain(target);
                if (d == 0) return;
                CachedLaunchers(unit, w);
                int before = list.Count;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    int idx;
                    if (list[i] == null || !w.IndexOf.TryGetValue(list[i], out idx)) continue;   // an unknown mount: not ours to judge
                    if (w.ClickPairs[s].Contains(idx * 64 + d)) continue;                        // the event turned this pair on: it fires
                    if (R.B(R.F(list[i], "_executingEngageTask"))) continue;                     // carrying an order out already: the under-way fire goes on
                    list.RemoveAt(i);
                }
                if (_debug && before != list.Count)
                    TraceLimited("chipwin" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit) + ammoId, 5f,
                        "chip window: " + UidName(unit) + " " + ammoId + " -> " + UidName(target) + " at Weapons " + StNames[s] + ": offered " + before + " mount(s), kept " + list.Count + " (only the launcher(s) the chip turned on may fire, the ones already on repeat nothing)");
            }
            catch (Exception e) { TraceLimited("chip-win", 60f, "chip window filter: " + e.Message); }
        }

        // SAM: only engage aircraft in the no-escape zone at Weapons Tight (option Fire/SamTightNezOnly)
        static MethodInfo _miNez; static object[] _nezArgs;
        sealed class NezEntry { public double Time; public float Nez; }
        static readonly Dictionary<KeyValuePair<object, object>, NezEntry> _nezCache = new Dictionary<KeyValuePair<object, object>, NezEntry>();

        /// <summary>The unit's automatic fire at an aircraft on Weapons Tight: the SAM launchers stay out of the offer until the aircraft is inside the missile's no-escape zone
        /// (the game's own AmmunitionParameters.NoEscapeRangePrecise, cached for a second of game time per unit/target/missile as the game does).</summary>
        static void SamTightNez(object unit, string ammoId, object target, IList list)
        {
            var a = Active;
            if (a == null || a._samTightNez == null || !a._samTightNez.Value || list.Count == 0) return;
            try
            {
                if (_aiDepth <= 0 && !(ReferenceEquals(_hetUnit, unit) && TasksAuto(unit, ammoId, target))) return;   // an order of the player is not held back
                if (!R.B(R.P(unit, "IsPlayerObject")) || !R.B(R.P(target, "IsAirUnit")) || R.S(R.F(unit, "_weaponStatus")) != "Tight") return;
                var am = R.Call(unit, "getAmmunitionByName", ammoId);
                var ap = am == null ? null : R.F(am, "_ap");
                if (ap == null || R.S(R.F(ap, "_type")) != "Missile" || R.S(R.F(ap, "_targetType")) != "AAW") return;
                if (_miNez == null)
                {
                    _miNez = ap.GetType().GetMethod("NoEscapeRangePrecise", BindingFlags.Instance | BindingFlags.Public);
                    if (_miNez == null) { Trace("NoEscapeRangePrecise not found: SamTightNezOnly does nothing"); a._samTightNez.Value = false; return; }
                    var ps = _miNez.GetParameters();
                    _nezArgs = new object[ps.Length];
                    for (int i = 3; i < ps.Length; i++) _nezArgs[i] = ps[i].DefaultValue;
                }
                double now = MissionTime();
                var key = new KeyValuePair<object, object>(unit, target);
                NezEntry e;
                float dist = ((UnityEngine.Vector3)R.P(R.P(target, "transform"), "position") - (UnityEngine.Vector3)R.P(R.P(unit, "transform"), "position")).magnitude;
                if (!_nezCache.TryGetValue(key, out e) || now - e.Time >= 1.0 || now < e.Time)
                {
                    float wez = ((UnityEngine.Vector2)R.F(ap, "_launchRangesInUnity")).y;
                    var args = (object[])_nezArgs.Clone(); args[0] = unit; args[1] = target; args[2] = wez;
                    if (_nezCache.Count > 256) _nezCache.Clear();
                    e = new NezEntry { Time = now, Nez = (float)_miNez.Invoke(ap, args) };
                    _nezCache[key] = e;
                }
                if (e.Nez < 0f) return;   // not computed (not a missile against an aircraft): no restriction
                if (dist > e.Nez) list.Clear();
            }
            catch (Exception ex) { TraceLimited("samnez", 10f, "SamTightNez: " + ex.Message); }
        }

        static void CiwsEnter(object __instance)
        {
            if (!Enabled) return;
            _ciws = null;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                UnitW w;
                if (unit == null || !UnitsW.TryGetValue(unit, out w) || w.OvCount == 0) return;
                SyncDoctrine(unit, w, false);
                CachedLaunchers(unit, w);
                int idx, off;
                if (!w.IndexOf.TryGetValue(__instance, out idx) || !OffNow(unit, w).TryGetValue(idx, out off) || off == 0) return;
                var cur = R.F(__instance, "_currentClosestTarget");
                if (cur != null && (off & TargetDomain(cur)) != 0) R.SetF(__instance, "_currentClosestTarget", null);
                var skip = _ciwsSkip ?? (_ciwsSkip = new HashSet<Vector3>());
                skip.Clear();
                Action<object> add = o =>
                {
                    var c = o as Component;
                    if (c != null && (off & TargetDomain(o)) != 0) skip.Add(c.transform.position);
                };
                var threats = R.F(unit, "_threats") as IEnumerable;
                if (threats != null) foreach (var t in threats) add(t);
                var pt = R.P(R.V(unit, "_taskforce"), "PlottingTable");
                var vs = R.P(pt, "Vehicles") as IEnumerable;
                if (vs != null) foreach (var v in vs) add(R.P(v, "BaseObject"));
                var lv = R.P(pt, "LocalVehicles") as IDictionary;
                if (lv != null) foreach (var k in lv.Keys) add(k);
                if (skip.Count > 0) _ciws = __instance;
            }
            catch (Exception e) { Trace("weapons CIWS: " + e.Message); }
        }

        static void CiwsLeave() { _ciws = null; }

        static void ArcPostfix(object __instance, Vector3 interceptPosition, ref bool __result)
        {
            if (__result && _ciws != null && ReferenceEquals(__instance, _ciws) && _ciwsSkip.Contains(interceptPosition)) __result = false;
        }
    }
}
