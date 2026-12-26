// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using Noesis;

namespace AlternativeWeaponsControl
{
    public partial class AwcPlugin
    {
        // Flight Deck: launches without full ammunition (the owner's question: "can a sortie go out when the ship lacks ammunition
        // of a type?" - in the game it cannot: FlightDeck.createLaunchTask asks CanLaunchVehicle, and a "no" means the alert
        // "UnableToLaunchNoAmmo", the "UnableToComply" voice line and NO launch task at all). The option
        // [Aircraft] ShortAmmoLaunches (on) lets Ready and Launch of the Flight Deck window through that gate: the click opens a
        // warning that names every ammunition type the ship is short of (need, on board, per aircraft), and the acknowledge button
        // sends the aircraft anyway - SHORT. The confirmed launch deducts only what the ship actually holds: the loadout's
        // accountable values (and the general points) are cut to the ship's stock for the one call of createLaunchTask and
        // restored right after it, so the stock never sits below zero, and every aircraft of the launch takes an equal share
        // of what there is (the remainder stays aboard). The aircraft themselves are armed by the game from the loadout
        // definitions (getObjectToLaunch arms by the loadout's name), so every aircraft that spawns under a short plan is
        // stripped of the weapons its supply category did not get (the game's own decreaseLoadedAmmoCount keeps the counts
        // honest; the loadout mass follows the hardpoints). Off = as in the game.
        // The same window's loadout hints: the loadout picker and the rows of its open list show the weapon lines in the
        // owner's storage format ("name x 1 (15/16 in storage)" when the ship's magazine covers the loadout, "name x 24/36
        // (0/24 in storage)" when it does not); the mod's own lines are gone (round 5), the preparation time and the combat
        // radius stay the game's own. The game shows a tooltip it makes NEW at every hover (the kit's lesson from the
        // bottom panel), so the interception catches the SHOWN instance: two doors knock into one paint (FdCatchTip) -
        // our class handler of ToolTip.Opened and the kit's StatusPanel dispatcher of the same event (proven to reach
        // the game's tooltips; a Popup.Opened door is impossible - this Noesis has no OpenedEvent on Popup). A loadout
        // is recognized however
        // the game binds it: a Loadout in the placement target's / tooltip root's / deeper elements' data contexts, the
        // hooked picker's selected one, or the loadout's own weapon lines (the text blocks on the Tuple<string, int>
        // items of DisplayAmounts); the lines are rebuilt IN PLACE in the storage format and repainted while the tooltip
        // stays open, the game's other lines are never touched, and the instance dies with the hover, so there is nothing
        // to restore. Round 8 (the owner: the (i) hint and the picker's hint are GONE, the rows' hints are vanilla again):
        // round 7 had put a plain System.Object into the Noesis Tag - the engine answers "Unable to create an instance of
        // 'System.Object'" and the mod's own tooltips never came up (the trace's two "flight deck tooltip:" lines); the
        // marks ride a C# table now, and every door outcome is traced (rate limited) so a silent failure cannot hide.
        // Round 9 (the owner, build 0300: the hints in loadouts are gone, the elements' hints are the game's own again;
        // the trace at that shows "the loadout tooltip is in - 2/3 weapon line(s) rebuilt" with no error at all): the
        // paint DID land, it just never rendered. Rounds 5-8 wrote TextBlock.Text - and a text the game's binding owns
        // does not give the line up to a local Text write in this Noesis (four rounds of vanilla screenshots, zero
        // errors). What provably renders here is the INLINE content: the kit's StatusPanel colours and re-texts the runs
        // of the bottom panel's tooltips, and the tab's (i) is written into the tab's own bound TextBlock through
        // Inlines - both visible in the game. So PaintLine writes the line as one Run over a cleared Inlines (the tab
        // decoration's way), and a tooltip whose lines are plain texts gets the same treatment per line - the whole-
        // content replacement is gone (round 2: a re-hosted ToolTip draws nothing).
        // Hooks (all found by name; a missing member = the feature is off with a warning):
        //   FlightDeckViewModel.Launch / Ready - the prefixes (the window's buttons only: the AI and the automatic missions
        //     (PatrolZone, save loads) call createLaunchTask themselves and keep the game's own rules);
        //   FlightDeck.createLaunchTask - the prefix cuts the loadout to the stock when the warning was confirmed (_shortOk),
        //     the postfix restores the loadout and re-runs UpdateLoadoutsAvailability (the ship's counters are clamped to zero);
        //   FlightDeck.CanLaunchVehicle - postfix passes it when the warning was confirmed (_shortOk, set around the
        //     re-invocation only, so the game's launch-disabled check and every other caller are untouched);
        //   FlightDeck.launchVehicle - the postfix strips the shortfall off every aircraft that spawns under a short plan;
        //   FlightDeck.UpdateLoadoutsAvailability - postfix clamps the availability counters of the loadouts (a short launch
        //     can drive them below zero). Found by name alone (MiByName): the game's overload takes an optional parameter
        //     (string iniName = ""), and an exact-signature lookup of a parameterless method misses it - the beta build
        //     0.9.3-261216b traced "Missing: FlightDeck.UpdateLoadoutsAvailability" while the method was there all along.
        static MethodInfo _miFdLaunch, _miFdReady;
        static bool _shortOk;               // the confirmed re-invocation: the gate lets the task through once
        static object _shortDialog;         // the warning that is up (one at a time)
        static WeakReference _shortDialogVm; static float _shortDialogAt = -1e9f;

        /// <summary>A confirmed short launch in flight: every aircraft it spawns is stripped of the weapons its supply
        /// category did not get (the category -> how many units per aircraft stay ashore). The plan serves the launch's
        /// aircraft one by one (the pending task spawns them over the ready-up), it dies by count or by time.</summary>
        sealed class ShortPlan
        {
            public WeakReference Fd, Vehicle, Loadout;
            public int Left;                        // aircraft of this launch still to spawn
            public Dictionary<string, int> Strip;   // supply category -> units to take off every aircraft
            public float Expires;
        }
        static readonly List<ShortPlan> ShortPlans = new List<ShortPlan>();
        // the loadout values of the createLaunchTask call in flight (cut to the stock in the prefix, restored in the postfix)
        static List<KeyValuePair<string, int>> _fdMutate;
        static float _fdMutatePts = float.NaN;

        static void HookShortLaunch(Harmony harmony, Assembly asm)
        {
            var tVm = asm.GetType("SeapowerUI.ViewModels.FlightDeckViewModel");
            var tFd = asm.GetType("SeaPower.FlightDeck");
            var tLo = asm.GetType("SeaPower.Loadout");
            if (tVm == null || tFd == null || tLo == null) { Warn("Flight Deck types not found (game version?): the launches without full ammunition are not available."); return; }
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            _miFdLaunch = tVm.GetMethod("Launch", inst, null, Type.EmptyTypes, null);
            _miFdReady = tVm.GetMethod("Ready", inst, null, Type.EmptyTypes, null);
            var can = tFd.GetMethod("CanLaunchVehicle", inst, null, new[] { tLo, typeof(int) }, null);
            var upd = MiByName(tFd, "UpdateLoadoutsAvailability");
            var create = MiByName(tFd, "createLaunchTask");
            var launchV = MiByName(tFd, "launchVehicle");
            if (_miFdLaunch == null || _miFdReady == null || can == null || upd == null || create == null || launchV == null)
            {
                Warn("Flight Deck members not found (game updated?): the launches without full ammunition are not available. Missing: "
                     + (_miFdLaunch == null ? "FlightDeckViewModel.Launch " : "") + (_miFdReady == null ? "FlightDeckViewModel.Ready " : "")
                     + (can == null ? "FlightDeck.CanLaunchVehicle " : "") + (upd == null ? "FlightDeck.UpdateLoadoutsAvailability " : "")
                     + (create == null ? "FlightDeck.createLaunchTask " : "") + (launchV == null ? "FlightDeck.launchVehicle" : ""));
                return;
            }
            Trace("flight deck: the Ready/Launch gate is armed (Launch/Ready prefixes, CanLaunchVehicle/UpdateLoadoutsAvailability/createLaunchTask/launchVehicle postfixes; option \"Flight Deck: launch without full ammunition\")");
            PatchOne(harmony, _miFdLaunch, "FlightDeckViewModel.Launch (the short launches)", "ShortLaunchPrefix");
            PatchOne(harmony, _miFdReady, "FlightDeckViewModel.Ready (the short launches)", "ShortReadyPrefix");
            PatchOne(harmony, can, "FlightDeck.CanLaunchVehicle (the short launches)", null, "CanLaunchPostfix");
            PatchOne(harmony, upd, "FlightDeck.UpdateLoadoutsAvailability (the short launches)", null, "AvailPostfix");
            PatchOne(harmony, create, "FlightDeck.createLaunchTask (the short launches arm short)", "ShortCreatePrefix", "ShortCreatePostfix");
            PatchOne(harmony, launchV, "FlightDeck.launchVehicle (the short launches arm short)", null, "ShortSpawnPostfix");
        }

