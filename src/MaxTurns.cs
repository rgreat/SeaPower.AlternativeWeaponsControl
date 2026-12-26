// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Reflection;
using HarmonyLib;

namespace AlternativeWeaponsControl
{
    public partial class AwcPlugin
    {
        // "Max maneuverability" (the Weapons tab, next to Strict EMCON, fixed-wing aircraft only).
        // The game's flight models, and what the switch lifts on each of them:
        //
        // 1. The release and the first beta (the doctrine turns): the unit's own Standing Orders values
        //    "Aircraft turns out of combat" and "Aircraft turns in combat" (TacticalDoctrine.AircraftTurnsOutOfCombat /
        //    AircraftTurnsInCombat) are overridden with Max rate; pressing again restores what the unit had (its own
        //    value or the inheritance). The physics of that model also caps a transit turn (FixedWingFlightPhysics.
        //    TransitTurnLimit) and its bank (MaxRollForHeading): while the switch is on the limit of a transit turn is
        //    the most the aircraft has (BleedTurnHorizontalLimit), the sustained / energy limited combat turns are freed
        //    (SustainedTurnsOnly / EnergyLimitedTurns), and the route turn bank is uncapped.
        // 2. The reworked beta flight model (the doctrine turn options and all the limits above are gone): a turn is
        //    commanded with the full load factor already, but the G of the command is capped by the G the aircraft's max
        //    pitch rate gives at its speed (turnSpeed.x * rad * Velocity / 9.81) - well under _maxG below the corner
        //    speed - and the commanded bank is scaled down by the aircraft's MaxRollForHeading ini key. While the switch
        //    is on and above the chosen minimum speed (the arrow menu) the pitch rate cap is lifted to the airframe's
        //    full load factor for the turn command, so the commanded bank asks the steep bank of the true turn (the
        //    max-roll raise of the earlier builds is gone: pass 4 never raises the max bank on any model).
        // 3. The hybrid build (the owner's beta of 24.12): the old names are back (TransitTurnLimit, the doctrine, the
        //    _routeTurn* fields, _nCmd) beside the reworked command math. The end-to-end reading of the traces (.2146
        //    and 20261223.2309) settled the split of the two layers: the DELIVERED G of a turn comes from the old
        //    law's own command _nCmd - it flies a LEVEL turn at that load factor, the bank follows as its Atan pair
        //    (nCmd 7.7 -> GLoad 7.3 with 268 -> 224 m/s of bleed when the route itself demanded it; stock cruise turns
        //    nCmd 2.5-3.3, GLoad 1/cos(68 deg) = 2.6, altitude held) - while the reworked math only steers the
        //    attitude on top. The bank lifts of the earlier passes died on exactly that: pushing the bank past the
        //    game's command moved the attitude, not the command, so the G stayed at the gentle level pair while the
        //    steep bank starved the vertical - the sharp altitude loss the owner saw (bank 79-83, GLoad 2.5-3.3,
        //    -300 m in 20 s) and ordered removed ("убрать повышение максимального крена"). Pass 4 lifts the COMMAND:
        //    (a) the pitch-rate cap lift stays (the reworked math caps its G command by the rate: turnSpeed.x * rad *
        //        Velocity / 9.81 - the full-load bank needs the full-G rate there), held for the whole tick
        //        (FlyControlRates clamps the actual pitch rate by the same turnSpeed.x);
        //    (b) NCmdLift: while the game itself commands a real turn (its DesiredBankAngle past 20 deg - cruise and
        //        climb-out keep 0-16), not below the chosen minimum speed, the _nCmd command is lifted to the
        //        airframe's full load factor. The level-turn law then delivers 1 / cos(bank) G with the vertical at
        //        1 G (no sink), the bank follows the G (the Atan pairing - the mod never raises the max bank), and
        //        the speed bleed follows the G. If a trace still shows loadG far under nCmd, the consumer of the
        //        command is the next hook (the write may need to sit on the consumer, not the field).
        //
        // Pass 5 (the owner's report: the speed floors of the menu were far too high for a fast airframe - they were
        // multiples of its corner speed, around 500-780 kt for a MiG-21 - and the speed was gone in seconds of hard
        // turning):
        //   (c) the speed floor is no longer a multiple of the corner speed. It is
        //           V = stall speed + (ordered speed - stall speed) x D,   D = 0.2 / 0.4 / 0.6 / 0.8
        //       for the four levels (minimum / low / optimal / high). The ordered speed is the unit's SpeedCommand
        //       (the game's ISpeedCommand: its CommandSpeedInKnots carries the speed orders of the player and the AI);
        //       where there is none (no speed order) the speed the aircraft flies now is used.
        //   (d) a bleed-rate limiter (BleedFactor): while the aircraft loses speed faster than Aircraft/TurnBleedRateMax
        //       (m/s per second, 5 by default) the lifted command / rate / limit is scaled back by the share of the
        //       excess, so the extra maneuverability costs its speed gradually instead of dumping it in seconds, and
        //       the turn keeps pulling as hard as that loss allows. Without the extra maneuverability nothing is scaled.
        //
        // Pass 6 (the owner's report on 20261224.0027: the menu floors changed on their own - "постоянно меняются,
        // причем до каких-то очень мелких значений" - and TurnBleedRateMax read as ignored, the speed still dumped):
        //   (e) the ordered speed is FROZEN between the player's speed orders. The trace + decompile settled it:
        //       aircraft telegraph / Mach orders leave SpeedCommand.CommandSpeedInKnots = NaN (the demand lives in
        //       SpeedInKnots / SpeedInMach, which the game recomputes from the speed of sound EVERY tick), and with
        //       no order the game writes the CURRENT speed into CommandSpeedInKnots - so the pass-5 read either fell
        //       back to the current velocity or followed that per-tick value, and the floors sank with the speed of
        //       the turn itself. Now the demand is read once per order (SpeedState.GetDemandedSpeedInKnots covers
        //       every kind) and cached with the ORDER'S IDENTITY (the game's SpeedRequest: kind + value + telegraph
        //       step); the cache refreshes only when that identity changes - i.e. a new speed order was issued.
        //       No order at all: the first speed seen, frozen until an order appears.
        //   (f) the bleed limiter's sampler advanced its clock on EVERY call (several per physics tick), so its
        //       window never reached the 0.05 s threshold and the loss was never measured (the trace: loss=-,
        //       bf=1.00 through the whole dump of 311 -> 57 m/s in 20 s) - TurnBleedRateMax had nothing to limit.
        //       The sampler now takes a sample on a fixed 0.1 s cadence (the clock advances only when a sample is
        //       taken), the smoothing and the limiter law are kept; the rate diag names the live speed floor too.
        //
        // Pass 7 (the owner: the limit in absolute m/s per second fits the fast jets and the slow props poorly -
        // "BleedRateMax у нас задается в абсолютных числах, что плохо из-за разных скоростей разных самолетов"):
        //   (g) TurnBleedRateMax is a PERCENT of the aircraft's current speed per second now: the same
        //       setting scales with the airframe - a MiG-21 at 300 m/s may bleed 15 m/s/s at 5 %, a slow turboprop
        //       at 120 m/s only 6 - and the allowed loss shrinks with the speed itself, so the last knots of a turn
        //       are spent as gently as the first hundreds. A value of 100 or more disables the limit (as documented).
        //
        // Pass 8 (the owner: "1. BleedRateMax = 2% по умолчанию. 2. скорость для Min/Low/Optimal/High не меняется
        // при смене целевой скорости самолета (той что задается в меню игры Loiter/Cruise/Max/Afterburner)"):
        //   (h) the bleed limit's default is 2 % per second (was 5).
        //   (i) the set speed the floors are built on is FROZEN ONCE per aircraft now: the first usable reading
        //       (an order's demand, a real commanded speed, or the speed the aircraft flies at) stays for the whole
        //       mission, and a new speed order - the game menu's Loiter / Cruise / Max / Afterburner included -
        //       does NOT move the menu floors any more. The floors follow nothing but the stall speed; a fresh
        //       reading happens only while nothing usable has been read yet (the pass-6 reading logic kept as is).
        //
        // The button and the G box are hidden where neither model is found. The switch and the minimum speed are saved
        // with the unit (the four-value form keeps the release's doctrine backup, the one-value form is the reworked
        // model's switch alone).
        const int TurnMaxRate = 2;

