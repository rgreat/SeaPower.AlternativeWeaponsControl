// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;

namespace AlternativeWeaponsControl
{
    public partial class AwcPlugin
    {
        // With the game's option "Require vision to engage" on, an order at an air target is thrown away for good as soon as the target is not seen:
        //  - ObjectBase.HandleEngageTasks, every 5 s: a waiting task whose air target CantSeeAirTarget is removed;
        //  - WeaponSystemLauncher.OnUpdate: a launcher whose search sensors (the guidance of a radio command / semi-active missile) have not seen the target
        //    for 5 s ends its task (EndEngageTask after _asssociatedSensorsAllOnTime).
        // The player's own orders (not automatic, of the player's unit) are kept instead: they wait - the launcher stays ready - and go when the target is seen.
        // They still end as the game ends them otherwise (target destroyed or off the plot, out of ammunition, the player's cease fire). The game's own
        // automatic tasks keep the game's rule (the AI gives them again when it sees the target).
        internal static ConfigEntry<bool> _keepUnseen;
        static MethodInfo _miEndEngage;
        [ThreadStatic] static object _visUnit;

        void HookKeepUnseen(Harmony harmony, Assembly asm)
        {
            const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var tWs = asm.GetType("SeaPower.WeaponSystem");
            var tL = asm.GetType("SeaPower.WeaponSystemLauncher");
            _miEndEngage = tWs == null ? null : tWs.GetMethod("EndEngageTask", inst, null, new[] { typeof(bool) }, null);
            var onUpdate = tL == null ? null : tL.GetMethod("OnUpdate", inst | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (_miEndEngage != null && onUpdate != null)
            {
                try { harmony.Patch(onUpdate, transpiler: Hm("KeepUnseenTranspile")); }
                catch (Exception e) { Warn("patching WeaponSystemLauncher.OnUpdate (orders at unseen targets) failed: " + e.Message); }
            }
            else Warn("WeaponSystem.EndEngageTask / WeaponSystemLauncher.OnUpdate not found: the orders of the player at unseen targets are not kept by the launchers");
            var handle = _tObjectBase == null ? null : _tObjectBase.GetMethod("HandleEngageTasks", inst, null, Type.EmptyTypes, null);
            var cant = _tObjectBase == null ? null : _tObjectBase.GetMethod("CantSeeAirTarget", inst);
            if (handle != null && cant != null)
            {
                PatchOne(harmony, handle, "ObjectBase.HandleEngageTasks", "KeepUnseenHandlePrefix", null, "KeepUnseenHandleFinalizer");
                PatchOne(harmony, cant, "ObjectBase.CantSeeAirTarget", "KeepUnseenCantSeePrefix");
            }
            else Warn("ObjectBase.HandleEngageTasks / CantSeeAirTarget not found: the waiting orders of the player at unseen targets are not kept");
        }

        /// <summary>The EndEngageTask of the launcher's "the search sensors do not see the target" check (the call right after _asssociatedSensorsAllOnTime) goes to KeepUnseenEnd.</summary>
        static IEnumerable<CodeInstruction> KeepUnseenTranspile(IEnumerable<CodeInstruction> ins)
        {
            var l = new List<CodeInstruction>(ins);
            var me = typeof(AwcPlugin).GetMethod("KeepUnseenEnd", BindingFlags.Static | BindingFlags.NonPublic);
            int found = 0;
            for (int i = 0; i < l.Count; i++)
            {
                var f = l[i].operand as FieldInfo;
                if (f == null || f.Name != "_asssociatedSensorsAllOnTime" || l[i].opcode != OpCodes.Ldfld) continue;
                for (int k = i + 1; k < l.Count && k < i + 8; k++)
                {
                    var m = l[k].operand as MethodInfo;
                    if (m == null) continue;
                    if (m.Name == "EndEngageTask" && m.GetParameters().Length == 1) { l[k].opcode = OpCodes.Call; l[k].operand = me; found++; }
                    break;
                }
            }
            if (found != 1) Warn("WeaponSystemLauncher.OnUpdate: the end of an engagement at an unseen target was found " + found + " time(s): " + (found == 0 ? "the orders of the player are not kept there" : "all of them are kept"));
            else Trace("orders at unseen targets: the launchers keep the orders of the player");
            return l;
        }

        static bool KeepUnseenOn() { var a = Active; return a != null && _keepUnseen != null && _keepUnseen.Value; }

        /// <summary>A task the player gave to a unit of his (not an automatic one).</summary>
        static bool PlayersOwnTask(object unit, object task)
        {
            return task != null && unit != null && !R.B(R.F(task, "_isAutoAttack")) && R.B(R.P(unit, "IsPlayerObject"));
        }

        static void KeepUnseenEnd(object ws, bool endAlignment)
        {
            try
            {
                if (KeepUnseenOn() && PlayersOwnTask(R.F(ws, "_baseObject"), R.F(ws, "_takenEngageTask")))
                {
                    R.SetF(ws, "_asssociatedSensorsAllOnTime", -1.0);   // the game asks again in 5 s; the order waits, the launcher stays ready (ReadyUpWhileWaiting follows)
                    if (_debug && TraceDue("unseen" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ws), 10f)) Trace("order kept (target not seen by the launcher's search sensors): " + SamName(ws) + " -> " + UName(R.F(ws, "_targetObject")) + SightDiag(ws));
                    return;
                }
            }
            catch { }
            _miEndEngage.Invoke(ws, new object[] { endAlignment });
        }