        /// <summary>A declared instance method found by name alone, the parameterless overload first, then the single-string one:
        /// the game's optional parameters are invisible to an exact-signature lookup (see the hooks note above).</summary>
        static MethodInfo MiByName(Type t, string name)
        {
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            MethodInfo best = null; int bestScore = int.MaxValue;
            foreach (var m in t.GetMethods(inst))
            {
                if (m.IsStatic || m.IsGenericMethodDefinition || m.Name != name) continue;
                var ps = m.GetParameters();
                int score = ps.Length == 0 ? 0 : ps.Length == 1 && ps[0].ParameterType == typeof(string) ? 1 : 10 + ps.Length;
                if (score < bestScore) { bestScore = score; best = m; }
            }
            return best;
        }

        static bool ShortLaunchPrefix(object __instance) { return ShortGate(__instance, _miFdLaunch); }
        static bool ShortReadyPrefix(object __instance) { return ShortGate(__instance, _miFdReady); }

        /// <summary>The click on Ready / Launch: enough of everything - the game's own way goes on; short of something and the option
        /// on - the warning comes up instead of the click (the game would refuse), and the acknowledge button re-invokes the method
        /// through the opened gate.</summary>
        static bool ShortGate(object vm, MethodInfo original)
        {
            try
            {
                if (!Enabled || _shortOk || original == null) return true;
                if (_inst == null || _inst._shortLaunch == null || !_inst._shortLaunch.Value)
                { TraceLimited("fd-gate-off", 300f, "flight deck: the gate is skipped: the option \"Flight Deck: launch without full ammunition\" is off"); return true; }
                var fd = R.P(vm, "FlightDeck");
                if (fd == null) { TraceLimited("fd-gate-fd", 60f, "flight deck: the gate is skipped: the window's FlightDeck is not set"); return true; }
                if (!R.B(R.P(R.F(fd, "_baseObject"), "AcceptsOrdersFromPlayer"))) return true;   // the AI and the automatic flights keep the game's rules
                var loadout = R.P(vm, "SelectedLoadout");
                int n = R.I(R.P(vm, "Assigned"));
                if (n < 1 && loadout != null)
                {
                    // the beta's count picker ("Assigned") loses its number when the game rebuilds the lists under it
                    // (every rebuild replaces AssignedVariants and the empty selection writes 0 back into the view model),
                    // and the game's own Launch()/Ready() return at once when Assigned < 1 - the click would be lost for
                    // good, even behind the confirmed warning. The click means "send the shown loadout": one aircraft of
                    // the squadron goes (the game's own default count) and the picker gets its number back.
                    var squadron = R.P(vm, "SelectedSquadron");
                    int sqN = squadron == null ? 0 : R.I(R.P(squadron, "Numbers"));
                    if (sqN > 0)
                    {
                        n = 1;
                        R.SetP(vm, "Assigned", 1);
                        TraceLimited("fd-gate-auto", 60f, "flight deck: the count picker had lost its number: 1 of the squadron's " + sqN + " goes");
                    }
                }
                if (loadout == null || n < 1)
                { TraceLimited("fd-gate-lo", 60f, "flight deck: the gate is skipped (SelectedLoadout: " + (loadout == null ? "none" : "set") + ", Assigned: " + n + ")"); return true; }
                var lines = new List<string>();
                if (!ShortageLines(fd, loadout, n, lines)) return true;
                if (_shortDialog != null)
                {
                    bool alive = _shortDialogVm != null && _shortDialogVm.IsAlive && ReferenceEquals(_shortDialogVm.Target, vm)
                                 && UnityEngine.Time.realtimeSinceStartup - _shortDialogAt < 120f;
                    if (alive) return false;   // the warning of this flight deck is already up: the clicks wait for it
                    _shortDialog = null;       // a stale warning (another ship, or the window went without a button): a fresh one comes up
                }
                Trace("flight deck: " + n + " x " + R.S(R.P(loadout, "Name")) + " is short of ammunition: the warning comes up");
                ShortDialog(vm, original, lines, loadout, n);
                return false;
            }
            catch (Exception e) { TraceLimited("fd-gate", 10f, "short launch gate: " + e.Message); return true; }
        }

        /// <summary>What the loadout needs and the ship does not hold (the game's own CanLaunchVehicle test, in words). True = short.</summary>
        static bool ShortageLines(object fd, object loadout, int n, List<string> lines)
        {
            bool any = false;
            float pts = R.Fl(R.F(loadout, "_ammoPoints"));
            float cur = R.Fl(R.F(fd, "_currentAmmo"));
            if (pts > 0f && cur < pts * n) { lines.Add(Loc.F("fd.warnPoints", N1(pts * n), N1(cur))); any = true; }
            var req = R.F(loadout, "_accountableAmmunition") as IDictionary;
            var stock = R.F(fd, "_accountableAmmunition") as IDictionary;
            if (req != null)
                foreach (DictionaryEntry e in req)
                {
                    string key = e.Key as string;
                    if (key == null) continue;
                    int per = R.I(e.Value);
                    int have = stock != null && stock.Contains(key) ? R.I(stock[key]) : 0;
                    if (have < per * n) { lines.Add(Loc.F("fd.warnLine", AmmoShown(key), per * n, have, per)); any = true; }
                }
            return any;
        }

        /// <summary>The warning itself: the game's message box (what the Recover-all button uses), the acknowledge button sends the aircraft.</summary>
        static void ShortDialog(object vm, MethodInfo original, List<string> lines, object loadout, int n)
        {
            try
            {
                var asm = GameAssembly();
                var tMsg = asm == null ? null : asm.GetType("SeapowerUI.ViewModels.MessageBoxViewModel");
                var tDel = asm == null ? null : asm.GetType("SeaPower.DelegateCommand");
                var tHost = asm == null ? null : asm.GetType("SeapowerUI.WindowHostCommands");
                var tMain = asm == null ? null : asm.GetType("SeapowerUI.MainGameView");
                if (tMsg == null || tDel == null || tHost == null || tMain == null) { Trace("short launch dialog: the game's message box was not found"); return; }
                var main = tMain.GetField("Instance", BindingFlags.Static | BindingFlags.Public).GetValue(null);
                if (main == null) return;
                var open = tHost.GetProperty("OpenWindowCommand", BindingFlags.Static | BindingFlags.Public).GetValue(null, null);
                var close = tHost.GetProperty("CloseWindowCommand", BindingFlags.Static | BindingFlags.Public).GetValue(null, null);
                string name = R.S(R.P(loadout, "DisplayName"));
                if (string.IsNullOrEmpty(name)) name = R.S(R.P(loadout, "Name"));
                var sb = new StringBuilder();
                sb.Append(Loc.F("fd.warnBody", n, name));
                foreach (var l in lines) sb.Append('\n').Append(l);
                object msg = Activator.CreateInstance(tMsg);
                R.SetP(msg, "Header", Loc.T("fd.warnHeader"));
                R.SetP(msg, "Message", sb.ToString());
                R.SetP(msg, "AcknowledgeCommandLabel", Loc.T("fd.warnProceed"));
                _shortDialog = msg; _shortDialogVm = new WeakReference(vm); _shortDialogAt = UnityEngine.Time.realtimeSinceStartup;
                R.SetP(msg, "AcknowledgeCommand", Activator.CreateInstance(tDel, new Action<object>(delegate
                {
                    _shortDialog = null;
                    try { R.Call(close, "Execute", msg, main); } catch { }
                    Trace("flight deck: the short launch is confirmed: " + n + " x " + R.S(R.P(loadout, "Name")));
                    ShortProceed(vm, original);
                })));
                R.SetP(msg, "CancelCommand", Activator.CreateInstance(tDel, new Action<object>(delegate
                {
                    _shortDialog = null;
                    try { R.Call(close, "Execute", msg, main); } catch { }
                    Trace("flight deck: the short launch is cancelled");
                })));
                R.Call(open, "Execute", msg, main);
            }
            catch (Exception e) { _shortDialog = null; Trace("short launch dialog: " + e.Message); }
        }