        /// <summary>Only where the game has one of the flight models the switch works through; elsewhere the button and the G box are hidden.</summary>
        static bool CanMaxTurns(object unit)
        {
            if (_legacy || _tAircraft == null || unit == null || !R.Is(unit, _tAircraft)) return false;
            if (_tFwPhys != null)
            {   // the pitch-rate lift serves this controller (the reworked model and the hybrid of it:
                // a fixed-wing aircraft in flight - the helicopter's controller is a different class)
                try { var mc = R.P(unit, "Motioncontroller"); if (mc != null && _tFwPhys.IsInstanceOfType(mc)) return true; } catch { }
            }
            if (_miBleedLimit == null) return false;
            try { return TurnOptions(unit) != null; } catch { return false; }
        }

        static object[] TurnOptions(object unit)
        {
            var d = R.P(unit, "TacticalDoctrine");
            var a = R.P(d, "AircraftTurnsOutOfCombat"); var b = R.P(d, "AircraftTurnsInCombat");
            return a == null || b == null ? null : new[] { a, b };
        }

        static bool _maxTurnsAny;   // some unit has the switch on: the physics hooks do nothing otherwise (they run every tick)
        static bool _newTurnsPhysics;   // the reworked beta flight model (the doctrine turn options are gone there)
        static Type _tFwPhys;   // FixedWingFlightPhysics of the reworked model

        /// <summary>The load factor of the aircraft now (the game's GLoad of its motion controller: + pulls up, - pushes down).</summary>
        static bool CurrentG(object unit, out float g)
        {
            g = 0f;
            try { var mc = R.P(unit, "Motioncontroller"); var v = mc == null ? null : R.P(mc, "GLoad"); if (v == null) return false; g = Convert.ToSingle(v); return true; }
            catch { return false; }
        }

        static bool MaxTurnsActive(object unit) { UnitW w; return unit != null && UnitsW.TryGetValue(unit, out w) && w.MaxTurns; }

