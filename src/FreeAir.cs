// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// "On Free: engage approaching fast unidentified aircraft" (a per-ship switch in the Weapons tab, saved with the unit).
    /// The game's AI takes a unit for a target only when the player's plot has it as hostile (AI.IdentifiedAsHostile); an aircraft not yet
    /// identified is never engaged. For a ship on Free with the switch on (default: off for the player's ships, on for the enemy's AI), the targets list of the AI
    /// (AI.GetPossibleTargetsList) gets the aircraft that are: still unidentified on the plot (relation Unknown), faster than
    /// [Fire] UnknownAirMinKnots (500), closer than [Fire] UnknownAirMaxNm (50) and coming towards the ship (within 45 degrees of the bearing to it). Whose aircraft it is in fact
    /// is NOT looked at (no cheating: the switch does not know it) - a friendly or neutral one that fits is engaged like any other.
    /// </summary>
    public partial class AwcPlugin
    {
        internal ConfigEntry<float> _freeAirKnots, _freeAirNm;
        internal ConfigEntry<bool> _freeAirOwn, _freeAirEnemy, _tightAirOwn;

        // Debug: what the AI of one of the player's units may engage (the game's possible targets with their priorities), traced when it changes
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, string[]> _tgtSig = new System.Runtime.CompilerServices.ConditionalWeakTable<object, string[]>();
        // the same for the hostile-side vessels' fixed update ticks (a separate table: one line of a unit must not reset the other's dedup)
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, string[]> _tickSig = new System.Runtime.CompilerServices.ConditionalWeakTable<object, string[]>();
        /// <summary>Debug: the unit's engage tasks as the aircraft AI of the game sees them: ammunition type, the player's (P) or the automatic (A) one, distance to the target and the reach of the ammunition
        /// (nm, rounded to 5), whether the task is beyond the shot range (the aircraft is then sent towards the target), and whether the game has a move-to-engage task for the unit.</summary>
        static string AirTaskDetail(object unit)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                try { sb.Append(" move=").Append(R.B(R.Call(unit, "HasMoveToEngageTask"))); } catch { }
                var tasks = R.F(unit, "_currentEngageTasks") as IList;
                if (tasks == null) return sb.ToString();
                var up = (Vector3)R.V(R.V(unit, "transform"), "position");
                int n = 0;
                foreach (var t in tasks)
                {
                    if (t == null || ++n > 4) break;
                    string d = "?", r = "?", beyond = "?", type = "?";
                    try
                    {
                        var am = R.F(t, "_ammunition"); var ap = am == null ? null : R.F(am, "_ap");
                        if (ap != null) type = R.S(R.F(ap, "_type"));
                        var tg = R.F(t, "_targetObject");
                        if (tg != null)
                        {
                            var tp = (Vector3)R.V(R.V(tg, "transform"), "position");
                            d = (Math.Round((tp - up).magnitude * 67.200066f / 1000f / 1.852f / 5f) * 5).ToString();
                            if (am != null) { try { r = (Math.Round(Convert.ToSingle(R.Call(unit, "GetMaxRangeForAmmo", am, tg)) * 67.200066f / 1000f / 1.852f / 5f) * 5).ToString(); } catch { } }
                        }
                        try { beyond = R.B(R.Call(unit, "EngageTaskBeyondShotRange", t)).ToString(); } catch { }
                    }
                    catch { }
                    sb.Append(" {").Append(R.B(R.F(t, "_isAutoAttack")) ? "A " : "P ").Append(R.S(R.F(t, "_ammoId"))).Append(' ').Append(type).Append(" dist=").Append(d).Append(" reach=").Append(r).Append(" beyond=").Append(beyond).Append('}');
                }
            }
            catch { }
            return sb.ToString();
        }

        static void TraceTargets(object ai)
        {
            try
            {
                var unit = R.F(ai, "_baseObject");
                if (unit == null) return;
                if (!R.B(R.P(unit, "IsPlayerObject"))) { TraceAiTargets(ai, unit); return; }   // a unit of the other side: the same picture with the game's own admission gates
                var dict = R.F(ai, "_possibleTargetsWithPriorities") as IDictionary;
                var sb = new System.Text.StringBuilder(); var sg = new System.Text.StringBuilder();
                sb.Append(R.S(R.F(unit, "_weaponStatus"))).Append(" |"); sg.Append(sb.ToString());
                // an aircraft: what its AI has made of the player's order (the click on a target puts it into the list; the game pursues the committed one only)
                if (R.B(R.P(unit, "IsAirUnit")))
                {
                    string ex = "";
                    try
                    {
                        var dest = R.V(ai, "_objectToDestroy"); var lst = R.F(ai, "_objectsToDestroyList") as ICollection;
                        var st = R.P(R.P(unit, "StateMachine"), "CurrentState");
                        string ds = "-";
                        if (dest != null)
                        {
                            ds = UidName(dest);
                            try { ds += R.B(R.Call(ai, "IsCommittedPursuit", dest)) ? " committed" : " not committed"; } catch { }
                            try
                            {
                                var dp = (Vector3)R.V(R.V(dest, "transform"), "position"); var up2 = (Vector3)R.V(R.V(unit, "transform"), "position");
                                ds += " dist=" + (Math.Round((dp - up2).magnitude * 0.036285132f / 5) * 5) + "nm maxrange=" + (Math.Round(Convert.ToSingle(R.Call(ai, "MaxRangeForObject", dest)) * 0.036285132f / 5) * 5) + "nm";
                            }
                            catch { }
                            try { ds += " ordered=" + R.B(R.Call(ai, "IsOrderedTarget", dest)); } catch { }
                        }
                        ex = " destroy=" + ds + " list=" + (lst == null ? 0 : lst.Count) +
                             " state=" + (st == null ? "?" : st.GetType().Name) + " HasAAM=" + R.B(R.P(R.F(unit, "_currentLoadoutCapabilities"), "HasAAM")) + " aamUsable=" + AamNow(unit) + " tasks=" + R.I(R.P(R.F(unit, "_currentEngageTasks"), "Count")) + AirTaskDetail(unit) + " |";
                    }
                    catch { }
                    sb.Append(ex); sg.Append(ex);
                }
                else
                {
                    // a ship or a submarine: how many contacts the AI's search sees and how many of them are hostile on the plot
                    // (what Tight admits - a chip on against the domain, or the doctrine aircraft - and what Hold admits with a chip on at Hold)
                    string ex = "";
                    try
                    {
                        var lst = R.F(ai, "_processedObjects") as IList;
                        int n = 0, host = 0;
                        if (lst != null)
                        {
                            var tf = R.V(unit, "_taskforce");
                            foreach (var o in lst)
                            {
                                if (o == null || !R.B(R.Call(o, "isUnit"))) continue;
                                n++;
                                var mv = R.Call(o, "GetMapVehicle", tf);
                                if (mv != null && (R.Call(mv, "CurrentRelationship") ?? "").ToString() == "Hostile") host++;
                            }
                        }
                        ex = " proc=" + n + " host=" + host + " tasks=" + R.I(R.P(R.F(unit, "_currentEngageTasks"), "Count")) + " |";
                    }
                    catch { }
                    sb.Append(ex); sg.Append(ex);
                }
                var up = (Vector3)R.V(R.V(unit, "transform"), "position");
                if (dict != null)
                    foreach (DictionaryEntry de in dict)
                    {
                        var o = de.Key; var oc = o as Component;
                        sg.Append(' ').Append(UidName(o)).Append(" p").Append(de.Value);
                        sb.Append(' ').Append(UidName(o)).Append(" p").Append(de.Value);
                        if (oc != null) sb.Append(' ').Append(((oc.transform.position - up).magnitude * 0.036285132f).ToString("0")).Append("nm");
                        sb.Append(';');
                    }
                var sig = sg.ToString();
                string[] last;
                if (!_tgtSig.TryGetValue(ai, out last)) { last = new string[1]; _tgtSig.Add(ai, last); }
                if (last[0] == sig) return;
                last[0] = sig;
                Trace("ai targets " + UidName(unit) + ": " + sb);
            }
            catch { }
        }

        // ------------------------------------------------------------------ debug: the other side's vessels
        // Why an AI vessel of the enemy is or is not engaging. The game's admission of the search (AI.GetPossibleTargetsList) for a non-player vessel:
        // a candidate passes when the taskforces are hostile, the doctrine "Auto attack surface" is on (a surface target), and - at every status other
        // than Free - it is a threat within 10 nm, for ShipsOnWeaponsTightCanEngageHostileAircraft answers false to the other side always (it wants
        // IsPlayerObject). The mod's TightAdmit postfix restores the return fire there: an identified hostile within the same 10 nm that is attacking
        // the unit right now (atk=Y) is admitted at Tight. Traced when the line changes, like the player's "ai targets" line.

        static MethodInfo _miIdent; static bool _identLooked;
        static FieldInfo _fiPlayerTf; static bool _playerTfLooked;

        /// <summary>The player's taskforce (SeaPower.Globals._playerTaskforce).</summary>
        static object PlayerTaskforce()
        {
            if (!_playerTfLooked)
            {
                _playerTfLooked = true;
                try { _fiPlayerTf = GameAssemblyStatic().GetType("SeaPower.Globals").GetField("_playerTaskforce", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic); } catch { }
            }
            return _fiPlayerTf == null ? null : _fiPlayerTf.GetValue(null);
        }

        /// <summary>The taskforce is hostile to the player's one (the other side; neutral and friendly AI vessels are not traced).</summary>
        static bool HostileToPlayer(object tf)
        {
            var ptf = PlayerTaskforce();
            return tf != null && ptf != null && !ReferenceEquals(tf, ptf) && (R.Call(tf, "RelationshipTo", ptf) ?? "").ToString() == "Hostile";
        }

        /// <summary>AI.IdentifiedAsHostile(mapVehicle): the contact is identified as hostile on the unit's own plot.</summary>
        static bool IdentifiedAsHostileOf(object ai, object mapVehicle)
        {
            if (mapVehicle == null) return false;
            if (!_identLooked) { _identLooked = true; _miIdent = ai.GetType().GetMethod("IdentifiedAsHostile", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic); }
            if (_miIdent == null) return false;
            try { return R.B(_miIdent.Invoke(ai, new[] { mapVehicle })); } catch { return false; }
        }

        static string MissionTypeOf(object ai)
        {
            try { var rp = R.P(ai, "CurrentMissionType"); return rp == null ? "?" : Convert.ToInt32(R.P(rp, "Value")).ToString(); } catch { return "?"; }
        }

        static float NmBetween(object a, object b)
        {
            var ac = a as Component; var bc = b as Component;
            if (ac == null || bc == null) return -1f;
            return (ac.transform.position - bc.transform.position).magnitude * 0.036285132f;
        }

        /// <summary>Debug: the same picture for a vessel of the other side, with the gates of the game's admission: the contacts (proc), those hostile on the
        /// plot (host), the incoming threats (thr - at Tight a threat within 10 nm is all a non-player vessel is admitted by the game; the mod's attacker
        /// admission adds the contact that attacks the unit), the doctrine "Auto attack surface" (aas), the mission type filter (mt, 0 = none), the engage
        /// tasks, the per-candidate gates (rel = the true relation of the taskforces, id = identified as hostile on the plot, thr = an incoming threat,
        /// in10 = within the 10 nm threat window, atk = the contact is attacking the unit right now) and the target list.</summary>
        static void TraceAiTargets(object ai, object unit)
        {
            try
            {
                if (!R.Is(unit, _tVessel) || !HostileToPlayer(R.V(unit, "_taskforce"))) return;
                var tf = R.V(unit, "_taskforce");
                var threats = R.F(unit, "_threats") as IList;
                int thr = threats == null ? 0 : threats.Count;
                var doc = R.P(R.P(unit, "TacticalDoctrine"), "AutoAttackSurface");
                var list = R.F(ai, "_processedObjects") as IList;
                var up = ((Component)unit).transform.position;
                int det = 0, host = 0, shown = 0;
                var cands = new System.Text.StringBuilder();
                if (list != null)
                    foreach (var o in list)
                    {
                        if (o == null || !R.B(R.Call(o, "isUnit"))) continue;
                        det++;
                        var mv = R.Call(o, "GetMapVehicle", tf);
                        if (mv != null && (R.Call(mv, "CurrentRelationship") ?? "").ToString() == "Hostile") host++;
                        if (shown >= 4) continue;
                        shown++;
                        var otf = R.V(o, "_taskforce");
                        string rel = otf == null || tf == null ? "?" : (R.Call(tf, "RelationshipTo", otf) ?? "").ToString();
                        float nm = NmBetween(unit, o);
                        cands.Append(' ').Append(UidName(o)).Append(" rel=").Append(rel)
                             .Append(" id=").Append(mv == null ? "?" : IdentifiedAsHostileOf(ai, mv) ? "Y" : "N")
                             .Append(" thr=").Append(threats != null && threats.Contains(o) ? "Y" : "N")
                             .Append(" in10=").Append(nm >= 0f && nm <= 10.001f ? "Y" : "N")
                             .Append(" atk=").Append(IsAttacking(o, unit) ? "Y" : "N").Append(' ').Append(nm.ToString("0")).Append("nm;");
                    }
                var sb = new System.Text.StringBuilder(); var sg = new System.Text.StringBuilder();
                sb.Append(R.S(R.F(unit, "_weaponStatus"))).Append(" |"); sg.Append(sb.ToString());
                string ex = " proc=" + det + " host=" + host + " thr=" + thr + (thr > 0 ? "(" + UidName(threats[0]) + ")" : "")
                          + " aas=" + R.B(R.P(doc, "ResolvedValue")) + " mt=" + MissionTypeOf(ai)
                          + " tasks=" + R.I(R.P(R.F(unit, "_currentEngageTasks"), "Count")) + " |" + cands;
                sb.Append(ex); sg.Append(ex);
                var dict = R.F(ai, "_possibleTargetsWithPriorities") as IDictionary;
                if (dict != null)
                    foreach (DictionaryEntry de in dict)
                    {
                        var o = de.Key; var oc = o as Component;
                        sg.Append(' ').Append(UidName(o)).Append(" p").Append(de.Value);
                        sb.Append(' ').Append(UidName(o)).Append(" p").Append(de.Value);
                        if (oc != null) sb.Append(' ').Append(((oc.transform.position - up).magnitude * 0.036285132f).ToString("0")).Append("nm");
                        sb.Append(';');
                    }
                var sig = "side|" + sg;
                string[] last;
                if (!_tgtSig.TryGetValue(ai, out last)) { last = new string[1]; _tgtSig.Add(ai, last); }
                if (last[0] == sig) return;
                last[0] = sig;
                Trace("ai side " + UidName(unit) + ": " + sb);
            }
            catch { }
        }

        /// <summary>Debug: the AI's fixed update of a hostile-side vessel - proves the AI itself is alive and shows why the "ai side" line may stay silent:
        /// the search does not run at Weapons Hold (without a Hold chip the game returns there) or with no usable ammunition at all.</summary>
        static void AiTickPostfix(object __instance)
        {
            try
            {
                if (!_debug) return;
                var unit = R.F(__instance, "_baseObject");
                if (unit == null || R.B(R.P(unit, "IsPlayerObject")) || !R.Is(unit, _tVessel) || !HostileToPlayer(R.V(unit, "_taskforce"))) return;
                int ammo = 0;
                var ammoDict = R.P(unit, "AmmunitionAmountDictionary") as IDictionary;
                if (ammoDict != null) foreach (DictionaryEntry de in ammoDict) if (de.Value is int && (int)de.Value > 0) ammo++;
                string st = R.S(R.F(unit, "_weaponStatus"));
                int tasks = R.I(R.P(R.F(unit, "_currentEngageTasks"), "Count"));
                var sig = "tick|" + st + "|" + ammo + "|" + tasks;
                string[] last;
                if (!_tickSig.TryGetValue(__instance, out last)) { last = new string[1]; _tickSig.Add(__instance, last); }
                if (last[0] == sig) return;
                last[0] = sig;
                Trace("ai tick " + UidName(unit) + ": " + st + " | ammo=" + ammo + " tasks=" + tasks);
            }
            catch { }
        }

        /// <summary>
        /// The game's AI (GetPossibleTargetsList) takes a unit for a target only if the contact is hostile on the plot (IdentifiedAsHostile) AND its true taskforce is
        /// hostile to the ship's (RelationshipTo): a neutral airliner the player marked hostile is passed by - the AI uses what the player cannot know. For the player's
        /// ships the contacts hostile on the plot are added when the unit's auto-engage rules let it engage them.
        /// </summary>
        /// <summary>AutoEngageRules.UnitMayAutoEngage: do the unit's rules let it engage the contact by itself in its weapon status?</summary>
        static bool IsFreeStatus(object unit) { var ws = R.F(unit, "_weaponStatus"); return ws != null && ws.ToString() == "Free"; }

        /// <summary>Release game (doctrine switches): Free - every contact, a surface one only with AutoAttackSurface; Tight - aircraft and helicopters with "On Tight: engage
        /// hostile aircraft", and the contacts of any domain a chip is on against at Tight (the same admission the target search uses), plus the contacts in self-defence -
        /// the player's chips, and since 2.3.0 the rules' own Tight self-defence - when the contact is a threat of the unit (its weapons in flight at it, an aircraft heading
        /// at it, the ship attacking it); Hold - the contacts of the domains a chip is on against at Hold (the search gates of the mod let the unit look for targets then),
        /// the self-defence ones by the same threat test.</summary>
        static bool LegacyMayEngage(object unit, object target)
        {
            var ws = R.F(unit, "_weaponStatus");
            string st = ws == null ? null : ws.ToString();
            bool air = R.B(R.P(target, "IsAirUnit"));
            if (st == "Free") return air || ItemValue(unit, 0);
            int s = StIdx(st);
            if (s == 1)
            {
                var it = TightAirItem(unit);
                if (it != null && R.B(R.P(it, "ResolvedValue")) && (R.Is(target, _tAircraft) || R.Is(target, _tHelicopter))) return true;
            }
            if (s == 1 || s == 2)
            {
                if (ChipAdmitsDomain(unit, target, s)) return true;
                UnitW w;
                if (UnitsW.TryGetValue(unit, out w))
                {
                    int d = TargetDomain(target);
                    if (d != 0)
                    {
                        if (s == 1 && (RuleSdDomMask(unit, w, s) & d) != 0) return IsThreatFor(unit, target);   // the rules' own Tight self-defence (2.3.0): the same threat test
                        if (w.OvSd[s].Count > 0) foreach (var kv in w.OvSd[s]) if ((kv.Value & d) != 0) return IsThreatFor(unit, target);
                    }
                }
            }
            return false;
        }

        static bool MayAutoEngage(object unit, object target)
        {
            if (_legacy) return LegacyMayEngage(unit, target);
            // without the game's rules (not found) the game's own answer is used: no doctrine = Weapons Free only
            if (_miMayEngage == null) return IsFreeStatus(unit);
            try { return (bool)_miMayEngage.Invoke(null, new[] { unit, target }); } catch { return IsFreeStatus(unit); }
        }

        static void PlotHostilePostfix(object __instance)
        {
            try
            {
                var a = Active;
                if (a == null || !Enabled || a._plotHostile == null || !a._plotHostile.Value) return;   // (cheap checks first: this runs for every ship's AI)
                var unit = R.F(__instance, "_baseObject");
                if (unit == null || !R.Is(unit, _tVessel) || !R.B(R.P(unit, "IsPlayerObject"))) return;
                // The game's AI takes a contact only if the player's plot calls it hostile AND its true side is hostile; the contacts hostile on the plot are added here for
                // every weapon status, as far as the unit's auto-engage rules let it engage them (Hold: only what a rule with Always allows).
                var list = R.F(__instance, "_processedObjects") as IList;
                var dict = R.F(__instance, "_possibleTargetsWithPriorities") as IDictionary;
                var tf = R.V(unit, "_taskforce");
                if (list == null || dict == null || tf == null || list.Count == 0) return;
                List<object> add = null;
                foreach (var o in list)
                {
                    if (o == null || dict.Contains(o) || R.B(R.P(o, "IsDestroyed")) || !R.B(R.Call(o, "isUnit"))) continue;
                    if (!MayAutoEngage(unit, o)) continue;
                    var mv = R.Call(o, "GetMapVehicle", tf);
                    if (mv == null || !(R.Call(mv, "CurrentRelationship") ?? "").ToString().Equals("Hostile")) continue;
                    (add ?? (add = new List<object>())).Add(o);
                }
                if (add == null) return;
                foreach (var o in add) dict[o] = R.I(R.Call(unit, "GetEngagePriority", o));
                // the game sorts the list (priority, then distance): sorted again with the added ones, else the order of adding decides
                var up = ((Component)unit).transform.position;
                var pairs = new List<DictionaryEntry>();
                foreach (DictionaryEntry de in dict) pairs.Add(de);
                var sorted = new List<DictionaryEntry>(System.Linq.Enumerable.ThenBy(
                    System.Linq.Enumerable.OrderBy(pairs, de => (int)de.Value),
                    de => { var c = de.Key as Component; return c == null ? 0f : (c.transform.position - up).sqrMagnitude; }));
                var nd = (IDictionary)Activator.CreateInstance(dict.GetType());
                foreach (var de in sorted) nd[de.Key] = de.Value;
                R.SetF(__instance, "_possibleTargetsWithPriorities", nd);
                a.Verbose("plot hostile: " + add.Count + " contact(s) marked hostile added to the targets of " + UidName(unit));
            }
            catch (Exception e) { Trace("plot hostile: " + e.Message); }
        }

        static void FreeAirPostfix(object __instance)
        {
            try
            {
                if (_debug) TraceTargets(__instance);
                var a = Active;
                if (a == null || !Enabled || a._freeAirKnots == null) return;   // (cheap checks first: this runs for every ship's AI)
                var unit = R.F(__instance, "_baseObject");
                if (unit == null || !R.Is(unit, _tVessel) || !FreeAirOn(unit)) return;
                var ws = R.F(unit, "_weaponStatus");
                if (ws == null || ws.ToString() != "Free") return;
                var list = R.F(__instance, "_processedObjects") as IList;
                var dict = R.F(__instance, "_possibleTargetsWithPriorities") as IDictionary;
                var tf = R.V(unit, "_taskforce");
                var uc = unit as Component;
                if (list == null || dict == null || tf == null || uc == null) return;
                float min = a._freeAirKnots.Value, maxNm = a._freeAirNm.Value;
                List<object> add = null;
                foreach (var o in list)
                {
                    var oc = o as Component;
                    if (oc == null || dict.Contains(o) || R.B(R.P(o, "IsDestroyed")) || !R.B(R.P(o, "IsAirUnit")) || !R.B(R.Call(o, "isUnit"))) continue;
                    var mv = R.Call(o, "GetMapVehicle", tf);
                    if (mv == null || !(R.Call(mv, "CurrentRelationship") ?? "").ToString().Equals("Unknown")) continue;
                    var vel = (Vector3)R.P(o, "UnityVelocityVector");
                    if (vel.magnitude / 0.0076554087f < min) continue;
                    var to = uc.transform.position - oc.transform.position;
                    if (to.sqrMagnitude < 1e-6f || to.magnitude * 0.036285132f > maxNm || Vector3.Dot(vel.normalized, to.normalized) < 0.7071f) continue;
                    (add ?? (add = new List<object>())).Add(o);
                }
                if (add == null) return;
                foreach (var o in add) dict[o] = R.I(R.Call(unit, "GetEngagePriority", o));
                a.Verbose("free air: " + add.Count + " unidentified fast aircraft added to the targets of " + UidName(unit));
            }
            catch (Exception e) { Trace("free air: " + e.Message); }
        }
    }
}