        /// <summary>The re-invocation of the game's own Launch / Ready with the gate opened. The createLaunchTask prefix (below)
        /// cuts the loadout to the stock for the call, so the ship's counters end at zero at worst, and the spawn plan takes the
        /// shortfall off every aircraft as it comes out.</summary>
        static void ShortProceed(object vm, MethodInfo original)
        {
            _shortOk = true;
            try { original.Invoke(vm, null); }
            catch (Exception e) { Trace("short launch: " + (e.InnerException ?? e).Message); }
            finally { _shortOk = false; }
        }

        static void CanLaunchPostfix(ref bool __result) { if (_shortOk) __result = true; }

        /// <summary>The confirmed short launch: the loadout's accountable values and its general points are cut to what the ship
        /// holds (an equal share per aircraft, the remainder stays aboard) for the one call of createLaunchTask - the game's own
        /// deduction inside ends at zero at worst instead of below it. The shortfall is remembered as a spawn plan (every aircraft
        /// of the launch is stripped of it as it comes out of launchVehicle).</summary>
        static void ShortCreatePrefix(object __instance, object vehicle, object loadout, object ltp)
        {
            _fdMutate = null; _fdMutatePts = float.NaN;
            try
            {
            // only the CONFIRMED launch is cut (the gate re-invocation): every other call of createLaunchTask - the AI's,
            // the automatic missions', the save loads' - keeps the game's own rules (CanLaunchVehicle refuses a short launch
            // before any deduction, so the game never takes the stock below zero on its own); the round-3 build had the
            // guard here backwards (_shortOk), the cut worked on the AI's calls and was SKIPPED on the confirmed launch -
            // the owner's trace: "the short launch splits the stock" on the mission load, no split at the confirmed launch,
            // the full need deducted, the stock below zero, the aircraft fully armed
                if (!Enabled || !_shortOk || loadout == null || ltp == null) return;
                if (_inst == null || _inst._shortLaunch == null || !_inst._shortLaunch.Value) return;
                int n = R.I(R.F(ltp, "_launchCount"));
                if (n < 1) return;
                var stock = R.F(__instance, "_accountableAmmunition") as IDictionary;
                var req = R.F(loadout, "_accountableAmmunition") as IDictionary;
                if (req == null) return;
                var orig = new List<KeyValuePair<string, int>>();
                var strip = new Dictionary<string, int>();
                var sb = new StringBuilder();
                // the need is read first, written after: a Dictionary bumps its version on a value update too, and a write
                // inside the foreach threw "Collection was modified" on every multi-line loadout (the trace line "short
                // launch prefix: Collection was modified") - the prefix died, no plan, the game deducted the full need
                // and the stock went below zero while the aircraft flew out fully armed
                var need = new List<KeyValuePair<string, int>>();
                foreach (DictionaryEntry e in req)
                {
                    string key = e.Key as string;
                    if (key == null) continue;
                    need.Add(new KeyValuePair<string, int>(key, R.I(e.Value)));
                }
                foreach (var kv in need)
                {
                    string key = kv.Key;
                    int per = kv.Value;
                    int have = stock != null && stock.Contains(key) ? Math.Max(0, R.I(stock[key])) : 0;
                    int carry = Math.Min(per, have / n);   // an equal share per aircraft, the remainder stays aboard
                    orig.Add(new KeyValuePair<string, int>(key, per));
                    req[key] = carry;
                    if (carry < per)
                    {
                        strip[key] = per - carry;
                        if (sb.Length > 0) sb.Append(", ");
                        sb.Append(AmmoShown(key)).Append(' ').Append(per - carry).Append(" of ").Append(per);
                    }
                }
                float pts = R.Fl(R.F(loadout, "_ammoPoints"));
                if (pts > 0f)
                {
                    float cur = Math.Max(0f, R.Fl(R.F(__instance, "_currentAmmo")));
                    if (cur < pts * n)
                    {
                        _fdMutatePts = pts;
                        R.SetF(loadout, "_ammoPoints", cur / n);   // the same equal share for the points pool
                    }
                }
                _fdMutate = orig;   // even when the loadout has no accounted types: the points alone may have been cut
                if (strip.Count > 0)
                    ShortPlans.Add(new ShortPlan
                    {
                        Fd = new WeakReference(__instance),
                        Vehicle = new WeakReference(vehicle),
                        Loadout = new WeakReference(loadout),
                        Left = n,
                        Strip = strip,
                        Expires = UnityEngine.Time.realtimeSinceStartup + 600f,
                    });
                if (sb.Length > 0 || !float.IsNaN(_fdMutatePts))
                    Trace("flight deck: the short launch splits the stock " + n + " x " + R.S(R.P(loadout, "Name")) + ": " + sb + (float.IsNaN(_fdMutatePts) ? "" : (sb.Length > 0 ? "; " : "") + "the general points as well"));
            }
            catch (Exception e)
            {
                if (_fdMutate != null) RestoreLoadout(loadout, _fdMutate, _fdMutatePts);
                _fdMutate = null; _fdMutatePts = float.NaN;
                TraceLimited("fd-short-pfx", 30f, "short launch prefix: " + e.Message);
            }
        }

        /// <summary>The loadout is back to its own values (the spawn arms the aircraft by the loadout's NAME later), the
        /// availability counts again with them, and the ship's counters are clamped to zero - belt and braces.</summary>
        static void ShortCreatePostfix(object __instance, object loadout)
        {
            var orig = _fdMutate; float pts = _fdMutatePts;
            _fdMutate = null; _fdMutatePts = float.NaN;
            if (orig == null || loadout == null) return;
            try
            {
                RestoreLoadout(loadout, orig, pts);
                R.Call(__instance, "UpdateLoadoutsAvailability");
                var stock = R.F(__instance, "_accountableAmmunition") as IDictionary;
                if (stock != null)
                {
                    // the keys first, the writes after - a write inside the foreach would throw (see the prefix note)
                    var neg = new List<object>();
                    foreach (DictionaryEntry e in stock)
                        if (R.I(e.Value) < 0) neg.Add(e.Key);
                    foreach (var k in neg) stock[k] = 0;
                }
                if (R.Fl(R.F(__instance, "_currentAmmo")) < 0f) R.SetF(__instance, "_currentAmmo", 0f);
            }
            catch (Exception e) { TraceLimited("fd-short-rest", 30f, "short launch restore: " + e.Message); }
        }

        static void RestoreLoadout(object loadout, List<KeyValuePair<string, int>> orig, float pts)
        {
            var req = R.F(loadout, "_accountableAmmunition") as IDictionary;
            if (req != null) foreach (var kv in orig) req[kv.Key] = kv.Value;
            if (!float.IsNaN(pts)) R.SetF(loadout, "_ammoPoints", pts);
        }

