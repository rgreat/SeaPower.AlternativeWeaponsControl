// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// SAM readiness button (Weapons tab). A launcher with a warm-up (WeaponSystemLauncher: _vwp._hasWarmUp) is "charged" by hand:
    /// the game's load system puts the missiles onto the rails (triggerLoadSystem), then WarmUp() (IsHot + the reload time) - the warm-up
    /// runs on the rails, as in the game's own order of a fire order to a cold launcher (and as the real launcher does it).
    /// The time limit starts when the warm-up is over; when it ends and the launcher was not used, the missiles go back to the
    /// magazine and the launcher cools down. A launch (rails empty) stops the count; it starts again when the rails are loaded again.
    /// Reload on such a launcher = unload the rails, charge again.
    /// </summary>
    public partial class AwcPlugin
    {
        // One launcher under our control. Until: end of the time limit of a ready launcher. Pending: the rails are to be loaded. Warm: after the load the warm-up
        // (the reload count) is to start - on the loaded rails. Unload/Started: our own unloading. Recharge: charge again after it. Btn: the button is ON (a demand).
        sealed class Box { public double Until, NeedAt; public bool Pending, Unload, Recharge, Started, Warm, Btn, Need, Real; }
        static readonly ConditionalWeakTable<object, Box> _warmBox = new ConditionalWeakTable<object, Box>();

        void HookWarmUp(Harmony harmony, Assembly asm)
        {
            var t = asm.GetType("SeaPower.WeaponSystemLauncher");
            var m = t == null ? null : t.GetMethod("OnUpdate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (m == null) { Trace("WeaponSystemLauncher.OnUpdate not found: no SAM ready time limit"); return; }
            harmony.Patch(m, postfix: Hm("WarmPostfix"));
            var lm = t == null ? null : t.GetMethod("launch", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (lm != null) harmony.Patch(lm, postfix: Hm("LaunchPostfix")); else Trace("WeaponSystemLauncher.launch not found: the reload after the last missile is not skipped");
            var ai = asm.GetType("SeaPower.AI");
            var am = ai == null ? null : ai.GetMethod("OnUpdate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (am != null) harmony.Patch(am, postfix: Hm("AutoChargePostfix")); else Trace("AI.OnUpdate not found: no SAM auto charge");
            var sn = t == null ? null : t.GetMethod("setNextAmmunitionLauncherPositions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            var pu = t == null ? null : t.GetMethod("playUnloadAnimation", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (sn != null) harmony.Patch(sn, postfix: Hm("AnimLoadPostfix")); else Trace("setNextAmmunitionLauncherPositions not found: no load animation fix");
            if (pu != null) harmony.Patch(pu, postfix: Hm("AnimUnloadPostfix")); else Trace("playUnloadAnimation not found: no unload animation fix");
            var tu = t == null ? null : t.GetMethod("TryTopUpRails", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (tu != null) harmony.Patch(tu, prefix: Hm("TopUpPrefix")); else Trace("WeaponSystemLauncher.TryTopUpRails not found (the release game?): the game's own top-up of partly loaded rails stays");
            var wsT = asm.GetType("SeaPower.WeaponSystem");
            var sr = wsT == null ? null : wsT.GetMethod("StartReload", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (sr != null) harmony.Patch(sr, prefix: Hm("StartReloadTracePrefix"));
            var cs = wsT == null ? null : wsT.GetMethod("closeSystem", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, new[] { typeof(float) }, null);
            if (cs != null) harmony.Patch(cs, prefix: Hm("CloseHoldPrefix")); else Trace("WeaponSystem.closeSystem not found: the rails of a ready launcher may go down again by themselves");
        }

        /// <summary>Debug trace only: who starts the reload count of a player's missile launcher (the game's order flow, its top-up, a launch, the mod): the first frames of the call stack.</summary>
        static void StartReloadTracePrefix(object __instance)
        {
            if (!_debug) return;
            try
            {
                if (!R.Is(__instance, _tLauncher)) return;
                var bo = R.F(__instance, "_baseObject");
                if (bo == null || !R.B(R.P(bo, "IsPlayerObject"))) return;
                var st = new System.Diagnostics.StackTrace(2, false);
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < st.FrameCount && i < 6; i++)
                {
                    var mb = st.GetFrame(i).GetMethod();
                    if (mb == null) continue;
                    if (sb.Length > 0) sb.Append(" < ");
                    sb.Append(mb.DeclaringType == null ? "?" : mb.DeclaringType.Name).Append('.').Append(mb.Name);
                }
                Trace("order flow: the game starts the reload count of " + SamName(__instance) + " (loaded " + Loaded(__instance) + ", hot " + R.B(R.P(__instance, "IsHot")) + "): " + sb);
            }
            catch { }
        }

        static float WarmSeconds() { return _inst == null || _inst._samMinutes == null ? 900f : Math.Max(1f, _inst._samMinutes.Value) * 60f; }

        /// <summary>The rails: slots per container and what is loaded (slots in order, the loaded ones first in each container).</summary>
        internal static List<bool> Rails(object ws)
        {
            var res = new List<bool>();
            var cs = R.F(ws, "_containers") as IList;
            if (cs == null) return res;
            foreach (var c in cs)
            {
                var pos = R.F(c, "_attachmentPositions") as IList;
                var w = R.F(c, "_weapons") as IList;
                int have = w == null ? 0 : w.Count, cap = Math.Max(pos == null ? 0 : pos.Count, have);
                for (int i = 0; i < cap; i++) res.Add(i < have);
            }
            return res;
        }

        static bool Idle(object ws) { var s = R.F(ws, "_state"); return s == null || s.ToString() == "Idle"; }
        static bool IsEngaging(object ws) { return R.B(R.F(ws, "_executingEngageTask")) || R.B(R.F(ws, "_isAutoEngaging")); }

        /// <summary>The state the game's own status does not tell: "Rails empty" (cold, missiles in the magazine), "Loading", "Unloading"; null: the game's text.</summary>
        internal static string SamStatus(object ws)
        {
            try
            {
                if (!CanWarm(ws) || R.B(R.F(ws, "_isReloading")) || IsEngaging(ws)) return null;
                Box b; bool has = _warmBox.TryGetValue(ws, out b);
                if (has && b.Unload) return Loc.T("st.unloading");
                double left = PauseLeft(ws);
                if (left > 0.5) { int sec = (int)Math.Ceiling(left); return Loc.F("st.unloadPause", (sec / 60).ToString("00") + ":" + (sec % 60).ToString("00")); }   // the pause after an unloading
                if (has && b.Pending || RailsRising(ws)) return Loc.T("st.loading");
                if (Idle(ws) && Loaded(ws) == 0 && MagazineCount(ws) > 0) return Loc.T("st.railsEmpty");
            }
            catch { }
            return null;
        }

        // The pause after an unloading is its own block: it starts when a real unloading ends (the Missile button, the Reload button, the time limit)
        // and only holds the next load back. Unloading and loading do not depend on each other, they only wait for each other to end.
        sealed class PauseBox { public double End; }
        static readonly ConditionalWeakTable<object, PauseBox> _pause = new ConditionalWeakTable<object, PauseBox>();
        static double PauseEnd(object ws) { PauseBox p; return _pause.TryGetValue(ws, out p) ? p.End : 0.0; }
        static double PauseLeft(object ws) { return PauseEnd(ws) - MissionTime(); }
        static void StartPause(object ws) { _pause.Remove(ws); _pause.Add(ws, new PauseBox { End = MissionTime() + LoadPause(ws) }); }

        /// <summary>The launcher is unloading, in the pause after it, or loading: for the weapons list this is a reload (the same category and colour).</summary>
        internal static bool SamBusy(object ws)
        {
            try
            {
                if (!CanWarm(ws) || IsEngaging(ws)) return false;
                Box b; if (_warmBox.TryGetValue(ws, out b) && (b.Unload || b.Pending)) return true;
                return PauseLeft(ws) > 0.5;
            }
            catch { return false; }
        }

        static int Loaded(object ws) { int n = 0; foreach (var b in Rails(ws)) if (b) n++; return n; }

        // ------------------------------------------------------------------ the model
        // Cold: nothing on the rails. Loading / warming: the missiles go onto the rails, then the warm-up (the game's reload count) runs ON them.
        // Ready: loaded, warm, idle. "Hot" means "warm missiles on the rails": a hot launcher with empty rails is cold. The demand (hot missiles are needed)
        // is one thing: the button is ON, or an open order with a live target, or an unknown aircraft closing in. One function (Reconcile) moves a launcher
        // between the states; it is called by the launcher's update (about 4 times a second, for the launchers under control only) and after a launch.

        /// <summary>The demand for hot missiles (the need is asked once a second).</summary>
        static bool Demand(object ws, Box b, double now, bool fresh)
        {
            if (b == null) return NeedHot(ws);
            if (b.Btn) return true;
            if (fresh || now >= b.NeedAt)
            {
                b.Need = NeedHot(ws);
                b.NeedAt = now + 1.0;
            }
            return b.Need;
        }

        static void ResetReload(object ws) { R.SetF(ws, "_isReloading", false); R.SetF(ws, "_remainingReloadTime", 0f); R.SetF(ws, "_reloadStartTime", -1000.0); }

        // The newer game (0.9.3 beta): WarmUp() only makes the launcher hot, the count of the warm-up is gone; the launcher's "reload cycle" is a flag
        // (_reloadCycleReady) that the game sets when a count ends after the load began and clears on a load / after the idle shut-down.
        // Probed once by the method the game asks it with (release 0.9.3: NeedsReloadCycleBeforeFiring; beta 261216 renamed it to ReloadWaitBeforeFiring,
        // the flag / WaitForReloadCycle / OnReloadTimerElapsed / _loadStartedTime set is unchanged); older games have neither, nothing below runs for them.
        static bool? _cycleModel;
        static bool CycleModel()
        {
            if (_cycleModel == null)
            {
                try { _cycleModel = _tLauncher != null && (_tLauncher.GetMethod("NeedsReloadCycleBeforeFiring", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null || _tLauncher.GetMethod("ReloadWaitBeforeFiring", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null); }
                catch { _cycleModel = false; }
            }
            return _cycleModel.Value;
        }

        /// <summary>Cycle model: the rails are gone (our own unload, cold), so the next order from empty rails pays the cycle again, as in the game's own shut-down.</summary>
        static void ClearCycle(object ws) { if (CycleModel()) R.SetF(ws, "_reloadCycleReady", false); }

        /// <summary>The warm-up of loaded rails. The release game / 0.9.2: WarmUp() counts by itself. The cycle model: the count is started here, after the load
        /// began, so the game itself marks the cycle ready when it ends and the launcher is not usable during it (as before).</summary>
        static void WarmRails(object ws)
        {
            R.Call(ws, "WarmUp");   // the cycle model: the count ran BEFORE the load (CountFirst), as in the game's own flow; WarmUp only makes the launcher hot
        }

        /// <summary>Cycle model, the game's own order: a launcher with empty rails counts its reload cycle first, the rails are loaded after it
        /// (WeaponSystemLauncher.WaitForReloadCycle -> StartReload, then triggerLoadSystem). True while that count is still to run or running: the load waits.</summary>
        static bool CountFirst(object ws)
        {
            if (!CycleModel() || Loaded(ws) > 0 || R.B(R.F(ws, "_reloadCycleReady"))) return false;
            if (!R.B(R.F(ws, "_isReloading")))
            {
                R.Call(ws, "StartReload", false);
                if (_debug) Trace("sam count before the load (cycle model) " + SamName(ws));
            }
            return true;
        }

        /// <summary>Cold: no reload count, not hot (the box goes with it).</summary>
        static void GoCold(object ws)
        {
            // the reload clock is reset too: the game's load flow (InitiateLoading) sets _isReloading again and counts from the LAST StartReload, so the count
            // of the launch would run once more during the load, and the warm-up on the rails after it (two counts in a row)
            ResetReload(ws); R.SetP(ws, "IsHot", false);
            ClearCycle(ws);
            _warmBox.Remove(ws);
        }

        /// <summary>After a launch the game counts a reload when the rails are empty. A count on empty rails is not a warm-up: it is dropped at once; with a
        /// demand the rails are loaded now and the warm-up runs on them, without one the launcher is cold. Launchers without a warm-up (the MK 141 / MK 143
        /// canisters) are recharged here too: the game reloads them only for its own orders (an open task, a prep), and the click's one-shot task is already
        /// consumed at this moment - without this the rails stay empty until the next order pays the whole cycle again (the trace 00:08:37: four AShM mounts
        /// fired one missile each with needHot=False, were not reloaded, and no second salvo happened until the target died 4.5 minutes later).</summary>
        static void LaunchPostfix(object __instance)
        {
            try
            {
                var ws = __instance;
                if (_debug && Loaded(ws) == 0) TraceOrders(ws, "launch: rails empty");
                if (!R.B(R.F(ws, "_isReloading")) || !Idle(ws) || Loaded(ws) != 0) return;
                Box b; _warmBox.TryGetValue(ws, out b);
                if (b != null && b.Btn) { b.Btn = false; if (_debug) Trace("sam button: ready ON dropped, the last missile is gone " + SamName(ws)); }   // the button holds the missiles on the rails, not the reloading
                bool need = Demand(ws, b, MissionTime(), true);
                if (!CanWarm(ws))
                {
                    // the demand (an open engage order, or the player's click order that goes on) must reach the game's own reload flow:
                    // its top-up flag loads the rails after the count, and the mod's box machine holds them ready (the same flow the ready
                    // button runs - it works for the canisters, the trace shows it working when pressed by hand)
                    if (need && MagazineCount(ws) > 0 && R.B(R.P(R.F(ws, "_baseObject"), "IsPlayerObject")))
                    {
                        R.SetF(ws, "_topUpAfterReload", true);
                        Charge(ws, "launch: the order goes on (no warm-up: the rails are loaded after the count)");
                    }
                    return;
                }
                if (CycleModel())
                {
                    // the game's own order after a salvo: the reload count runs on the empty rails, the load comes after it (with a demand), as for its own orders
                    if (need && MagazineCount(ws) > 0) Charge(ws, "launch: demand (load after the count)");
                    else _warmBox.Remove(ws);
                    return;
                }
                GoCold(ws);
                if (need && MagazineCount(ws) > 0) Charge(ws, "launch: demand");
            }
            catch (Exception e) { Trace("launch postfix: " + e.Message); }
        }

        /// <summary>Reconcile, from the launcher's update.</summary>
        static void WarmPostfix(object __instance)
        {
            try
            {
                var ws = __instance;
                Box b;
                bool has = _warmBox.TryGetValue(ws, out b);
                if (!has && !CanWarm(ws)) return;
                if (Offline(ws)) { if (_debug) TraceLimited("offst" + RuntimeHelpers.GetHashCode(ws), 30f, "sam offline (the game's _isOffline): " + SamName(ws)); if (has) { _warmBox.Remove(ws); if (_debug) Trace("sam offline: the mod lets go of " + SamName(ws)); } return; }   // an offline system: nothing of the mod touches it   // tubes, guns, launchers without a warm-up: nothing here (this runs for every launcher every frame)
                if (_debug) { WarmTrace(ws, has ? b : null); SamIdleDiag(ws); }
                if (has && b.Unload) { UnloadStep(ws, b); return; }
                if (_inst != null && _inst._samKeep != null && _inst._samKeep.Value && R.B(R.F(ws, "_triggerShutDown")) && R.B(R.P(ws, "IsHot")) && Idle(ws))
                    R.SetF(ws, "_triggerShutDown", false);   // the game's "idle: unload the rails" waits while the launcher is hot
                int tick = UnityEngine.Time.frameCount + RuntimeHelpers.GetHashCode(ws);
                if (has ? !b.Pending && tick % 15 != 0 : tick % 30 != 0) return;   // about 4 (2 for a launcher not yet taken) times a second
                bool hot = R.B(R.P(ws, "IsHot"));
                // the game's order started the reload count of an empty launcher (cycle model: count first, load after it): that is a charge now - when the order
                // ends before the count is over (Weapons Tight, the target out of reach, the order cancelled) the rails are still loaded after the count and kept
                // until the time limit runs out, unless a new order or demand uses them (before: the count ran out and the rails stayed empty)
                if ((!has || !b.Pending) && _inst != null && _inst._samKeep != null && _inst._samKeep.Value && CycleModel() && IsEngaging(ws)
                    && R.B(R.F(ws, "_isReloading")) && Loaded(ws) == 0 && MagazineCount(ws) > 0 && R.B(R.P(R.F(ws, "_baseObject"), "IsPlayerObject")))
                {
                    Charge(ws, "the order's count: the rails are loaded after it and kept for the time limit");
                    if (!has) { has = _warmBox.TryGetValue(ws, out b); if (!has) return; }
                }
                if (!has)
                {
                    if (!hot) return;                    // cold and not asked: the game's business
                    b = new Box(); _warmBox.Add(ws, b);   // the game made it hot (an order, a known hostile, the mission start): it is under our rules now
                }
                else if (!hot && !b.Pending) { _warmBox.Remove(ws); return; }
                double now = MissionTime();
                int loaded = Loaded(ws);
                bool reloading = R.B(R.F(ws, "_isReloading"));
                if (b.Btn && loaded == 0 && !b.Pending && !b.Unload && !IsEngaging(ws))
                {
                    b.Btn = false;   // empty rails and no load asked for: the button's demand is over (what loads them again is a real demand only)
                    if (_debug) Trace("sam button: ready ON dropped, rails empty " + SamName(ws));
                }
                if (IsEngaging(ws))
                {
                    if (loaded > 0) b.Until = now + WarmSeconds();   // in use: the limit counts from the last use
                    if (!b.Pending)
                    {
                        // the game's order flow of a cold launcher counts first (on empty rails) and loads the rails after the count. The agreed order: the load
                        // animation opens the reload, the count runs on / after it. The load is started now; the count goes on (the game does the same on a repeated salvo).
                        if (!CycleModel() && reloading && loaded == 0 && Idle(ws) && R.F(ws, "_ammoForEngage") != null && MagazineCount(ws) > 0) R.Call(ws, "triggerLoadSystem");   // cycle model: the game counts, then loads
                        return;                                  // the rest is the game's own flow of the order
                    }
                }
                if (reloading)
                {
                    // a count on empty rails is not a warm-up (see LaunchPostfix); the demand is asked fresh: the game starts such a count for its own prep / order
                    if (CycleModel())
                    {
                        // the count on the empty rails is the game's reload cycle: it runs; with a demand the rails are loaded when it is over
                        if (loaded == 0 && Idle(ws) && !IsEngaging(ws) && !b.Pending && Demand(ws, b, now, true) && MagazineCount(ws) > 0) Charge(ws, "count on empty rails: demand (load after it)");
                        return;
                    }
                    if (loaded == 0 && Idle(ws) && !IsEngaging(ws) && !b.Pending)
                    {
                        bool wanted = Demand(ws, b, now, true);
                        if (_debug && !wanted) Trace("sam cancel: a count on empty rails without a demand (" + SysName(ws) + ")");
                        GoCold(ws);
                        if (wanted && MagazineCount(ws) > 0) Charge(ws, "count on empty rails: demand");
                    }
                    else if (b.Pending && now >= PauseEnd(ws) && loaded == 0 && Idle(ws) && MagazineCount(ws) > 0)
                    {
                        // the rails are to be loaded but a count is still running (the old one after our unloading, or the game's own warm-up on the empty rails):
                        // the load animation must open the reload, so it starts now and the count goes on
                        if (R.F(ws, "_ammoForEngage") == null) R.SetF(ws, "_ammoForEngage", PickAmmo(ws));
                        if (R.F(ws, "_ammoForEngage") != null) R.Call(ws, "triggerLoadSystem");
                    }
                    return;
                }
                bool need = Demand(ws, b, now, false);
                if (!Idle(ws)) return;
                if (b.Pending)
                {
                    if (now < PauseEnd(ws)) return;   // the pause after an unloading
                    if (CountFirst(ws)) return;        // cycle model: the reload count on the empty rails first, the load after it
                    var rails = Rails(ws);
                    if (loaded < rails.Count && MagazineCount(ws) > 0)
                    {
                        if (R.F(ws, "_ammoForEngage") == null) R.SetF(ws, "_ammoForEngage", PickAmmo(ws));
                        var ae = R.F(ws, "_ammoForEngage");
                        if (ae != null) { R.Call(ws, "triggerLoadSystem"); if (!Idle(ws) || R.B(R.F(ws, "_isReloading"))) return; }
                    }
                    // the rails are loaded: the warm-up runs on them, the time limit starts when it is over
                    if (b.Warm && Loaded(ws) > 0 && !R.B(R.P(ws, "IsHot"))) { b.Warm = false; WarmRails(ws); return; }
                    b.Warm = false; b.Pending = false;
                    if (Loaded(ws) > 0) b.Until = now + WarmSeconds(); else _warmBox.Remove(ws);
                    return;
                }
                if (loaded == 0)
                {
                    // hot with empty rails is cold; with a demand the rails are loaded and warmed
                    if (hot) R.SetP(ws, "IsHot", false);
                    if (need && MagazineCount(ws) > 0) { if (_debug) Trace("sam charge " + SamName(ws) + " src=hot with empty rails: demand"); b.Pending = true; b.Warm = true; b.Until = 0.0; }
                    else _warmBox.Remove(ws);
                    return;
                }
                if (b.Until <= 0.0) { b.Until = now + WarmSeconds(); return; }
                if (now < b.Until) RaiseRails(ws);
                if (now >= b.Until)
                {
                    // the limit is over: the missiles go back; with a demand (not the button: it ends here) they are loaded and warmed again
                    b.Btn = false;
                    StartUnload(ws, Demand(ws, b, now, true));
                }
            }
            catch { }
        }

        /// <summary>Our own unloading (the game's animated one); when it is done: charge again when asked or needed, else cold.</summary>
        static void UnloadStep(object ws, Box b)
        {
            if (IsEngaging(ws)) { b.Unload = false; b.Recharge = false; b.Started = false; R.SetF(ws, "_triggerShutDown", false); return; }
            if (!b.Started)
            {
                // the game stops its load flow while the shut-down flag is up: a load animation in progress would freeze for good; wait until the launcher is free
                if (!Idle(ws)) return;
                b.Started = true;
                b.Real = Loaded(ws) > 0 || R.F(ws, "_ammunitionOnWeapon") != null;   // an unloading of empty rails is no unloading: no pause after it
                // rails loaded without the game's load system have no "ammunition on the weapon": the unload animation needs it
                if (R.F(ws, "_ammunitionOnWeapon") == null)
                {
                    var cs0 = R.F(ws, "_containers") as IList;
                    if (cs0 != null) foreach (var c0 in cs0) { var la = R.F(c0, "_loadedAmmunition"); var w0 = R.F(c0, "_weapons") as IList; if (la != null && w0 != null && w0.Count > 0) { R.SetF(ws, "_ammunitionOnWeapon", la); break; } }
                }
                R.SetF(ws, "_triggerShutDown", true);
                return;
            }
            if (!R.B(R.F(ws, "_triggerShutDown")) && Idle(ws))
            {
                string why = b.Recharge ? "Reload" : NeedHotWhy(ws);   // after a put away: loaded again only for a reason from outside (an order, a target, an aircraft coming in)
                bool again = why != null;
                if (_debug) Trace("sam unload done " + SamName(ws) + ": " + (again ? "load again (" + why + ")" : "stays down"));
                if (b.Real && !CycleModel()) StartPause(ws);   // the missiles stay down for a while before they go up again (cycle model: the reload count before the next load does that)
                b.Unload = false; b.Started = false; b.Recharge = false; b.Real = false;
                R.SetP(ws, "IsHot", false);
                ClearCycle(ws);
                if (again && MagazineCount(ws) > 0) Charge(ws, "after unload");
                else _warmBox.Remove(ws);
            }
        }

        /// <summary>The pause between the end of an unloading and the next load: half of the launcher's reload cycle.</summary>
        static double LoadPause(object ws)
        {
            try { return Math.Max(0.0, R.Fl(R.F(R.F(ws, "_vwp"), "_magazineReloadTime")) * 0.5); } catch { return 0.0; }
        }

        /// <summary>
        /// Hot missiles are needed: the unit has open engage orders for the launcher's ammunition (a live target), or an unknown / hostile
        /// aircraft is coming in within [Fire] SamAutoChargeRange (the same test as the automatic charging).
        /// </summary>
        /// <summary>Debug: the unit's open engage orders for this launcher's ammunition (what makes NeedHot true).</summary>
        static void TraceOrders(object ws, string why)
        {
            try
            {
                var bo = R.F(ws, "_baseObject");
                var tasks = R.F(bo, "_currentEngageTasks") as IList;
                var sb = new System.Text.StringBuilder();
                if (tasks != null)
                    foreach (var t in tasks)
                    {
                        if (t == null) continue;
                        var tg = R.F(t, "_targetObject");
                        sb.Append(" [uid " + R.I(R.F(t, "_uid")) + " " + R.S(R.F(t, "_ammoId")) + " shots=" + R.I(R.F(t, "_shotsToFire")) + " target=" + (tg == null ? "-" : UidName(tg)) + (tg != null && R.B(R.P(tg, "IsDestroyed")) ? " destroyed" : "") + "]");
                    }
                var taken = R.F(ws, "_takenEngageTask");
                Trace("sam orders (" + why + ") " + SysName(ws) + ": list=" + (tasks == null ? 0 : tasks.Count) + sb + " taken=" + (taken == null ? "none" : "uid " + R.I(R.F(taken, "_uid")) + " shots=" + R.I(R.F(taken, "_shotsToFire"))) + " needHot=" + NeedHot(ws));
            }
            catch (Exception e) { Trace("sam orders: " + e.Message); }
        }

        /// <summary>The unit has an open engage order (a live target) for one of the missiles in the launcher's magazine.</summary>
        static bool OpenOrderFor(object ws, object bo)
        {
            try
            {
                var tasks = R.F(bo, "_currentEngageTasks") as IList;
                var mag = Magazine(ws);
                var list = mag == null ? null : R.F(mag, "_ammunitionList") as IList;
                if (list == null) return false;
                var names = new List<string>();
                foreach (var a in list) { var n = R.S(R.F(R.F(a, "_ap"), "_ammunitionFileName")); if (n != null) names.Add(n); }
                if (ClickOrderFor(bo, names)) return true;   // the click order of the player goes on: all launchers of that missile are charged, not one
                if (tasks == null) return false;
                foreach (var t in tasks)
                {
                    if (t == null || !names.Contains(R.S(R.F(t, "_ammoId")))) continue;
                    var tg = R.F(t, "_targetObject");
                    if (tg != null && !R.B(R.P(tg, "IsDestroyed"))) return true;
                }
            }
            catch { }
            return false;
        }

        static bool NeedHot(object ws) { return NeedHotWhy(ws) != null; }

        /// <summary>The reason from outside the launcher that wants hot missiles (for the trace), or null when there is none.</summary>
        static string NeedHotWhy(object ws)
        {
            try
            {
                var bo = R.F(ws, "_baseObject");
                if (bo == null || R.B(R.P(bo, "IsDestroyed"))) return null;
                var held = R.F(bo, "_weaponStatus"); if (held != null && held.ToString() == "Hold") return null;
                // the game's own request to ready the launcher (AI.PrepareLaunchersForClosingThreats -> RequestPrep: a target is about to come into range)
                var pAmmo = R.F(ws, "_prepAmmo"); var pTgt = R.F(ws, "_prepTarget");
                // (the game drops its request 2 s after it was made: an older one left in the fields is no request)
                if (pAmmo != null && pTgt != null && !R.B(R.P(pTgt, "IsDestroyed")) && MissionTime() - Convert.ToDouble(R.F(ws, "_prepRequestedTime") ?? -1000.0) <= 2.0) return "the game's prep for " + UName(pTgt);
                // the game's AI (AI.cs ~705-726) warms up ALL launchers on every cycle while its list of possible targets holds an air unit or a missile
                // aimed at a non-airborne target (no range test: the list is the contacts known as hostile). That is its own demand for hot missiles.
                var ai0 = R.F(bo, "_ai");
                var pt = ai0 == null ? null : R.F(ai0, "_possibleTargetsWithPriorities") as IDictionary;
                if (pt != null)
                    foreach (DictionaryEntry de in pt)
                    {
                        var k = de.Key;
                        if (k == null || R.B(R.P(k, "IsDestroyed"))) continue;
                        if (R.B(R.V(k, "IsAirUnit"))) return "hostile aircraft known: " + UName(k);
                        if (IsMissileAtSurface(k)) return "missile at a surface target: " + UName(k);
                    }
                var mag = Magazine(ws);
                var list = mag == null ? null : R.F(mag, "_ammunitionList") as IList;
                var names = new List<string>();
                if (list != null) foreach (var a in list) { var n = R.S(R.F(R.F(a, "_ap"), "_ammunitionFileName")); if (n != null) names.Add(n); }
                var tasks = R.F(bo, "_currentEngageTasks") as IList;
                if (tasks != null)
                    foreach (var t in tasks)
                    {
                        if (t == null || !names.Contains(R.S(R.F(t, "_ammoId")))) continue;
                        var tg = R.F(t, "_targetObject");
                        if (tg != null && !R.B(R.P(tg, "IsDestroyed"))) return "open order at " + UName(tg);
                    }
                // the player's click order goes on (OrderRepeat): the click's one-shot task is consumed by the first salvo,
                // but the demand must live on - the launchers are recharged for the next salvo without a new order (the trace
                // 00:08:37: needHot=False right at the launch, the rails stayed empty)
                if (ClickOrderFor(bo, names)) return "the player's click order goes on";
                var me = _inst;
                var ai = R.F(bo, "_ai");
                if (me != null && me._samAutoRange != null && AirClosing(bo, me._samAutoRange.Value)) return "aircraft (unknown / hostile) coming in";
            }
            catch { }
            return null;
        }

        /// <summary>A missile whose target is not airborne (the game's AI warms the launchers up for it too).</summary>
        static bool IsMissileAtSurface(object o)
        {
            for (var ty = o.GetType(); ty != null; ty = ty.BaseType)
                if (ty.Name == "Missile") return !R.B(R.F(o, "_isTargetAirborne"));
            return false;
        }

        // Debug: every change of a SAM launcher's loading state is traced (to find out why the rails load before the reload ends)
        static readonly ConditionalWeakTable<object, string[]> _warmSig = new ConditionalWeakTable<object, string[]>();
        /// <summary>"unit system #n" for the trace lines.</summary>
        static string SamName(object ws)
        {
            try
            {
                int ix = -1; var all = R.F(R.F(R.F(ws, "_baseObject"), "_obp"), "_weaponSystems") as IList; if (all != null) ix = all.IndexOf(ws);
                return UidName(R.F(ws, "_baseObject")) + " " + SysName(ws) + " #" + ix;
            }
            catch { return "?"; }
        }

        static void WarmTrace(object ws, Box b)
        {
            try
            {
                var st = R.F(ws, "_state");
                string sig = (st == null ? "?" : st.ToString()) + " reloading=" + R.B(R.F(ws, "_isReloading")) + " left=" + (R.Fl(R.F(ws, "_remainingReloadTime")) > 0f ? "yes" : "no")
                           + " hot=" + R.B(R.P(ws, "IsHot")) + " weapons=" + Loaded(ws) + "/" + Rails(ws).Count + " onWeapon=" + (R.F(ws, "_ammunitionOnWeapon") != null)
                           + " engaging=" + IsEngaging(ws) + " shutDown=" + R.B(R.F(ws, "_triggerShutDown")) + " rails=" + SysState(ws)
                           + (b == null ? " box=none" : " box(pending=" + b.Pending + " unload=" + b.Unload + " recharge=" + b.Recharge + " btn=" + b.Btn + ")");
                string[] last;
                if (!_warmSig.TryGetValue(ws, out last)) { last = new string[1]; _warmSig.Add(ws, last); }
                if (last[0] == sig) return;
                last[0] = sig;
                int ix = -1; try { var all = R.F(R.F(R.F(ws, "_baseObject"), "_obp"), "_weaponSystems") as IList; if (all != null) ix = all.IndexOf(ws); } catch { }
                Trace("sam load " + UidName(R.F(ws, "_baseObject")) + " " + SysName(ws) + " #" + ix + ": " + sig + " t=" + MissionTime().ToString("0.0"));
                if (IsEngaging(ws) || Loaded(ws) == 0) TraceOrders(ws, "state change");
            }
            catch { }
        }

        static MethodInfo _miDiagAmmoFor, _miDiagHandled;

        /// <summary>Debug: a loaded, hot launcher that has no order while the AI knows a hostile air target - why the AI gives it none (once per 5 s per launcher):
        /// the distance against the missile's launch ranges, whether the AI's ammunition choice for the target holds the missile, whether the AI counts the target
        /// as handled already, and the unit's open orders at it.</summary>
        static void SamIdleDiag(object ws)
        {
            try
            {
                if (Loaded(ws) == 0 || IsEngaging(ws) || !R.B(R.P(ws, "IsHot"))) return;
                if (!TraceDue("samidle" + RuntimeHelpers.GetHashCode(ws), 5f)) return;
                var bo = R.F(ws, "_baseObject"); var ai = R.F(bo, "_ai");
                var pt = ai == null ? null : R.F(ai, "_possibleTargetsWithPriorities") as IDictionary;
                if (pt == null || pt.Count == 0) return;
                var ap = R.F(R.F(ws, "_ammunitionOnWeapon"), "_ap"); string mine = R.S(R.F(ap, "_ammunitionFileName"));
                if (ap == null || mine == null) return;
                var rr = R.F(ap, "_launchRangesInUnity"); float minR = 0f, maxR = 0f;
                if (rr is UnityEngine.Vector2) { minR = ((UnityEngine.Vector2)rr).x * NmPerUnit; maxR = ((UnityEngine.Vector2)rr).y * NmPerUnit; }
                const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                if (_miDiagAmmoFor == null) foreach (var m in ai.GetType().GetMethods(inst)) if (m.Name == "AmmoForTarget" && m.GetParameters().Length == 3) { _miDiagAmmoFor = m; break; }   // two overloads: GetMethod(name) throws AmbiguousMatch
                if (_miDiagHandled == null) foreach (var m in ai.GetType().GetMethods(inst)) if (m.Name == "CheckIfAlreadyHandled") { _miDiagHandled = m; break; }
                var myPos = (UnityEngine.Vector3)R.V(R.V(bo, "transform"), "position");
                var sb = new System.Text.StringBuilder();
                foreach (DictionaryEntry de in pt)
                {
                    var k = de.Key;
                    if (k == null || R.B(R.P(k, "IsDestroyed")) || !R.B(R.V(k, "IsAirUnit"))) continue;
                    var d = (UnityEngine.Vector3)R.V(R.V(k, "transform"), "position") - myPos; d.y = 0f;
                    float nm = d.magnitude * NmPerUnit;
                    string ammoOk = "?", handled = "?";
                    try { var l = new List<string>(); _miDiagAmmoFor.Invoke(ai, new object[] { k, l, true }); ammoOk = l.Contains(mine) ? "yes" : "no (" + string.Join(",", l.ToArray()) + ")"; } catch { }
                    try { handled = R.B(_miDiagHandled.Invoke(ai, new object[] { k, 0f, 0f, true, false, false })) ? "yes" : "no"; } catch { }
                    int orders = 0; var tasks = R.F(bo, "_currentEngageTasks") as IList;
                    if (tasks != null) foreach (var t in tasks) if (t != null && ReferenceEquals(R.F(t, "_targetObject"), k)) orders++;
                    sb.Append(" | ").Append(UName(k)).Append(' ').Append(nm.ToString("0.0")).Append(" nm (launch ").Append(minR.ToString("0.0")).Append('-').Append(maxR.ToString("0.0"))
                      .Append(") ammo for it: ").Append(ammoOk).Append(", handled: ").Append(handled).Append(", orders at it: ").Append(orders)
                      .Append(", crew: ").Append(CrewState(ai, k)).Append(SightDiag(ws, k));
                }
                if (sb.Length > 0) Trace("sam idle " + SamName(ws) + " (" + mine + " loaded, no order)" + sb);
            }
            catch (Exception e) { TraceLimited("samidleErr", 30f, "sam idle diag: " + e.GetType().Name + " " + e.Message); }
        }

        /// <summary>Debug: what the unit's crew has done with the contact (the game's reaction time): processed (assessed: every weapon may take it), automatic-only (only
        /// the automatic mounts - guns, CIWS - may engage it so far), being assessed, or not taken up.</summary>
        static string CrewState(object ai, object k)
        {
            try
            {
                var procs = R.F(ai, "_processedObjects") as IList;
                var autoOnly = R.F(ai, "_automaticOnlyTargets") as System.Collections.IEnumerable;
                int uid = R.I(R.P(k, "UniqueID"));
                bool ao = false; if (autoOnly != null) foreach (var x in autoOnly) if (R.I(x) == uid) { ao = true; break; }
                if (procs != null && procs.Contains(k)) return ao ? "automatic mounts only (being assessed)" : "assessed";
                var being = R.F(ai, "_objectsBeingProcessed") as IList;
                if (being != null) foreach (var t in being) if (t != null && ReferenceEquals(R.F(t, "Item1"), k)) return "being assessed";
                return "not taken up";
            }
            catch (Exception e) { return "? " + e.Message; }
        }

        static object Magazine(object ws) { return R.F(R.F(ws, "_vwp"), "_associatedMagazine"); }

        static int MagazineCount(object ws)
        {
            try
            {
                var mag = Magazine(ws); if (mag == null) return 0;
                var list = R.F(mag, "_ammunitionList") as IList; if (list == null) return 0;
                int n = 0;
                foreach (var a in list) n += R.I(R.Call(mag, "getAmmunitionCount", R.S(R.F(R.F(a, "_ap"), "_ammunitionFileName"))));
                return n;
            }
            catch { return 0; }
        }

        /// <summary>An ammunition of the launcher's magazine that is left and fits the launcher (the first; the position filter is a preference).</summary>
        static object PickAmmo(object ws)
        {
            try
            {
                var mag = Magazine(ws);
                var list = R.F(mag, "_ammunitionList") as IList;
                if (list == null) return null;
                var names = new List<string> { R.S(R.F(ws, "_systemName")), R.S(R.F(R.F(ws, "_vwp"), "_systemName")) };
                object any = null;
                foreach (var a in list)
                {
                    var ap = R.F(a, "_ap");
                    if (ap == null) continue;
                    string file = R.S(R.F(ap, "_ammunitionFileName"));
                    int left = 0;
                    try { left = R.I(R.Call(mag, "getAmmunitionCount", file)); } catch { }
                    if (left <= 0) continue;
                    if (any == null) any = a;
                    var lp = R.F(ap, "_launcherPositions");
                    foreach (var n in names)
                        if (!string.IsNullOrEmpty(n) && lp != null && R.B(R.Call(lp, "ContainsKey", n))) return a;
                }
                return any;
            }
            catch { }
            return null;
        }

        /// <summary>The game's own unloading (the missiles go back with the animation); then charge again (recharge) or cool down.</summary>
        static void StartUnload(object ws, bool recharge)
        {
            Box b;
            if (!_warmBox.TryGetValue(ws, out b)) { b = new Box(); _warmBox.Add(ws, b); }
            b.Pending = false; b.Until = 0.0; b.Unload = true; b.Recharge = recharge; b.Started = false;
        }

        /// <summary>The launcher can be charged (a SAM / missile launcher with a warm-up and a magazine).</summary>
        sealed class Flag { public bool V; }
        static readonly ConditionalWeakTable<object, Flag> _canWarm = new ConditionalWeakTable<object, Flag>();   // what a launcher is does not change: asked once

        static bool CanWarm(object ws)
        {
            if (ws == null) return false;
            Flag f;
            if (_canWarm.TryGetValue(ws, out f)) return f.V;
            bool r = false, known = false;
            try
            {
                if (R.Is(ws, _tLauncher))
                {
                    var vwp = R.F(ws, "_vwp");
                    if (vwp != null) { known = true; r = R.B(R.F(vwp, "_hasWarmUp")) && R.B(R.F(vwp, "_hasWarmUpAmmo")) && R.F(vwp, "_associatedMagazine") != null; }
                }
                else known = true;
            }
            catch { }
            if (known) _canWarm.Add(ws, new Flag { V = r });
            return r;
        }

        internal sealed class WarmInfo { public int St; public List<bool> Rails; public float Left = -1f; }

        /// <summary>0 grey (nothing loaded), 1 loading, 2 partly loaded, 3 ready (all rails). Left: seconds of the time limit, -1 none.</summary>
        static WarmInfo WarmState(object ws)
        {
            var wi = new WarmInfo { Rails = Rails(ws) };
            int loaded = 0; foreach (var b in wi.Rails) if (b) loaded++;
            bool hot = R.B(R.P(ws, "IsHot"));
            Box bx; bool has = _warmBox.TryGetValue(ws, out bx);
            // the rails count the missiles the game has SPAWNED: the load animation spawns them at its start, and a reload can still be counting -
            // not ready until the load state machine is idle and no reload is counting
            bool busy = (hot || has && bx.Pending) && loaded > 0 && (has && bx.Pending || !Idle(ws) || R.B(R.F(ws, "_isReloading")));
            if (has && bx.Unload) wi.St = 1;
            else if (busy && loaded >= wi.Rails.Count) { wi.St = 1; for (int i = 0; i < wi.Rails.Count; i++) wi.Rails[i] = false; }
            else if (loaded > 0 && loaded >= wi.Rails.Count) wi.St = 3;
            else if (loaded > 0) wi.St = 2;
            else if (has && bx.Pending || (hot || IsEngaging(ws)) && (R.B(R.F(ws, "_isReloading")) || !Idle(ws))) wi.St = 1;   // also the game's own order on a cold launcher: it counts, then loads (not hot in the cycle model)
            if (has && bx.Until > 0.0 && loaded > 0) wi.Left = (float)Math.Max(0.0, bx.Until - MissionTime());
            return wi;
        }

        /// <summary>Click: ON charges and is a demand (until the time limit ends); OFF is a single unload (a demand that is still there charges again).</summary>
        static void WarmToggle(object ws)
        {
            try
            {
                if (Offline(ws)) return;
                var wi = WarmState(ws);
                if (wi.St == 0) { if (_debug) Trace("sam button: ready ON " + SamName(ws)); Charge(ws, "button"); Box b; if (_warmBox.TryGetValue(ws, out b)) b.Btn = true; return; }
                if (IsEngaging(ws)) { if (_debug) Trace("sam button: ready OFF ignored, engaging " + SamName(ws)); return; }
                if (_debug) Trace("sam button: ready OFF " + SamName(ws));
                DropLoadRequests(ws);
                StartUnload(ws, false);
            }
            catch (Exception e) { Trace("warm: " + e.Message); }
        }

        /// <summary>The player puts the missiles away: every request to load them that is still waiting goes with it - the button's own (Btn, a load not done yet, the
        /// cached demand) and the game's: a top-up of the rails after the reload count (_topUpAfterReload, set by the game's TryTopUpRails after a launch or a prep),
        /// and that count itself when it only waits to load (_awaitingReloadCycle / the top-up). The next order from empty rails pays the cycle again (ClearCycle after the unload).</summary>
        static void DropLoadRequests(object ws)
        {
            var sb = _debug ? new System.Text.StringBuilder() : null;
            Box b;
            if (_warmBox.TryGetValue(ws, out b))
            {
                if (sb != null && (b.Btn || b.Pending || b.Need || b.Recharge)) sb.Append(" mod(").Append(b.Btn ? "button " : "").Append(b.Pending ? "load " : "").Append(b.Need ? "demand " : "").Append(b.Recharge ? "reload" : "").Append(')');
                b.Btn = false; b.Pending = false; b.Need = false; b.NeedAt = 0.0; b.Recharge = false;
            }
            bool topUp = R.B(R.F(ws, "_topUpAfterReload")), awaiting = R.B(R.F(ws, "_awaitingReloadCycle"));
            if (topUp || awaiting)
            {
                if (sb != null) sb.Append(" game(").Append(topUp ? "top-up after the count " : "").Append(awaiting ? "count before a load" : "").Append(')');
                R.SetF(ws, "_topUpAfterReload", false); R.SetF(ws, "_sameTypeTopUp", false); R.SetF(ws, "_awaitingReloadCycle", false);
                if (R.B(R.F(ws, "_isReloading"))) ResetReload(ws);   // the count only waited to load the rails
            }
            if (sb != null) Trace("sam put away: load requests dropped " + SamName(ws) + (sb.Length > 0 ? ":" + sb : ": none"));
        }

        /// <summary>The missiles go onto the rails; the warm-up (the reload count) runs on the rails.</summary>
        static void Charge(object ws, string src = null)
        {
            if (Offline(ws)) { if (_debug) TraceLimited("off" + RuntimeHelpers.GetHashCode(ws), 5f, "sam charge refused: the game has the launcher Offline (_isOffline) " + SamName(ws) + " src=" + (src ?? "?")); return; }   // an offline system cannot be controlled
            if (_debug) Trace("sam charge " + SamName(ws) + " src=" + (src ?? "?"));
            bool hotBefore = R.B(R.P(ws, "IsHot"));
            Box b;
            if (!_warmBox.TryGetValue(ws, out b)) { b = new Box(); _warmBox.Add(ws, b); }
            b.Pending = true; b.Until = 0.0; b.Warm = !hotBefore;
        }

        /// <summary>The launcher is unloading, loading (the pause before it, the animation) or counting the warm-up: the Reload button is off for it.</summary>
        internal static bool ReloadBusy(object ws)
        {
            try
            {
                Box b; if (_warmBox.TryGetValue(ws, out b) && (b.Unload || b.Pending)) return true;
                return R.B(R.F(ws, "_isReloading")) || !Idle(ws) || R.B(R.F(ws, "_triggerShutDown"));
            }
            catch { return false; }
        }

        /// <summary>Reload button: what is on the rails goes back, then the launcher is charged again (the button is ON).</summary>
        static void Recharge(object ws)
        {
            try
            {
                if (Offline(ws)) return;
                if (IsEngaging(ws)) { if (_debug) Trace("sam button: Reload ignored, engaging " + SamName(ws)); return; }
                if (ReloadBusy(ws)) { if (_debug) Trace("sam button: Reload ignored, busy " + SamName(ws)); return; }   // a reload (or a separate unload / load) is already going: the button is grey, a press must not restart anything
                bool onRails = Loaded(ws) > 0 || R.F(ws, "_ammunitionOnWeapon") != null;
                if (_debug) Trace("sam button: Reload " + SamName(ws) + (onRails ? " (unload, then load)" : " (rails empty: load)"));
                if (onRails) StartUnload(ws, true); else if (MagazineCount(ws) > 0) Charge(ws, "Reload button");   // empty rails: nothing to unload, the load goes at once
                Box b; if (_warmBox.TryGetValue(ws, out b)) b.Btn = true;
            }
            catch (Exception e) { Trace("recharge: " + e.Message); }
        }

        // ------------------------------------------------------------------ no reload by itself
        // The beta game tops up a launcher with a free rail on its own (WeaponSystemLauncher.TryTopUpRails: from the silent prep of a launcher, and when an engage order has been
        // blocked for 5 s): StartReload + a load cycle, the rails go down and come up again. The player reloads with the Reload button (our own flow, not this method).
        static bool TopUpPrefix(object __instance, ref bool __result)
        {
            try
            {
                if (_inst == null || _inst._noTopUp == null || !_inst._noTopUp.Value || !Enabled) return true;
                var bo = R.F(__instance, "_baseObject");
                if (bo == null || !R.B(R.P(bo, "IsPlayerObject"))) return true;
                __result = false;
                if (_debug) TraceLimited("topup" + RuntimeHelpers.GetHashCode(__instance), 30f, "no automatic top-up of the rails: " + SamName(__instance));
                return false;
            }
            catch { return true; }
        }

        // ------------------------------------------------------------------ rails up while ready
        // A launcher that loads below the deck (ReloadsLowerDeck, an opening animation: the Osa) has its rails DOWN while it loads; the game raises them only for
        // an engage order (openSystem in the engage flow) and puts them down again once MoveToRestPositionTime has passed since the last launch - for a launcher
        // that has not fired yet that is at once. A launcher the mod holds ready (hot, loaded, the time limit running) gets its rails raised with the game's own
        // openSystem and the game's own closing is skipped while the hold lasts; load, unload, an order and the end of the limit are the game's flow as before.
        // The hold belongs to the option "Keep SAM missiles on the rails while hot".
        static readonly ConditionalWeakTable<object, Flag> _lowerDeck = new ConditionalWeakTable<object, Flag>();

        /// <summary>The launcher loads below the deck and has an opening animation (what a launcher is does not change: asked once). Mobile land units follow the game's own rules.</summary>
        static bool LowerDeckRails(object ws)
        {
            Flag f;
            if (_lowerDeck.TryGetValue(ws, out f)) return f.V;
            bool r = false, known = false;
            try
            {
                if (R.Is(ws, _tLauncher))
                {
                    var vwp = R.F(ws, "_vwp");
                    var bo = R.F(ws, "_baseObject");
                    if (vwp != null && bo != null)
                    {
                        known = true;
                        var lt = R.F(vwp, "_loadingType");
                        r = lt != null && lt.ToString() == "ReloadsLowerDeck" && R.F(ws, "_openSystemAnimation") != null && !bo.GetType().Name.Contains("LandUnit");
                    }
                }
                else known = true;
            }
            catch { }
            if (known) _lowerDeck.Add(ws, new Flag { V = r });
            return r;
        }

        static string SysState(object ws) { var s = R.F(ws, "_systemState"); return s == null ? "" : s.ToString(); }

        /// <summary>The rails are held up: ready (hot, loaded, idle, the limit running), nothing is loading or unloading and no order is being carried out.</summary>
        static bool HoldRailsUp(object ws)
        {
            try
            {
                if (_inst == null || _inst._samKeep == null || !_inst._samKeep.Value || !Enabled) return false;
                if (!LowerDeckRails(ws)) return false;
                Box b; if (!_warmBox.TryGetValue(ws, out b) || b.Pending || b.Unload || b.Until <= 0.0) return false;
                return R.B(R.P(ws, "IsHot")) && !IsEngaging(ws) && Idle(ws) && Loaded(ws) > 0;
            }
            catch { return false; }
        }

        /// <summary>The game's own closing of the rails (the rest position rule) is skipped while the hold lasts.</summary>
        static bool CloseHoldPrefix(object __instance)
        {
            try
            {
                if (!R.Is(__instance, _tLauncher) || !LowerDeckRails(__instance)) return true;
                if (!HoldRailsUp(__instance)) return true;
                if (_debug) TraceLimited("hold" + RuntimeHelpers.GetHashCode(__instance), 20f, "sam rails: the game's closing skipped while ready " + SamName(__instance));
                return false;
            }
            catch { return true; }
        }

        /// <summary>From the launcher's update (about 4 times a second, for the launchers under control only): a held launcher with its rails down raises them.</summary>
        static void RaiseRails(object ws)
        {
            if (!HoldRailsUp(ws) || SysState(ws) != "SystemClosed") return;
            R.Call(ws, "openSystem");
            if (_debug) Trace("sam rails: raised (the game's openSystem) " + SamName(ws));
        }

        /// <summary>The rails of a held launcher are on their way up: for the weapons list this is still the load.</summary>
        static bool RailsRising(object ws) { return LowerDeckRails(ws) && SysState(ws) == "OpeningSystem" && HoldRailsUp(ws); }

        // ------------------------------------------------------------------ load / unload animation
        // The animations (MoveMissileUp / Down) move the missiles between the ammunition's LoadedPosition and UnloadedPosition for the
        // launcher's system name ([Launchers] in the ammunition file). When the name is not there (in 0.9.3: the FQF-1200 / 1200D / 2500 mortars, RBU1000 entry),
        // the game uses zeros: the missiles do not move at all. The nearest entry is given to the animation instead.
        static void AnimLoadPostfix(object __instance) { FixAnim(__instance, true); }
        static void AnimUnloadPostfix(object __instance) { FixAnim(__instance, false); }

        static void FixAnim(object ws, bool load)
        {
            try
            {
                if (_inst == null || _inst._loadAnim == null || !_inst._loadAnim.Value) return;
                var anim = R.F(ws, load ? "_loadAmmunitionAnimation" : "_unloadAmmunitionAnimation");
                if (anim == null) return;
                var ammo = load ? (R.F(ws, "_spawnedAmmunition") ?? R.F(ws, "_ammunitionOnWeapon")) : (R.F(ws, "_ammunitionOnWeapon") ?? R.F(ws, "_spawnedAmmunition"));
                var lp = R.F(R.F(ammo, "_ap"), "_launcherPositions") as IDictionary;
                string sys = R.S(R.F(R.F(ws, "_vwp"), "_systemName"));
                if (lp == null || lp.Count == 0) return;
                if (lp.Contains(sys)) return;                       // the game has it
                object best = null; int bestLen = -1;
                foreach (DictionaryEntry de in lp)
                {
                    var k = de.Key as string; if (k == null) continue;
                    int n = 0;
                    if (sys.StartsWith(k, StringComparison.OrdinalIgnoreCase)) n = k.Length;
                    else if (k.StartsWith(sys, StringComparison.OrdinalIgnoreCase)) n = sys.Length;
                    if (n > bestLen) { bestLen = n; best = de.Value; }
                }
                if (best == null && lp.Count == 1) foreach (DictionaryEntry de in lp) best = de.Value;
                if (best == null) return;
                R.Call(anim, "setAmmunitionLoaderPositions", best);
            }
            catch (Exception e) { Trace("anim fix: " + e.Message); }
        }

        // ------------------------------------------------------------------ automatic charging
        static readonly ConditionalWeakTable<object, Box> _autoNext = new ConditionalWeakTable<object, Box>();
        const float NmPerUnit = 0.036285132f;

        /// <summary>
        /// A unit (any side) with SAM launchers: an unknown aircraft, already processed by the unit's OODA loop (the AI's
        /// _processedObjects), closer than the range and closing in, charges the launchers allowed against aircraft.
        /// </summary>
        static void AutoChargePostfix(object __instance)
        {
            try
            {
                var me = _inst;
                if (me == null || me._samAuto == null || !me._samAuto.Value || !Enabled) return;
                double now = MissionTime();
                Box nb;
                if (!_autoNext.TryGetValue(__instance, out nb)) { nb = new Box(); _autoNext.Add(__instance, nb); nb.Until = now + 1.0; }
                if (now < nb.Until) return;
                nb.Until = now + 3.0;
                var bo = R.F(__instance, "_baseObject");
                if (bo == null || R.B(R.P(bo, "IsDestroyed"))) return;
                var ws = R.F(bo, "_weaponStatus"); if (ws != null && ws.ToString() == "Hold") return;
                // open engage orders (any target: aircraft, ships, land) for the ammunition of a cold launcher: it is charged too, not only the launcher the game gave the
                // first order to (the game hands its orders to one launcher at a time; the other one stayed cold until the first had fired its salvo)
                foreach (var l in CachedLaunchers(bo, W(bo)))
                {
                    var lw = l.Ws;
                    if (!CanWarm(lw) || R.B(R.P(lw, "IsHot")) || R.B(R.F(lw, "_isReloading")) || IsEngaging(lw) || !Idle(lw) || Loaded(lw) > 0 || MagazineCount(lw) <= 0) continue;
                    Box bx; if (_warmBox.TryGetValue(lw, out bx) && (bx.Pending || bx.Unload)) continue;
                    if (!OpenOrderFor(lw, bo)) continue;
                    if (_debug) Trace("auto charge: " + UidName(bo) + " " + SamName(lw) + ": an open engage order for its missiles");
                    Charge(lw, "auto-charge: engage order");
                }
                var launchers = new List<Launcher>();
                foreach (var l in CachedLaunchers(bo, W(bo)))
                    if ((l.Domains & DAir) != 0 && CanWarm(l.Ws) && !PlayerOff(bo, l, DAir) && WarmState(l.Ws).St == 0 && !R.B(R.P(l.Ws, "IsHot"))) launchers.Add(l);
                if (launchers.Count == 0) return;
                if (!AirClosing(bo, me._samAutoRange.Value)) return;
                if (_debug) { var sbn = new System.Text.StringBuilder(); foreach (var l in launchers) sbn.Append(' ').Append(SysName(l.Ws)).Append(" #").Append(l.Index).Append(Offline(l.Ws) ? " (Offline)" : ""); Trace("auto charge: " + UidName(bo) + " launchers:" + sbn); }
                foreach (var l in launchers) Charge(l.Ws, "auto-charge");
            }
            catch (Exception e) { Trace("auto charge: " + e.Message); }
        }

        static MethodInfo _miLocalPlotOnly;

        /// <summary>An unknown or hostile aircraft the unit sees now (a live track on the plot its AI reads: its own, or the taskforce's when its datalink lets it) closes in
        /// within the range. Not the AI's list of processed contacts: the crew's assessment (the reaction time) takes that long that the missiles came too late.</summary>
        static bool AirClosing(object bo, float rangeNm)
        {
            // the plot the unit's AI reads its contacts from (AI.ProcessContacts): its own, or the taskforce's when its datalink lets it (ReactionTime.UsesLocalPlotOnly)
            object table = null;
            try
            {
                if (_miLocalPlotOnly == null) { var rt = _tObjectBase.Assembly.GetType("SeaPower.ReactionTime"); _miLocalPlotOnly = rt == null ? null : rt.GetMethod("UsesLocalPlotOnly", BindingFlags.Static | BindingFlags.Public); }
                bool local = _miLocalPlotOnly != null && R.B(_miLocalPlotOnly.Invoke(null, new[] { bo }));
                table = R.V(R.V(local ? bo : R.V(bo, "_taskforce"), "PlottingTable"), "LocalVehicles");
            }
            catch { }
            var td = table as IDictionary;
            if (td == null) return false;
            var myPos = (UnityEngine.Vector3)R.V(R.V(bo, "transform"), "position");
            var myTf = R.V(bo, "_taskforce");
            foreach (DictionaryEntry de in td)
            {
                var o = de.Key; var veh = de.Value;
                if (o == null || veh == null || R.B(R.V(o, "IsDestroyed")) || !R.B(R.V(o, "IsAirUnit")) || ReferenceEquals(R.V(o, "_taskforce"), myTf)) continue;
                if (!R.B(R.V(veh, "HasLiveTrack"))) continue;            // seen now (an old track is no reason to charge)
                var rel = R.Call(veh, "CurrentRelationship");
                string rs = rel == null ? "" : rel.ToString();
                if (rs == "Friendly" || rs == "Neutral") continue;   // identified as no threat; unknown and hostile ones charge (a hostile one: before the crew has finished assessing it and the game's own warm-up starts)
                var pos = (UnityEngine.Vector3)R.V(R.V(o, "transform"), "position");
                var d = pos - myPos; d.y = 0f;                          // from the ship to the aircraft
                float nm = d.magnitude * NmPerUnit;
                if (nm > rangeNm) continue;
                // Charging is NOT engaging (its own setting: SamAutoChargeRange, nothing of the "On Free" settings): the range to the aircraft shrinks, i.e. its
                // velocity RELATIVE to the ship points towards the ship (a slower aircraft on a parallel course does not close)
                var vel = R.V(o, "_velocityVecInUnity");
                if (!(vel is UnityEngine.Vector3)) continue;
                var rv = (UnityEngine.Vector3)vel;
                var mv = R.V(bo, "_velocityVecInUnity");
                if (mv is UnityEngine.Vector3) rv -= (UnityEngine.Vector3)mv;
                rv.y = 0f;
                if (UnityEngine.Vector3.Dot(rv, d) >= 0f) continue;
                if (_debug) { try { TraceLimited("demand" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(bo) + "/" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o), 10f, "sam demand: aircraft " + UidName(o) + " " + rs + " " + nm.ToString("0.0") + " nm, closing at " + (rv.magnitude / 0.0076554087f).ToString("0") + " kn"); } catch { } }   // once per 10 s per ship and aircraft
                return true;
            }
            return false;
        }
    }
}