        void HookMaxTurns(Harmony harmony, Assembly asm)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var t = asm.GetType("SeaPower.FixedWingFlightPhysics");
            if (t == null) { Warn("Max maneuverability: FixedWingFlightPhysics not found: the button stays hidden"); return; }
            var mr = t.GetProperty("MaxRollForHeading", all);
            var mrGet = mr == null ? null : mr.GetGetMethod(true);
            var ap = t.GetMethod("ApplyQuaternionControlInput", all);
            bool rateLift = false, oldModel = false;
            // 1. The pitch-rate turn cap - the reworked model's math, probed by name and any signature (a rebuilt beta
            // changed the parameter list only): the switch lifts it for the turn command.
            _miTurnSpeed = t.GetField("turnSpeed", all) ?? (System.Reflection.MemberInfo)t.GetProperty("turnSpeed", all);
            if (ap != null && _miTurnSpeed != null)
            {
                _tFwPhys = t; _newTurnsPhysics = true;
                harmony.Patch(ap, prefix: Hm("MaxTurnRatePrefix"), postfix: Hm("MaxTurnRatePostfix"));
                Trace("Max maneuverability: the pitch-rate turn cap patched");
                rateLift = true;
            }
            // 2. The older doctrine / TransitTurnLimit model - lifted wherever it exists: a hybrid build (the old names
            // kept beside the reworked math) gets both lifts side by side.
            var lim = t.GetMethod("TransitTurnLimit", all, null, new[] { typeof(float) }, null);
            if (lim != null && t.GetMethod("BleedTurnHorizontalLimit", all, null, new[] { typeof(float) }, null) != null && t.GetProperty("_aircraft", all) != null)
            {
                _miBleedLimit = t.GetMethod("BleedTurnHorizontalLimit", all, null, new[] { typeof(float) }, null);
                harmony.Patch(lim, postfix: Hm("MaxTurnLimitPostfix"));
                Trace("Max maneuverability: TransitTurnLimit patched");
                // In combat the physics does not use the Standing Orders limit: it turns with all the load factor, except when the state asks for sustained turns only
                // (surface attack) or energy limited turns (missile evasion). A unit with the switch on is freed from both.
                if (ap == null || t.GetField("SustainedTurnsOnly", all) == null || t.GetField("EnergyLimitedTurns", all) == null)
                { Warn("Max maneuverability: ApplyQuaternionControlInput / SustainedTurnsOnly not found: combat turns stay as the game has them"); }
                else
                {
                    _fiSustained = t.GetField("SustainedTurnsOnly", all); _fiEnergy = t.GetField("EnergyLimitedTurns", all);
                    harmony.Patch(ap, prefix: Hm("MaxTurnCombatPrefix"));
                }
                _miCorner = t.GetMethod("CornerSpeed", all); _miEnergyRate = t.GetMethod("EnergyTurnRateSpeed", all);
                if (_miCorner == null || _miEnergyRate == null) Warn("Max maneuverability: CornerSpeed / EnergyTurnRateSpeed not found: the speed floor follows the pitch rate");
                _miTransitLim = lim; _miAvailLf = t.GetMethod("AvailableLoadFactor", all);
                oldModel = true;
                if (!rateLift)
                {   // The route turn limit is tan(bank) with the bank capped by the aircraft's MaxRollForHeading (50 deg for an A-4: 1.2 G horizontal, even if 7 G are available).
                    if (mrGet != null) { harmony.Patch(mrGet, postfix: Hm("MaxRollPostfix")); Trace("Max maneuverability: MaxRollForHeading patched"); }
                    else Warn("Max maneuverability: MaxRollForHeading not found: the bank of route turns stays capped");
                }
                Trace("Max maneuverability: combat turn limits patched");
            }
            if (!rateLift && !oldModel)
            { Warn("Max maneuverability: no known flight model of the aircraft turn limits: the button stays hidden"); return; }
            // The turn-command lift (pass 4): the old law's command field. The hybrid kept it beside the reworked
            // math; a pure reworked model has none (its own law commands the full G already - the rate lift serves it).
            _miNCmd = (System.Reflection.MemberInfo)t.GetField("_nCmd", all) ?? t.GetProperty("_nCmd", all);
            if (_miNCmd != null) Trace("Max maneuverability: the turn-command lift ready (_nCmd)");
            else if (oldModel) Warn("Max maneuverability: _nCmd not found: the turn-command lift is out");
            // The diagnostics: the old-fields line where the old model exists (also beside the rate lift in a hybrid),
            // the rate line lives in MaxTurnRatePostfix.
            if (oldModel && _fiSustained != null && ap != null) harmony.Patch(ap, postfix: Hm("MaxTurnDiagPostfix"));
        }

        static FieldInfo _fiSustained, _fiEnergy;
        static System.Reflection.MemberInfo _miTurnSpeed;   // turnSpeed: a field in the reworked model, maybe a property elsewhere
        static System.Reflection.MemberInfo _miNCmd;        // _nCmd: the old law's turn command (a field in the hybrid)
        static MethodInfo _miCorner, _miEnergyRate;

        /// <summary>The stock pitch rate of the controller now: the lift of a unit with the switch on is held right on turnSpeed.x, so the readers of the stock value
        /// (the corner speed of the speed floor, the pitchG diagnostics) take the stored original - otherwise the lifted rate would raise the corner speed and close
        /// the very speed floor the lift stands on.</summary>
        static float StockRateX(object phys)
        {
            float x = TurnSpeedOf(phys).x;
            RateBox b;
            if (_rateBox.TryGetValue(phys, out b) && b.Lifted && x > b.X + 0.01f) return b.X;
            return x;
        }

        static UnityEngine.Vector3 TurnSpeedOf(object phys)
        {
            return _miTurnSpeed is FieldInfo f ? (UnityEngine.Vector3)f.GetValue(phys) : (UnityEngine.Vector3)((PropertyInfo)_miTurnSpeed).GetValue(phys, null);
        }

        static void SetTurnSpeedOf(object phys, UnityEngine.Vector3 v)
        {
            if (_miTurnSpeed is FieldInfo f) f.SetValue(phys, v); else ((PropertyInfo)_miTurnSpeed).SetValue(phys, v, null);
        }

        /// <summary>The full load factor the airframe turns with now: EffectiveMaxG, else _maxG x the crew's turn efficiency.</summary>
        static float FullGOf(object phys)
        {
            var g = R.P(phys, "EffectiveMaxG");
            if (g == null)
            {
                float e = R.Fl(R.P(phys, "TurnEfficiency"));
                if (e <= 0.01f) e = 1f;
                g = e * R.Fl(R.V(R.V(phys, "_aircraftParameters"), "_maxG"));
            }
            return R.Fl(g);
        }

        /// <summary>How much of the ordered speed above the stall each level keeps as the speed floor:
        /// V = stall speed + (ordered speed - stall speed) x D - minimum / low / optimal / high (the owner's pass 5:
        /// the old corner-speed multiples were far too high for a fast airframe).</summary>
        static readonly float[] TurnsFloorD = { 0.2f, 0.4f, 0.6f, 0.8f };

