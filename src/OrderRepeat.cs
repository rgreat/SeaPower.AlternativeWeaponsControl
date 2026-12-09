// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// Click on a target: missiles fire until it is destroyed. The game's right click on a contact (UnitSelectedState.AutoAttack -> AI.AutoAttackByClick(ignoreExecuting: true))
    /// makes ONE task with a salvo of one shot; a launcher takes it, fires and the order is over (ObjectBase.HandleEngageTasks counts the shots down for every weapon
    /// except a gun: a gun keeps engaging until the target is destroyed or Cease fire). Here the click is remembered (the unit, the target and the missile ammunition)
    /// and, like the game's own auto-engagement (AI.BidOnEngagement), the salvo still needed is worked out once a second with AutoEngageRules.SaturationSalvo (the missiles in flight
    /// and the committed ones counted) and ordered through the game's AutoAttackByClick (only missiles, no player feedback) when the unit has no task for the target and no
    /// launcher carrying one out. So the target is engaged continuously up to the saturation of the unit's rules, not one missile after the other. It ends when the target is destroyed, on Cease fire, with a new click, or when no weapon could be given the order for a minute.
    /// Ships, submarines and ground units only (an aircraft has its own attack logic).
    /// </summary>
    public partial class AwcPlugin
    {
        sealed class Repeat { public object Target; public string Ammo; public double Next, Active; }
        static readonly Dictionary<object, Repeat> _repeats = new Dictionary<object, Repeat>(new RefCmp());
        static MethodInfo _miClick;
        static object _typeMissile;
        static bool _repeating;
        const double RepeatGiveUp = 60.0;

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
        }

        static bool RepeatOn { get { return _inst != null && _inst._clickRepeat != null && _inst._clickRepeat.Value && Enabled; } }

        /// <summary>The player's click (the only caller with ignoreExecuting and the player's feedback both set): remember the target when the click ordered a missile.</summary>
        static void ClickOrderPostfix(object __instance, object targetObject, bool ignoreExecuting, bool showPlayerFeedback)
        {
            try
            {
                if (_repeating || !ignoreExecuting || !showPlayerFeedback || targetObject == null || !RepeatOn) return;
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
                _repeats[bo] = new Repeat { Target = targetObject, Ammo = ammo, Next = now + 1.0, Active = now };
                if (_debug) Trace("click order: missiles go on until " + UName(targetObject) + " is destroyed: " + UName(bo) + " " + ammo);
            }
            catch (Exception e) { Trace("click order: " + e.Message); }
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

        /// <summary>From the unit's AI update (the game's own loop; only a unit with a remembered click order does anything): the next missile when nothing is left to wait for.</summary>
        static void RepeatPostfix(object __instance)
        {
            try
            {
                if (_repeats.Count == 0) return;
                var bo = R.F(__instance, "_baseObject");
                Repeat r; if (bo == null || !_repeats.TryGetValue(bo, out r)) return;
                double now = MissionTime();
                if (now < r.Next) return;
                r.Next = now + 1.0;
                var tg = r.Target;
                if (!RepeatOn || R.B(R.P(bo, "IsDestroyed")) || tg == null || R.B(R.P(tg, "IsDestroyed")))
                {
                    _repeats.Remove(bo);
                    if (_debug) Trace("click order: over (" + (RepeatOn ? "target or unit destroyed" : "option off") + ") " + UName(bo));
                    return;
                }
                if (RepeatBusy(bo, tg)) { r.Active = now; return; }
                int salvo = RepeatSalvo(__instance, bo, tg, r.Ammo, false);
                if (salvo <= 0) { r.Active = now; return; }   // a salvo is committed against the target (in the air): wait for it, as the game does
                if (now - r.Active > RepeatGiveUp)
                {
                    _repeats.Remove(bo);
                    if (_debug) Trace("click order: over, no missile could take the order for " + (int)RepeatGiveUp + " s: " + UName(bo) + " -> " + UName(tg));
                    return;
                }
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
                if (RepeatBusy(bo, tg)) { r.Active = now; if (_debug) Trace("click order: " + salvo + " more ordered " + UName(bo) + " -> " + UName(tg)); }
            }
            catch (Exception e) { _repeating = false; Trace("click order repeat: " + e.Message); }
        }

        /// <summary>The click order of the unit goes on with the missile ammunition `names` holds (null: no click order).</summary>
        internal static bool ClickOrderFor(object bo, List<string> names)
        {
            Repeat r;
            return RepeatOn && bo != null && _repeats.TryGetValue(bo, out r) && r.Ammo != null && names.Contains(r.Ammo);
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

        /// <summary>Something is still to be done for the target: a task of the unit or a launcher carrying one out (the missiles in flight are counted by the salvo math).</summary>
        static bool RepeatBusy(object bo, object tg)
        {
            var tasks = R.F(bo, "_currentEngageTasks") as IList;
            if (tasks != null)
                foreach (var t in tasks) if (t != null && ReferenceEquals(R.F(t, "_targetObject"), tg)) return true;
            foreach (var l in CachedLaunchers(bo, W(bo)))
            {
                var ws = l.Ws;
                if (ws != null && R.Is(ws, _tLauncher) && R.B(R.F(ws, "_executingEngageTask")) && ReferenceEquals(R.F(ws, "_targetObject"), tg)) return true;
            }
            return false;
        }

        /// <summary>Cease fire (the player's, or the game's own: winchester, a closer allied shooter): the order is over.</summary>
        static void RepeatCeasePostfix(object __instance)
        {
            try { if (__instance != null && _repeats.Count > 0 && _repeats.Remove(__instance) && _debug) Trace("click order: over (Cease fire) " + UName(__instance)); }
            catch { }
        }
    }
}