        static MethodInfo _miCanSensorsSee;

        /// <summary>Debug: the game's option Require vision to engage, the distance, and for each search sensor of the launcher and each sensor of the unit whether the game
        /// says it sees the target (WeaponSystem.CanSensorsSeeTarget with that one sensor: a radar must be on, working, able to see aircraft and detect the target).</summary>
        static string SightDiag(object ws, object tgt = null)
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                if (tgt == null) tgt = R.F(ws, "_targetObject"); var bo = R.F(ws, "_baseObject");
                sb.Append(" | vision option ").Append(VisionModeName());
                if (tgt != null && bo != null)
                {
                    var d = (UnityEngine.Vector3)R.V(R.V(tgt, "transform"), "position") - (UnityEngine.Vector3)R.V(R.V(bo, "transform"), "position");
                    sb.Append(", ").Append((d.magnitude * NmPerUnit).ToString("0.0")).Append(" nm");
                }
                if (_miCanSensorsSee == null) _miCanSensorsSee = ws.GetType().GetMethod("CanSensorsSeeTarget", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var tSens = _tObjectBase.Assembly.GetType("SeaPower.SensorSystem");
                var ps = _miCanSensorsSee.GetParameters();
                Func<object, string> one = x =>
                {
                    string n = R.S(R.Rv(R.P(x, "DisplayName"))) ?? R.S(R.F(x, "_systemName")) ?? "?";
                    string st = R.B(R.Rv(R.P(x, "Inoperable"))) ? "inoperable" : !R.B(R.Rv(R.P(x, "IsOn"))) ? "off" : "on";
                    string sees = "?";
                    try
                    {
                        var l = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(tSens)); l.Add(x);
                        var args = new object[] { l, tgt, 0f, Activator.CreateInstance(ps[3].ParameterType.IsByRef ? ps[3].ParameterType.GetElementType() : ps[3].ParameterType) };
                        sees = R.B(_miCanSensorsSee.Invoke(ws, args)) ? "sees" : "does not see";
                    }
                    catch (Exception e) { sees = "? " + e.Message; }
                    return n + " (" + x.GetType().Name.Replace("SensorSystem", "") + ", " + st + ", " + sees + ")";
                };
                var srch = R.F(R.F(ws, "_vwp"), "_associatedSearchSensors") as IList;
                sb.Append(" | search sensors of the launcher:");
                if (srch == null || srch.Count == 0) sb.Append(" none");
                else foreach (var x in srch) if (x != null) sb.Append(' ').Append(one(x)).Append(';');
                var all = R.F(R.F(bo, "_obp"), "_sensorSystems") as IList;
                sb.Append(" | sensors of the unit:");
                if (all != null) foreach (var x in all) if (x != null) sb.Append(' ').Append(one(x)).Append(';');
            }
            catch (Exception e) { sb.Append(" | sight diag: ").Append(e.Message); }
            return sb.ToString();
        }

        static string VisionModeName() { int m = VisionModeOf(); return m == 0 ? "None" : m == 1 ? "Any sensor" : m == 2 ? "Associated sensors" : "?"; }

        static void KeepUnseenHandlePrefix(object __instance, out object __state) { __state = _visUnit; _visUnit = __instance; }
        static Exception KeepUnseenHandleFinalizer(Exception __exception, object __state) { _visUnit = __state; return __exception; }

        /// <summary>In HandleEngageTasks: the air target of an order of the player counts as seen (the order is not thrown away; the game still checks all the rest).</summary>
        static bool KeepUnseenCantSeePrefix(object __instance, object targetObject, ref bool __result)
        {
            try
            {
                if (_visUnit == null || !ReferenceEquals(_visUnit, __instance) || targetObject == null || !KeepUnseenOn() || !R.B(R.P(__instance, "IsPlayerObject"))) return true;
                var tasks = R.F(__instance, "_currentEngageTasks") as IList;
                if (tasks == null) return true;
                foreach (var t in tasks)
                    if (t != null && ReferenceEquals(R.F(t, "_targetObject"), targetObject) && !R.B(R.F(t, "_isAutoAttack")))
                    {
                        if (_debug) TraceLimited("unseenT" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t), 10f, "order kept (target not seen): " + UName(__instance) + " " + R.S(R.F(t, "_ammoId")) + " -> " + UName(targetObject));
                        __result = false; return false;
                    }
            }
            catch { }
            return true;
        }
    }
}