        /// <summary>The stall speed of the aircraft in m/s (the old model's controller property, or the aircraft parameters
        /// of the reworked one - those carry knots).</summary>
        static float StallSpeedMs(object mc)
        {
            var p = R.P(mc, "StallSpeed");
            if (p != null) return Convert.ToSingle(p);   // the old property is in m/s
            var par = R.P(mc, "_aircraftParameters");
            return Convert.ToSingle(R.P(par, "_stallSpeed")) * 0.514444f;
        }

        /// <summary>The per-unit memory of the set speed the floors are built on (pass 8): the speed itself in m/s,
        /// read ONCE - the first usable value (the demand of the order the aircraft carries, a real commanded
        /// speed, or the speed it flies at) stays for the whole mission. Kind / Value / Step describe what that
        /// first reading was; nothing refreshes them any more.</summary>
        sealed class SpeedMemo { public bool Has; public object Kind; public float Value = float.NaN; public int Step = int.MinValue; public float SetMs = -1f; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, SpeedMemo> _speedMemo = new System.Runtime.CompilerServices.ConditionalWeakTable<object, SpeedMemo>();

        /// <summary>The set speed of the aircraft in m/s the floors are built on, FROZEN ONCE (pass 8; pass 6 froze
        /// it between orders only): the first usable reading - the demand of the order the aircraft carries, a real
        /// commanded speed, or the speed it flies at - stays for the whole mission, and a new speed order (the game
        /// menu's Loiter / Cruise / Max / Afterburner included) does NOT move the menu floors any more (the owner:
        /// "скорость для Min/Low/Optimal/High не меняется при смене целевой скорости самолета"). The reading
        /// machinery is the pass-6 one: SpeedCommand.CommandSpeedInKnots is unreliable for aircraft (telegraph /
        /// Mach orders leave it NaN, with no order the game writes the CURRENT speed there), so the demand goes
        /// through SpeedState's own GetDemandedSpeedInKnots (SpeedInKnots as the fallback where the hybrid moved
        /// it). Fresh readings happen only while nothing usable has been read yet; on a total failure the current
        /// velocity answers without caching.</summary>
        static float SetSpeedMs(object unit, object phys)
        {
            var memo = _speedMemo.GetOrCreateValue(unit);
            try
            {
                if (memo.Has && memo.SetMs > 0f) return memo.SetMs;   // pass 8: the first reading wins, frozen for the mission
                float now = Convert.ToSingle(R.P(phys, "Velocity"));
                var sc = R.P(unit, "SpeedCommand");
                var req = sc == null ? null : R.V(sc, "_request");
                if (req == null)
                {   // no order (or the hybrid moved the request field): a commanded speed where CommandSpeedInKnots
                    // carries one after all, else the speed now - frozen either way
                    float kt = R.Fl(R.P(sc, "CommandSpeedInKnots"));
                    if (kt > 10f)
                    {
                        if (!memo.Has || memo.Kind != null || memo.SetMs <= 0f)
                        { memo.Has = true; memo.Kind = null; memo.Value = kt; memo.Step = 0; memo.SetMs = kt * 0.514444f; }
                        return memo.SetMs;
                    }
                    if (!memo.Has || memo.Kind != null || memo.SetMs <= 0f)
                    { memo.Has = true; memo.Kind = null; memo.Value = float.NaN; memo.Step = int.MinValue; memo.SetMs = now; }
                    return memo.SetMs;
                }
                object kind = R.V(req, "Kind");
                float val = R.Fl(R.V(req, "Value"));
                int step = R.I(R.V(req, "Step"));
                bool same = memo.Has && Equals(kind, memo.Kind) && step == memo.Step
                    && (float.IsNaN(val) ? float.IsNaN(memo.Value) : Math.Abs(val - memo.Value) < 0.001f);
                if (same && memo.SetMs > 0f) return memo.SetMs;
                float ktd;
                try { ktd = R.Fl(R.Call(sc, "GetDemandedSpeedInKnots", unit)); }
                catch { ktd = R.Fl(R.P(sc, "SpeedInKnots")); }
                if (float.IsNaN(ktd)) ktd = 0f;
                if (ktd > 10f)
                {   // a real order with its demand: cache it - frozen for the mission, new orders do not refresh it
                    if (!memo.Has || memo.SetMs <= 0f)
                    { memo.Has = true; memo.Kind = kind; memo.Value = val; memo.Step = step; memo.SetMs = ktd * 0.514444f; }
                    return memo.SetMs;
                }
                // an order the game has not filled in yet (None / Zero, or the demand not built this tick): nothing
                // cached - retried until it carries a speed, the speed now meanwhile (never cached: a turn must not
                // bake its own speed in)
                return now;
            }
            catch { return Convert.ToSingle(R.P(phys, "Velocity")); }
        }

        /// <summary>The speed floor of a level in m/s: stall + (ordered speed - stall) x D; false when the stall speed is not known.</summary>
        static bool TurnsFloorMs(object unit, object phys, int level, out float floor)
        {
            floor = 0f;
            try
            {
                if (level < 0 || level >= TurnsFloorD.Length) return false;
                var mc = R.P(unit, "Motioncontroller");
                float stall = StallSpeedMs(mc);
                if (stall <= 1f) return false;
                float set = SetSpeedMs(unit, phys);
                if (set < stall) set = stall;
                floor = stall + (set - stall) * TurnsFloorD[level];
                return true;
            }
            catch { return false; }
        }