        /// <summary>An aircraft spawns under a short plan: the weapons its supply category did not get are taken off it (the
        /// plan matches the flight deck, the vehicle and the loadout it was confirmed for; the AI launches of the same ship keep
        /// the stock's own honesty - they are stripped alike when a plan of the ship is still in flight).</summary>
        static void ShortSpawnPostfix(object __instance, object __result, int vehicleIndex, int loadoutIndex)
        {
            try
            {
                if (__result == null || ShortPlans.Count == 0) return;
                float now = UnityEngine.Time.realtimeSinceStartup;
                ShortPlan plan = null;
                for (int i = 0; i < ShortPlans.Count && plan == null; i++)
                {
                    var p = ShortPlans[i];
                    if (p.Left < 1 || now > p.Expires) continue;
                    if (p.Fd == null || !p.Fd.IsAlive || !ReferenceEquals(p.Fd.Target, __instance)) continue;
                    var vehicle = p.Vehicle != null && p.Vehicle.IsAlive ? p.Vehicle.Target : null;
                    var loadout = p.Loadout != null && p.Loadout.IsAlive ? p.Loadout.Target : null;
                    if (vehicle == null || loadout == null) continue;
                    var vobs = R.F(__instance, "_vehiclesOnBoard") as IList;
                    if (vobs == null || vehicleIndex < 0 || vehicleIndex >= vobs.Count || !ReferenceEquals(vobs[vehicleIndex], vehicle)) continue;
                    var los = R.F(vehicle, "_loadouts") as IList;
                    if (los == null || loadoutIndex < 0 || loadoutIndex >= los.Count || !ReferenceEquals(los[loadoutIndex], loadout)) continue;
                    plan = p;
                }
                if (plan == null) return;
                plan.Left--;
                int taken = ShortArmVehicle(__result, plan.Strip);
                if (taken > 0)
                {
                    var sb = new StringBuilder();
                    foreach (var kv in plan.Strip) if (kv.Value > 0) { if (sb.Length > 0) sb.Append(", "); sb.Append(AmmoShown(kv.Key)).Append(' ').Append(kv.Value); }
                    Trace("flight deck: the short aircraft takes " + taken + " weapon(s) fewer (" + sb + ")");
                }
                for (int i = ShortPlans.Count - 1; i >= 0; i--)
                    if (ShortPlans[i].Left < 1 || now > ShortPlans[i].Expires) ShortPlans.RemoveAt(i);
            }
            catch (Exception e) { TraceLimited("fd-short-spawn", 30f, "short launch spawn: " + e.Message); }
        }

        /// <summary>The shortfall comes off the spawned aircraft: the weapons of the short supply categories are destroyed on the
        /// hardpoints and in the containers (the game's own way of unloading: the loadout mass follows the hardpoints,
        /// decreaseLoadedAmmoCount keeps the launcher's counts and the object's ammunition honest). The count taken is returned.</summary>
        static int ShortArmVehicle(object ob, Dictionary<string, int> strip)
        {
            int taken = 0;
            var obp = R.F(ob, "_obp");
            var wss = R.F(obp, "_weaponSystems") as IList;
            if (wss == null) return 0;
            var lists = new List<IList>();
            var hpFlags = new List<bool>();
            foreach (var wsObj in wss)
            {
                var ws = wsObj;
                if (ws == null) continue;
                bool hp = ws.GetType().Name == "WeaponSystemHardpoint";
                lists.Clear(); hpFlags.Clear();
                if (hp)
                {
                    var w = R.F(ws, "_weapons") as IList;
                    if (w != null) { lists.Add(w); hpFlags.Add(true); }
                }
                else
                {
                    var cs = R.F(ws, "_containers") as IList;
                    if (cs != null)
                        foreach (var c in cs)
                        {
                            var w = c == null ? null : R.F(c, "_weapons") as IList;
                            if (w != null) { lists.Add(w); hpFlags.Add(false); }
                        }
                }
                for (int li = 0; li < lists.Count; li++)
                {
                    var wlist = lists[li];
                    bool hpList = hpFlags[li];
                    for (int i = wlist.Count - 1; i >= 0; i--)
                    {
                        var w = wlist[i];
                        if (w == null) continue;
                        var ap = R.F(w, "_ap");
                        string ammo = ap == null ? null : R.S(R.F(ap, "_ammunitionFileName"));
                        string cat = CatOf(ammo);
                        if (cat == null) continue;
                        int left;
                        if (!strip.TryGetValue(cat, out left) || left < 1) continue;
                        try
                        {
                            if (hpList)
                            {
                                float m = R.Fl(R.F(ap, "_massInKg"));
                                if (m > 0f) R.SetF(obp, "_loadoutMass", R.Fl(R.F(obp, "_loadoutMass")) - m);
                            }
                            R.Call(w, "destroyObject", false, false);
                        }
                        catch (Exception e) { TraceLimited("fd-arm", 30f, "short loadout weapon remove: " + e.Message); continue; }
                        wlist.RemoveAt(i);
                        R.Call(ws, "decreaseLoadedAmmoCount", ammo, 1);
                        strip[cat] = left - 1;
                        taken++;
                    }
                }
            }
            return taken;
        }

        static MethodInfo _miAmmoLoadInfo;
        static readonly Dictionary<string, object> _ammoLoadInfo = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The game's own cached load info of an ammunition (its supply category, its points; the game reads the
        /// ammunition ini once). Null when the game knows nothing of the name.</summary>
        static object LoadInfoOf(string ammo)
        {
            if (string.IsNullOrEmpty(ammo)) return null;
            object info;
            if (_ammoLoadInfo.TryGetValue(ammo, out info)) return info;
            try
            {
                if (_miAmmoLoadInfo == null)
                {
                    var t = GameAssembly().GetType("SeaPower.Utils");
                    _miAmmoLoadInfo = t == null ? null : t.GetMethod("GetAmmoLoadInfo", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(string) }, null);
                }
                info = _miAmmoLoadInfo == null ? null : _miAmmoLoadInfo.Invoke(null, new object[] { ammo });
            }
            catch { info = null; }
            _ammoLoadInfo[ammo] = info;
            return info;
        }

        /// <summary>The supply category of an ammunition (the accounted stock it is bought from; null = the general points buy it).</summary>
        static string CatOf(string ammo)
        {
            var info = LoadInfoOf(ammo);
            if (info == null) return null;
            var cat = R.F(info, "SupplyCategory") as string;
            return string.IsNullOrEmpty(cat) ? null : cat;
        }

        /// <summary>A short launch can drive the loadout availability counters below zero (the game divides the stock by the per-aircraft
        /// need): back to 0, so the picker shows no odd negative numbers.</summary>
        static void AvailPostfix(object __instance)
        {
            try
            {
                if (!Enabled) return;
                var vobs = R.F(__instance, "_vehiclesOnBoard") as IList;
                if (vobs == null) return;
                foreach (var vob in vobs)
                {
                    var los = R.F(vob, "_loadouts") as IList;
                    if (los == null) continue;
                    foreach (var lo in los)
                    {
                        var av = R.P(lo, "Available");
                        if (av != null && R.I(R.P(av, "Value")) < 0) R.SetP(av, "Value", 0);
                    }
                }
            }
            catch (Exception e) { TraceLimited("fd-avail", 30f, "flight deck availability clamp: " + e.Message); }
        }

        // ------------------------------------------------------------------ the loadout hints
        // The Flight Deck window's loadout picker and the rows of its open list show the weapon lines with the ship's
        // numbers. The picker is found by its selected item being a Loadout (its own tooltip is the mod's, rebuilt under
        // the mouse); the tooltips of the rows (and of the picker's selection, when the game tips it) are the game's own,
        // shown in instances the game makes new at every hover - they are caught by the ToolTip.Opened class handler and
        // their weapon lines are rebuilt in place (see FdTipOpened below).
        static readonly ConditionalWeakTable<object, object> FdTipHooked = new ConditionalWeakTable<object, object>();   // the picker -> itself
        static readonly List<WeakReference> FdVms = new List<WeakReference>();   // the flight deck windows seen (their view models)
        static TextBlock _fdTip; static Func<string> _fdTipText; static FrameworkElement _fdTipOwner; static float _fdTipNext;
        static bool _fdHandlersIn, _fdKitIn; static Action<object> _fdKitListener;
        const string KitTipKey = "rgreat.status.v1.tipopened";   // the kit's StatusPanel: its AppDomain list of the ToolTip.Opened listeners
        /// <summary>The mod's own tooltip texts, marked on the C# side. A plain System.Object must NEVER go into a Noesis
        /// Tag: the engine answers "Unable to create an instance of 'System.Object'" and the tooltip never comes up at all
        /// (the round-8 lesson: the (i) and the closed picker's hints died of exactly that in round 7; strings and boxed
        /// structs are fine, a bare object is not).</summary>
        static readonly ConditionalWeakTable<object, object> FdOurs = new ConditionalWeakTable<object, object>();

