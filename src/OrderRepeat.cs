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
    /// Missiles fire until the target is destroyed. Two origins:
    ///  - the player's click on a target (the game's right click on a contact: UnitSelectedState.AutoAttack -> AI.AutoAttackByClick(ignoreExecuting: true))
    ///    makes ONE task with a salvo of one shot; a launcher takes it, fires and the order is over (ObjectBase.HandleEngageTasks counts the shots down for every
    ///    weapon except a gun). The click is remembered (the unit, the target and the missile ammunition) and, like the game's own auto-engagement (AI.BidOnEngagement),
    ///    the salvo still needed is worked out once a second with AutoEngageRules.SaturationSalvo (the missiles in flight and the committed ones counted) and ordered
    ///    through the game's AutoAttackByClick (only missiles, no player feedback) when the unit has no task for the target and no launcher carrying one out.
    ///  - the game's own automatic attack (AI.AutoAttackOpponentInRange -> ObjectBase.InsertEngageTask(autoAttack: true)): the task is remembered the same way, so the
    ///    engagement goes on while the target is alive and ammunition is left (the game orders one salvo and then waits; a missile that misses and flies on holds
    ///    its damage assessment for minutes - the fire stalled after the first shot). Only anti-ship, land attack and ASW missiles of the player's units.
    /// It ends when the target is destroyed, on Cease fire, with a new click, when the ammunition is over (winchester), or - for the automatic ones - when the
    /// weapons status no longer allows the launcher (Tight = only where a chip or a rule says yes). The wait for the missiles already in flight (the game's own
    /// damage assessment) is limited to CommittedMax seconds: foreign shooters and slow missiles kept the plot "committed" for minutes and the order stalled after
    /// the first salvo (the trace 00:08:46 - 00:13:17: four Harpoons away, the target alive for another 4.5 minutes, not one new order, until the user clicks the
    /// ready buttons by hand). While the order goes on the launchers are reloaded right after each launch (the warm-up demand counts the remembered order in,
    /// WarmUp.NeedHotWhy). Ships, submarines and ground units only (an aircraft has its own attack logic).
    /// </summary>
    public partial class AwcPlugin
    {
        sealed class Repeat { public object Target; public string Ammo; public double Next, Active, Wait; public bool Click; }
        static readonly Dictionary<object, Repeat> _repeats = new Dictionary<object, Repeat>(new RefCmp());
        static MethodInfo _miClick, _miInsert;
        static object _typeMissile;
        static bool _repeating;
        /// <summary>The longest wait for the missiles already in flight (the game's damage assessment, MissilesCommittedAgainst counts the whole taskforce's).
        /// After it the next salvo is ordered anyway: the reload of the launchers takes about as long, so the fire continues without a dead gap.</summary>
        const double CommittedMax = 120.0;

        void HookOrderRepeat(Harmony harmony, Assembly asm)
        {
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var ai = asm.GetType("SeaPower.AI");
            var amT = asm.GetType("SeaPower.Ammunition");
            var typeT = amT == null ? null : amT.GetNestedType("Type", BindingFlags.Public | BindingFlags.NonPublic);
            _miClick = ai == null ? null : ai.GetMethod("AutoAttackByClick", inst | BindingFlags.DeclaredOnly);
            var upd = ai == null ? null : ai.GetMethod("OnUpdate", inst, null, Type.EmptyTypes, null);
            var cf = _tObjectBase == null ? null : _tObjectBase.GetMethod("CeaseFire", inst | BindingFlags.DeclaredOnly);
            if (_miClick == null || upd == null || cf == null || typeT == null || !Enum.IsDefined(typeT, "Missile"))
            { Trace("Click on a target: missiles until destroyed: AI.AutoAttackByClick / OnUpdate, ObjectBase.CeaseFire or Ammunition.Type not found: the click stays one salvo"); return; }
            _typeMissile = Enum.Parse(typeT, "Missile");
            harmony.Patch(_miClick, postfix: Hm("ClickOrderPostfix"));
            harmony.Patch(upd, postfix: Hm("RepeatPostfix"));
            harmony.Patch(cf, postfix: Hm("RepeatCeasePostfix"));
            // the game's own automatic attack tasks (AI.AutoAttackOpponentInRange and the other auto makers use the 8 parameter overload without a Vector3 position,
            // the same one the mod's gun join uses): their missile tasks against surface, land and submarine targets are remembered like a click
            foreach (var m in _tObjectBase.GetMethods(inst | BindingFlags.DeclaredOnly))
            {
                if (m.Name != "InsertEngageTask") continue;
                var ps = m.GetParameters();
                if (ps.Length == 8 && ps[1].ParameterType != typeof(Vector3)) { _miInsert = m; break; }
            }
            if (_miInsert != null) harmony.Patch(_miInsert, postfix: Hm("AutoOrderPostfix"));
            else Trace("click order: ObjectBase.InsertEngageTask not found: the automatic missile engagements are not continued");
        }

        static bool ClickOptOn() { return _inst != null && (_inst._clickRepeat == null || _inst._clickRepeat.Value) && Enabled; }
        static bool AutoOptOn() { return _inst != null && (_inst._autoRepeat == null || _inst._autoRepeat.Value) && Enabled; }
        static bool RepeatOn(Repeat r) { return r != null && (r.Click ? ClickOptOn() : AutoOptOn()); }

        /// <summary>The player's click (the only caller with ignoreExecuting and the player's feedback both set): remember the target when the click ordered a missile.</summary>
        static void ClickOrderPostfix(object __instance, object targetObject, bool ignoreExecuting, bool showPlayerFeedback)
        {
            try
            {
                if (_repeating || !ignoreExecuting || !showPlayerFeedback || targetObject == null || !ClickOptOn()) return;
                var bo = R.F(__instance, "_baseObject");
                if (bo == null || !R.B(R.P(bo, "IsPlayerObject")) || !IsRepeatShooter(bo)) return;
                _repeats.Remove(bo);   // a new click replaces the earlier order
                string ammo = null;
                var tasks = R.F(bo, "_currentEngageTasks") as IList;
                if (tasks != null)
                    foreach (var t in tasks)
                        if (t != null && ReferenceEquals(R.F(t, "_targetObject"), targetObject) && IsMissileTask(t))
                        {
                            ammo = R.S(R.F(t, "_ammoId"));
                            int sv = RepeatSalvo(__instance, bo, targetObject, ammo, true);
                            if (sv > R.I(R.F(t, "_shotsToFire"))) { R.SetF(t, "_shotsToFire", sv); if (_debug) Trace("click order: the game's salvo " + sv + " " + ammo + " against " + UName(targetObject)); }
                            break;
                        }
                if (ammo == null) return;   // the click gave no missile an order: nothing to repeat
                double now = MissionTime();
                _repeats[bo] = new Repeat { Target = targetObject, Ammo = ammo, Next = now + 1.0, Active = now, Click = true };
                TraceLog("repc" + R.I(R.P(bo, "UniqueID")), 5f, "click order: missiles go on until " + UName(targetObject) + " is destroyed: " + UName(bo) + " " + ammo);
            }
            catch (Exception e) { Trace("click order: " + e.Message); }
        }

        /// <summary>The game's own automatic attack (AI.AutoAttackOpponentInRange -> InsertEngageTask(autoAttack: true)): remember the missile tasks against surface,
        /// land and submarine targets the same way a click is, so the engagement goes on while the target is alive and ammunition is left. A click order of the
        /// unit is never replaced; an older automatic order of the same unit is (the newest task is the one the unit is working at).</summary>
        static void AutoOrderPostfix(object __instance, object __result)
        {
            try
            {
                // The click wake's registration (the stacking fix): an automatic missile task the woken decision placed at a target of the woken domain
                // marks the target engaged for this unit - the wake (ChipOverride.HandledPostfix) does not release it again in the same window. Runs
                // before the option gates: the wake exists whatever the repeat options say; a task inserted by the mod itself is skipped (_repeating).
                if (__result != null && __instance != null && !_repeating && R.B(R.F(__result, "_isAutoAttack")) && IsMissileTask(__result))
                {
                    // The patch is on ObjectBase.InsertEngageTask: __instance IS the base object. The old read of a "_baseObject" field
                    // answered null on it (ObjectBase has no such field - found in the game's code), so this postfix never did anything:
                    // the wake's engagement registration never fired (trace 17:44: not one "chip wake:" line, the stacking went on through
                    // the launcher hand-out gap) and the automatic repeat registration was dead the same way.
                    var wob = __instance;
                    var wtg = R.F(__result, "_targetObject");
                    if (wob != null && R.B(R.P(wob, "IsPlayerObject")) && wtg != null && !R.B(R.P(wtg, "IsDestroyed")))
                    {
                        int wd = TargetDomain(wtg);
                        UnitW ww;
                        if (wd != 0 && UnitsW.TryGetValue(wob, out ww))
                        {
                            int ws = CurSt(wob);
                            // The wake that released the target: the click's window (a click, a chip reset or a standing-orders transition stamped
                            // into ClickDom / ClickUntil), or a persistent chip-on override (the override branch of ChipOverride.HandledPostfix
                            // releases without any window). Both need the registration: the launcher's task is consumed by the launch, so in the
                            // launch-to-impact gap only this list sees that the wake's engagement is under way (the reported stacking).
                            if ((MissionTime() < ww.ClickUntil && (ww.ClickDom[ws] & wd) != 0) || OvReleases(ww, ws, wd))
                            {
                                if (ww.ClickEngagedStamp != ww.ClickUntil) { ww.ClickEngaged.Clear(); ww.ClickEngagedStamp = ww.ClickUntil; }
                                bool has = false;
                                for (int i = 0; i < ww.ClickEngaged.Count; i++) if (ReferenceEquals(ww.ClickEngaged[i], wtg)) { has = true; break; }
                                if (!has)
                                {
                                    ww.ClickEngaged.Add(wtg);
                                    if (_debug) Trace("chip wake: " + UName(wob) + " engaged " + UName(wtg) + ": the wake does not release the target again (the chip's engagement is under way)");
                                }
                            }
                        }
                    }
                }
                if (__result == null || __instance == null || _repeating || !AutoOptOn()) return;
                var bo = __instance;   // the same: __instance is the ObjectBase itself, the "_baseObject" read always answered null
                if (!R.B(R.P(bo, "IsPlayerObject")) || !IsRepeatShooter(bo)) return;
                if (!R.B(R.F(__result, "_isAutoAttack")) || !IsMissileTask(__result)) return;
                var tg = R.F(__result, "_targetObject");
                if (tg == null || R.B(R.P(tg, "IsDestroyed"))) return;
                int d = TargetDomain(tg);
                if (d == 0 || (d & DAir) != 0) return;   // anti-ship, land attack and ASW missiles only: the air defence re-evaluates by itself
                string ammo = R.S(R.F(__result, "_ammoId"));
                if (ammo == null) return;
                Repeat r;
                if (_repeats.TryGetValue(bo, out r))
                {
                    if (r.Click) return;                                                                     // the player's click order wins
                    if (ReferenceEquals(r.Target, tg) && r.Ammo == ammo) return;                             // already followed
                    TraceLog("aore" + R.I(R.P(bo, "UniqueID")), 5f, "auto order: the earlier order at " + UName(r.Target) + " is replaced: " + UName(bo) + " " + ammo + " -> " + UName(tg));
                }
                double now = MissionTime();
                _repeats[bo] = new Repeat { Target = tg, Ammo = ammo, Next = now + 1.0, Active = now, Click = false };
                TraceLog("aoreg" + R.I(R.P(bo, "UniqueID")), 5f, "auto order: missiles go on until " + UName(tg) + " is destroyed: " + UName(bo) + " " + ammo);
            }
            catch (Exception e) { Trace("auto order: " + e.Message); }
        }

        static bool IsRepeatShooter(object bo)
        {
            for (var t = bo.GetType(); t != null; t = t.BaseType)
            {
                var n = t.Name;
                if (n == "Vessel" || n == "Submarine" || n == "LandUnit") return true;
                if (n == "Aircraft") return false;
            }
            return false;
        }

        static bool IsMissileTask(object task)
        {
            var a = R.F(task, "_ammunition");
            var ap = a == null ? null : R.F(a, "_ap");
            var ty = ap == null ? null : R.F(ap, "_type");
            return ty != null && ty.ToString() == "Missile";
        }

        /// <summary>From the unit's AI update (the game's own loop; only a unit with a remembered order does anything): the next missile when nothing is left to wait for.</summary>
        static void RepeatPostfix(object __instance)
        {
            try
            {
                ChipOrderTick(__instance);   // the chip ON order (below): the player's chip turned on engages like a click, while its window lasts
                if (_repeats.Count == 0) return;
                var bo = R.F(__instance, "_baseObject");
                Repeat r; if (bo == null || !_repeats.TryGetValue(bo, out r)) return;
                double now = MissionTime();
                if (now < r.Next) return;
                r.Next = now + 1.0;
                var tg = r.Target;
                string tag = r.Click ? "click order" : "auto order";
                string uid = R.I(R.P(bo, "UniqueID")).ToString();
                if (!RepeatOn(r) || R.B(R.P(bo, "IsDestroyed")) || tg == null || R.B(R.P(tg, "IsDestroyed")))
                {
                    _repeats.Remove(bo);
                    TraceLog("rep-ov" + uid, 5f, tag + ": over (" + (!RepeatOn(r) ? "option off" : "target or unit destroyed") + ") " + UName(bo));
                    return;
                }
                if (RepeatBusy(bo, tg))
                {
                    r.Active = now; r.Wait = 0.0;
                    TraceLog("rep-busy" + uid, 30f, tag + ": busy at " + UName(tg) + " (a task of the unit or a launcher carrying one out)");
                    return;
                }
                // the automatic continuation obeys the weapons status: at Tight / Hold it goes on only where a rule or the player's chip keeps a launcher allowed
                if (!r.Click && !RepeatAllowedByRoe(bo, tg, r.Ammo))
                {
                    _repeats.Remove(bo);
                    TraceLog("rep-roe" + uid, 5f, tag + ": over (Weapons " + StNames[CurSt(bo)] + " does not allow " + r.Ammo + " at " + UName(tg) + ") " + UName(bo));
                    return;
                }
                int salvo = RepeatSalvo(__instance, bo, tg, r.Ammo, false);
                if (salvo <= 0)
                {
                    int left = -1; try { left = R.I(R.Call(bo, "getAmmunitionAmountByName", r.Ammo)); } catch { }
                    if (left == 0)   // winchester: nothing left to repeat
                    { _repeats.Remove(bo); TraceLog("rep-win" + uid, 5f, tag + ": over (winchester) " + UName(bo) + " -> " + UName(tg)); return; }
                    if (r.Wait <= 0.0) r.Wait = now;   // the damage-assessment wait starts (a salvo is committed against the target: in the air)
                    if (now - r.Wait < CommittedMax)
                    {
                        r.Active = now;
                        TraceLog("rep-com" + uid, 15f, tag + ": waiting for the missiles in flight at " + UName(tg) + " (up to " + (int)CommittedMax + " s, " + (int)(CommittedMax - (now - r.Wait)) + " s left)");
                        return;
                    }
                    TraceLog("rep-go" + uid, 30f, tag + ": the damage-assessment wait is over (" + (int)CommittedMax + " s), ordered anyway " + UName(bo) + " -> " + UName(tg));
                    salvo = RepeatSalvo(__instance, bo, tg, r.Ammo, true);   // the same salvo, asked without the committed wait
                    if (salvo <= 0)
                    {
                        int left2 = -1; try { left2 = R.I(R.Call(bo, "getAmmunitionAmountByName", r.Ammo)); } catch { }
                        if (left2 > 0) salvo = 1;   // the guidance channels are still busy with the earlier missile: fire one - the game's click path needs no free channel
                        else { r.Active = now; return; }   // nothing to order after all (the load): the order stays alive
                    }
                }
                else r.Wait = 0.0;
                var ps = _miClick.GetParameters();
                var args = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++)
                {
                    switch (ps[i].Name)
                    {
                        case "targetObject": args[i] = tg; break;
                        case "ammoType": args[i] = _typeMissile; break;
                        case "ignoreExecuting": args[i] = false; break;
                        case "salvo": args[i] = salvo; break;
                        case "showPlayerFeedback": args[i] = false; break;
                        default: args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null); break;
                    }
                }
                _repeating = true;
                try { _miClick.Invoke(__instance, args); }
                finally { _repeating = false; }
                if (RepeatBusy(bo, tg))
                {
                    r.Active = now; r.Wait = 0.0;
                    TraceLog("rep-ok" + uid, 5f, tag + ": " + salvo + " more ordered " + UName(bo) + " -> " + UName(tg));
                }
                else
                {
                    // the game did not take the order yet (the rails are empty, the launchers are busy): the order goes on, try again soon -
                    // the launchers are being reloaded for it (WarmUp.LaunchPostfix), so the next salvo fires as soon as they are ready
                    r.Active = now; r.Next = now + 5.0;
                    TraceLog("rep-try" + uid, 20f, tag + ": no launcher took the order yet, retrying " + UName(bo) + " -> " + UName(tg));
                }
            }
            catch (Exception e) { _repeating = false; Trace("order repeat: " + e.Message); }
        }

        /// <summary>The weapons status lets the automatic continuation go on with the ammunition: at Weapons Free always; at Tight / Hold when a rule or the
        /// player's chip keeps one of the launchers that carry it allowed against the target's domain (the same answer the selector and the purge use).</summary>
        static bool RepeatAllowedByRoe(object bo, object tg, string ammo)
        {
            int s = CurSt(bo);
            if (s == 0) return true;
            int d = TargetDomain(tg);
            if (d == 0) return true;
            UnitW w = W(bo);
            foreach (var l in CachedLaunchers(bo, w))
            {
                int ix = l.Ammo.IndexOf(ammo);
                if (ix < 0 || ix >= l.AmmoDom.Length || (l.AmmoDom[ix] & d) == 0) continue;
                if (EffectiveAt(bo, w, l, d, s)) return true;
            }
            return false;
        }

        /// <summary>The remembered order of the unit goes on with the missile ammunition `names` holds (null: no order) - the warm-up demand counts it in
        /// (WarmUp.NeedHotWhy), so the launchers are reloaded right after each launch while the fire continues.</summary>
        internal static bool ClickOrderFor(object bo, List<string> names)
        {
            Repeat r;
            return bo != null && _repeats.TryGetValue(bo, out r) && RepeatOn(r) && r.Ammo != null && names.Contains(r.Ammo);
        }

        static MethodInfo _miSat;
        static bool _satLooked;

        /// <summary>The salvo the game's own AI orders against a surface/land target (AI.cs, the engage-order builder): ceil(target.MissilesToSaturateValue / missile._saturationValue),
        /// replaced by AutoEngageRules.SaturationSalvo when the unit's rules have one, at most the missiles left and the free guidance channels. Once it is in the air the game waits:
        /// it orders again only when nothing is committed against the target (MissilesCommittedAgainst: the missiles in flight at it and the tasks of the taskforce). `first` = the
        /// click's own task is the only commitment: the salvo is asked for without that wait.</summary>
        static int RepeatSalvo(object ai, object bo, object tg, string ammoId, bool first)
        {
            try
            {
                if (!first && R.F(tg, "_incomingWeapons") != null)
                {
                    float committed = 0f;
                    try { committed = Convert.ToSingle(R.Call(ai, "MissilesCommittedAgainst", tg)); } catch { }
                    if (committed > 0f) return 0;
                }
                var ammo = R.Call(bo, "getAmmunitionByName", ammoId);
                var ap = ammo == null ? null : R.F(ammo, "_ap");
                if (ap == null) return 1;
                float sat = Math.Max(Convert.ToSingle(R.F(ap, "_saturationValue") ?? 1f), 0.1f);
                float need = Convert.ToSingle(R.P(tg, "MissilesToSaturateValue") ?? 2f);
                float n = (float)Math.Ceiling(need / sat);
                if (!_satLooked)
                {
                    _satLooked = true;
                    var t = _gameAsm == null ? null : _gameAsm.GetType("SeaPower.AutoEngageRules");
                    _miSat = t == null ? null : t.GetMethod("SaturationSalvo", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                }
                if (_miSat != null && n > 0f)
                {
                    var ps = _miSat.GetParameters();
                    var args = new object[ps.Length];
                    for (int i = 0; i < ps.Length; i++) args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : null;
                    args[0] = bo; args[1] = ap; args[2] = tg;
                    var res = _miSat.Invoke(null, args);
                    if (res != null) n = (int)res;
                }
                int left = R.I(R.Call(bo, "getAmmunitionAmountByName", ammoId));
                int salvo = (int)Math.Clamp(n, 0f, left);
                if (R.B(R.F(ap, "_requiresGuidance")) && salvo > 0)
                    try { salvo = Math.Min(salvo, R.I(R.Call(ai, "FreeGuidanceChannelsForAmmo", ammoId, tg))); } catch { }
                return Math.Max(0, salvo);
            }
            catch (Exception e) { Trace("click order salvo: " + e.Message); return 1; }
        }

        /// <summary>Something is still to be done for the target: a task of the unit or a launcher carrying one out (the missiles in flight are counted by the salvo math).
        /// A launcher with empty rails is skipped: its shot is away and it only reloads - its engage flags can linger for the whole reload (the trace 00:08:37:
        /// taken=uid 301 with an empty order list) and must not stall the repeat for minutes.</summary>
        static bool RepeatBusy(object bo, object tg)
        {
            var tasks = R.F(bo, "_currentEngageTasks") as IList;
            if (tasks != null)
                foreach (var t in tasks) if (t != null && ReferenceEquals(R.F(t, "_targetObject"), tg)) return true;
            foreach (var l in CachedLaunchers(bo, W(bo)))
            {
                var ws = l.Ws;
                if (ws == null || !R.Is(ws, _tLauncher) || !R.B(R.F(ws, "_executingEngageTask")) || !ReferenceEquals(R.F(ws, "_targetObject"), tg)) continue;
                if (Loaded(ws) == 0) continue;   // the shot is away, the rails are empty: nothing is being carried out any more
                return true;
            }
            return false;
        }

        /// <summary>Cease fire (the player's, or the game's own: winchester, a closer allied shooter): the order is over.</summary>
        static void RepeatCeasePostfix(object __instance)
        {
            try { if (__instance != null && _repeats.Count > 0 && _repeats.Remove(__instance) && _debug) Trace("order: over (Cease fire) " + UName(__instance)); }
            catch { }
        }

        // ------------------------------------------------------------------ the chip ON order: a click without a click
        // Design (the user): a chip pair the PLAYER turned on - by a click on the chip, by dropping the overrides (right click), or by a standing-orders
        // transition without any click (WakeOnTransitions: the status moved Tight -> Free, a doctrine switch flipped) - is a human order, and the human
        // order must engage the way a direct click on the weapon does, not wait on the unit's own decision pipeline. Trace 01:03 (build .2230): the
        // click wake let the decision run, but the URK-5 of the Burevestnik got its task 13 s later and its selector refused the ammunition twice on
        // the way ("auto select ... pick=none"), the launch came only after the trace ended. So all three ON events stamp ClickDom / ClickUntil
        // (WeaponsModel.cs), and while the window lasts this tick places the order itself. The human order outranks the saturation: the click path
        // needs no free guidance channel, and ChipBusy lets only a missile task or a missile launcher of the unit hold the order - guns and the
        // torpedoes / missiles of the taskforce in flight do not. Release game only (_legacy); the beta runs its own rule machinery.
        // Refinement (the user, after the .2307 trace worked): on a chip event only the launchers whose pair BECAME on may fire - the pairs already
        // on repeat nothing, the player's command changed nothing for them. The wake is already a rising-edge one (per pair), but the order went out
        // at the DOMAIN level through AI.AutoAttackByClick, and the game handed it to any admissible missile launcher - an already-on one included.
        // Now the tick keeps the pairs the event turned on (UnitW.ClickPairs) and orders per AMMUNITION of those launchers through
        // ObjectBase.InsertEngageTask - the same call the game's own auto attack and the mod's gun join use: the task carries the ammunition, so only
        // the launchers that carry it can execute it, and they are the ones the chip actually turned on (two mounts of one ammunition share the task,
        // the way the game's own click distributes it). The task is a player's order (autoAttack: false - the rules check never purges it), its salvo
        // is the saturation one asked without the committed-missiles wait (the same math the game's click applies in ClickOrderPostfix), and the
        // repeat is registered here by hand - the postfix of AutoAttackByClick does not run for a direct insertion. A rise without missile ammunition
        // for the target (guns, torpedoes) orders nothing here: those run the unit's own decision the wake released, and that decision is itself scoped
        // to the pairs the event turned on while the window lasts (WeaponsAi.ChipWindowFilter: the pairs already on are out of the selector's offer for
        // new automatic orders). Where InsertEngageTask is not found the old domain-wide click order stays as the fallback.
        // Off when the pair is turned off again: the click off withdraws the pending order (WeaponsModel.Cycle / ResetToDefault clear the wake).

        sealed class ChipOrder { public object Target; public bool Taken; }
        static readonly Dictionary<object, ChipOrder> _chipOrders = new Dictionary<object, ChipOrder>(new RefCmp());

        /// <summary>The unit's AI update tick: while a chip ON window lasts, order the ammunition of the launchers the event turned on at the unit's best
        /// target of the clicked domains (one attempt a second; the window is 30 s). The order placed, the game's own machinery takes over (the task is
        /// a player's order, the repeat registered here remembers the fire until the target is destroyed).</summary>
        static void ChipOrderTick(object ai)
        {
            try
            {
                if (!Enabled || !_legacy) return;
                var bo = R.F(ai, "_baseObject");
                if (bo == null || !R.B(R.P(bo, "IsPlayerObject")) || R.B(R.P(bo, "IsDestroyed"))) return;
                UnitW w;
                if (!UnitsW.TryGetValue(bo, out w)) return;
                double now = MissionTime();
                if (now >= w.ClickUntil)
                {
                    // the window is over: the pairs it turned on stop being an open order
                    if (_chipOrders.Count > 0) _chipOrders.Remove(bo);
                    if (w.ChipPlaced.Count > 0) w.ChipPlaced.Clear();
                    for (int i = 0; i < 3; i++) if (w.ClickPairs[i].Count > 0) w.ClickPairs[i].Clear();
                    return;
                }
                int s = CurSt(bo);
                int doms = w.ClickDom[s];
                if (doms == 0 || now < w.ChipTry) return;
                w.ChipTry = now + 1.0;
                object best = null; int bp = int.MinValue;
                var dict = R.F(ai, "_possibleTargetsWithPriorities") as IDictionary;
                if (dict != null)
                    foreach (DictionaryEntry de in dict)
                    {
                        var t = de.Key;
                        if (t == null || R.B(R.P(t, "IsDestroyed"))) continue;
                        int d = TargetDomain(t);
                        if ((d & doms) == 0 || (d & DAir) != 0 || ChipBusy(bo, t)) continue;   // aircraft: the air doctrine has its own engagement path (FreeAir); engaged by a missile already: not a candidate
                        int p; try { p = Convert.ToInt32(de.Value); } catch { p = 0; }
                        if (p > bp) { bp = p; best = t; }
                    }
                if (best == null) return;
                if (_miInsert == null || _miClick == null || _typeMissile == null) { FallbackClickOrder(ai, bo, w, s, best, now); return; }
                int dBest = TargetDomain(best);
                CachedLaunchers(bo, w);
                var ammos = new List<string>();
                foreach (var key in w.ClickPairs[s])   // only the pairs THIS event turned on: a launcher already on repeats nothing (the user's rule)
                {
                    Launcher l;
                    if (!w.ByIndex.TryGetValue(key / 64, out l)) continue;
                    for (int i = 0; i < l.Ammo.Count && i < l.AmmoDom.Length; i++)
                    {
                        if ((l.AmmoDom[i] & dBest) == 0 || ammos.Contains(l.Ammo[i])) continue;
                        object ap = null; try { ap = R.F(R.Call(bo, "getAmmunitionByName", l.Ammo[i]), "_ap"); } catch { }
                        var ty = ap == null ? null : R.F(ap, "_type");
                        if (ty == null || ty.ToString() != "Missile") continue;   // torpedoes and guns run the unit's own decision the wake released (scoped to the rising pairs, WeaponsAi.ChipWindowFilter)
                        ammos.Add(l.Ammo[i]);
                    }
                }
                if (ammos.Count == 0)
                {
                    TraceLimited("chip-ordn" + R.I(R.P(bo, "UniqueID")), 30f, "chip order: " + UName(bo) + " at Weapons " + StNames[s] + ": nothing turned on by the chip(s) carries missile ammunition for " + UName(best) + ": no order, the launchers already on do not fire again");
                    return;
                }
                foreach (var ammo in ammos)
                {
                    if (w.ChipPlaced.Contains(ammo)) continue;
                    int salvo = Math.Max(1, RepeatSalvo(ai, bo, best, ammo, true));
                    object t = null;
                    try { t = _miInsert.Invoke(bo, new object[] { ammo, best, UnityEngine.Vector3.zero, salvo, 10, false, false, false }); }
                    catch (Exception e) { TraceLimited("chip-ordi", 30f, "chip order: " + e.Message); }
                    if (t == null) continue;
                    w.ChipPlaced.Add(ammo);
                    _repeats.Remove(bo);   // like the game's own click: the newest order is the one the unit works at
                    _repeats[bo] = new Repeat { Target = best, Ammo = ammo, Next = now + 1.0, Active = now, Click = true };
                    Trace("chip order: " + UName(bo) + " -> " + UName(best) + " at Weapons " + StNames[s] + ": the chip ON order of " + ammo + " is placed on the launcher(s) the chip turned on, a player's task x" + salvo);
                }
            }
            catch (Exception e) { TraceLimited("chip-ordx", 30f, "chip order: " + e.Message); }
        }

        /// <summary>The old domain-wide order through AI.AutoAttackByClick, kept only where ObjectBase.InsertEngageTask is not found: the game hands the
        /// order to any admissible missile launcher there, an already-on one included - the refinement above is impossible on that path.</summary>
        static void FallbackClickOrder(object ai, object bo, UnitW w, int s, object best, double now)
        {
            if (_miClick == null || _typeMissile == null) return;
            ChipOrder co;
            if (!_chipOrders.TryGetValue(bo, out co) || !ReferenceEquals(co.Target, best)) _chipOrders[bo] = co = new ChipOrder { Target = best };
            if (co.Taken) return;
            var ps = _miClick.GetParameters();
            var args = new object[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                switch (ps[i].Name)
                {
                    case "targetObject": args[i] = best; break;
                    case "ammoType": args[i] = _typeMissile; break;
                    case "ignoreExecuting": args[i] = true; break;
                    case "salvo": args[i] = 1; break;
                    case "showPlayerFeedback": args[i] = true; break;
                    default: args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null); break;
                }
            }
            _miClick.Invoke(ai, args);
            co.Taken = ChipBusy(bo, best);
            if (co.Taken) Trace("chip order: " + UName(bo) + " -> " + UName(best) + " at Weapons " + StNames[s] + ": the chip ON order is placed like a click, a launcher took it");
            else { w.ChipTry = now + 5.0; TraceLimited("chip-ord" + R.I(R.P(bo, "UniqueID")), 5f, "chip order: " + UName(bo) + " -> " + UName(best) + " at Weapons " + StNames[s] + ": no launcher took it yet, retrying"); }
        }

        /// <summary>The chip order's busy check: a MISSILE task of the unit at the target, or a non-gun launcher of the unit carrying one out
        /// (a launcher with empty rails is skipped - its shot is away and it only reloads, like RepeatBusy). The guns' own duel at the same
        /// target does not block, and neither does the rest of the taskforce's fire: the chip ON is the player's order to this unit.</summary>
        static bool ChipBusy(object bo, object tg)
        {
            var tasks = R.F(bo, "_currentEngageTasks") as IList;
            if (tasks != null)
                foreach (var t in tasks)
                    if (t != null && ReferenceEquals(R.F(t, "_targetObject"), tg) && IsMissileTask(t)) return true;
            foreach (var l in CachedLaunchers(bo, W(bo)))
            {
                var ws = l.Ws;
                if (ws == null || !R.Is(ws, _tLauncher) || !R.B(R.F(ws, "_executingEngageTask")) || !ReferenceEquals(R.F(ws, "_targetObject"), tg)) continue;
                var wt = R.S(R.F(ws, "_weaponType"));
                if (wt == "Gun" || wt == "CIWS") continue;
                if (Loaded(ws) == 0) continue;
                return true;
            }
            return false;
        }

        /// <summary>The pairs were turned off again before the window ended: the pending order is withdrawn with the wake.</summary>
        internal static void ChipOrderCancel(object bo)
        {
            if (_chipOrders.Count > 0) _chipOrders.Remove(bo);
            UnitW w;
            if (bo != null && UnitsW.TryGetValue(bo, out w) && w.ChipPlaced.Count > 0) w.ChipPlaced.Clear();
        }
    }
}