        /// <summary>The speed floors of the four levels in knots for the unit as it flies now (the ordered speed and the stall
        /// depend on the aircraft's orders); false if not known.</summary>
        static bool TurnsFloorsKt(object unit, out float[] kt)
        {
            kt = new float[4];
            try
            {
                var mc = R.P(unit, "Motioncontroller");
                if (StallSpeedMs(mc) <= 1f) return false;
                for (int i = 0; i < 4; i++)
                    if (!TurnsFloorMs(unit, mc, i, out float f)) return false;
                    else kt[i] = f * 1.943844f;
                return true;
            }
            catch { return false; }
        }

        /// <summary>The corner speed of the airframe (m/s): the old model's CornerSpeed / EnergyTurnRateSpeed, or the speed where the max pitch rate
        /// gives the full load factor (the reworked model caps its turn G by exactly that pair). Kept for the diagnostics.</summary>
        static float CornerSpeedMs(object phys)
        {
            try
            {
                if (phys == null) return 0f;
                if (_miCorner != null && _miEnergyRate != null && _miCorner.DeclaringType.IsInstanceOfType(phys))
                    return Math.Max(Convert.ToSingle(_miCorner.Invoke(phys, null)), Convert.ToSingle(_miEnergyRate.Invoke(phys, null)));
                if (_miTurnSpeed == null) return 0f;
                float x = StockRateX(phys);
                if (x <= 0.01f) return 0f;
                float full = FullGOf(phys);
                return full * 9.81f / (0.0174532925f * x);
            }
            catch { return 0f; }
        }

        static int TurnsLevel(object unit) { UnitW w; return unit != null && UnitsW.TryGetValue(unit, out w) ? w.TurnsLevel : 2; }

        static void SetTurnsLevel(object unit, int level)
        {
            if (unit == null || level < 0 || level > 3) return;
            W(unit).TurnsLevel = level;
            Trace("max maneuverability speed floor: " + UName(unit) + " level " + level + " (" + TurnsFloorD[level].ToString("0.00") + " of the ordered speed above the stall)");
        }

        sealed class ShareBox { public int Frame = -1; public float V = 1f; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, ShareBox> _shareBox = new System.Runtime.CompilerServices.ConditionalWeakTable<object, ShareBox>();

        /// <summary>The share is asked several times per physics step (the turn limit, the bank cap, the rate prefix): worked out once per frame for an aircraft (the speed changes slowly).</summary>
        static float HardShare(object phys)
        {
            var b = _shareBox.GetOrCreateValue(phys);
            int fr = UnityEngine.Time.frameCount;
            if (b.Frame == fr) return b.V;
            b.V = HardShareCalc(phys); b.Frame = fr;
            return b.V;
        }

        /// <summary>How much of the extra maneuverability a unit with the switch on may use at its speed (0..1): none at or under its chosen
        /// speed floor (stall + (ordered speed - stall) x D), all of it 15 % above. Without the floor's share an aircraft pulls hard turns
        /// until it can hardly keep level flight.</summary>
        static float HardShareCalc(object phys)
        {
            try
            {
                var ac = R.P(phys, "_aircraft");
                float v = Convert.ToSingle(R.P(phys, "Velocity"));
                if (!TurnsFloorMs(ac, phys, TurnsLevel(ac), out float f)) return 1f;   // no stall speed known: no floor
                if (f <= 1f) return 1f;
                return Math.Max(0f, Math.Min(1f, (v - f) / (0.15f * f)));
            }
            catch { return 1f; }
        }

        /// <summary>The bank cap of a route turn lifted for a unit with the switch on - the OLDER model only (the release
        /// game: the route turn limit is tan(bank) with the bank capped by the aircraft's MaxRollForHeading, 50 deg for
        /// an A-4: 1.2 G horizontal even if 7 G are available). The hybrid and the reworked model get NO max-roll raise
        /// any more (pass 4): the delivered G follows the command there, and a bank past the command starves the vertical.</summary>
        static void MaxRollPostfix(object __instance, ref float __result)
        {
            if (!_maxTurnsAny || __result >= 89f) return;
            try { if (MaxTurnsActive(R.P(__instance, "_aircraft"))) __result += (89f - __result) * HardShare(__instance) * BleedFactor(__instance); } catch { }
        }
        static MethodInfo _miTransitLim, _miAvailLf;

        /// <summary>The per-call state of the reworked model's rate lift: the original turnSpeed.x, restored when the lift no longer holds (the stock rate is what the speed floor reads),
        /// and the turn-command lift's stock _nCmd of the engagement, restored when the lift lets go. LastV / LastT / Loss / BFactor are the bleed-rate limiter's
        /// own book (pass 5; the sampler runs on a fixed 0.1 s cadence since pass 6).</summary>
        sealed class RateBox { public float X; public bool Lifted; public bool Keep; public int KeepFrame = -1; public float NCmd0; public bool NCmdOn;
                                public float LastV; public double LastT = -1.0; public float Loss; public bool LossSeen; public float BFactor = 1f; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, RateBox> _rateBox = new System.Runtime.CompilerServices.ConditionalWeakTable<object, RateBox>();

