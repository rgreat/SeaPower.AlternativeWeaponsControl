// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The player's chip overrides as a layer of the mod over the game's rules (the game's rule lists and doctrine switches are not changed).
    /// "Off": the mod's AI hooks keep the launcher out of the unit's automatic fire (weapon selector, CIWS, ending automatic tasks).
    /// "On" where the rules say no - beta: the rule check (AutoEngageRules.Permits, the same prefix as the "On Tight" layer) says yes for the overridden ammunition / weapon class
    /// against the domain's target categories at that weapons status, Weapons Hold lets the unit look for targets (UnitHasHoldTimeAutoEngage); release: the two doctrine checks of the
    /// AI (SAMs / anti-ship missiles against surface targets) and "Auto attack surface" while the unit looks for targets. The weapon selector then keeps the launchers that are not
    /// overridden on out of the automatic fire where the rules do not allow them (the rule check answers per ammunition, not per launcher).
    /// </summary>
    public partial class AwcPlugin
    {
        [ThreadStatic] static bool _ovSkip;          // the mod asks the rules themselves (DocAllowed): no chip overrides in the answer
        [ThreadStatic] static object _surfItem;      // release: the unit's "Auto attack surface" item that answers yes while the unit looks for targets
        static int[] _catDom;                         // target category -> domain bits

        static int CatDom(int cat)
        {
            var t = _catDom;
            if (t == null)
            {
                t = new int[64];
                for (int i = 0; i < Domains.Length; i++) foreach (var c in DomainCats[i]) if (c >= 0 && c < 64) t[c] |= Domains[i];
                _catDom = t;
            }
            return cat >= 0 && cat < t.Length ? t[cat] : 0;
        }

        /// <summary>The lookups of the "on" overrides (ammunition -> domains, weapon class -> domains, per status), rebuilt when the overrides or the launchers changed.</summary>
        static void EnsureOnSets(object unit, UnitW w)
        {
            CachedLaunchers(unit, w);
            if (w.OnSetVersion == w.OvVersion) return;
            for (int s = 0; s < 3; s++)
            {
                w.OnAmmo[s].Clear(); Array.Clear(w.OnCls[s], 0, w.OnCls[s].Length);
                foreach (var kv in w.OvOn[s])
                {
                    Launcher l;
                    if (!w.ByIndex.TryGetValue(kv.Key, out l)) continue;
                    for (int i = 0; i < l.Ammo.Count; i++)
                    {
                        int dm = kv.Value & l.AmmoDom[i];
                        if (dm == 0) continue;
                        int old; w.OnAmmo[s].TryGetValue(l.Ammo[i], out old); w.OnAmmo[s][l.Ammo[i]] = old | dm;
                        for (int k = 0; k < 32; k++) if ((l.AmmoCls[i] & (1 << k)) != 0) w.OnCls[s][k] |= dm;
                    }
                }
            }
            w.OnSetVersion = w.OvVersion;
        }

        /// <summary>Beta: the rule check AutoEngageRules.Permits(rules, domain, class, category, status, ref context, any, ammoName, range) for the unit - yes when the player turned
        /// a launcher with that ammunition (or, without an ammunition name, of that weapon class) on against the category's domain at that status.</summary>
        static bool OvOnPermits(object unit, object[] a)
        {
            UnitW w;
            if (!UnitsW.TryGetValue(unit, out w) || w.OvOnCount == 0 || a[4] == null || a[3] == null || a[2] == null) return false;
            int gs = Convert.ToInt32(a[4]);   // WeaponStatus: Tight = 0, Free = 1, Hold = 2
            int s = gs == 1 ? 0 : gs == 0 ? 1 : 2;
            if (w.OvOn[s].Count == 0) return false;
            int d = CatDom(Convert.ToInt32(a[3]));
            if (d == 0 || !CanEngageFast(a[2], a[3])) return false;
            EnsureOnSets(unit, w);
            var ammo = a.Length > 7 ? a[7] as string : null;
            if (ammo != null) { int m; return w.OnAmmo[s].TryGetValue(ammo, out m) && (m & d) != 0; }
            int cls = Convert.ToInt32(a[2]);
            return cls >= 0 && cls < 32 && (w.OnCls[s][cls] & d) != 0;
        }

        /// <summary>Beta, Weapons Hold: the unit looks for targets only when a rule saying Always covers one of its weapons; a chip turned on at Hold does too.</summary>
        static void HoldTimePostfix(object __0, ref bool __result)
        {
            if (__result || __0 == null || !Enabled) return;
            UnitW w;
            if (UnitsW.TryGetValue(__0, out w) && w.OvOn[2].Count > 0) __result = true;
        }

        /// <summary>The weapon selector of the unit's automatic fire: the launchers turned off at the current status are taken out; where the player turned some launcher on against
        /// the domain, the launchers that are not overridden and that the rules do not allow are taken out too (the rule check let their ammunition in for the overridden one).</summary>
        static void OvSelectorFilter(object unit, UnitW w, int d, System.Collections.IList list)
        {
            int s = CurSt(unit);
            var off = w.OvOff[s]; var on = w.OvOn[s];
            if (off.Count == 0 && on.Count == 0) return;
            bool onD = false;
            foreach (var kv in on) if ((kv.Value & d) != 0) { onD = true; break; }
            for (int i = list.Count - 1; i >= 0; i--)
            {
                int idx, m;
                if (list[i] == null || !w.IndexOf.TryGetValue(list[i], out idx)) continue;
                if (off.TryGetValue(idx, out m) && (m & d) != 0) { list.RemoveAt(i); continue; }
                if (!onD || (on.TryGetValue(idx, out m) && (m & d) != 0)) continue;
                Launcher l;
                if (w.ByIndex.TryGetValue(idx, out l) && !RulesAt(unit, l, d, s)) list.RemoveAt(i);
            }
        }

        // ------------------------------------------------------------------ release game (doctrine switches)

        /// <summary>Release: AI.ShipSAMAntiSurfaceAutoEngagementBlocked / ShipAntiShipMissileAutoEngagementBlocked(ap, target): not blocked when the player turned a launcher with that
        /// ammunition on against the target's domain at the current status.</summary>
        static void LegacyBlockedPostfix(object __instance, object __0, object __1, ref bool __result)
        {
            if (!__result || !Enabled || __0 == null || __1 == null) return;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                UnitW w;
                if (unit == null || !UnitsW.TryGetValue(unit, out w) || w.OvOnCount == 0) return;
                int s = CurSt(unit);
                if (w.OvOn[s].Count == 0) return;
                int d = TargetDomain(__1);
                var ammo = R.S(R.F(__0, "_ammunitionFileName"));
                if (d == 0 || ammo == null) return;
                EnsureOnSets(unit, w);
                int m;
                if (w.OnAmmo[s].TryGetValue(ammo, out m) && (m & d) != 0) __result = false;
            }
            catch (Exception e) { TraceLimited("ov-legacy", 60f, "chip override (release doctrine): " + e.Message); }
        }

        /// <summary>Release: while the unit looks for targets (AI.GetPossibleTargetsList), its "Auto attack surface" says yes when the player turned a launcher on against
        /// surface, submarine or land targets at the current status.</summary>
        static void LegacyTargetsPrefix(object __instance, out object __state)
        {
            __state = _surfItem; _surfItem = null;
            if (!Enabled) return;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                UnitW w;
                if (unit == null || !UnitsW.TryGetValue(unit, out w) || w.OvOnCount == 0) return;
                var on = w.OvOn[CurSt(unit)];
                bool surf = false;
                foreach (var kv in on) if ((kv.Value & (DSur | DSub | DLnd)) != 0) { surf = true; break; }
                if (surf) _surfItem = R.P(R.P(unit, "TacticalDoctrine"), "AutoAttackSurface");
            }
            catch (Exception e) { TraceLimited("ov-surf", 60f, "chip override (auto attack surface): " + e.Message); }
        }

        static Exception LegacyTargetsFinalizer(object __state, Exception __exception) { _surfItem = __state; return __exception; }

        static void ResolvedValuePostfix(object __instance, ref bool __result)
        {
            if (!__result && _surfItem != null && ReferenceEquals(__instance, _surfItem)) __result = true;
        }

        /// <summary>Beta: ObjectBase.HandleEngageTasks hands an automatic gun task only to the mounts that AutoEngageRules.MountAllowedAgainst lets through, and the game
        /// decides that by weapon class only. A chip of one mount (one turret of four) is the player's override for that mount: here the answer follows the chip, so a mount
        /// switched on gets the task at once and a mount switched off never takes it (before, the switched-off turrets fired one salvo until the rules check stopped them,
        /// and a turret switched on later never got the task). Not for the AI's units; a mount without a chip override keeps the game's answer.</summary>
        /// <summary>Beta: the weapon classes the Standing Orders use for an ammunition (AutoEngageRules.AmmoClassMask: unit context, AmmoAllowedAgainst, saturation): a missile
        /// with a second role also gets the class of that role (Fire/DualRoleRulesPerTarget), for the player's units and for the tables without a unit. The game then takes for each
        /// target the class that can engage it (IsValidCell): URK-5 (ASuW, ASW second) follows the anti-ship rules against ships and the ASW missile rules against submarines.</summary>
        static void AmmoClassMaskPostfix(object ap, object owner, ref int __result)
        {
            try
            {
                if (ap == null || (owner != null && !R.B(R.P(owner, "IsPlayerObject")))) return;
                __result |= SecondaryClassBit(ap, owner);
            }
            catch { }
        }

        static void MountAllowedPostfix(object unit, object mount, string ammoName, object target, ref bool __result)
        {
            try
            {
                if (!Enabled || unit == null || mount == null || target == null || !R.B(R.P(unit, "IsPlayerObject"))) return;
                var w = W(unit);
                if (w.OvCount == 0) return;
                int d = TargetDomain(target); if (d == 0) return;
                Launcher l = null;
                foreach (var x in CachedLaunchers(unit, w)) if (ReferenceEquals(x.Ws, mount)) { l = x; break; }
                if (l == null || (l.Domains & d) == 0) return;
                bool eff = EffectiveAt(unit, w, l, d, CurSt(unit));
                if (eff != __result && _debug) TraceLimited("mount-ok" + l.Index + "/" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit), 5f,
                    "chip at hand-out: " + UidName(unit) + " " + WpnTag(l.Name) + " #" + l.Index + " -> " + UidName(target) + ": " + (eff ? "allowed by its chip" : "held by its chip"));
                __result = eff;
            }
            catch { }
        }

        static string ListIdx(UnitW w, System.Collections.IList list)
        {
            if (list == null || list.Count == 0) return "-";
            var sb = new System.Text.StringBuilder();
            foreach (var o in list) { int ix; sb.Append(o != null && w.IndexOf.TryGetValue(o, out ix) ? "#" + ix : "?").Append(' '); }
            return sb.ToString().Trim();
        }

        // Automatic gun tasks the mod made so that a mount the player switched on by its chip joins the fight (see JoinGuns)
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> _joinTasks = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();
        static readonly Dictionary<object, double> _joinAt = new Dictionary<object, double>();
        static MethodInfo _miInsertTask;
        static object InsertAutoTask(object unit, string ammo, object target)
        {
            try
            {
                if (_miInsertTask == null) foreach (var m in unit.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public))
                        if (m.Name == "InsertEngageTask" && m.GetParameters().Length == 8 && m.GetParameters()[1].ParameterType != typeof(UnityEngine.Vector3)) { _miInsertTask = m; break; }
                if (_miInsertTask == null) return null;
                return _miInsertTask.Invoke(unit, new object[] { ammo, target, UnityEngine.Vector3.zero, 1, 10, true, false, false });
            }
            catch (Exception e) { TraceLimited("join-err", 10f, "chip join: " + e.Message); return null; }
        }

        static bool IsJoinTask(object unit, string ammo, object target)
        {
            var tasks = R.F(unit, "_currentEngageTasks") as System.Collections.IList; if (tasks == null) return false;
            object dummy;
            foreach (var t in tasks) if (t != null && R.S(R.F(t, "_ammoId")) == ammo && ReferenceEquals(R.F(t, "_targetObject"), target) && _joinTasks.TryGetValue(t, out dummy)) return true;
            return false;
        }

        /// <summary>Beta: the game makes ONE automatic gun task per ammunition and target (AI.AutoFireGunsInRange skips an ammunition that a mount already fires at the target) and
        /// hands it out at once (the task leaves the list). A mount switched on by its chip later never gets one, so it idled while its sister turret fired. Here such a mount
        /// (free, in arc, loaded with that ammunition) gets a new automatic task of the game for the same target; the selector gives it only to the free mounts the chips allow.
        /// At most once per 3 s per mount.</summary>
        static void JoinGuns(object unit, UnitW w, int s, System.Collections.IList tasks, List<Launcher> ls)
        {
            if (w.OvOnCount == 0) return;
            double now = MissionTime();
            foreach (var busy in ls)
            {
                var bg = busy.Ws;
                if (!IsPlainGun(bg) || !R.B(R.F(bg, "_executingEngageTask")) || !R.B(R.F(bg, "_isAutoEngaging"))) continue;
                var tgt = R.F(bg, "_targetObject"); if (tgt == null || R.B(R.Call(tgt, "isAirTarget"))) continue;
                int d = TargetDomain(tgt); if (d == 0) continue;
                var ammo = R.S(R.F(R.F(R.F(bg, "_ammoForEngage"), "_ap"), "_ammunitionFileName")); if (ammo == null) continue;
                foreach (var l in ls)
                {
                    var g = l.Ws;
                    if (ReferenceEquals(g, bg) || !IsPlainGun(g) || Offline(g) || R.B(R.F(g, "_executingEngageTask")) || Ov(w, s, l.Index, d) != 1 || !EffectiveAt(unit, w, l, d, s)) continue;
                    if (!GunUsesAmmo(g, ammo)) continue;
                    try { if (!R.B(R.Call(g, "targetIsInFiringArc", ((UnityEngine.Transform)R.P(tgt, "transform")).position))) continue; } catch { continue; }
                    double at; if (_joinAt.TryGetValue(g, out at) && now - at < 3.0) continue;
                    _joinAt[g] = now;
                    if (IsJoinTask(unit, ammo, tgt)) continue;
                    var t = InsertAutoTask(unit, ammo, tgt);
                    if (t != null) _joinTasks.Add(t, true);
                    if (_debug) Trace("chip join: " + UidName(unit) + " " + WpnTag(l.Name) + " #" + l.Index + " joins " + WpnTag(busy.Name) + " #" + busy.Index + " -> " + UidName(tgt) + " (" + ammo + ")" + (t == null ? ": task not made" : ""));
                }
            }
            if (_joinAt.Count > 200) _joinAt.Clear();
        }

        // ------------------------------------------------------------------ automatic engagements that the rules no longer allow

        static MethodInfo _miOrderedTarget; static bool _orderedLooked;

        /// <summary>The player ordered this target (beta: AI.IsOrderedTarget; the release game has no such list: only the task's own flag tells).</summary>
        static bool OrderedTarget(object unit, object target)
        {
            var ai = R.F(unit, "_ai");
            if (ai == null || target == null) return false;
            if (!_orderedLooked) { _orderedLooked = true; _miOrderedTarget = ai.GetType().GetMethod("IsOrderedTarget", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); }
            try { return _miOrderedTarget != null && (bool)_miOrderedTarget.Invoke(ai, new[] { target }); } catch { return false; }
        }

        /// <summary>The unit's task list holds a player's (not automatic) task at this target.</summary>
        static bool HasPlayerTask(System.Collections.IList tasks, object target)
        {
            if (tasks == null || target == null) return false;
            foreach (var t in tasks) if (t != null && ReferenceEquals(R.F(t, "_targetObject"), target) && !R.B(R.F(t, "_isAutoAttack"))) return true;
            return false;
        }

        /// <summary>After the unit's task distribution (HandleEngageTasks): when the weapons status, the player's chip overrides or the rules changed, the automatic engagements that
        /// they no longer allow are ended - a mount busy with such a task stops, a queued automatic task that no launcher of the unit may fire any more leaves the list. The game itself
        /// checks the rules only when it creates an automatic task (and for gun mounts when it hands the task out), so a salvo planned at Weapons Free went on after the switch to Tight.
        /// Not touched: the player's orders (not automatic, an ordered target, a launcher's individual target). Checked at once on a change, else once a second.</summary>
        static void PurgeAgainstRules(object unit)
        {
            try
            {
                if (unit == null || !R.B(R.P(unit, "IsPlayerObject"))) return;
                if (!_legacy && !RulesAvailable) return;
                var w = W(unit);
                int s = CurSt(unit);
                int key = unchecked((((s * 7919) ^ w.OvVersion * 31) ^ w.DocVersion * 131071) ^ w.DocEpoch * 524287);
                double now = MissionTime();
                if (key == w.PurgeKey && now < w.PurgeAgain) return;
                w.PurgeKey = key; w.PurgeAgain = now + 1.0;   // at once when something changed, else once a second (a task the game created later, the release doctrine switches)
                var tasks = R.F(unit, "_currentEngageTasks") as System.Collections.IList;
                var ls = CachedLaunchers(unit, w);
                int ended = 0, removed = 0;
                // mounts busy with an automatic task that this mount may not fire now
                foreach (var l in ls)
                {
                    if (!R.B(R.F(l.Ws, "_executingEngageTask"))) continue;
                    var task = R.F(l.Ws, "_takenEngageTask");
                    // automatic: the task says so, or the mount engages by itself (the guns' automatic fire: WeaponSystem._isAutoEngaging, AI.AutoFireGunsInRange)
                    bool auto = task != null ? R.B(R.F(task, "_isAutoAttack")) : false;
                    if (!auto && R.B(R.F(l.Ws, "_isAutoEngaging"))) auto = task == null || R.B(R.F(task, "_isAutoAttack")) || !HasPlayerTask(tasks, R.F(l.Ws, "_targetObject"));
                    if (!auto || (task != null && PinOf(task) != null)) continue;
                    var tgt = task != null ? R.F(task, "_targetObject") : R.F(l.Ws, "_targetObject");
                    int d = TargetDomain(tgt);
                    if (d == 0 || (l.Domains & d) == 0) continue;
                    bool eff = EffectiveAt(unit, w, l, d, s), ord = OrderedTarget(unit, tgt);
                    if (_debug) TraceLimited("purge-m" + l.Index, 5f, "rules check: " + UidName(unit) + " " + WpnTag(l.Name) + " #" + l.Index + (string.IsNullOrEmpty(l.Loc) ? "" : " (" + l.Loc + ")") + " -> " + UidName(tgt) + " at Weapons " + StNames[s] + ": allowed=" + eff + " ordered=" + ord);
                    if (eff || ord) continue;
                    R.Call(l.Ws, "EndEngageTask", true); ended++;
                }
                // queued automatic tasks that no launcher of the unit may fire now
                if (tasks != null) for (int i = tasks.Count - 1; i >= 0; i--)
                {
                    var t = tasks[i];
                    if (t == null || !R.B(R.F(t, "_isAutoAttack")) || PinOf(t) != null) continue;
                    var tgt = R.F(t, "_targetObject");
                    int d = TargetDomain(tgt);
                    var ammo = R.S(R.F(t, "_ammoId"));
                    if (d == 0 || ammo == null || OrderedTarget(unit, tgt)) continue;
                    bool any = false, carried = false;
                    foreach (var l in ls)
                    {
                        int ix = l.Ammo.IndexOf(ammo);
                        if (ix < 0 || ix >= l.AmmoDom.Length || (l.AmmoDom[ix] & d) == 0) continue;
                        carried = true;
                        if (EffectiveAt(unit, w, l, d, s)) { any = true; break; }
                    }
                    if (!carried || any) continue;
                    foreach (var l in ls)
                        if (R.B(R.F(l.Ws, "_executingEngageTask")) && ReferenceEquals(R.F(l.Ws, "_takenEngageTask"), t)) { R.Call(l.Ws, "EndEngageTask", true); ended++; }
                    if (i < tasks.Count && ReferenceEquals(tasks[i], t)) { tasks.RemoveAt(i); removed++; }
                }
                if (!_legacy) JoinGuns(unit, w, s, tasks, ls);
                if (_debug) GunIdleTrace(unit, w, s, tasks, ls);
                if (ended + removed > 0) Trace("rules check: " + UidName(unit) + " at Weapons " + StNames[s] + ": " + ended + " mount(s) stopped, " + removed + " automatic task(s) removed (not allowed by the Standing Orders / the chips now)");
            }
            catch (Exception e) { TraceLimited("purge", 30f, "rules check of automatic tasks: " + e.Message); }
        }

        /// <summary>Beta: AI.AutoEngageSelfDefenceExempt(target) lets the AI engage a target among the unit's threats (a hostile ship in its weapon range, an incoming missile...)
        /// whatever the rules say (task creation, the guns' automatic attack, staying engaged). For the player's units only the player's ordered targets stay exempt: the unit
        /// follows its rules and the player's chips.</summary>
        static bool SelfDefencePrefix(object __instance, object __0, ref bool __result)
        {
            if (!Enabled || __0 == null) return true;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                if (unit == null || !R.B(R.P(unit, "IsPlayerObject"))) return true;
                __result = OrderedTarget(unit, __0);
                return false;
            }
            catch (Exception e) { TraceLimited("selfdef", 60f, "self-defence exemption: " + e.Message); return true; }
        }

        internal static void PatchChipOverrides(Harmony harmony, Assembly asm)
        {
            const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var me = typeof(AwcPlugin);
            string ok = "";
            try
            {
                if (_legacy)
                {
                    var ai = asm.GetType("SeaPower.AI");
                    foreach (var n in new[] { "ShipSAMAntiSurfaceAutoEngagementBlocked", "ShipAntiShipMissileAutoEngagementBlocked" })
                    {
                        var m = ai == null ? null : ai.GetMethod(n, all);
                        if (m == null) { Trace("chip overrides: AI." + n + " not found"); continue; }
                        try { harmony.Patch(m, postfix: new HarmonyMethod(me.GetMethod("LegacyBlockedPostfix", all))); ok += " " + n; } catch (Exception e) { Trace("chip overrides: " + n + ": " + e.Message); }
                    }
                    var gl = ai == null ? null : ai.GetMethod("GetPossibleTargetsList", all, null, Type.EmptyTypes, null);
                    var tog = asm.GetType("SeaPower.TacticalDoctrineToggleViewModel");
                    var rv = tog == null ? null : tog.GetProperty("ResolvedValue", BindingFlags.Instance | BindingFlags.Public);
                    if (gl != null && rv != null && rv.GetGetMethod() != null)
                    {
                        try
                        {
                            harmony.Patch(rv.GetGetMethod(), postfix: new HarmonyMethod(me.GetMethod("ResolvedValuePostfix", all)));
                            harmony.Patch(gl, prefix: new HarmonyMethod(me.GetMethod("LegacyTargetsPrefix", all)), finalizer: new HarmonyMethod(me.GetMethod("LegacyTargetsFinalizer", all)));
                            ok += " AutoAttackSurface";
                        }
                        catch (Exception e) { Trace("chip overrides: auto attack surface: " + e.Message); }
                    }
                    else Trace("chip overrides: AI.GetPossibleTargetsList " + (gl != null) + ", ResolvedValue " + (rv != null));
                }
                else if (RulesAvailable)
                {
                    var t = asm.GetType("SeaPower.AutoEngageRules");
                    var ht = t == null ? null : t.GetMethod("UnitHasHoldTimeAutoEngage", BindingFlags.Static | BindingFlags.Public);
                    if (ht != null)
                    {
                        try { harmony.Patch(ht, postfix: new HarmonyMethod(me.GetMethod("HoldTimePostfix", all))); ok += " UnitHasHoldTimeAutoEngage"; } catch (Exception e) { Trace("chip overrides: hold: " + e.Message); }
                    }
                    else Trace("chip overrides: AutoEngageRules.UnitHasHoldTimeAutoEngage not found: a chip turned on at Weapons Hold does not make the unit look for targets");
                    var aiT = asm.GetType("SeaPower.AI");
                    var sd = aiT == null ? null : aiT.GetMethod("AutoEngageSelfDefenceExempt", all);
                    if (sd != null)
                    {
                        try { harmony.Patch(sd, prefix: new HarmonyMethod(me.GetMethod("SelfDefencePrefix", all))); ok += " AutoEngageSelfDefenceExempt"; } catch (Exception e) { Trace("chip overrides: self-defence: " + e.Message); }
                    }
                    else Trace("chip overrides: AI.AutoEngageSelfDefenceExempt not found: threats stay exempt from the rules");
                    var acm = t == null ? null : t.GetMethod("AmmoClassMask", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                    if (acm != null)
                    {
                        try { harmony.Patch(acm, postfix: new HarmonyMethod(me.GetMethod("AmmoClassMaskPostfix", all))); ok += " AmmoClassMask"; } catch (Exception e) { Trace("chip overrides: dual role: " + e.Message); }
                    }
                    else Trace("chip overrides: AutoEngageRules.AmmoClassMask not found: dual-role missiles keep one weapon class");
                    var ma = t == null ? null : t.GetMethod("MountAllowedAgainst", BindingFlags.Static | BindingFlags.Public);
                    if (ma != null)
                    {
                        try { harmony.Patch(ma, postfix: new HarmonyMethod(me.GetMethod("MountAllowedPostfix", all))); ok += " MountAllowedAgainst"; } catch (Exception e) { Trace("chip overrides: mount: " + e.Message); }
                    }
                    else Trace("chip overrides: AutoEngageRules.MountAllowedAgainst not found: single chips act only through the rules check");
                    ok += " (Permits: with the On Tight layer)";
                }
            }
            catch (Exception e) { Trace("chip overrides patch: " + e.Message); }
            Trace("chip overrides: patched" + (ok.Length > 0 ? ok : " nothing"));
        }
    }
}
