// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The player's chip overrides as a layer of the mod over the game's rules (the game's rule lists and doctrine switches are not changed).
    /// "Off": the mod's AI hooks keep the launcher out of the unit's automatic fire (weapon selector, CIWS, ending automatic tasks).
    /// "On" where the rules say no - beta: the rule check (AutoEngageRules.Permits, the same prefix as the "On Tight" layer) says yes for the overridden ammunition / weapon class
    /// against the domain's target categories at that weapons status, Weapons Hold lets the unit look for targets (UnitHasHoldTimeAutoEngage); release: the two doctrine checks of the
    /// AI (SAMs / anti-ship missiles against surface targets), "Auto attack surface" while the unit looks for targets, and the "On Tight" admission check of the target search
    /// (ShipsOnWeaponsTightCanEngageHostileAircraft - the AI's copy and the CheckForTargets behaviour task's copy alike): a chip on against a domain - one the player turned on,
    /// or one the rules themselves hold on at the status (the chip shows on without an override, e.g. the guns with "Auto attack surface" on at Tight) - admits the targets of
    /// that domain at Tight, so the unit attacks them by itself (the game admits hostile aircraft by the doctrine and, for its own AI ships, only the incoming weapons:
    /// the ship firing them is never a threat - the mod restores the return fire of the other side, AttackerAdmitsTight). The release AI never looks for targets at Weapons Hold:
    /// the two gates of the search (AI.OnFixedUpdate, AI.GetPossibleTargetsList) read the status they compare with from the mod, and a chip turned on at Hold makes the unit look
    /// for targets and admits the candidates like at Free. The weapon selector then keeps the launchers that are not
    /// overridden on out of the automatic fire where the rules do not allow them (the rule check answers per ammunition, not per launcher).
    /// A chip the player turned on also takes the target out of the taskforce's stand-down (AI.CheckIfAlreadyHandled: a teammate already engaging it, weapons inbound,
    /// the taskforce's missile / torpedo target lists): the game skips the whole engage decision for a handled target, so a chip turned on later would change nothing -
    /// the unit runs its own decision again instead (the rule-on engagements without an override keep the game's deconfliction).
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

        /// <summary>The lookups of the "on" overrides (ammunition -> domains, weapon class -> domains, per status) and of the self-defence overrides
        /// (ammunition -> domains), rebuilt when the overrides or the launchers changed.</summary>
        static void EnsureOnSets(object unit, UnitW w)
        {
            CachedLaunchers(unit, w);
            if (w.OnSetVersion == w.OvVersion) return;
            for (int s = 0; s < 3; s++)
            {
                w.OnAmmo[s].Clear(); Array.Clear(w.OnCls[s], 0, w.OnCls[s].Length);
                w.SdAmmo[s].Clear();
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
                foreach (var kv in w.OvSd[s])
                {
                    Launcher l;
                    if (!w.ByIndex.TryGetValue(kv.Key, out l)) continue;
                    for (int i = 0; i < l.Ammo.Count; i++)
                    {
                        int dm = kv.Value & l.AmmoDom[i];
                        if (dm == 0) continue;
                        int old; w.SdAmmo[s].TryGetValue(l.Ammo[i], out old); w.SdAmmo[s][l.Ammo[i]] = old | dm;
                    }
                }
            }
            w.OnSetVersion = w.OvVersion;
        }

        /// <summary>The ammunition of the pairs the RULES hold in self-defence at the status (release, Tight, 2.3.0), per frame - the same admission the player's
        /// self-defence chips get from SdAmmo: the doctrine gates (SAM / AShM vs surface) let such an ammunition through for a threat of the unit.</summary>
        static void EnsureRuleSdSets(object unit, UnitW w)
        {
            int f = UnityEngine.Time.frameCount;
            if (w.SdRuleFrame == f) return;
            w.SdRuleFrame = f;
            for (int s = 0; s < 3; s++) w.RuleSdAmmo[s].Clear();
            var ls = CachedLaunchers(unit, w);
            for (int s = 0; s < 3; s++)
                foreach (var l in ls)
                    foreach (var d in Domains)
                    {
                        if ((l.Domains & d) == 0 || !RulesSd(unit, l, d, s)) continue;
                        for (int i = 0; i < l.Ammo.Count; i++)
                        {
                            int dm = l.AmmoDom[i] & d;
                            if (dm == 0) continue;
                            int old; w.RuleSdAmmo[s].TryGetValue(l.Ammo[i], out old); w.RuleSdAmmo[s][l.Ammo[i]] = old | dm;
                        }
                    }
        }

        static bool RuleSdCovers(object unit, UnitW w, int s, string ammo, int d)
        {
            if (s != 1 || ammo == null) return false;
            EnsureRuleSdSets(unit, w);
            int m;
            return w.RuleSdAmmo[s].TryGetValue(ammo, out m) && (m & d) != 0;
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
            if (UnitsW.TryGetValue(__0, out w) && (w.OvOn[2].Count > 0 || RulesAvailable && SdAlwaysAny(__0, w))) __result = true;   // a chip on at Hold, or a Standing Orders cell "Always + self-defence": the unit keeps looking (the threats stay answerable)
        }

        /// <summary>The weapon selector of the unit's automatic fire: the launchers turned off at the current status are taken out; where the player turned some launcher on against
        /// the domain, the launchers that are not overridden and that the rules do not allow are taken out too (the rule check let their ammunition in for the overridden one).
        /// The launchers in self-defence - the player's chips, and since 2.3.0 the rules' own Tight self-defence - stay only when the target is a threat of the unit
        /// (in _threats, or attacking it right now): against the ordinary contacts of the domain they are taken out.</summary>
        static void OvSelectorFilter(object unit, UnitW w, int d, System.Collections.IList list, object target)
        {
            int s = CurSt(unit);
            var off = w.OvOff[s]; var on = w.OvOn[s]; var sd = w.OvSd[s];
            if (off.Count == 0 && on.Count == 0 && sd.Count == 0) return;   // no overrides: the offer is the game's own (at Tight only the threats reach it)
            bool onD = false;
            foreach (var kv in on) if ((kv.Value & d) != 0) { onD = true; break; }
            bool sdD = false;
            foreach (var kv in sd) if ((kv.Value & d) != 0) { sdD = true; break; }
            bool rsdD = (!_legacy || s == 1) && (RuleSdDomMask(unit, w, s) & d) != 0;   // the rules' own self-defence (2.3.0; in the beta any status: the Standing Orders' self-defence cells)
            bool isThreat = (sdD || rsdD) && IsThreatFor(unit, target);   // computed once for the whole offer
            for (int i = list.Count - 1; i >= 0; i--)
            {
                int idx, m;
                if (list[i] == null || !w.IndexOf.TryGetValue(list[i], out idx)) continue;
                if (off.TryGetValue(idx, out m) && (m & d) != 0) { list.RemoveAt(i); continue; }
                bool sdPair = (sd.TryGetValue(idx, out m) && (m & d) != 0) || (rsdD && Ov(w, s, idx, d) == 0 && w.ByIndex.TryGetValue(idx, out var l2) && RulesSd(unit, l2, d, s));
                if (sdPair)
                {
                    if (!isThreat) { list.RemoveAt(i); continue; }   // a self-defence launcher: only the threats stay in its offer
                    continue;
                }
                if (!onD || (on.TryGetValue(idx, out m) && (m & d) != 0)) continue;
                Launcher l;
                if (w.ByIndex.TryGetValue(idx, out l) && !RulesAt(unit, l, d, s) && !RulesSd(unit, l, d, s)) list.RemoveAt(i);
            }
        }

        // ------------------------------------------------------------------ release game (doctrine switches)

        /// <summary>Release: AI.ShipSAMAntiSurfaceAutoEngagementBlocked / ShipAntiShipMissileAutoEngagementBlocked(ap, target): not blocked when the player turned a launcher with that
        /// ammunition on against the target's domain at the current status. The other way round: the AShM gate stops saying "not blocked" at Tight / Hold - the doctrine item
        /// "auto-use anti-ship missiles against surface targets" covers Weapons Free only, so while no chip of the player is on for the ammunition the missile stays blocked
        /// for a vessel OF THE PLAYER (IsPlayerObject - the same scope the vanilla gate itself uses; the AI ships keep the vanilla behaviour, the doctrine switch does not
        /// bind them). (A chip clicked on is an override, its OnAmmo entry keeps the game's answer; the selector carries the same filter, AsmFreeOnlyFilter.)</summary>
        static void LegacyBlockedPostfix(object __instance, object __0, object __1, ref bool __result)
        {
            if (!Enabled || __0 == null || __1 == null) return;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                if (unit == null) return;
                UnitW w;
                bool haveW = UnitsW.TryGetValue(unit, out w);   // an AI vessel can have no state yet: no chips of the player live there
                int s = CurSt(unit);
                int d = TargetDomain(__1);
                var ammo = R.S(R.F(__0, "_ammunitionFileName"));
                if (d == 0 || ammo == null) return;
                if (__result)
                {   // blocked by the game: a chip the player turned on lets it through (as before); a self-defence chip does too, but only for a threat of the unit -
                    // and since 2.3.0 so does the rules' own Tight self-defence (the yellow by the rules, no click behind it)
                    bool rsdC = haveW && RuleSdCovers(unit, w, s, ammo, d);
                    if (!haveW || (w.OvOnCount == 0 && w.OvSdCount == 0 && !rsdC)) return;
                    EnsureOnSets(unit, w);
                    int m;
                    if (w.OvOn[s].Count > 0 && w.OnAmmo[s].TryGetValue(ammo, out m) && (m & d) != 0) { __result = false; return; }
                    if (w.OvSd[s].Count > 0 && w.SdAmmo[s].TryGetValue(ammo, out m) && (m & d) != 0 && IsThreatFor(unit, __1)) __result = false;
                    else if (rsdC && IsThreatFor(unit, __1)) __result = false;
                    return;
                }
                // not blocked by the game: at Tight / Hold an anti-ship missile of a PLAYER's unit stays blocked (ships, aircraft,
                // ground units - the vanilla gate's own IsPlayerObject scope widened to the player's units the mod governs;
                // the AI's own units keep the vanilla behaviour, the doctrine switch does not bind them)
                if (!_legacy) return;   // the beta game: the auto-engage rules govern, the doctrine switch does not exist there
                if (s == 0 || d != DSur) return;
                object ap = IsAsm(__0) ? __0 : R.F(__0, "_ap");   // the gate takes the ammunition parameters; accept the ammunition object too
                if (ap == null || !IsAsm(ap)) return;
                if (!R.B(R.P(unit, "IsPlayerObject"))) return;
                if (haveW && w.OvOn[s].Count > 0)
                {
                    EnsureOnSets(unit, w);
                    int m;
                    if (w.OnAmmo[s].TryGetValue(ammo, out m) && (m & d) != 0) return;   // the player's chip on: the game's answer stands
                }
                if (haveW && w.OvSd[s].Count > 0)
                {
                    EnsureOnSets(unit, w);
                    int m;
                    if (w.SdAmmo[s].TryGetValue(ammo, out m) && (m & d) != 0 && IsThreatFor(unit, __1)) return;   // self-defence: the threat keeps the game's answer
                }
                if (haveW && RuleSdCovers(unit, w, s, ammo, d) && IsThreatFor(unit, __1)) return;   // the rules' Tight self-defence (2.3.0): the threat keeps the game's answer
                __result = true;
                if (_debug) TraceLimited("asmblock" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit) + ammo, 5f,
                    "asm free only: " + UidName(unit) + " " + ammo + " blocked at Weapons " + StNames[s] + " (the AShM switch covers Weapons Free only)");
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

        /// <summary>Release: the "On Tight" admission check of the target search (ShipsOnWeaponsTightCanEngageHostileAircraft - called by AI.GetPossibleTargetsList at every
        /// status other than Free, and by the CheckForTargets behaviour task's own copy of it). The game says yes only for hostile aircraft while the doctrine item
        /// "On Tight: engage hostile aircraft" is on. When the game says no, a chip on against the target's domain at the unit's CURRENT weapons status says yes - a chip
        /// the player turned on (an override), and a chip the rules hold on themselves as well (the chip shows on without an override: the doctrine switches allow the
        /// domain at that status, e.g. the guns with "Auto attack surface" on at Tight; the legend calls it "automatic, as the Standing Orders say"): the unit then attacks
        /// the targets of that domain by itself (ships, submarines, land units, aircraft - whatever a chip is on against), and the same answer keeps the CheckForTargets
        /// task consistent at Tight and at Weapons Hold. At Hold the search gates (HoldGateValue / GptFreeValue) already admit the candidates like at Free, and the rules
        /// hold nothing on at Hold, so the answer stays the game's without an override. The choice of the launchers stays with the weapon selector and the chips.
        /// For a unit of the OTHER side (no chips) the postfix restores the vanilla self-defence of Tight: the game admits only its threats within 10 nm there and
        /// the threats are the incoming weapons - an AI ship under surface fire could not answer at all (AttackerAdmitsTight).</summary>
        static void TightAirChipPostfix(object __instance, object __0, ref bool __result)
        {
            if (__result || !Enabled || __0 == null) return;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                if (unit == null) return;
                if (!R.B(R.P(unit, "IsPlayerObject")))
                {
                    // the other side: the threats are the incoming weapons only, the ship firing them never enters _threats
                    if (!AttackerAdmits(unit, __0)) return;
                    __result = true;
                    if (_debug) TraceLimited("tight-en" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit), 5f,
                        "tight admission: " + UidName(unit) + " -> " + UidName(__0) + " at Weapons Tight: returns fire (the contact is attacking the unit)");
                    return;
                }
                int s = CurSt(unit);
                bool sdD = false;   // a self-defence pair against the target's domain at the current status: the target must be a threat of the unit (below)
                int sdTarget = TargetDomain(__0);
                var w0 = W(unit);
                bool rsdD = sdTarget != 0 && (RuleSdDomMask(unit, w0, s) & sdTarget) != 0;   // the rules' own Tight self-defence (2.3.0): the yellow by the rules, no click behind it
                bool anySd = w0.OvSd[s].Count > 0 || rsdD;
                if (!ChipAdmitsDomain(unit, __0, s))
                {
                    // a self-defence pair admits the threats only: the vanilla Tight block already admits the _threats of the unit
                    // (the weapons in flight at it, an aircraft heading at it within the 10 nm window); the game's own admission of
                    // a surface attacker is dead code (a vessel never enters _threats), so the attacker test of the restored
                    // self-defence (AttackerAdmits) answers here for the player's units too - a yellow chip answers the ship shelling it.
                    // Since 2.3.0 the yellow is also the RULES' own Tight state (the vanilla self-defence) - no click needed
                    if (!anySd) return;
                    int d = sdTarget;
                    if (d == 0) return;
                    bool sd = rsdD;
                    foreach (var kv in w0.OvSd[s]) if ((kv.Value & d) != 0) { sd = true; break; }
                    if (!sd || !IsThreatFor(unit, __0)) return;
                    sdD = true;
                }
                var tf = R.V(unit, "_taskforce"); var tt = R.V(__0, "_taskforce");
                if (tf == null || tt == null || ReferenceEquals(tf, tt) || (R.Call(tf, "RelationshipTo", tt) ?? "").ToString() != "Hostile") return;
                __result = true;
                if (_debug) TraceLimited("ov-tight" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit), 5f,
                    sdD ? "sd admission: " + UidName(unit) + " -> " + UidName(__0) + " at Weapons " + StNames[s] + ": admitted by a self-defence chip (a threat of the unit)"
                        : "chip admission: " + UidName(unit) + " -> " + UidName(__0) + " at Weapons " + StNames[s] + ": admitted by a chip on" + (_admitOv ? " (an override)" : " (the rules)"));
            }
            catch (Exception e) { TraceLimited("ov-tightair", 60f, "chip override (tight admission): " + e.Message); }
        }

        /// <summary>The admission test of the restored self-defence of Tight (the vanilla game's own admission of a non-player vessel is "a threat within 10 nm" only, and
        /// the threats are the incoming weapons (the shells / missiles in flight) - the ship firing them is never in _threats, so an AI ship under surface fire cannot
        /// answer at Tight at all (trace 21:54, the enemy Iowa [7001]: every attacker id=Y in10=Y thr=N, the threat list held its shells only, tasks=0; at Free the
        /// same contacts were admitted at once and the MK 7 answered). An identified hostile contact that is attacking THIS unit right now is admitted, AT ANY RANGE
        /// (the owner, 12.12: identified + attacking = a threat wherever it is; the weapons' own range still limits what can answer). The plot identification stays the
        /// knowledge rule (no cheating), the doctrine "Auto attack surface" stays the gate of a non-air contact,
        /// the taskforce relation stays hostile. The CheckForTargets task's copy gets the same answer (the same postfix). The self-defence chips of the player's
        /// units use the same test (IsThreatFor).</summary>
        static bool AttackerAdmits(object unit, object target)
        {
            if (!R.Is(unit, _tVessel) || ReferenceEquals(unit, target)) return false;
            if (!R.B(R.Call(target, "isUnit")) || R.B(R.P(target, "IsDestroyed"))) return false;
            var tf = R.V(unit, "_taskforce"); var tt = R.V(target, "_taskforce");
            if (tf == null || tt == null || ReferenceEquals(tf, tt) || (R.Call(tf, "RelationshipTo", tt) ?? "").ToString() != "Hostile") return false;
            var mv = R.Call(target, "GetMapVehicle", tf);
            var ai = R.F(unit, "_ai");
            if (mv == null || ai == null || !IdentifiedAsHostileOf(ai, mv)) return false;   // the unit's own plot must call it hostile
            if (!R.B(R.P(target, "IsAirUnit")))
            {
                var doc = R.P(R.P(unit, "TacticalDoctrine"), "AutoAttackSurface");
                if (doc != null && !R.B(R.P(doc, "ResolvedValue"))) return false;           // the game's own surface gate
            }
            return IsAttacking(target, unit);
        }

        /// <summary>Is this target a threat of the unit: it is in the unit's threat list (_threats, recalculated by the game twice a second: the weapons in flight at it,
        /// an aircraft heading at it within the 10 nm window; a vessel NEVER enters the list - the game's isDangerous answers no for ships), or it is attacking the
        /// unit right now (AttackerAdmits: an identified hostile attacking the unit right now, at any range). This is what a self-defence chip (release game) lets the launchers
        /// fire at - and nothing else.</summary>
        static bool IsThreatFor(object unit, object target)
        {
            if (unit == null || target == null || ReferenceEquals(unit, target)) return false;
            try
            {
                var th = R.F(unit, "_threats") as System.Collections.IEnumerable;
                if (th != null) foreach (var t in th) if (ReferenceEquals(t, target)) return true;
                return AttackerAdmits(unit, target);
            }
            catch { return false; }
        }

        /// <summary>Is this contact attacking the unit right now: its task list holds an engage task at the unit, or one of its mounts is busy engaging it
        /// (the guns' automatic engagement lives on the mount; its task leaves the list when handed out).</summary>
        static bool IsAttacking(object attacker, object unit)
        {
            try
            {
                var tasks = R.F(attacker, "_currentEngageTasks") as System.Collections.IList;
                if (tasks != null) foreach (var t in tasks) if (t != null && ReferenceEquals(R.F(t, "_targetObject"), unit)) return true;
                var wss = R.F(R.F(attacker, "_obp"), "_weaponSystems") as System.Collections.IList;
                if (wss != null)
                    foreach (var ws in wss)
                    {
                        if (ws == null) continue;
                        if (!R.B(R.F(ws, "_executingEngageTask")) && !R.B(R.F(ws, "_isAutoEngaging"))) continue;
                        if (ReferenceEquals(R.F(ws, "_targetObject"), unit)) return true;
                    }
            }
            catch { }
            return false;
        }

        /// <summary>AI.CheckIfAlreadyHandled: the taskforce's stand-down - the target counts as handled when a teammate (or the unit itself) already has a non-gun engage task on
        /// it in range-time, weapons are inbound to it (missiles / rockets / enough torpedoes), or it is on the taskforce's missile / torpedo target lists. The game then skips
        /// the whole engage decision for the target (AutoAttackOpponentInRange), so a chip the player turns on later changes nothing: the unit stands down with everybody else.
        /// (Seen in the trace 21:10: a rule-on ship fired a torpedo at the target, from then on the manual chip on at another ship produced no selector run and no order.)
        /// Here, when the game says handled and the unit has a chip the PLAYER turned on against the target's domain at the current status, the answer becomes "not handled":
        /// the chip is the order to engage, so the unit runs its own decision again (the doctrine gates of that decision are the mod's already - the blocked SAM / AShM checks
        /// and the Tight admission - and the launcher choice stays with the chips and the selector). The rule-on engagements without an override keep the game's
        /// deconfliction (one automatic shooter per target, as the game distributes it). A chip CLICK that ends with a pair on counts as the player's order too for
        /// a short while (WeaponsModel.ClickUntil), even where the click left no override because the rules say the same: the game's stand-down would otherwise
        /// swallow the click until the current wave of weapons ends. BOTH branches release a target ONCE per wake: while the unit's own engagement of it is
        /// under way (an automatic missile task the released decision placed - OrderRepeat.AutoOrderPostfix registers it - or a live non-gun task), the
        /// vanilla stand-down answers again, else every re-release placed another single-shot task (with AA Salvo Size One one aircraft collected
        /// eleven missiles; the override branch stacks the same way as the click window - trace 17:32, nine uid orders in 15 s with a chip on).</summary>
        static void HandledPostfix(object __instance, object __0, ref bool __result)
        {
            if (!__result || !Enabled || __0 == null) return;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                if (unit == null || !R.B(R.P(unit, "IsPlayerObject"))) return;
                int s = CurSt(unit);
                UnitW w;
                if (!UnitsW.TryGetValue(unit, out w)) return;
                int d = TargetDomain(__0);
                if (d == 0) return;
                WakeOnTransitions(unit, w);   // release: a status / standing-orders change that turned pairs on wakes the decision like a click does (below)
                if (w.OvOn[s].Count > 0)
                    foreach (var kv in w.OvOn[s])
                        if ((kv.Value & d) != 0)
                        {
                            // The same one-engagement-per-wake rule as the click window below: the persistent chip-on override released the
                            // decision on EVERY tick the game called the target handled, and with AA Salvo Size One every run placed another
                            // single-shot task (trace 17:32: nine uid orders in 15 s after a chip on at Tight - the click's protection never
                            // ran, this branch returns before it, and the registration never armed because the stamp is armed below only).
                            // The wake's engagement registered (a task the released decision placed, OrderRepeat.AutoOrderPostfix) or under
                            // way: the vanilla stand-down answers again for this target - the standing order is carried out, and the unit
                            // still engages anything the game itself calls not handled (a chip on later still engages despite somebody
                            // else's engagement: WakeEngaged looks at the unit's OWN tasks and registration only).
                            if (w.ClickEngagedStamp != w.ClickUntil) { w.ClickEngaged.Clear(); w.ClickEngagedStamp = w.ClickUntil; }
                            if (WakeEngaged(unit, w, __0))
                            {
                                if (_debug) TraceLimited("ov-handov" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit), 5f,
                                    "chip deconfliction: " + UidName(unit) + " -> " + UidName(__0) + " at Weapons " + StNames[s] + ": handled again, the chip's engagement is under way");
                                return;
                            }
                            __result = false;
                            if (_debug) TraceLimited("ov-hand" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit), 5f,
                                "chip deconfliction: " + UidName(unit) + " -> " + UidName(__0) + " at Weapons " + StNames[s] + ": not handled for this unit, a chip is on (an override)");
                            return;
                        }
                // a chip click that turned a pair on wakes the unit's own decision for the domain for a while, even where it left no override (the click restored the
                // rules' answer): trace 22:14, the URK-5 of the Burevestnik - its only launcher offer came while the chip was clicked off, the click back on changed
                // nothing and the taskforce's stand-down kept the URK-5 out of the fight. The wake releases a target ONCE: when the unit's own engagement against it
                // is under way (a non-gun task at it, or the decision placed one - OrderRepeat.AutoOrderPostfix registers it), the vanilla stand-down answers again
                // for the rest of the window. Reported: with AA Salvo Size = One every run of the decision inside the window inserted another single-shot task (the
                // launcher's task is consumed by the launch, so only the registration sees the gap) - one aircraft collected eleven missiles in half a minute.
                if (MissionTime() < w.ClickUntil && (w.ClickDom[s] & d) != 0)
                {
                    if (w.ClickEngagedStamp != w.ClickUntil) { w.ClickEngaged.Clear(); w.ClickEngagedStamp = w.ClickUntil; }
                    if (WakeEngaged(unit, w, __0))
                    {
                        if (_debug) TraceLimited("ov-handce" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit), 5f,
                            "chip deconfliction: " + UidName(unit) + " -> " + UidName(__0) + " at Weapons " + StNames[s] + ": handled again, the click's engagement is under way");
                        return;
                    }
                    __result = false;
                    if (_debug) TraceLimited("ov-handc" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit), 5f,
                        "chip deconfliction: " + UidName(unit) + " -> " + UidName(__0) + " at Weapons " + StNames[s] + ": not handled for this unit, a chip click is on");
                    return;
                }
                // Release, Weapons Free: the doctrine item "auto-use anti-ship missiles against surface targets" is the player's standing order to fire them, and
                // the taskforce's stand-down must not swallow it where nobody is actually delivering. The game's stand-down holds a target "handled" while ANY
                // weapons of the taskforce are in flight to it (the gun shells of a duel included: they count into the missile saturation) and while a non-gun
                // engage order sits at it - even an order a launcher cannot execute (trace 01:33-01:40, build .2230: the whole Weapons Free passed with the Iowa
                // at 10-13 nm and not ONE anti-ship missile ordered by anyone - no "auto order" line at all; the Berkut's SA-N-1 order against the Iowa, out of
                // the missile's surface range, could not fire - "стрелять не смогло из-за дальности" - and nothing replaced it). Here, at Weapons Free with the
                // AShM rules on for the unit (AsmFreeRuleOn), the answer becomes "not handled" while nothing is DELIVERING to the target (DeliveringTo: no
                // missile / rocket / torpedo of the taskforce in flight, no non-gun engage order within the ammunition's range): the unit runs its own engage
                // decision, the launcher choice stays with the selector and the chips (AsmFreeOnlyFilter does nothing at Free), and the "missiles until
                // destroyed" loop (OrderRepeat) keeps ordering after the first missile. Where missiles or torpedoes ARE in flight the stand-down stands (one
                // shooter per target, as the game distributes it). The AI's own units are untouched (the .2057 revert stands).
                if (__result && _legacy && s == 0 && d == DSur && AsmFreeRuleOn(unit, w) && !DeliveringTo(unit, __0))
                {
                    __result = false;
                    if (_debug) TraceLimited("ov-handasm" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit), 5f,
                        "asm deconfliction: " + UidName(unit) + " -> " + UidName(__0) + " at Weapons Free: not handled for this unit, the anti-ship missile rules are on and nothing is delivering");
                }
            }
            catch (Exception e) { TraceLimited("ov-handled", 60f, "chip override (deconfliction): " + e.Message); }
        }

        /// <summary>Does a chip-on override of the unit release this domain at the status (the same test the override branch of HandledPostfix
        /// applies): any launcher's "on" override covering the domain at the current status. The registration of the wake's engagement
        /// (OrderRepeat.AutoOrderPostfix) uses it to cover the override branch too - the branch releases without any ClickUntil window.</summary>
        internal static bool OvReleases(UnitW w, int s, int d)
        {
            if (d == 0 || s < 0 || s > 2 || w.OvOn[s].Count == 0) return false;
            foreach (var kv in w.OvOn[s]) if ((kv.Value & d) != 0) return true;
            return false;
        }

        /// <summary>Is the unit's own engagement of the target under way: the wake registered it (an automatic missile task the woken decision placed
        /// at it, OrderRepeat.AutoOrderPostfix), the unit holds a non-gun engage task at it right now, or one of its launchers carries the
        /// engagement out at it (a task whose ammunition is a projectile / chaff / noisemaker is a gun or a decoy and does not count). A read
        /// failure = not engaged: the wake keeps releasing.</summary>
        static bool WakeEngaged(object unit, UnitW w, object target)
        {
            for (int i = 0; i < w.ClickEngaged.Count; i++) if (ReferenceEquals(w.ClickEngaged[i], target)) return true;
            try
            {
                var tasks = R.F(unit, "_currentEngageTasks") as System.Collections.IList;
                if (tasks != null)
                    foreach (var t in tasks)
                    {
                        if (t == null || !ReferenceEquals(R.F(t, "_targetObject"), target)) continue;
                        var ap = R.F(R.F(t, "_ammunition"), "_ap");
                        string ty = ap == null ? null : R.S(R.F(ap, "_type"));
                        if (ty == "Projectile" || ty == "Chaff" || ty == "Noisemaker") continue;
                        return true;
                    }
                // a launcher of the unit carrying out the engagement at the target: the task leaves the unit's list when handed out
                // (the launch / reload gap), but the vanilla stand-down still counts the launcher's executing flags - the game's own
                // CheckIfAlreadyHandled walks ObjectBase._obp._weaponSystems the same way (_executingEngageTask + target, a reloading
                // launcher with the task included). The wake must not release while they stand: trace 17:44, with the registration
                // dead every hand-out gap ordered another single-shot task (uid 1..10, one a second).
                var wss = R.F(R.F(unit, "_obp"), "_weaponSystems") as System.Collections.IList;
                if (wss != null)
                    foreach (var ws in wss)
                    {
                        if (ws == null || !R.B(R.F(ws, "_executingEngageTask")) || !ReferenceEquals(R.F(ws, "_targetObject"), target)) continue;
                        var ap = R.F(R.F(ws, "_ammoForEngage"), "_ap");
                        string ty = ap == null ? null : R.S(R.F(ap, "_type"));
                        if (ty == "Projectile" || ty == "Chaff" || ty == "Noisemaker") continue;
                        return true;
                    }
            }
            catch { }
            return false;
        }

        /// <summary>Is the taskforce actually delivering weapons to the target: a missile / rocket / torpedo of the taskforce in flight to it, or a non-gun
        /// engage order at it from a taskforce unit within the ammunition's range. The gun shells in flight do not count (the stand-down holds the MISSILE
        /// saturation of the target, not the gun duel), and an engage order of a launcher that cannot reach the target does not hold it either (a SAM
        /// against a surface ship beyond the missile's surface range - the Berkut's SA-N-1 order against the Iowa in the trace 01:33-01:40). Any failure
        /// of the check reads as "delivering": the game's stand-down then stays (never fire MORE than the game would).</summary>
        static bool DeliveringTo(object unit, object target)
        {
            try
            {
                var iw = R.F(target, "_incomingWeapons") as System.Collections.IList;
                if (iw != null)
                    foreach (var wpn in iw)
                    {
                        if (wpn == null || R.B(R.P(wpn, "IsDefeatedShot"))) continue;
                        string t = null;
                        try { var ap = R.F(wpn, "_ap"); t = ap == null ? null : R.S(R.F(ap, "_type")); } catch { }
                        if (t == "Missile" || t == "Torpedo" || t == "ASROC" || t == "RBU") return true;
                    }
                var tf = R.V(unit, "_taskforce");
                var units = tf == null ? null : R.F(tf, "_taskforceUnits") as System.Collections.IList;
                if (units != null)
                    foreach (var u in units)
                    {
                        if (u == null || R.B(R.P(u, "IsDestroyed"))) continue;
                        var tasks = R.F(u, "_currentEngageTasks") as System.Collections.IList;
                        if (tasks == null) continue;
                        foreach (var task in tasks)
                        {
                            if (task == null || !ReferenceEquals(R.F(task, "_targetObject"), target)) continue;
                            var ammo = R.F(task, "_ammunition");
                            if (ammo == null) continue;
                            var ap = R.F(ammo, "_ap");
                            string t = ap == null ? null : R.S(R.F(ap, "_type"));
                            if (t == "Projectile" || t == "Chaff" || t == "Noisemaker") continue;
                            if (InAmmoRange(u, ammo, target)) return true;
                        }
                    }
            }
            catch (Exception e) { TraceLimited("ov-deliv", 60f, "asm deconfliction (delivering): " + e.Message); }
            return true;   // cannot tell: the game's stand-down stands
        }

        /// <summary>Is the shooter within the ammunition's range against the target (the game's own GetMaxRangeForAmmo)? The range or the positions not
        /// readable: "no" (the unit may run its own decision, the selection still checks the range by itself).</summary>
        static bool InAmmoRange(object shooter, object ammo, object target)
        {
            try
            {
                float r = Convert.ToSingle(R.Call(shooter, "GetMaxRangeForAmmo", ammo, target));
                if (r <= 0f) return false;
                var sc = shooter as UnityEngine.Component; var tc = target as UnityEngine.Component;
                if (sc == null || tc == null) return true;
                return (sc.transform.position - tc.transform.position).magnitude <= r;
            }
            catch (Exception e) { TraceLimited("ov-range", 60f, "asm deconfliction (range): " + e.Message); return false; }
        }

        [ThreadStatic] static bool _admitOv;   // the last "yes" of ChipAdmitsDomain: by an override of the player (false: by the rules)

        /// <summary>Does the unit have a chip on against the target's domain at the status (0 Free, 1 Tight, 2 Hold)? A chip the player turned on admits, and so does a chip
        /// the rules hold on at the status (RuleOn without an override; since 2.3.0 that is only where the vanilla game itself hunts: everything it allows at Weapons Free,
        /// and at Tight the AIR domain while the doctrine item "engage hostile aircraft" is on - at Tight the other domains are held in the rules' self-defence, RuleSd,
        /// not on). The per-candidate answer of the release "On Tight" admission (TightAirChipPostfix) and of the
        /// "plot hostile" option (LegacyMayEngage). Sets _admitOv on a "yes".</summary>
        static bool ChipAdmitsDomain(object unit, object target, int s)
        {
            if (s < 0 || s > 2 || target == null) return false;
            UnitW w;
            if (!UnitsW.TryGetValue(unit, out w)) return false;
            int d = TargetDomain(target);
            if (d == 0) return false;
            if (w.OvOn[s].Count > 0) foreach (var kv in w.OvOn[s]) if ((kv.Value & d) != 0) { _admitOv = true; return true; }
            _admitOv = false;
            return (RuleAdmitMask(unit, w, s) & d) != 0;
        }

        /// <summary>The domains the unit's rules hold a chip on at the status (the RuleOn chips without an override act as "on" chips in the AI's admission), computed once per frame.</summary>
        static int RuleAdmitMask(object unit, UnitW w, int s)
        {
            int f = UnityEngine.Time.frameCount;
            if (w.RuleFrame != f) { w.RuleFrame = f; w.RuleDom[0] = w.RuleDom[1] = w.RuleDom[2] = -1; }
            int v = w.RuleDom[s];
            if (v >= 0) return v;
            v = 0;
            var ls = CachedLaunchers(unit, w);
            for (int i = 0; i < ls.Count; i++)
                for (int k = 0; k < Domains.Length; k++)
                {
                    int d = Domains[k];
                    if ((v & d) != 0 || (ls[i].Domains & d) == 0 || !RulesAt(unit, ls[i], d, s)) continue;
                    v |= d;
                }
            w.RuleDom[s] = v;
            return v;
        }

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
                bool eff = EffectiveAt(unit, w, l, d, CurSt(unit)) || (Ov(w, CurSt(unit), l.Index, d) == 2 && IsThreatFor(unit, target));   // a self-defence mount takes the task at a threat of the unit only (it is not "on")
                if (eff != __result && _debug) TraceLimited("mount-ok" + l.Index + "/" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(unit), 5f,
                    "chip at hand-out: " + UidName(unit) + " " + WpnTag(l.Name) + " #" + l.Index + " -> " + UidName(target) + ": " + (eff ? "allowed by its chip" + (Ov(w, CurSt(unit), l.Index, d) == 2 ? " (a threat)" : "") : "held by its chip"));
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
                    int pm = Ov(w, s, l.Index, d);
                    bool sdT = !eff && (pm == 2 || (pm == 0 && RulesSd(unit, l, d, s))) && IsThreatFor(unit, tgt);   // a self-defence launcher (the player's, or the rules' own Tight one) stays on a threat
                    if (_debug) TraceLimited("purge-m" + l.Index, 5f, "rules check: " + UidName(unit) + " " + WpnTag(l.Name) + " #" + l.Index + (string.IsNullOrEmpty(l.Loc) ? "" : " (" + l.Loc + ")") + " -> " + UidName(tgt) + " at Weapons " + StNames[s] + ": allowed=" + eff + " ordered=" + ord + (sdT ? " sd-threat" : ""));
                    if (eff || ord || sdT) continue;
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
                        int pm = Ov(w, s, l.Index, d);
                        if (EffectiveAt(unit, w, l, d, s) || ((pm == 2 || (pm == 0 && RulesSd(unit, l, d, s))) && IsThreatFor(unit, tgt))) { any = true; break; }   // a self-defence carrier (the player's or the rules') keeps the task when the target is a threat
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
        /// whatever the rules say (task creation, the guns' automatic attack, staying engaged). For the player's units the ordered targets stay exempt, and the threats of the
        /// pairs held in self-defence: the player's sd chips, and the Standing Orders' self-defence cells (2.4.x) - a threat answers them, the ordinary contacts follow the rules.</summary>
        static bool SelfDefencePrefix(object __instance, object __0, ref bool __result)
        {
            if (!Enabled || __0 == null) return true;
            try
            {
                var unit = R.F(__instance, "_baseObject");
                if (unit == null || !R.B(R.P(unit, "IsPlayerObject"))) return true;
                __result = OrderedTarget(unit, __0) || SdThreatAdmits(unit, __0);
                return false;
            }
            catch (Exception e) { TraceLimited("selfdef", 60f, "self-defence exemption: " + e.Message); return true; }
        }

        /// <summary>Does the unit hold a launcher in self-defence (the player's chip, or the rules' own cell) against the target's domain, and the target is a threat of the unit?
        /// The same pairs the chips show yellow for: they answer the threats and the attackers wherever they are, and stay silent on the ordinary contacts.</summary>
        static bool SdThreatAdmits(object unit, object target)
        {
            UnitW w;
            if (!UnitsW.TryGetValue(unit, out w)) return false;
            int d = TargetDomain(target);
            if (d == 0) return false;
            int s = CurSt(unit);
            foreach (var l in CachedLaunchers(unit, w))
            {
                if ((l.Domains & d) == 0) continue;
                int pm = Ov(w, s, l.Index, d);
                if ((pm == 2 || (pm == 0 && RulesSd(unit, l, d, s))) && IsThreatFor(unit, target)) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ release, Weapons Hold (the search gates read the mod's answer)

        /// <summary>The status the search gates compare with: the Hold gate of AI.OnFixedUpdate and the Free gates of AI.GetPossibleTargetsList take the value
        /// from HoldGateValue / GptFreeValue, so a chip turned on at Weapons Hold lets the unit look for targets. The place of the constant keeps a Nop so a jump target on it survives.</summary>
        static IEnumerable<CodeInstruction> StatusGates(IEnumerable<CodeInstruction> ins, int value, string helper)
        {
            var l = new List<CodeInstruction>(ins);
            var call = typeof(AwcPlugin).GetMethod(helper, BindingFlags.Static | BindingFlags.NonPublic);
            int n = 0;
            for (int i = 1; i < l.Count; i++)
            {
                var f = l[i - 1].operand as FieldInfo;
                if (l[i - 1].opcode != OpCodes.Ldfld || f == null || f.Name != "_weaponStatus") continue;
                int? v = LdcI4(l[i]);
                if (v != value) continue;
                l[i].opcode = OpCodes.Nop; l[i].operand = null;   // keeps a jump target on it
                l.Insert(++i, new CodeInstruction(OpCodes.Ldarg_0));
                l.Insert(++i, new CodeInstruction(OpCodes.Call, call));
                n++;
            }
            Trace("chip overrides: " + helper + ": " + n + " place(s) patched");
            return l;
        }

        static IEnumerable<CodeInstruction> HoldGateTranspile(IEnumerable<CodeInstruction> ins) { return StatusGates(ins, 2, "HoldGateValue"); }

        static IEnumerable<CodeInstruction> GptFreeTranspile(IEnumerable<CodeInstruction> ins) { return StatusGates(ins, 1, "GptFreeValue"); }

        static int? LdcI4(CodeInstruction ci)
        {
            if (ci.opcode == OpCodes.Ldc_I4_M1) return -1;
            if (ci.opcode == OpCodes.Ldc_I4_0) return 0;
            if (ci.opcode == OpCodes.Ldc_I4_1) return 1;
            if (ci.opcode == OpCodes.Ldc_I4_2) return 2;
            if (ci.opcode == OpCodes.Ldc_I4_S || ci.opcode == OpCodes.Ldc_I4) return ci.operand as int?;
            return null;
        }

        /// <summary>The status the Hold gate of AI.OnFixedUpdate compares with: Free while the player turned a chip of the unit on - or into self-defence - at Weapons Hold
        /// (the search then runs; the selector and the doctrine checks still see the real Hold status and let only the overridden weapons through, a self-defence
        /// launcher answers the threats only), the game's Hold otherwise.</summary>
        static int HoldGateValue(object ai)
        {
            try
            {
                var unit = ai == null ? null : R.F(ai, "_baseObject");
                UnitW w;
                if (unit == null || !Enabled || !UnitsW.TryGetValue(unit, out w) || (w.OvOn[2].Count == 0 && w.OvSd[2].Count == 0)) return 2;
                if (StIdx(WeaponStatusOf(unit)) != 2) return 2;              // not at Hold: the comparison stays the game's (a stale Hold chip must not open it)
                if (R.V(unit, "_objectToDestroy") != null) return 2;         // an ordered target: the gate passes by itself (261216 made it a property, R.V reads both)
                return 1;                                                    // Free: the search runs
            }
            catch { return 2; }
        }

        /// <summary>The status the Free gates of AI.GetPossibleTargetsList compare with. The gates read "_weaponStatus != Free" and the game's enum is
        /// Tight = 0, Free = 1, Hold = 2, so the answer is always the game's Free and the "not Free" block behaves as in the release game at every status:
        /// skipped at Weapons Free (every identified hostile is admitted), run at Tight and Hold - there a candidate must be a threat within 10 nm or the
        /// "On Tight" admission must say yes, which TightAirChipPostfix answers for a chip the player turned on (at Hold too, after HoldGateValue of
        /// AI.OnFixedUpdate has opened the search for a Hold chip). The mod's own status indexes must not be returned here: the game reads the value in its
        /// own enum space (its Tight = 0 is the mod's Free = 0), and returning the unit's own status made the block run at Weapons Free as well - the units
        /// at Free then engaged threats only (2026-12-10: an enemy Iowa never answered the ships shelling it).</summary>
        static int GptFreeValue(object ai) { return 1; }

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
                    // the "On Tight" admission check: the AI's copy (the target search) and the CheckForTargets behaviour task's copy (the same answer in both places)
                    int staN = 0;
                    foreach (var tn in new[] { "SeaPower.AI", "SeaPower.ActionTask_CheckForTargets" })
                    {
                        var t = asm.GetType(tn);
                        var sta = t == null ? null : t.GetMethod("ShipsOnWeaponsTightCanEngageHostileAircraft", all);
                        if (sta == null) { Trace("chip overrides: " + tn + ".ShipsOnWeaponsTightCanEngageHostileAircraft not found: a chip turned on at Tight does not admit its targets by themselves there"); continue; }
                        try { harmony.Patch(sta, postfix: new HarmonyMethod(me.GetMethod("TightAirChipPostfix", all))); staN++; ok += " TightAdmit"; } catch (Exception e) { Trace("chip overrides: tight admission (" + tn + "): " + e.Message); }
                    }
                    if (staN == 0) Trace("chip overrides: no ShipsOnWeaponsTightCanEngageHostileAircraft patched: a chip turned on at Tight does not make the unit attack by itself");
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
                    // release, Weapons Hold: the search gates read the compared status from the mod, so a chip turned on at Hold makes the unit look for targets;
                    // the selector still sees the real Hold and keeps the launchers without a chip on out of the automatic fire.
                    MethodInfo of = null;
                    if (ai != null) foreach (var m in ai.GetMethods(all)) if (m.Name == "OnFixedUpdate" && m.GetMethodBody() != null) { of = m; break; }
                    int sites = 0;
                    if (of == null) Trace("chip overrides: AI.OnFixedUpdate not found: a chip turned on at Weapons Hold does not make the unit look for targets");
                    else try { harmony.Patch(of, transpiler: new HarmonyMethod(me.GetMethod("HoldGateTranspile", all))); sites++; } catch (Exception e) { Trace("chip overrides: hold gate: " + e.Message); }
                    if (gl != null) try { harmony.Patch(gl, transpiler: new HarmonyMethod(me.GetMethod("GptFreeTranspile", all))); sites++; } catch (Exception e) { Trace("chip overrides: free gates: " + e.Message); }
                    if (sites > 0) ok += " HoldGates";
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
            // both game variants: the taskforce stand-down must not silence a unit whose chip the player turned on (the engage decision is skipped for a handled target otherwise)
            try
            {
                var aiH = asm.GetType("SeaPower.AI");
                var ch = aiH == null ? null : aiH.GetMethod("CheckIfAlreadyHandled", all);
                if (ch != null)
                {
                    try { harmony.Patch(ch, postfix: new HarmonyMethod(me.GetMethod("HandledPostfix", all))); ok += " Deconflict"; } catch (Exception e) { Trace("chip overrides: deconfliction: " + e.Message); }
                }
                else Trace("chip overrides: AI.CheckIfAlreadyHandled not found: a chip turned on does not override the taskforce's stand-down");
            }
            catch (Exception e) { Trace("chip overrides deconflict patch: " + e.Message); }
            Trace("chip overrides: patched" + (ok.Length > 0 ? ok : " nothing"));
        }
    }
}