        /// <summary>Pass 5/6. How much of the lifted command / rate / limit is kept now (0.15..1) while the aircraft loses speed:
        /// all of it as long as the loss stays within Aircraft/TurnBleedRateMax (% of the current speed per second,
        /// 2 by default), then the share of the excess - so a hard turn bleeds its speed gradually instead of dumping
        /// it in seconds, and the allowed loss scales with the airframe's speed. The loss is
        /// sampled on a fixed 0.1 s cadence (pass 6: the clock used to advance on every call - several per physics tick -
        /// so the window never reached the threshold and the loss was never seen: the limiter stood at 1.0 and
        /// TurnBleedRateMax read as ignored), smoothed over a few samples; the factor follows a little slower still, so
        /// the command does not oscillate. Nothing is counted outside the lifts (no loss without the extra
        /// maneuverability), a falling-loss or accelerating aircraft gets its full lift back at once.</summary>
        static float BleedFactor(object phys)
        {
            var box = _rateBox.GetOrCreateValue(phys);
            try
            {
                float v = Convert.ToSingle(R.P(phys, "Velocity"));
                double t = UnityEngine.Time.time;
                if (box.LastT < 0 || box.LastV <= 1f || v <= 1f)
                {   // not flying (or the sampler just started): wait for a window, drop the seen loss
                    box.LastV = v; box.LastT = t;
                    if (v <= 1f) { box.Loss = 0f; box.LossSeen = false; }
                    return box.BFactor;
                }
                double dt = t - box.LastT;
                if (dt >= 0.1)
                {
                    float loss = (float)((box.LastV - v) / Math.Min(dt, 2.0));
                    box.Loss = box.LossSeen ? box.Loss + (loss - box.Loss) * 0.35f : loss;
                    box.LossSeen = true;
                    // pass 7/8: the limit is % of the CURRENT speed per second (2 by default); 100 or more means no limit
                    float pct = _inst == null || _inst._turnBleedMax == null ? 2f : Math.Max(0.5f, _inst._turnBleedMax.Value);
                    float max = pct >= 100f ? float.MaxValue : v * pct * 0.01f;
                    float tgt = box.Loss <= max ? 1f : Math.Max(0.15f, max / box.Loss);
                    box.BFactor += (tgt - box.BFactor) * 0.25f;
                    if (_debug && tgt < 1f && TraceDue("maxturnb" + UName(R.P(phys, "_aircraft")), 5f))
                        Trace("max maneuverability bleed: " + UName(R.P(phys, "_aircraft")) + " loss " + box.Loss.ToString("0.0") + " m/s/s -> factor " + box.BFactor.ToString("0.00") + " (v=" + v.ToString("0") + " m/s)");
                    box.LastV = v; box.LastT = t;   // the clock advances only when a sample is taken
                }
            }
            catch { }
            return box.BFactor;
        }

        /// <summary>The reworked model: the G of a turn command is capped by the G the aircraft's max pitch rate gives at its speed (well under _maxG below the corner speed).
        /// For a unit with the switch on, above its chosen minimum speed, the cap is lifted to the airframe's full load factor and the lift STAYS for the whole
        /// physics tick (FlyControlRates clamps the actual pitch rate by the same turnSpeed.x - the old restore before it threw the lift away).</summary>
        static void MaxTurnRatePrefix(object __instance)
        {
            if (!_maxTurnsAny) return;
            try
            {
                var ac = R.P(__instance, "_aircraft");
                if (!MaxTurnsActive(ac)) return;
                var ts = TurnSpeedOf(__instance);
                float v = Convert.ToSingle(R.P(__instance, "Velocity"));
                if (v < 1f || ts.x <= 0.01f) return;
                float full = FullGOf(__instance);
                if (full <= 0.1f) return;
                float need = full * 9.81f / (0.0174532925f * v);   // the pitch rate that gives the full load factor at this speed
                float share = HardShare(__instance);
                var box = _rateBox.GetOrCreateValue(__instance);
                box.Keep = share > 0f;   // the lifted rate stays through the tick (the postfix drops it when false)
                if (box.Keep) box.KeepFrame = UnityEngine.Time.frameCount;
                if (need <= ts.x) return;
                if (share <= 0f) return;
                if (!box.Lifted) { box.X = ts.x; box.Lifted = true; }   // the stock rate, stored once
                ts.x += (need - ts.x) * share * BleedFactor(__instance);
                SetTurnSpeedOf(__instance, ts);
                if (_debug && TraceDue("maxturnl" + UName(ac), 20f)) Trace("max maneuverability: " + UName(ac) + " pitch rate cap lifted " + box.X.ToString("0.0") + " -> " + ts.x.ToString("0.0") + " deg/s (v=" + v.ToString("0") + " m/s, full " + full.ToString("0.0") + " G)");
            }
            catch (Exception e) { TraceLimited("maxturnP", 60f, "max maneuverability rate: " + e.Message); }
        }

