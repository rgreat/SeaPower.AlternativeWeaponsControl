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
        // (0/24 in storage)" when it does not); the preparation time and the combat radius stay the game's own. History:
        // rounds 5-9 caught the SHOWN tooltip instance (a ToolTip.Opened class handler + the kit's dispatcher door) and
        // repainted the weapon lines in place - four rounds of vanilla screenshots with zero errors: a text the game's
        // binding owns never gives the line up (round 9 proved even an Inline rewrite does not stick for the rows' ListBox
        // item blocks). Round 10 (the owner: "Ты очень плохо перехватываешь отрисовку. Вместо этого перехвати само
        // создание хинтов и подмени (или пост-обработай) саму функцию создающую текст") - the drawing is not touched any
        // more; the TEXT CREATION is patched: the game's own tooltip XAML (FlightDeckContentView.xaml, both branches)
        // builds every weapon line as "<Run Item1, AmmunitionNameConverter/> x <Run Item2>" off the ListBox
        // ItemsSource={Binding DisplayAmounts} of a Loadout, so the postfix on SeaPower.Loadout.get_DisplayAmounts
        // rewrites the list AT BIRTH - the game itself renders the storage lines fresh at every hover. The game's name
        // converter passes an unknown string through (the ini lookup falls back to the key given), so the line comes up
        // as built; the count stays Item2 (the game's XAML appends " x " + Item2 itself). A loadout with no flight deck
        // of an open Flight Deck window behind it (the mission editor, the campaign screens) keeps the game's own list.
        // The stock numbers: the deck's magazine is accounted by SUPPLY CATEGORY (the keys of
        // FlightDeck._accountableAmmunition are the General/SupplyCategory of the ammunition, not weapon names - rounds
        // 5-9 looked a weapon name up in that dictionary and the "in storage" never came up), resolved per weapon
        // through the game's own Utils.GetAmmoLoadInfo (CatOf); a weapon the ship does not account (the general points
        // buy it) keeps the game's plain line. The closed picker keeps the mod's own tooltip (FdTip + GameRowText); the
        // paint machinery and its doors are deleted.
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
            // the rows' hints: the source of the tooltip lines, patched in place of creation (the owner's round 10)
            var disp = tLo.GetMethod("get_DisplayAmounts", inst, null, Type.EmptyTypes, null);
            PatchOne(harmony, disp, "Loadout.DisplayAmounts (the loadout hints in the ship's storage format)", null, "DisplayAmountsPostfix");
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
        /// need): back to 0, so the picker shows no odd negative numbers. Round 13: the postfix is also THE event the
        /// shown flight deck tips (the closed picker's, the tab's (i)) refresh on - UpdateLoadoutsAvailability is the
        /// game's own "the loadout data has changed" signal (a launch, a rearm, a preparation step); no timers.</summary>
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
                FdTipRefresh();   // event-driven tip refresh (round 13)
            }
            catch (Exception e) { TraceLimited("fd-avail", 30f, "flight deck availability clamp: " + e.Message); }
        }

        // ------------------------------------------------------------------ the loadout hints
        // The Flight Deck window's loadout picker and the rows of its open list show the weapon lines with the ship's
        // numbers in the owner's storage format; the preparation time and the combat radius stay
        // the game's own. Round 10 (the owner: "Ты очень плохо перехватываешь отрисовку. Вместо этого перехвати само
        // создание хинтов и подмени (или пост-обработай) саму функцию создающую текст") - the drawing is not touched at
        // all any more: the SOURCE of the lines is patched instead. The function creating the text is
        // SeaPower.Loadout.get_DisplayAmounts (List<Tuple<string,int>>; the game's XAML renders it). Round 11 (the owner:
        // "игра в своём XAML после имени прибавляет свой счётчик - ... UGMT-1 x 1 (15/16 in storage) x 1 ... все можно
        // убрать, ты просто плохо старался. можно либо отредактировать xaml либо функцию генератор" + the new format
        // "RBG-NM-1 x 26/36 (0/26 left in storage)", full magazine: "RBG-NM-1 x 36/36 (14/50 left in storage)") - BOTH
        // halves are done: (1) THE XAML IS EDITED (FdXaml.cs): the game's two hint files (FlightDeckView.xaml - the
        // stand-alone window, FlightDeckContentView.xaml - the Unit Status tab's body) build every line as
        // "<Run Item1, AmmunitionNameConverter/> x <Run Item2>" off the ListBox ItemsSource={Binding DisplayAmounts} -
        // the literal " x " and the count run are MARKUP, no data can take them away - so the mod ships edited copies of
        // the two files (xaml/, per build) and swaps the game's NoesisXaml assets' content; the template's line becomes
        // one bound run - Item1 renders AS BUILT. (2) THE GENERATOR is the DisplayAmounts postfix below: once both files
        // are ours (FdXamlOurs; before that the vanilla template would paint "<line> x <per>" behind the line) every
        // line leaves as the whole storage text in Item1 - "shown name x loaded/need (rest/have left in storage)" with
        // loaded = min(stock, need) - and the game itself renders the hint fresh at every hover. A loadout with no
        // flight deck of an open Flight Deck window behind it (the mission editor, the campaign screens) keeps the
        // game's own list.
        // The stock numbers (the round-11 truth): the deck's magazine is accounted by SUPPLY CATEGORY (the keys of
        // FlightDeck._accountableAmmunition are the ammunition's General/SupplyCategory, not weapon names) and the
        // game matches it to the loadout's own dictionary Loadout._accountableAmmunition (AddAmmo fills it per weapon
        // from the SAME categories; UpdateLoadoutsAvailability divides its values into the deck's stock). So the
        // category is validated against the LOADOUT's dictionary: a weapon whose category the loadout does not account
        // (the general points buy it) - or a category shared by several weapons (the loadout's dictionary sums them,
        // no honest per-weapon split of the stock exists) - keeps the game's plain line. The closed picker keeps the
        // mod's own tooltip (FdTip, GameRowText); the ToolTip.Opened paint machinery of the rounds 7-9 stays deleted.
        // Round 12 (the owner: "похоже хинты не обновляются вовремя при переключении активного корабля") - the rows'
        // resolver FdOfLoadout answered from a STALE deck: the view models it may use (FdVms) were registered only
        // through the picker's Loaded door, and the Unit Status window re-points to the selected ship WITHOUT
        // reloading its tab visuals - the new ship's view model never wandered in, and with one stale model alive
        // the single-window fallback answered for ANY loadout with the PREVIOUS ship's magazine. Now a sighting has
        // a timestamp (FdVmRef.Seen): the exact-reference walk stays over every alive model (a reference match is
        // always honest), the fallback answers only for a model SEEN in the last 2 s, and two fresh doors feed the
        // registry - the tab re-sees its flight deck view model every 0.5 s (FdTabVmSeen, two property reads off the
        // window's own view model, no tree walk) and the picker re-sees its DataContext at every read of its tip.
        static readonly ConditionalWeakTable<object, object> FdTipHooked = new ConditionalWeakTable<object, object>();   // the picker -> itself
        /// <summary>A flight deck view model seen alive and the moment of the last sighting: the rows' resolver
        /// (FdOfLoadout) answers off THESE, so a sighting must be fresh - the deck of a window that has gone (another
        /// ship selected) must not keep answering with its magazine (round 12).</summary>
        sealed class FdVmRef { public WeakReference Ref; public float Seen; }
        static readonly List<FdVmRef> FdVms = new List<FdVmRef>();   // the flight deck windows seen (their view models)
        static TextBlock _fdTip; static Func<string> _fdTipText; static FrameworkElement _fdTipOwner;
        static bool _fdHandlersIn;

        /// <summary>Registers a flight deck view model (or refreshes the sighting of a known one); the dead entries
        /// go. True when the view model is new here.</summary>
        static bool FdVmSeen(object vm)
        {
            if (vm == null) return false;
            float now = UnityEngine.Time.realtimeSinceStartup;
            for (int i = FdVms.Count - 1; i >= 0; i--) if (!FdVms[i].Ref.IsAlive) FdVms.RemoveAt(i);
            foreach (var r in FdVms) if (ReferenceEquals(r.Ref.Target, vm)) { r.Seen = now; return false; }
            FdVms.Add(new FdVmRef { Ref = new WeakReference(vm), Seen = now });
            return true;
        }
        /// <summary>The mod's own tooltip texts, marked on the C# side. A plain System.Object must NEVER go into a Noesis
        /// Tag: the engine answers "Unable to create an instance of 'System.Object'" and the tooltip never comes up at all
        /// (the round-8 lesson: the (i) and the closed picker's hints died of exactly that in round 7; strings and boxed
        /// structs are fine, a bare object is not).</summary>
        static readonly ConditionalWeakTable<object, object> FdOurs = new ConditionalWeakTable<object, object>();

        /// <summary>The Loaded class handler cannot go down before the game's XAML is alive (the Noesis types register
        /// late): tried every tick until it is in. It hooks the loadout picker itself (the closed picker's hint); the
        /// rows' hints need no door at all any more - they are the game's own tooltips built from the patched
        /// DisplayAmounts.</summary>
        static void FdTipsHookStep()
        {
            if (_fdHandlersIn) return;
            try
            {
                EventManager.RegisterClassHandler(typeof(ComboBox), FrameworkElement.LoadedEvent, new RoutedEventHandler(FdComboLoaded));
                _fdHandlersIn = true;
                Trace("flight deck: the loadout picker is watched (the closed picker's hint; the rows' hints come from the patched DisplayAmounts)");
            }
            catch (Exception e) { TraceLimited("fd-hook", 10f, "flight deck hints: the class handler is not in yet (" + e.Message + ")"); }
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
                FdVmSeen(dc);
                FdTip(combo, delegate
                {
                    var vm = combo.DataContext;
                    // the window may have re-pointed to another ship since its Loaded (the tip itself reads the deck
                    // fresh, but the rows' resolver FdOfLoadout needs a fresh sighting of the view model too)
                    FdVmSeen(vm);
                    var lo = vm == null ? null : R.P(vm, "SelectedLoadout");
                    return lo == null ? null : GameRowText(R.P(vm, "FlightDeck"), lo);
                });
            }
            catch (Exception ex) { TraceLimited("fd-combo", 30f, "flight deck picker hint: " + ex.Message); }
        }

        // ---------------------------------------------- the source of the rows' hints: DisplayAmounts
        // The game's item tooltip binds its weapon lines to Loadout.DisplayAmounts; the postfix rewrites the list at
        // birth - the game itself renders the storage lines, at every hover, in its own (edited) XAML (see the
        // section header and FdXaml.cs). Until the edited XAML is in the game the postfix does nothing.

        /// <summary>The loadout whose DisplayAmounts the game has just read (every binding evaluation of every loadout
        /// tooltip in the game): when a flight deck of an open Flight Deck window owns this loadout AND both of the
        /// game's hint XAMLs already carry the mod's one-run template (FdXamlOurs - behind the vanilla template our
        /// line would come up as "&lt;line&gt; x &lt;count&gt;"), every line leaves as the whole storage text in
        /// Item1 - "shown name x loaded/need (rest/have left in storage)" - and the count stays Item2 (the edited
        /// template no longer renders it; it stays honest for any other reader of the property). The game's name
        /// converter passes an unknown string through, so the line renders as built. No deck behind the loadout (the
        /// mission editor, the campaign lists) - the game's own list stays untouched.
        /// Round 13: the mod's OWN reader (GameRowText) gets the RAW game list (the _fdDaInner guard - the rewritten
        /// Item1 fed back as a weapon key built "our line x per", the owner's screenshot of the picker's hint); a list
        /// is returned as the SAME instance while its content stands (the game re-reads the property from its own
        /// 5 s flight deck refresh, RefreshNightWarnings - a fresh instance each time made Noesis regenerate the open
        /// tooltip's containers, the owner: "хинты периодически подергиваются. обойдись без таймеров перерисовки.
        /// работай событийно"); a real content change refreshes the shown tips once, by the event (FdTipRefresh).</summary>
        static bool _fdDaInner;   // a mod-internal read of DisplayAmounts is on the stack: the postfix keeps off
        sealed class DaCacheEntry { public List<Tuple<string, int>> List; }
        static readonly ConditionalWeakTable<object, DaCacheEntry> DaCache = new ConditionalWeakTable<object, DaCacheEntry>();

        static void DisplayAmountsPostfix(object __instance, ref List<Tuple<string, int>> __result)
        {
            if (_fdDaInner) return;   // GameRowText wants the RAW game list, not our rewrite
            if (__result == null || __result.Count == 0) return;
            if (!Enabled) return;
            if (!FdXamlOurs) return;   // the game's template still carries the counter run: our line would render "<line> x <per>" behind it
            try
            {
                var fd = FdOfLoadout(__instance);
                if (fd == null) return;
                var stock = R.F(fd, "_accountableAmmunition") as IDictionary;
                var lines = new List<Tuple<string, int>>(__result.Count);
                string first = null;
                foreach (var t in __result)
                {
                    if (t == null) continue;
                    string k = R.S(R.P(t, "Item1"));
                    int per = R.I(R.P(t, "Item2"));
                    string line = StorageLine(stock, __instance, k, per);
                    if (ReferenceEquals(line, null)) { lines.Add(t); continue; }   // no accountable stock: the game's plain line, the game's own tuple
                    lines.Add(Tuple.Create(line, per));
                    if (first == null) first = line;
                }
                if (lines.Count == 0) return;
                DaCacheEntry prev;
                if (DaCache.TryGetValue(__instance, out prev) && prev != null && SameLines(prev.List, lines))
                {
                    __result = prev.List;   // the content stands: the same instance - the binding re-reads rebuild nothing
                    return;
                }
                DaCache.Remove(__instance);
                DaCache.Add(__instance, new DaCacheEntry { List = lines });
                __result = lines;
                TraceLimited("fd-da", 20f, "loadout hints: DisplayAmounts rebuilt - " + lines.Count + " line(s), first '" + first + "'");
                FdTipRefresh();   // the storage numbers really moved: the open tips follow, by the event
            }
            catch (Exception e) { TraceLimited("fd-da2", 30f, "loadout hints: DisplayAmounts postfix: " + e.Message); }
        }

        /// <summary>Line-for-line equality of two rewritten lists (Item1 ordinal, Item2): the identity of the list
        /// the game binds stays stable while the numbers stand.</summary>
        static bool SameLines(List<Tuple<string, int>> a, List<Tuple<string, int>> b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                var ta = a[i]; var tb = b[i];
                if ((ta == null) != (tb == null)) return false;
                if (ta == null) continue;
                if (!string.Equals(R.S(R.P(ta, "Item1")), R.S(R.P(tb, "Item1")), StringComparison.Ordinal)) return false;
                if (R.I(R.P(ta, "Item2")) != R.I(R.P(tb, "Item2"))) return false;
            }
            return true;
        }

        /// <summary>The flight deck whose window owns this loadout: the view models of the open Flight Deck windows are
        /// walked for the loadout among the vehicles' loadouts (by reference; a reference match is always honest, no
        /// matter how old the sighting is). With one FRESH window alive its deck answers for a loadout the walk missed
        /// (a popup-bound list); a STALE model (not re-seen for 2 s: the window went, another ship is selected) does
        /// not answer any more - round 12, the hints used to keep the previous ship's numbers after a ship switch.
        /// Null elsewhere: no window (a closed one, the mission editor, the campaign screens) - the game's own text
        /// stays.</summary>
        static object FdOfLoadout(object lo)
        {
            for (int i = FdVms.Count - 1; i >= 0; i--) if (!FdVms[i].Ref.IsAlive) FdVms.RemoveAt(i);
            FdVmRef only = FdVms.Count == 1 ? FdVms[0] : null;
            foreach (var r in FdVms)
            {
                var vm = r.Ref.Target;
                if (vm == null) continue;
                var fd = R.P(vm, "FlightDeck");
                if (fd == null) continue;
                var vobs = R.F(fd, "_vehiclesOnBoard") as IEnumerable;
                if (vobs == null) continue;
                foreach (var vob in vobs)
                {
                    var los = R.F(vob, "_loadouts") as IList;
                    if (los == null) continue;
                    foreach (var l in los) if (ReferenceEquals(l, lo)) return fd;
                }
            }
            if (only == null) return null;
            if (UnityEngine.Time.realtimeSinceStartup - only.Seen > 2f)
            {
                TraceLimited("fd-stale", 30f, "loadout hints: the deck of a window that has gone does not answer any more (the hints follow the selected ship)");
                return null;
            }
            return R.P(only.Ref.Target, "FlightDeck");
        }

        /// <summary>The storage line for one of the loadout's weapons - the owner's round-11 format, ALWAYS with both
        /// numbers of the aircraft's bay: "RGB-NM-1 x 26/36 (0/26 left in storage)" when the magazine does not cover
        /// the loadout, "RGB-NM-1 x 36/36 (14/50 left in storage)" when it does (loaded = min(stock, need), the rest
        /// rides home). THE CATEGORY IS VALIDATED AGAINST THE LOADOUT'S OWN ACCOUNTING (Loadout._accountableAmmunition,
        /// the same keys the game's UpdateLoadoutsAvailability divides the deck's stock by): a weapon the loadout does
        /// not account (the general points buy it) or a category summed from several weapons (the dictionary holds one
        /// number for them all - no honest per-weapon split of the stock exists) keeps the game's plain line: null
        /// comes back and the caller keeps the game's own tuple.</summary>
        static string StorageLine(IDictionary stock, object lo, string k, int per)
        {
            string cat = CatOf(k);
            if (cat == null) return null;
            var need = lo == null ? null : R.F(lo, "_accountableAmmunition") as IDictionary;
            if (need == null || !need.Contains(cat)) return null;   // the game does not account the weapon
            if (R.I(need[cat]) != per) return null;                 // several weapons share the category: no per-weapon split
            int have = stock != null && stock.Contains(cat) ? Math.Max(0, R.I(stock[cat])) : 0;
            int loaded = Math.Min(have, per);
            return AmmoShown(k) + " x " + loaded + "/" + per + " (" + (have - loaded) + "/" + have + " " + Loc.T("fd.inStorage") + ")";
        }

        /// <summary>The whole text of a loadout's hint, for the closed picker (the mod's own tooltip under the mouse):
        /// the loadout's weapon lines in the owner's storage format (StorageLine; a weapon the ship does not account
        /// keeps the game's plain "name x per"), then the preparation time and the combat radius with the game's own
        /// interface strings. Round 13: the DisplayAmounts read goes through the _fdDaInner guard - the postfix keeps
        /// off, the RAW game list comes back; since round 11 the rewritten Item1 IS the whole storage text, and the
        /// old read fed it back as a weapon key: CatOf missed, the plain-line fallback appended " x per" again - the
        /// picker's hint read "UMGT-1 x 1/1 (14/15 left in storage) x 1" (the owner's screenshot: "ты забыл исправить
        /// хинт к самому контролу loadout. там не верный текст").</summary>
        static string GameRowText(object fd, object lo)
        {
            if (lo == null) return null;
            try
            {
                var sb = new StringBuilder();
                var stock = fd == null ? null : R.F(fd, "_accountableAmmunition") as IDictionary;
                var amounts = DisplayAmountsRaw(lo) as IEnumerable;
                if (amounts != null)
                    foreach (var t in amounts)
                    {
                        if (t == null) continue;
                        string k = R.S(R.P(t, "Item1"));
                        int per = R.I(R.P(t, "Item2"));
                        string line = StorageLine(stock, lo, k, per) ?? (AmmoShown(k) + " x " + per);
                        sb.Append(line).Append('\n');
                    }
                sb.Append(GameUiText("flightdeckloadoutpreptime", "fd.prepTime")).Append(' ')
                  .Append(R.S(R.P(lo, "DisplayReadyUpDuration"))).Append('\n');
                string cr = R.S(R.P(lo, "CombatRadiusText"));
                if (!string.IsNullOrEmpty(cr)) sb.Append(GameUiText("flightdeckcombatradius", "fd.combatRadius")).Append(' ').Append(cr).Append('\n');
                return sb.ToString().TrimEnd('\n');
            }
            catch (Exception e) { TraceLimited("fd-gamerow", 30f, "flight deck row game text: " + e.Message); return null; }
        }

        /// <summary>The RAW game list of DisplayAmounts: one property read with the postfix guard up (see
        /// DisplayAmountsPostfix; the guard is try/finally-cleaned, the UI thread is the only writer).</summary>
        static object DisplayAmountsRaw(object lo)
        {
            _fdDaInner = true;
            try { return R.P(lo, "DisplayAmounts"); }
            finally { _fdDaInner = false; }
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

        /// <summary>The tooltip of a hover target whose text is rebuilt at every ENTER of the mouse (fresh numbers at
        /// every hover). Used for the closed picker and the (i) of the tab; the rows' tooltips need none of this -
        /// they are the game's own, built from the patched DisplayAmounts.</summary>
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
                    _fdTip = tb; _fdTipText = text; _fdTipOwner = el;
                }
                catch (Exception ex) { TraceLimited("fd-tip", 30f, "flight deck tooltip: " + ex.Message); }
            };
            el.MouseLeave += delegate { if (ReferenceEquals(_fdTipOwner, el)) { _fdTip = null; _fdTipOwner = null; } };
        }

        /// <summary>EVENT-DRIVEN refresh of a shown flight deck tip (the closed picker's, the tab's (i)): called from
        /// the loadout-data signals - the game's own UpdateLoadoutsAvailability (AvailPostfix) and a real DisplayAmounts
        /// change - and NEVER on a timer (round 13, the owner: "хинты периодически подергиваются. обойдись без таймеров
        /// перерисовки. работай событийно" - the 0.25 s rewrite tick of the rounds 7-12 re-rendered the whole tip text
        /// while the mouse stood still). A stale number between two events is honest vanilla-like behaviour: the next
        /// hover rebuilds from scratch.</summary>
        static void FdTipRefresh()
        {
            var tb = _fdTip;
            if (tb == null || _fdTipText == null) return;
            try
            {
                if (_fdTipOwner == null || !_fdTipOwner.IsMouseOver) { _fdTip = null; _fdTipOwner = null; return; }
                var s = _fdTipText();
                if (string.IsNullOrEmpty(s)) { ToolTipService.SetToolTip(_fdTipOwner, null); _fdTip = null; _fdTipOwner = null; return; }
                if (tb.Text != s) tb.Text = s;   // one write per real change: no periodic re-render
            }
            catch (Exception ex) { TraceLimited("fd-tipr", 30f, "flight deck tooltip refresh: " + ex.Message); _fdTip = null; }
        }

        // ------------------------------------------------------------------ the (i) of the Flight Deck tab
        // The game's Flight Deck tab of Unit Status (UnitStatusTabViewModel.Kind == FlightDeck) gets the same (i) as the
        // Weapons tab: a tooltip with the whole magazine of the ship - the general ammunition points (the game's
        // FlightDeck_AmmoCapacity value: on board / maximum) and every accounted ammunition type (on board / maximum). The
        // numbers rebuild under the mouse, and the tab is found again when the window re-points to another ship.
        sealed class FdTabState { public TextBlock Tb; public float Next; public float NextVm; }
        static readonly ConditionalWeakTable<object, FdTabState> FdTabStates = new ConditionalWeakTable<object, FdTabState>();

        static void FdTabStep(FrameworkElement usv, object status, float now)
        {
            if (_inst == null || _inst._ustType == null) return;
            FdTabState st;
            if (!FdTabStates.TryGetValue(usv, out st)) { st = new FdTabState(); FdTabStates.Add(usv, st); }
            FdTabVmSeen(status, now, st);   // round 12: the rows' hints follow the ship switch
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

        /// <summary>The tab's own door into the rows' hint registry (round 12): the Unit Status window re-points to the
        /// selected ship WITHOUT reloading its tab visuals, so the picker's Loaded door (FdComboLoaded) fires once for
        /// the first ship only - the rows' resolver FdOfLoadout would keep answering from the previous ship's deck
        /// ("хинты не обновляются вовремя при переключении активного корабля"). Re-seen here every 0.5 s: the flight
        /// deck view model of the tab the window currently shows - two property reads off the window's own view model
        /// (the same road ShipAmmoText takes; no tree walk).</summary>
        static void FdTabVmSeen(object status, float now, FdTabState st)
        {
            if (now < st.NextVm) return;
            st.NextVm = now + 0.5f;
            try
            {
                var tab = status == null ? null : R.P(status, "FlightDeckTab");
                var vm = tab == null ? null : R.P(tab, "Content");
                if (vm != null && vm.GetType().Name == "FlightDeckViewModel" && FdVmSeen(vm))
                    TraceLimited("fd-tabvm", 30f, "flight deck: the tab's deck view model is in (the rows' hints follow the selected ship)");
            }
            catch { }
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