        /// <summary>The class handlers of Loaded / ToolTip.Opened cannot go down before the game's XAML is alive (the
        /// Noesis types register late): tried every tick until they are in. Two doors knock into the same paint: our own
        /// ToolTip.Opened class handler and the kit's StatusPanel dispatcher of the same event (its registration works in
        /// this game for sure - the bottom panel's tooltips ride it). A third door on Popup.Opened is impossible here:
        /// this Noesis has no OpenedEvent on Popup at all (only the per-instance CLR event), checked against the game's
        /// assembly.</summary>
        static void FdTipsHookStep()
        {
            if (_fdHandlersIn && _fdKitIn) return;
            if (!_fdHandlersIn)
            {
                try
                {
                    EventManager.RegisterClassHandler(typeof(ComboBox), FrameworkElement.LoadedEvent, new RoutedEventHandler(FdComboLoaded));
                    EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(FdTipOpened));
                    _fdHandlersIn = true;
                    Trace("flight deck: the loadout hints listen to the game's tooltips (ToolTip.Opened)");
                }
                catch (Exception e) { TraceLimited("fd-hook", 10f, "flight deck hints: the class handlers are not in yet (" + e.Message + ")"); }
            }
            if (!_fdKitIn)
            {
                try
                {
                    var listeners = AppDomain.CurrentDomain.GetData(KitTipKey) as List<Action<object>>;
                    if (listeners != null)
                    {
                        if (_fdKitListener == null) _fdKitListener = FdKitTipOpened;
                        if (!listeners.Contains(_fdKitListener)) listeners.Add(_fdKitListener);
                        _fdKitIn = true;
                        Trace("flight deck: the loadout hints also ride the kit's tooltip dispatcher");
                    }
                }
                catch (Exception e) { TraceLimited("fd-hook2", 10f, "flight deck hints: the kit's tooltip dispatcher is not in yet (" + e.Message + ")"); }
            }
        }

        static void FdComboLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!Enabled) return;
                var combo = sender as ComboBox;
                if (combo == null || FdTipHooked.TryGetValue(combo, out _)) return;
                var dc = combo.DataContext;
                if (dc == null || dc.GetType().Name != "FlightDeckViewModel") return;
                var sel = R.P(combo, "SelectedItem");
                if (sel == null || sel.GetType().Name != "Loadout") return;   // the aircraft type / squadron / callsign boxes stay alone
                FdTipHooked.Add(combo, combo);
                Trace("flight deck: the loadout picker hint is on");
                for (int i = FdVms.Count - 1; i >= 0; i--) if (!FdVms[i].IsAlive) FdVms.RemoveAt(i);
                bool seen = false;
                foreach (var w in FdVms) if (ReferenceEquals(w.Target, dc)) { seen = true; break; }
                if (!seen) FdVms.Add(new WeakReference(dc));
                FdTip(combo, delegate
                {
                    var vm = combo.DataContext;
                    var lo = vm == null ? null : R.P(vm, "SelectedLoadout");
                    return lo == null ? null : GameRowText(R.P(vm, "FlightDeck"), lo);
                });
            }
            catch (Exception ex) { TraceLimited("fd-combo", 30f, "flight deck picker hint: " + ex.Message); }
        }

        // ------------------------------------------------------------------ the shown tooltips of the loadout rows
        sealed class FdOpenTip { public WeakReference Tool, Pop, Lo; public float Next; public int ClosedTicks; }
        static readonly List<FdOpenTip> FdOpenTips = new List<FdOpenTip>();

        /// <summary>A ToolTip of the game opened (our class handler and the kit's dispatcher both knock - one ride is
        /// taken): the one with a loadout behind it - the rows of the open picker list, the picker itself when the game
        /// tips its selection - has its weapon lines rebuilt in the owner's storage format, right in the shown instance
        /// (the game makes the ToolTip new at every hover, so nothing is ever restored - the same lesson the bottom
        /// panel's painter works by). Every loadout-ish outcome is traced now (rate limited): round 7 failed silently and
        /// the owner's trace could not say why.</summary>
        static void FdTipOpened(object sender, RoutedEventArgs e)
        {
            if (!Enabled) return;
            var tt = sender as ToolTip;
            if (tt == null) return;
            try
            {
                var res = FdCatchTip(new WeakReference(tt), null, null, null);
                if (res != null) TraceLimited("fd-open", 15f, "flight deck tooltip: " + res);
            }
            catch (Exception ex) { TraceLimited("fd-opened", 30f, "flight deck tooltip opened: " + ex.Message); }
        }

        /// <summary>The kit's StatusPanel runs a class handler of ToolTip.Opened of its own and hands every opened ToolTip
        /// to the listeners on its AppDomain list (the bottom panel's tooltips ride it, so the event provably reaches the
        /// game's tooltips): the loadout hints are on that list too - a second door into the same paint.</summary>
        static void FdKitTipOpened(object sender) { FdTipOpened(sender, null); }


        /// <summary>The shared body of the doors: a loadout is looked for by the data context of the placement
        /// target, of the tooltip root, of anything deeper in the tree, then by the hooked picker's selection, then by
        /// the weapon lines themselves (their text blocks hang on the loadout's own Tuples); the ship comes from the
        /// holder, the anchor or the one open flight deck window. The lines are painted in place and the tooltip is
        /// ridden for the live repaints.</summary>
        /// <returns>null when nothing loadout-like was seen (quiet); otherwise a one-line outcome for the trace.</returns>
        static string FdCatchTip(WeakReference tool, FrameworkElement anchor, FrameworkElement content, WeakReference pop)
        {
            foreach (FdOpenTip t in FdOpenTips)
            {
                if (tool != null && t.Tool != null && ReferenceEquals(t.Tool.Target, tool.Target)) return null;
                if (pop != null && t.Pop != null && ReferenceEquals(t.Pop.Target, pop.Target)) return null;
            }
            var tt = tool == null ? null : tool.Target as ToolTip;
            if (tt != null)
            {
                try { var c = tt.Content as FrameworkElement; if (c != null && FdOurs.TryGetValue(c, out _)) return null; } catch { }
                if (anchor == null) anchor = tt.PlacementTarget as FrameworkElement;
                if (content == null) content = tt.Content as FrameworkElement;
            }
            object lo = null; DependencyObject holder = null;
            if (anchor != null) lo = LoadoutUp(anchor, out holder);
            if (lo == null && content != null) lo = LoadoutUp(content, out holder);
            if (lo == null && content != null) lo = LoadoutDown(content, out holder);   // the game's tooltip root may carry no data context of its own: the loadout hangs on the deeper elements (the lines' ListBox)
            if (lo == null && anchor != null && FdTipHooked.TryGetValue(anchor, out _))
            {   // the hooked loadout picker itself: the game tips its selected loadout
                var vm = anchor.DataContext;
                lo = vm == null ? null : R.P(vm, "SelectedLoadout");
                holder = anchor;
            }
            var sig = content != null ? FirstAmountText(content) : null;   // the loadout's own weapon lines: the one sure sign of a loadout tooltip
            if (lo == null && sig != null) lo = LoadoutUp(sig, out holder);
            if (lo == null)
            {
                if (sig != null || (tool != null && anchor != null && FdTipHooked.TryGetValue(anchor, out _)))
                    return "no loadout behind the weapon lines - " + FdTipWhere(anchor, content);
                return null;   // a tooltip of the game we have nothing to say in (a gun, a chip, a menu)
            }
            var fd = holder != null ? FdOf(holder) : null;
            if (fd == null && anchor != null) fd = FdOf(anchor);
            if (fd == null) { var vm = FdAnyVm(); fd = vm == null ? null : R.P(vm, "FlightDeck"); }
            if (fd == null) return "the loadout has no flight deck behind it - " + FdTipWhere(anchor, content);   // a mission editor's loadout list, a campaign screen
            int painted;
            string first;
            painted = PaintFdTip(content, fd, lo, tt, out first);
            for (int i = FdOpenTips.Count - 1; i >= 0; i--)
            {
                var t = FdOpenTips[i];
                if ((t.Tool != null && !t.Tool.IsAlive) || (t.Pop != null && !t.Pop.IsAlive) || !t.Lo.IsAlive) FdOpenTips.RemoveAt(i);
            }
            FdOpenTips.Add(new FdOpenTip { Tool = tool, Pop = pop, Lo = new WeakReference(lo) });
            return "the loadout tooltip is in - " + painted + " weapon line(s) rebuilt" + (string.IsNullOrEmpty(first) ? "" : ", first '" + first + "'")
                 + " - " + FdTipWhere(anchor, content) + (tool == null ? " (by the popup)" : "");
        }

        /// <summary>The nearest Loadout up the tree from an element of the tooltip (the placement target or the content):
        /// the row the tooltip belongs to, its DataContext taken as the game binds them.</summary>
        static object LoadoutUp(DependencyObject start, out DependencyObject holder)
        {
            holder = start;
            for (int i = 0; start != null && i < 16; i++)
            {
                var fe = start as FrameworkElement;
                if (fe != null)
                {
                    try { var dc = fe.DataContext; if (dc != null && dc.GetType().Name == "Loadout") { holder = fe; return dc; } } catch { }
                }
                start = VisualTreeHelper.GetParent(start);
            }
            return null;
        }

        /// <summary>The nearest Loadout DOWN the tree (a bounded walk): the tooltip's root may have no data context of its
        /// own while the deeper elements do - the weapon lines' ListBox hangs on the loadout through ItemsSource.</summary>
        static object LoadoutDown(DependencyObject start, out DependencyObject holder)
        {
            holder = null;
            var stack = new Stack<DependencyObject>();
            stack.Push(start);
            for (int budget = 300; stack.Count > 0 && budget-- > 0; )
            {
                var e = stack.Pop();
                var fe = e as FrameworkElement;
                if (fe != null)
                {
                    try { var dc = fe.DataContext; if (dc != null && dc.GetType().Name == "Loadout") { holder = fe; return dc; } } catch { }
                }
                int n = VisualTreeHelper.GetChildrenCount(e);
                for (int k = 0; k < n; k++) { var c = VisualTreeHelper.GetChild(e, k); if (c != null) stack.Push(c); }
            }
            return null;
        }

        /// <summary>The first text block of the tooltip's weapon lines: its DataContext is a Tuple&lt;string, int&gt; of the
        /// loadout's DisplayAmounts. Their presence marks a loadout tooltip however the game binds it; null elsewhere.</summary>
        static TextBlock FirstAmountText(FrameworkElement content)
        {
            if (content == null) return null;
            var tbs = new List<TextBlock>();
            CollectTexts(content, tbs, 300);
            foreach (var tb in tbs)
            {
                object dc = null;
                try { dc = tb.DataContext; } catch { }
                if (dc != null && IsAmountPair(dc)) return tb;
            }
            return null;
        }

        /// <summary>One line for the trace: the elements' types and the types of their data contexts.</summary>
        static string FdTipWhere(FrameworkElement anchor, FrameworkElement content) { return "anchor=" + FdElName(anchor) + " content=" + FdElName(content); }

        static string FdElName(FrameworkElement e)
        {
            if (e == null) return "none";
            string dc = "null";
            try { var d = e.DataContext; if (d != null) dc = d.GetType().Name; } catch { }
            return e.GetType().Name + "/" + dc;
        }

        /// <summary>The weapon lines of an opened loadout tooltip, rewritten in place: the text blocks that hang on the
        /// Tuple&lt;string, int&gt; items of the loadout's DisplayAmounts (the same pattern the bottom panel's tooltip lines
        /// have) get the storage-format line THROUGH THEIR INLINES (a Text the game's binding owns does not render from a
        /// local write - the round-9 lesson; the Inlines do, the kit's runs and the tab's (i) prove it); the preparation
        /// time, the combat radius and the name keep the game's own bindings. A tooltip whose weapon lines live in plain
        /// texts instead gets the same per-line rewrite by the line's name checked against the loadout's own ammunition
        /// (the loadout's name "1 x ASWHunter" carries an " x " too and must not count). Returns how many weapon lines
        /// were painted, and the first line painted (for the trace).</summary>
        static int PaintFdTip(FrameworkElement content, object fd, object lo, ToolTip tt, out string first)
        {
            first = null;
            var tbs = new List<TextBlock>();
            if (content != null) CollectTexts(content, tbs, 300);
            int painted = 0;
            foreach (var tb in tbs)
            {
                object dc = null;
                try { dc = tb.DataContext; } catch { }
                if (dc == null || !IsAmountPair(dc)) continue;
                string line = StorageLine(fd, R.S(R.P(dc, "Item1")), R.I(R.P(dc, "Item2")));
                PaintLine(tb, line);
                if (first == null) first = line;
                painted++;
            }
            if (painted == 0 && tbs.Count > 0)
            {   // a plain-text layout: the game's "name x count" lines are rewritten through their Inlines alike (the
                // round-2 lesson: replacing the tooltip's whole content draws nothing - no re-hosting here either)
                foreach (var tb in tbs)
                {
                    try { if (FdOurs.TryGetValue(tb, out _)) continue; } catch { }
                    string t = null; try { t = tb.Text; } catch { }
                    if (string.IsNullOrEmpty(t)) continue;
                    string line = FdPlainLine(fd, lo, t);
                    if (line == null) continue;
                    PaintLine(tb, line);
                    if (first == null) first = line;
                    painted++;
                }
            }
            return painted;
        }

        /// <summary>One line painted into the shown tooltip: one Run over a cleared Inlines - the way that renders in
        /// this Noesis (the kit's run texts in the bottom panel's tooltips, the tab's (i) in the tab's bound title).
        /// A line already carrying ours stays alone (the 0.25 s repaint keeps it true otherwise); TextBlock.Text is
        /// only the last resort for a block without Inlines at all.</summary>
        static void PaintLine(TextBlock tb, string line)
        {
            if (tb == null || string.IsNullOrEmpty(line)) return;
            try
            {
                var il = tb.Inlines;
                if (il.Count == 1)
                {
                    var r = il[0] as Run;
                    if (r != null && r.Text == line) return;
                }
                il.Clear();
                il.Add(new Run(line));
                if (!FdOurs.TryGetValue(tb, out _)) FdOurs.Add(tb, tb);
                return;
            }
            catch (Exception e) { TraceLimited("fd-line", 30f, "flight deck tooltip line: " + e.Message); }
            try { tb.Text = line; } catch { }
        }

        /// <summary>The storage line for one of the game's plain lines ("name x count"): null unless the left side is
        /// the shown name of an ammunition the loadout carries - the loadout's own name ("1 x ASWHunter") carries an
        /// " x " too and never counts.</summary>
        static string FdPlainLine(object fd, object lo, string t)
        {
            int x = t.IndexOf(" x ", StringComparison.Ordinal);
            if (x <= 0) return null;
            string left = t.Substring(0, x).Trim();
            var amounts = R.P(lo, "DisplayAmounts") as IEnumerable;
            if (amounts == null) return null;
            foreach (var a in amounts)
            {
                if (a == null) continue;
                try
                {
                    string k = R.S(R.P(a, "Item1"));
                    if (AmmoShown(k) != left) continue;
                    return StorageLine(fd, k, R.I(R.P(a, "Item2")));
                }
                catch { }
            }
            return null;
        }

        static void CollectTexts(DependencyObject root, List<TextBlock> into, int budget)
        {
            var stack = new Stack<DependencyObject>();
            stack.Push(root);
            while (stack.Count > 0 && budget-- > 0)
            {
                var e = stack.Pop();
                var tb = e as TextBlock;
                if (tb != null) into.Add(tb);
                int n = VisualTreeHelper.GetChildrenCount(e);
                for (int k = 0; k < n; k++) { var c = VisualTreeHelper.GetChild(e, k); if (c != null) stack.Push(c); }
            }
        }

        /// <summary>A Tuple&lt;string, int&gt;: one entry of the loadout's DisplayAmounts (the weapon's key and the count
        /// the aircraft carries of it).</summary>
        static bool IsAmountPair(object dc)
        {
            var t = dc.GetType();
            if (!t.IsGenericType || t.Name != "Tuple`2") return false;
            var a = t.GetGenericArguments();
            return a.Length == 2 && a[0] == typeof(string) && a[1] == typeof(int);
        }

        /// <summary>One weapon line in the owner's storage format: what the aircraft carries against what the loadout needs,
        /// with the ship's magazine behind it - "name x 1 (15/16 in storage)" when the magazine covers the loadout, "name x
        /// 24/36 (0/24 in storage)" when it does not. A weapon the ship stores nothing of keeps the game's plain line.</summary>
        static string StorageLine(object fd, string k, int per)
        {
            var stock = fd == null ? null : R.F(fd, "_accountableAmmunition") as IDictionary;
            int have = stock != null && stock.Contains(k) ? Math.Max(0, R.I(stock[k])) : -1;   // -1: the ship stores none of it
            string name = AmmoShown(k);
            if (have < 0) return name + " x " + per;
            if (have >= per) return name + " x " + per + " (" + (have - per) + "/" + have + " " + Loc.T("fd.inStorage") + ")";
            return name + " x " + have + "/" + per + " (0/" + have + " " + Loc.T("fd.inStorage") + ")";
        }

        /// <summary>The whole text of a loadout's hint, for the closed picker and for a tooltip whose lines could not be
        /// painted one by one (an unknown layout): the loadout's weapon lines in the owner's storage format (StorageLine),
        /// then the preparation time and the combat radius with the game's own interface strings.</summary>
        static string GameRowText(object fd, object lo)
        {
            if (lo == null) return null;
            try
            {
                var sb = new StringBuilder();
                var amounts = R.P(lo, "DisplayAmounts") as IEnumerable;
                if (amounts != null)
                    foreach (var t in amounts)
                    {
                        if (t == null) continue;
                        sb.Append(StorageLine(fd, R.S(R.P(t, "Item1")), R.I(R.P(t, "Item2")))).Append('\n');
                    }
                sb.Append(GameUiText("flightdeckloadoutpreptime", "fd.prepTime")).Append(' ')
                  .Append(R.S(R.P(lo, "DisplayReadyUpDuration"))).Append('\n');
                string cr = R.S(R.P(lo, "CombatRadiusText"));
                if (!string.IsNullOrEmpty(cr)) sb.Append(GameUiText("flightdeckcombatradius", "fd.combatRadius")).Append(' ').Append(cr).Append('\n');
                return sb.ToString().TrimEnd('\n');
            }
            catch (Exception e) { TraceLimited("fd-gamerow", 30f, "flight deck row game text: " + e.Message); return null; }
        }

        /// <summary>The flight deck behind an opened tooltip, for the repaints while it stays open.</summary>
        static object FdBehind(ToolTip tt, Popup pop)
        {
            DependencyObject pt = null;
            if (tt != null) pt = tt.PlacementTarget as DependencyObject;
            else if (pop != null) pt = R.V(pop, "PlacementTarget") as DependencyObject;
            var fd = pt != null ? FdOf(pt) : null;
            if (fd == null) { var vm = FdAnyVm(); fd = vm == null ? null : R.P(vm, "FlightDeck"); }
            return fd;
        }

        static Type _fdLangHandler, _fdLangSingleton;

        /// <summary>A string of the game's own interface language (the flat LanguageDictionary the game's XAML bindings
        /// index - "section" + "key" lower-cased); the mod's own translation when the game's is missing.</summary>
        static string GameUiText(string key, string fallbackKey)
        {
            try
            {
                var asm = GameAssembly();
                if (asm != null)
                {
                    if (_fdLangHandler == null) { _fdLangHandler = asm.GetType("SeaPower.LanguageResourceHandler"); _fdLangSingleton = asm.GetType("SeaPower.Singleton`1"); }
                    if (_fdLangHandler != null && _fdLangSingleton != null)
                    {
                        var inst = _fdLangSingleton.MakeGenericType(_fdLangHandler).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public).GetValue(null, null);
                        var dict = inst == null ? null : R.P(inst, "LanguageDictionary");
                        var idx = dict == null ? null : dict.GetType().GetProperty("Item", new[] { typeof(string) });
                        var s = idx != null ? idx.GetValue(dict, new object[] { key }) as string : null;
                        if (!string.IsNullOrEmpty(s) && s != "MISSING TEXT") return s;
                    }
                }
            }
            catch { }
            return Loc.T(fallbackKey);
        }

        /// <summary>The flight deck of the window the element belongs to: up the visual tree to a FlightDeckViewModel (a popup's
        /// content hangs on its own root: its placement target / parent is followed).</summary>
        static object FdOf(DependencyObject start)
        {
            DependencyObject up = start;
            for (int i = 0; up != null && i < 16; i++)
            {
                var fe = up as FrameworkElement;
                if (fe != null)
                {
                    var dc = fe.DataContext;
                    if (dc != null && dc.GetType().Name == "FlightDeckViewModel") return R.P(dc, "FlightDeck");
                }
                if (up is Popup)
                {
                    DependencyObject next = null;
                    try { next = R.V(up, "PlacementTarget") as DependencyObject; } catch { }
                    if (next == null) next = VisualTreeHelper.GetParent(up);
                    up = next;
                    continue;
                }
                up = VisualTreeHelper.GetParent(up);
            }
            return null;
        }

        /// <summary>The flight deck view model of the one flight deck window that is open (the fallback of the rows that hang on a
        /// popup root: there is one window at a time).</summary>
        static object FdAnyVm()
        {
            for (int i = FdVms.Count - 1; i >= 0; i--) if (!FdVms[i].IsAlive) FdVms.RemoveAt(i);
            return FdVms.Count == 1 ? FdVms[0].Target : null;
        }

        /// <summary>The tooltip of a hover target that rebuilds while it is shown (the numbers change: the same scheme as the gun
        /// tooltips). Used for the closed picker and the (i) of the tab; the rows' tooltips are the game's own (FdTipOpened
        /// paints the lines of the shown instance).</summary>
        static void FdTip(FrameworkElement el, Func<string> text)
        {
            el.MouseEnter += delegate
            {
                try
                {
                    string s = text();
                    if (string.IsNullOrEmpty(s)) { ToolTipService.SetToolTip(el, null); if (ReferenceEquals(_fdTipOwner, el)) { _fdTip = null; _fdTipOwner = null; } return; }
                    var tb = new TextBlock { Text = s, TextWrapping = TextWrapping.NoWrap, MaxWidth = float.PositiveInfinity };
                    FdOurs.Add(tb, tb);   // the plain-object Tag killed the tooltip in round 7 ("Unable to create an instance of 'System.Object'"): the mark rides a C# table now
                    ToolTipService.SetToolTip(el, tb);
                    ToolTipService.SetShowDuration(el, int.MaxValue);
                    _fdTip = tb; _fdTipText = text; _fdTipOwner = el; _fdTipNext = 0f;
                }
                catch (Exception ex) { TraceLimited("fd-tip", 30f, "flight deck tooltip: " + ex.Message); }
            };
            el.MouseLeave += delegate { if (ReferenceEquals(_fdTipOwner, el)) { _fdTip = null; _fdTipOwner = null; } };
        }

        /// <summary>Called from Update: refreshes the shown flight deck hint and the opened loadout tooltips.</summary>
        static void FdTipStep(float now)
        {
            var tb = _fdTip;
            if (tb != null && now >= _fdTipNext)
            {
                _fdTipNext = now + 0.25f;
                try
                {
                    if (_fdTipOwner != null && !_fdTipOwner.IsMouseOver) { _fdTip = null; _fdTipOwner = null; }
                    else { var s = _fdTipText(); if (!string.IsNullOrEmpty(s) && tb.Text != s) tb.Text = s; }
                }
                catch (Exception ex) { TraceLimited("fd-tipr", 30f, "flight deck tooltip refresh: " + ex.Message); _fdTip = null; }
            }
            FdOpenTipsStep(now);
        }

        /// <summary>The opened loadout tooltips: repainted while they stay up (their containers can come late - the first
        /// ticks after the open - and the ship's numbers move under a launch); a closed one is dropped after a few ticks.</summary>
        static void FdOpenTipsStep(float now)
        {
            for (int i = FdOpenTips.Count - 1; i >= 0; i--)
            {
                var t = FdOpenTips[i];
                var tt = t.Tool == null ? null : t.Tool.Target as ToolTip;
                var pop = t.Pop == null ? null : t.Pop.Target as Popup;
                var lo = t.Lo.Target;
                if ((tt == null && pop == null) || lo == null) { FdOpenTips.RemoveAt(i); continue; }
                try
                {
                    bool open = tt != null ? tt.IsOpen : pop.IsOpen;
                    if (!open) { if (++t.ClosedTicks > 3) FdOpenTips.RemoveAt(i); continue; }
                    t.ClosedTicks = 0;
                    if (now < t.Next) continue;
                    t.Next = now + 0.25f;
                    PaintFdTip(tt != null ? tt.Content as FrameworkElement : pop.Child as FrameworkElement, FdBehind(tt, pop), lo, tt, out _);
                }
                catch (Exception ex) { TraceLimited("fd-openstep", 30f, "flight deck tooltip repaint: " + ex.Message); FdOpenTips.RemoveAt(i); }
            }
        }

        // ------------------------------------------------------------------ the (i) of the Flight Deck tab
        // The game's Flight Deck tab of Unit Status (UnitStatusTabViewModel.Kind == FlightDeck) gets the same (i) as the
        // Weapons tab: a tooltip with the whole magazine of the ship - the general ammunition points (the game's
        // FlightDeck_AmmoCapacity value: on board / maximum) and every accounted ammunition type (on board / maximum). The
        // numbers rebuild under the mouse, and the tab is found again when the window re-points to another ship.
        sealed class FdTabState { public TextBlock Tb; public float Next; }
        static readonly ConditionalWeakTable<object, FdTabState> FdTabStates = new ConditionalWeakTable<object, FdTabState>();

        static void FdTabStep(FrameworkElement usv, object status, float now)
        {
            if (_inst == null || _inst._ustType == null) return;
            FdTabState st;
            if (!FdTabStates.TryGetValue(usv, out st)) { st = new FdTabState(); FdTabStates.Add(usv, st); }
            if (st.Tb != null)
            {
                try { if (VisualTreeHelper.GetParent(st.Tb) != null) return; } catch { }
                st.Tb = null;   // the game rebuilt the tab strip: find the button again
            }
            if (now < st.Next) return;
            st.Next = now + 0.5f;
            var stack = new Stack<DependencyObject>();
            stack.Push(usv);
            int budget = 8000;
            while (stack.Count > 0 && --budget > 0)
            {
                var e = stack.Pop();
                var rb = e as RadioButton;
                if (rb != null)
                {
                    object dc = null; try { dc = rb.DataContext; } catch { }
                    if (dc != null && dc.GetType() == _inst._ustType && Convert.ToString(R.P(dc, "Kind")) == "FlightDeck")
                    {
                        var content = R.P(dc, "Content");
                        if (content == null) return;   // no flight deck on this ship: the tab is not available
                        st.Tb = FirstText(rb);
                        break;
                    }
                    continue;
                }
                int n = VisualTreeHelper.GetChildrenCount(e);
                for (int k = n - 1; k >= 0; k--) { var c = VisualTreeHelper.GetChild(e, k); if (c != null) stack.Push(c); }
            }
            if (st.Tb != null) DecorateFdTab(st.Tb, status);
        }

        /// <summary>The (i) icon in the tab's title, its tooltip is the ship's magazine (ShipAmmoText): kept when the game
        /// rewrites the title, redone when the game replaces the text block.</summary>
        static void DecorateFdTab(TextBlock tb, object status)
        {
            if (tb == null) return;
            var hs = Headers.GetOrCreateValue(tb);
            if (hs.Shown != null && tb.Text == hs.Shown) return;
            string text = tb.Text ?? "";
            var il = tb.Inlines;
            il.Clear();
            il.Add(new Run(text + "  "));
            var info = HeaderIcon(InfoIcon());
            try
            {
                info.Cursor = Cursors.Hand;
                ToolTipService.SetPlacement(info, PlacementMode.Top);
                ToolTipService.SetShowDuration(info, int.MaxValue);
            }
            catch (Exception e) { Trace("flight deck (i): " + e.Message); }
            FdTip(info, delegate { return ShipAmmoText(status); });
            il.Add(new InlineUIContainer(new StackPanel { Orientation = Orientation.Horizontal, RenderTransform = new TranslateTransform(0f, 3f), Margin = new Thickness(0f, -6f, 0f, 0f), Children = { info } }));
            hs.Shown = tb.Text;
            hs.Text = text;
            Trace("flight deck: the (i) is on the Flight Deck tab");
        }

        /// <summary>The whole magazine of the ship behind the Unit Status window: every accounted ammunition type first (on
        /// board / maximum), then the general ammunition points (the game's FlightDeck_AmmoCapacity: on board / maximum).
        /// Resolved at every hover, so it follows the ship the window shows.</summary>
        static string ShipAmmoText(object status)
        {
            try
            {
                var tab = R.P(status, "FlightDeckTab");
                var vm = tab == null ? null : R.P(tab, "Content");
                var fd = vm == null ? null : R.P(vm, "FlightDeck");
                if (fd == null) return null;
                var sb = new StringBuilder();
                var stock = R.F(fd, "_accountableAmmunition") as IDictionary;
                var cap = R.F(fd, "_accountableAmmunitionCapacity") as IDictionary;
                if (stock != null)
                    foreach (DictionaryEntry e in stock)
                    {
                        string key = e.Key as string;
                        if (key == null) continue;
                        int have = R.I(e.Value);
                        int max = cap != null && cap.Contains(key) ? R.I(cap[key]) : 0;
                        sb.Append('\n').Append(Loc.F("fd.stockLine", AmmoShown(key), have, max));
                    }
                sb.Append('\n').Append(Loc.F("fd.tipPoints", N1(R.Fl(R.F(fd, "_currentAmmo"))), N1(R.Fl(R.F(fd, "_ammoCapacity")))));
                // the pool's breakdown: what the remainder of the general ammunition buys, WITHOUT the introductory
                // line (round 5: the owner asked to drop that line - and only it; round 3 had dropped the whole block)
                var lines = GeneralAmmoLines(fd);
                if (lines != null)
                    foreach (var l in lines) sb.Append('\n').Append(l);
                return sb.ToString().TrimStart('\n');
            }
            catch (Exception e) { TraceLimited("fd-ship", 30f, "flight deck (i): " + e.Message); return null; }
        }

        /// <summary>What the general ammunition pool buys: one line per ammunition that the points pay for (the loadouts of the
        /// aircraft types on board; the types with a supply category of their own are bought from the accounted stock - the lines
        /// above - and stay out) and the maximum count the remainder purchases (the game charges the ammunition's AmmoPoints per
        /// unit, the same points the confirmed launch deducts).</summary>
        static List<string> GeneralAmmoLines(object fd)
        {
            try
            {
                var vobs = R.F(fd, "_vehiclesOnBoard") as IEnumerable;
                if (vobs == null) return null;
                var names = new List<string>();
                var seen = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                foreach (var o in vobs)
                {
                    if (o == null || R.I(R.P(o, "Numbers")) < 1) continue;
                    var los = R.F(o, "_loadouts") as IEnumerable;
                    if (los == null) continue;
                    foreach (var lo in los)
                    {
                        if (lo == null) continue;
                        var amounts = R.P(lo, "AmmunitionAmounts") as IDictionary;
                        if (amounts == null) continue;
                        foreach (DictionaryEntry e in amounts)
                        {
                            string key = e.Key as string;
                            if (string.IsNullOrEmpty(key) || seen.ContainsKey(key)) continue;
                            seen[key] = null;
                            names.Add(key);
                        }
                    }
                }
                if (names.Count == 0) return null;
                float cur = R.Fl(R.F(fd, "_currentAmmo"));
                names.Sort(delegate (string a, string b) { return string.Compare(AmmoShown(a), AmmoShown(b), StringComparison.OrdinalIgnoreCase); });
                var lines = new List<string>();
                foreach (var name in names)
                {
                    var info = LoadInfoOf(name);
                    string cat = info == null ? "" : (R.F(info, "SupplyCategory") as string) ?? "";
                    if (!string.IsNullOrEmpty(cat)) continue;   // bought from the accounted stock, not from the points
                    float pts = info == null ? 0f : R.Fl(R.F(info, "AmmoPoints"));
                    int max = pts > 0f ? (int)(cur / pts) : -1;
                    lines.Add(max >= 0 ? Loc.F("fd.tipGeneralLine", AmmoShown(name), max, N1(pts))
                                       : Loc.F("fd.tipGeneralFree", AmmoShown(name)));
                }
                return lines.Count > 0 ? lines : null;
            }
            catch (Exception e) { TraceLimited("fd-gen", 30f, "flight deck (i) general: " + e.Message); return null; }
        }
    }
}