        /// <summary>The stock turnSpeed.x is put back when the lift no longer holds this tick (the switch off, the speed floor, a landing); the lifted rate is left for
        /// FlyControlRates and the rest of the tick while it holds. Then the turn-command lift and the diagnostics of a unit with the switch on (every 2 s).</summary>
        static void MaxTurnRatePostfix(object __instance)
        {
            if (!_maxTurnsAny) return;
            try
            {
                RateBox box;
                if (_rateBox.TryGetValue(__instance, out box) && box.Lifted
                    && (!box.Keep || box.KeepFrame != UnityEngine.Time.frameCount))   // not lifted this tick any more: put the stock rate back
                {
                    var ts0 = TurnSpeedOf(__instance);
                    ts0.x = box.X;
                    SetTurnSpeedOf(__instance, ts0);
                    box.Lifted = false;
                }
            }
            catch { }
            NCmdLift(__instance);
            if (!_debug) return;
            try
            {
                var ac = R.P(__instance, "_aircraft");
                if (!MaxTurnsActive(ac)) return;
                if (!TraceDue("maxturnr" + UName(ac), 2f)) return;
                float v = Convert.ToSingle(R.P(__instance, "Velocity"));
                RateBox b = null;
                _rateBox.TryGetValue(__instance, out b);
                float stock = b != null && b.Lifted ? b.X : TurnSpeedOf(__instance).x;   // the stock rate: what the pitch-rate G cap is built on
                float pitchG = stock * 0.0174532925f * v / 9.81f;   // the G the stock pitch rate gives now
                RateBox bb;
                _rateBox.TryGetValue(__instance, out bb);
                float fl; bool hasFl = TurnsFloorMs(ac, __instance, TurnsLevel(ac), out fl);   // the live speed floor of the chosen level
                Trace("max maneuverability rate diag " + UName(ac)
                    + ": v=" + v.ToString("0") + " m/s alt=" + Convert.ToSingle(R.P(__instance, "Altitude")).ToString("0") + " m"
                    + " floor=" + (hasFl ? fl.ToString("0") + " m/s (" + (fl * 1.943844f).ToString("0") + " kt)" : "-")
                    + " inCombat=" + R.F(ac, "_inCombat") + " direct=" + R.F(__instance, "_directPoint")
                    + " loadG=" + R.Fl(R.P(__instance, "GLoad")).ToString("0.0")
                    + " fullG=" + FullGOf(__instance).ToString("0.0")
                    + " pitchG=" + pitchG.ToString("0.0")
                    + " frac=" + R.Fl(R.V(__instance, "_smoothedHeadingFraction")).ToString("0.00")
                    + " bank=" + R.Fl(R.V(__instance, "BankAngle")).ToString("0") + " wantBank=" + R.Fl(R.V(__instance, "DesiredBankAngle")).ToString("0")
                    + " maxRoll=" + R.Fl(R.P(__instance, "MaxRollForHeading")).ToString("0")
                    + " share=" + HardShare(__instance).ToString("0.00")
                    + " loss=" + (bb != null && bb.LossSeen ? bb.Loss.ToString("0.0") : "-") + " bf=" + BleedFactor(__instance).ToString("0.00")
                    + " rate=" + TurnSpeedOf(__instance).x.ToString("0.0")
                    + (b != null && b.Lifted ? " stock=" + b.X.ToString("0.0") : "")
                    + " mrate=" + R.Fl(R.V(__instance, "MeasuredTurnRate")).ToString("0.0")
                    + " nCmd=" + NCmdOf(__instance).ToString("0.0")
                    + (b != null && b.NCmdOn ? " (stock " + b.NCmd0.ToString("0.0") + ")" : ""));
            }
            catch (Exception e) { TraceLimited("maxturnd-err", 60f, "max maneuverability diag: " + e.Message); }
        }

        static float NCmdOf(object phys)
        {
            if (_miNCmd == null) return 0f;
            try { return R.Fl(_miNCmd is FieldInfo f ? f.GetValue(phys) : ((PropertyInfo)_miNCmd).GetValue(phys, null)); }
            catch { return 0f; }
        }

        static void SetNCmd(object phys, float v)
        {
            if (_miNCmd is FieldInfo f) f.SetValue(phys, v); else ((PropertyInfo)_miNCmd).SetValue(phys, v, null);
        }

        /// <summary>Pass 4. The delivered G of a turn follows the old law's command _nCmd - a LEVEL turn at that load
        /// factor, the bank as its Atan pair - while the reworked math only steers the attitude on top. So for a unit
        /// with the switch on, while the game itself commands a real turn (its DesiredBankAngle past 20 deg - cruise
        /// and climb-out keep 0-16), with the speed over the chosen minimum, the command is lifted to the airframe's
        /// full load factor: the level-turn law then delivers 1 / cos(bank) G with the vertical at 1 G (no sink), the
        /// bank and the speed bleed follow the G. The max bank is never raised by the mod. The game rewrites the
        /// command every tick - the lift re-asserts each tick the same way and puts the game's own value back when it
        /// lets go (gun tracking, a landing, the speed floor, the switch off).</summary>
        static void NCmdLift(object phys)
        {
            if (_miNCmd == null) return;
            var box = _rateBox.GetOrCreateValue(phys);
            try
            {
                var ac = R.P(phys, "_aircraft");
                bool holds = ac != null && MaxTurnsActive(ac)
                    && !R.B(R.V(phys, "_directPoint")) && !R.B(R.V(ac, "isLanding"))
                    && Math.Abs(R.Fl(R.V(phys, "DesiredBankAngle"))) > 20f
                    && HardShare(phys) > 0.01f;
                if (!holds)
                {
                    if (box.NCmdOn) { SetNCmd(phys, box.NCmd0); box.NCmdOn = false; }   // the game's own command back (it rewrites each tick anyway)
                    return;
                }
                float cur = NCmdOf(phys);
                if (!box.NCmdOn) { box.NCmd0 = cur; box.NCmdOn = true; }
                float want = Math.Max(cur, FullGOf(phys) * HardShare(phys) * BleedFactor(phys));
                if (want > cur + 0.01f)
                {
                    SetNCmd(phys, want);
                    if (_debug && TraceDue("maxturnn" + UName(ac), 20f))
                        Trace("max maneuverability: " + UName(ac) + " turn command lifted " + cur.ToString("0.0") + " -> " + want.ToString("0.0") + " G (bank " + R.Fl(R.V(phys, "DesiredBankAngle")).ToString("0") + " deg, v=" + Convert.ToSingle(R.P(phys, "Velocity")).ToString("0") + " m/s, share " + HardShare(phys).ToString("0.00") + ")");
                }
            }
            catch (Exception e) { TraceLimited("maxturnN", 60f, "max maneuverability turn command: " + e.Message); }
        }

        static void MaxTurnCombatPrefix(object __instance)
        {
            if (!_maxTurnsAny || _fiSustained == null) return;
            try
            {
                if (!(bool)_fiSustained.GetValue(__instance) && !(bool)_fiEnergy.GetValue(__instance)) return;
                var ac = R.P(__instance, "_aircraft");
                if (!MaxTurnsActive(ac)) return;
                if (TraceDue("maxturnc" + UName(ac), 20f)) Trace("max maneuverability: " + UName(ac) + " combat turn limit lifted (sustained=" + _fiSustained.GetValue(__instance) + " energy=" + _fiEnergy.GetValue(__instance) + ")");
                _fiSustained.SetValue(__instance, false); _fiEnergy.SetValue(__instance, false);
            }
            catch (Exception e) { TraceLimited("maxturnc-err", 60f, "max maneuverability combat: " + e.Message); }
        }

