// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using HarmonyLib;
using System.Collections;
using System.Collections.Generic;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// "On Tight: engage hostile aircraft". The release game has a doctrine item for it (TightAirItem). The beta: a layer of the mod over the game's auto-engage rules (the rule
    /// lists are not changed): the unit's switch (Weapons tab box, saved with the unit) or the option for your and allied ships; applied where the game asks the rules (Permits).
    /// The box shows what the rules with the layer say (does every air-capable launcher engage at Weapons Tight); amber while the unit's own switch is set.
    /// </summary>
    public partial class AwcPlugin
    {
        /// <summary>The box is shown: the release game - the doctrine item exists; the beta - the player's ship that has a weapon against aircraft.</summary>
        public static bool TightAirShown(object unit)
        {
            if (_legacy) return TightAirItem(unit) != null;
            if (!RulesAvailable || _tAePolicy == null || !R.Is(unit, _tVessel) || !R.B(R.P(unit, "IsPlayerObject"))) return false;
            foreach (var l in CachedLaunchers(unit, W(unit))) if ((l.Domains & DAir) != 0) return true;
            return false;
        }

        /// <summary>The rules (not the release doctrine) engage at Weapons Tight: 2 - every launcher that can engage aircraft, 1 - some, 0 - none, -1 - there is no such launcher.</summary>
        public static int TightAirState(object unit)
        {
            int n = 0, yes = 0;
            foreach (var l in CachedLaunchers(unit, W(unit)))
            {
                if ((l.Domains & DAir) == 0) continue;
                n++;
                if (DocAllowed(unit, l, DAir, "Tight")) yes++;
            }
            return n == 0 ? -1 : yes == 0 ? 0 : yes == n ? 2 : 1;
        }

        /// <summary>The unit's own switch overrides the option (amber).</summary>
        public static bool TightAirOverrides(object unit)
        {
            UnitW w;
            return RulesAvailable && UnitsW.TryGetValue(unit, out w) && w.TightAirSet >= 0;
        }

        /// <summary>The mod's layer over the game's Standing Orders rules (beta): "On Tight: engage hostile aircraft". -1 = no layer (the rules decide), 1 = on Weapons Tight the
        /// unit's weapons that can engage aircraft do (as a rule saying Tight would), 0 = they do not (only a rule saying Always still fires on Tight). The unit's switch first
        /// (Weapons tab box), else the option for your and allied ships (Fire/TightAirOwn: on = 1, off = no layer); enemy AI ships: no layer. The game's rule lists are not changed.</summary>
        public static int TightOverlay(object unit)
        {
            if (!RulesAvailable || unit == null) return -1;
            UnitW w;
            if (UnitsW.TryGetValue(unit, out w) && w.TightAirSet >= 0) return w.TightAirSet;
            if (IsEnemyUnit(unit)) return -1;
            var a = Active;
            return a == null || a._tightAirOwn == null || a._tightAirOwn.Value ? 1 : -1;
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> _enemyOf = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();
        static readonly object _yes = new object(), _no = new object();

        /// <summary>The unit's taskforce is the enemy's (asked once per unit: the layer is asked on every check of the AI).</summary>
        static bool IsEnemyUnit(object unit)
        {
            object v;
            if (_enemyOf.TryGetValue(unit, out v)) return ReferenceEquals(v, _yes);
            var side = R.P(R.V(unit, "_taskforce"), "Side");
            if (side == null) return false;   // not known yet: asked again next time
            bool enemy = side.ToString() == "Enemy";
            try { _enemyOf.Add(unit, enemy ? _yes : _no); } catch { }
            return enemy;
        }

        static bool[] _canEngage;   // [class * 32 + category]: AutoEngageRules.CanEngage, worked out once
        static object _holdStatus;

        static bool CanEngageFast(object cls, object cat)
        {
            var t = _canEngage;
            if (t == null)
            {
                t = new bool[32 * 32];
                foreach (var c in Enum.GetValues(_tAeClass))
                    foreach (var g in Enum.GetValues(_tAeCat))
                    {
                        int ci = Convert.ToInt32(c), gi = Convert.ToInt32(g);
                        if (ci >= 0 && ci < 32 && gi >= 0 && gi < 32) t[ci * 32 + gi] = (bool)_miCanEngage.Invoke(null, new[] { c, g });
                    }
                _canEngage = t;
            }
            int a = Convert.ToInt32(cls), b = Convert.ToInt32(cat);
            return a >= 0 && a < 32 && b >= 0 && b < 32 && t[a * 32 + b];
        }

        [ThreadStatic] static object _aeUnit;
        [ThreadStatic] static bool _aeGuard;
        static System.Reflection.MethodInfo _miPermitsAe;

        /// <summary>The layer joins the game where it asks the rules for a unit: AutoEngageRules.ClassAllowedAgainst (a weapon) and UnitContext.Evaluate (the unit) remember the
        /// unit, AutoEngageRules.Permits applies the layer for that unit (also for the mod's own questions: DocAllowed sets the unit the same way).</summary>
        internal static void PatchTightOverlay(Harmony harmony, System.Reflection.Assembly asm)
        {
            if (!RulesAvailable) return;
            try
            {
                var t = asm.GetType("SeaPower.AutoEngageRules");
                const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var permits = t.GetMethod("Permits", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                var cls = t.GetMethod("ClassAllowedAgainst", all);
                var ctx = t.GetNestedType("UnitContext", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                var eval = ctx == null ? null : ctx.GetMethod("Evaluate", all);
                if (permits == null || cls == null || eval == null) { Trace("on tight layer: game methods not found (Permits " + (permits != null) + ", ClassAllowedAgainst " + (cls != null) + ", Evaluate " + (eval != null) + ")"); return; }
                _miPermitsAe = permits;
                var me = typeof(AwcPlugin);
                // each patch on its own: one failing must not leave the others out (Permits is the one that applies the layer; DocAllowed sets the unit itself)
                string ok = "";
                try { harmony.Patch(permits, prefix: new HarmonyMethod(me.GetMethod("AePermitsPrefix", all))); ok += " Permits"; } catch (Exception e) { Trace("on tight layer: Permits patch: " + e.Message); }
                try { harmony.Patch(cls, prefix: new HarmonyMethod(me.GetMethod("AeClassPrefix", all)), finalizer: new HarmonyMethod(me.GetMethod("AeUnitFinalizer", all))); ok += " ClassAllowedAgainst"; } catch (Exception e) { Trace("on tight layer: ClassAllowedAgainst patch: " + e.Message); }
                try { harmony.Patch(eval, prefix: new HarmonyMethod(me.GetMethod("AeEvalPrefix", all)), finalizer: new HarmonyMethod(me.GetMethod("AeUnitFinalizer", all))); ok += " UnitContext.Evaluate"; } catch (Exception e) { Trace("on tight layer: UnitContext.Evaluate patch: " + e.Message); }
                Trace("on tight layer: patched" + (ok.Length > 0 ? ok : " nothing"));
            }
            catch (Exception e) { Trace("on tight layer patch: " + e.Message); }
        }

        static void AeClassPrefix(object unit, out object __state) { __state = _aeUnit; _aeUnit = unit; }
        static void AeEvalPrefix(object ____unit, out object __state) { __state = _aeUnit; _aeUnit = ____unit; }   // (UnitContext is a struct: its _unit field is injected, not read from a boxed __instance)
        static Exception AeUnitFinalizer(object __state, Exception __exception) { _aeUnit = __state; return __exception; }

        static bool AePermitsPrefix(object[] __args, ref bool __result)
        {
            if (_aeGuard || _aeUnit == null) return true;
            try
            {
                if (!_ovSkip && OvOnPermits(_aeUnit, __args)) { __result = true; return false; }   // the player's chip override "on" at this status
                // (the cheap checks first: this runs on every check of the AI; WeaponStatus: Tight = 0, Free = 1, Hold = 2)
                if (__args[4] == null || Convert.ToInt32(__args[4]) != 0) return true;
                int cat = Convert.ToInt32(__args[3]);
                if (Array.IndexOf(DomainCats[0], cat) < 0) return true;   // aircraft and helicopters only
                int ov = TightOverlay(_aeUnit);
                if (ov < 0) return true;
                if (__args[0] == null || !CanEngageFast(__args[2], __args[3])) return true;
                if (ov == 1) { __result = true; return false; }
                var a = (object[])__args.Clone();
                a[4] = _holdStatus ?? (_holdStatus = Enum.Parse(_tWeaponStatus, "Hold"));   // off: only what would fire even on Hold (a rule saying Always)
                _aeGuard = true;
                try { __result = (bool)_miPermitsAe.Invoke(null, a); } finally { _aeGuard = false; }
                return false;
            }
            catch (Exception e) { TraceLimited("ae-layer", 60f, "on tight layer: " + e.Message); _aeGuard = false; return true; }
        }

        /// <summary>DocAllowed and the other questions of the mod ask the rules for this unit: the layer applies to them too.</summary>
        internal static object AeEnter(object unit) { var old = _aeUnit; _aeUnit = unit; return old; }
        internal static void AeLeave(object old) { _aeUnit = old; }

        /// <summary>Click on the box (beta): the unit's own switch, the opposite of what the unit does now; right click: back to the option.</summary>
        public static void ToggleTightRules(object unit)
        {
            if (!TightAirShown(unit)) return;
            var w = W(unit);
            w.TightAirSet = TightAirState(unit) == 2 ? 0 : 1; w.DocFrame = -1;
            w.SnapInit = false; SyncDoctrine(unit, w);
            Trace("on tight: " + UidName(unit) + " switch " + (w.TightAirSet == 1 ? "on" : "off"));
        }

        public static void ResetTightAir(object unit)
        {
            UnitW w;
            if (!UnitsW.TryGetValue(unit, out w) || w.TightAirSet < 0) return;
            w.TightAirSet = -1; w.DocFrame = -1; w.SnapInit = false; SyncDoctrine(unit, w);
            Trace("on tight: " + UidName(unit) + " switch back to the option");
        }
    }
}