        static MethodInfo _miBleedLimit;

        /// <summary>The older model: a unit with Max maneuverability turns in transit flight (route, waypoints) at all the load factor it has, not at the one its Standing Orders mode allows
        /// (the game's limit of a mode is lower, and a hard turn happens only when the route needs it, at exactly the load factor of the arc).</summary>
        static void MaxTurnLimitPostfix(object __instance, float verticalGs, ref float __result)
        {
            if (!_maxTurnsAny) return;
            try
            {
                if (!MaxTurnsActive(R.P(__instance, "_aircraft"))) return;
                var m = (float)_miBleedLimit.Invoke(__instance, new object[] { verticalGs });
                m = __result + (m - __result) * HardShare(__instance) * BleedFactor(__instance);
                if (m > __result + 0.01f)
                {
                    if (_debug) { var ac = R.P(__instance, "_aircraft"); if (TraceDue("maxturn" + UName(ac), 20f)) Trace("max maneuverability: " + UName(ac) + " turn limit " + __result.ToString("0.0") + " G -> " + m.ToString("0.0") + " G"); }
                    __result = m;
                }
            }
            catch (Exception e) { TraceLimited("maxturnE", 30f, "max maneuverability: " + e.Message); }
        }

        /// <summary>The older model's diagnostics of a unit with the switch on: what the physics decides about its turn (every 2 s).</summary>
        static void MaxTurnDiagPostfix(object __instance)
        {
            if (!_maxTurnsAny || !_debug) return;
            try
            {
                var ac = R.P(__instance, "_aircraft");
                if (!MaxTurnsActive(ac)) return;
                if (!TraceDue("maxturnd" + UName(ac), 2f)) return;
                var one = new object[] { 1f };
                Trace("max maneuverability diag " + UName(ac)
                    + ": v=" + Convert.ToSingle(R.P(__instance, "Velocity")).ToString("0") + " m/s alt=" + Convert.ToSingle(R.P(__instance, "Altitude")).ToString("0") + " m"
                    + " transit=" + R.P(__instance, "IsTransit") + " inCombat=" + R.F(ac, "_inCombat")
                    + " availLF=" + Convert.ToSingle(_miAvailLf.Invoke(__instance, null)).ToString("0.0")
                    + " transitLim=" + Convert.ToSingle(_miTransitLim.Invoke(__instance, one)).ToString("0.0")
                    + " bleedLim=" + Convert.ToSingle(_miBleedLimit.Invoke(__instance, one)).ToString("0.0")
                    + " needG=" + Convert.ToSingle(R.F(__instance, "_routeTurnNeedG")).ToString("0.0")
                    + " routeBleed=" + R.F(__instance, "_routeTurnBleed") + " hard=" + R.F(__instance, "_hardTurning")
                    + " nCmd=" + Convert.ToSingle(R.F(__instance, "_nCmd")).ToString("0.0") + " bank=" + Convert.ToSingle(R.P(__instance, "BankAngle")).ToString("0") + " maxRoll=" + Convert.ToSingle(R.P(__instance, "MaxRollForHeading")).ToString("0")
                    + " share=" + HardShare(__instance).ToString("0.00") + " lowBank=" + Convert.ToSingle(R.P(__instance, "LowLevelBankLimitDeg")).ToString("0")
                    + " sustOnly=" + _fiSustained.GetValue(__instance));
            }
            catch (Exception e) { TraceLimited("maxturnd-err", 60f, "max maneuverability diag: " + e.Message); }
        }

        static void SetMaxTurns(object unit, bool on)
        {
            try
            {
                var o = TurnOptions(unit);
                if (o == null && !_newTurnsPhysics) { Warn("Max maneuverability: the unit's doctrine has no AircraftTurnsOutOfCombat / AircraftTurnsInCombat"); return; }
                var w = W(unit);
                if (on)
                {
                    if (o != null && (!w.MaxTurns || w.TurnsPrev == null))
                    {
                        w.TurnsPrev = new int[4];
                        for (int i = 0; i < 2; i++) { w.TurnsPrev[i * 2] = R.B(R.P(o[i], "IsSet")) ? 1 : 0; w.TurnsPrev[i * 2 + 1] = Convert.ToInt32(R.P(o[i], "Value")); }
                    }
                    if (o != null)
                        // IsSet first: while the option is not set, a changed Value is taken back at once (Refresh: an unset option follows its parent)
                        foreach (var x in o) { R.SetP(x, "IsSet", true); R.SetP(x, "Value", Enum.ToObject(R.P(x, "Value").GetType(), TurnMaxRate)); R.Call(x, "Refresh"); }
                    w.MaxTurns = true; _maxTurnsAny = true;
                }
                else
                {
                    if (o != null && w.TurnsPrev != null)
                    {
                        var p = w.TurnsPrev;
                        for (int i = 0; i < 2; i++)
                        {
                            bool wasSet = p[i * 2] == 1;
                            if (wasSet) { R.SetP(o[i], "IsSet", true); R.SetP(o[i], "Value", Enum.ToObject(R.P(o[i], "Value").GetType(), p[i * 2 + 1])); R.Call(o[i], "Refresh"); }
                            else { R.SetP(o[i], "IsSet", false); R.Call(o[i], "Refresh"); }   // inherits again (Refresh takes the parent's value)
                        }
                    }
                    w.MaxTurns = false; w.TurnsPrev = null;
                }
                Trace("max maneuverability " + (on ? "on" : "off") + ": " + UName(unit) + (_newTurnsPhysics && o == null ? " (the reworked flight model)" : ""));
            }
            catch (Exception e) { Warn("Max maneuverability: " + e.Message); }
        }
    }
}
