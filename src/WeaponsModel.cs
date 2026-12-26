// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace AlternativeWeaponsControl
{
    /// <summary>Reflection helpers for game objects (fields and properties of any visibility, methods by name; cached).</summary>
    static class R
    {
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        // type -> name -> member: no key string is built per call (these run every frame)
        static readonly Dictionary<Type, Dictionary<string, FieldInfo>> Fields = new Dictionary<Type, Dictionary<string, FieldInfo>>();
        static readonly Dictionary<Type, Dictionary<string, PropertyInfo>> Props = new Dictionary<Type, Dictionary<string, PropertyInfo>>();
        static readonly Dictionary<Type, Dictionary<string, MethodInfo[]>> Methods = new Dictionary<Type, Dictionary<string, MethodInfo[]>>();
        static Dictionary<string, T> Of<T>(Dictionary<Type, Dictionary<string, T>> d, Type t)
        {
            Dictionary<string, T> m;
            if (!d.TryGetValue(t, out m)) d[t] = m = new Dictionary<string, T>();
            return m;
        }

        static FieldInfo Fi(Type t, string n)
        {
            var m = Of(Fields, t);
            FieldInfo f;
            if (m.TryGetValue(n, out f)) return f;
            for (var ty = t; ty != null && f == null; ty = ty.BaseType) f = ty.GetField(n, All);
            m[n] = f;
            return f;
        }

        static PropertyInfo Pi(Type t, string n)
        {
            var m = Of(Props, t);
            PropertyInfo p;
            if (m.TryGetValue(n, out p)) return p;
            for (var ty = t; ty != null && p == null; ty = ty.BaseType) p = ty.GetProperty(n, All);
            m[n] = p;
            return p;
        }

        public static object F(object o, string n)
        {
            if (o == null) return null;
            try { var f = Fi(o.GetType(), n); return f == null ? null : f.GetValue(o); } catch { return null; }
        }

        public static void SetF(object o, string n, object v)
        {
            if (o == null) return;
            try { var f = Fi(o.GetType(), n); if (f != null) f.SetValue(o, v); } catch { }
        }

        public static object P(object o, string n)
        {
            if (o == null) return null;
            try { var p = Pi(o.GetType(), n); return p == null ? null : p.GetValue(o, null); } catch { return null; }
        }

        public static void SetP(object o, string n, object v)
        {
            if (o == null) return;
            try { var p = Pi(o.GetType(), n); if (p != null) p.SetValue(o, v, null); } catch { }
        }

        /// <summary>A field or a property.</summary>
        public static object V(object o, string n)
        {
            if (o == null) return null;
            var f = Fi(o.GetType(), n);
            if (f != null) { try { return f.GetValue(o); } catch { return null; } }
            return P(o, n);
        }

        /// <summary>Value of a ReactiveProperty-like object (its Value property), or the object itself.</summary>
        public static object Rv(object o) { var v = P(o, "Value"); return v ?? o; }

        /// <summary>Calls a method by name: the overload whose parameters take the arguments; missing trailing ones get their defaults.</summary>
        // (GetParameters copies the array on every call: kept per method)
        static readonly Dictionary<MethodInfo, ParameterInfo[]> ParamCache = new Dictionary<MethodInfo, ParameterInfo[]>();
        static ParameterInfo[] Ps(MethodInfo m)
        {
            ParameterInfo[] ps;
            if (!ParamCache.TryGetValue(m, out ps)) ParamCache[m] = ps = m.GetParameters();
            return ps;
        }

        public static object Call(object o, string n, params object[] args)
        {
            if (o == null) return null;
            var t = o.GetType();
            var mm = Of(Methods, t);
            MethodInfo[] ms;
            if (!mm.TryGetValue(n, out ms))
            {
                var l = new List<MethodInfo>();
                for (var ty = t; ty != null; ty = ty.BaseType)
                    foreach (var m in ty.GetMethods(All)) if (m.Name == n && !m.ContainsGenericParameters) l.Add(m);
                ms = l.ToArray();
                mm[n] = ms;
            }
            foreach (var m in ms)
            {
                var ps = Ps(m);
                if (ps.Length < args.Length) continue;
                bool ok = true;
                for (int i = 0; i < ps.Length && ok; i++)
                {
                    if (i < args.Length)
                    {
                        var a = args[i];
                        if (a == null) ok = !ps[i].ParameterType.IsValueType;
                        else ok = ps[i].ParameterType.IsInstanceOfType(a);
                    }
                    else ok = ps[i].IsOptional;
                }
                if (!ok) continue;
                var full = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++) full[i] = i < args.Length ? args[i] : ps[i].DefaultValue;
                return m.Invoke(o, full);
            }
            throw new MissingMethodException(t.Name, n);
        }

        public static bool B(object v) { return v is bool && (bool)v; }
        public static int I(object v) { try { return v == null ? 0 : Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return 0; } }
        public static float Fl(object v) { try { return v == null ? 0f : Convert.ToSingle(v, CultureInfo.InvariantCulture); } catch { return 0f; } }
        public static string S(object v) { return v == null ? null : v as string ?? v.ToString(); }
        public static bool Is(object o, Type t) { return o != null && t != null && t.IsInstanceOfType(o); }
    }

    /// <summary>
    /// The Weapons tab model: the launchers of a unit (its weapon systems except decoys), grouped by kind; the target domains each can
    /// engage; the player's "no automatic use" switches per launcher and domain, merged with the unit's Standing Orders
    /// (game 0.9.0: TacticalDoctrine.AutoEngageRuleSet, the AutoEngageRules of weapon class x target category x weapon status);
    /// kept in the mission save (the unit's section); used by the AI hooks (WeaponsAi.cs).
    /// </summary>
    public partial class AwcPlugin
    {
        public const int DAir = 1, DMsl = 2, DSur = 4, DSub = 8, DLnd = 16, DAll = 31;
        public static readonly int[] Domains = { DAir, DMsl, DSur, DSub, DLnd };

        // Standing Orders: the game's auto-engage rules (AutoEngageRules), read and extended by reflection
        static Type _tRules, _tAeCtx, _tAeDomain, _tAeClass, _tAeCat, _tAeRule, _tAePolicy;
        static MethodInfo _miPermits, _miCanEngage, _miClassifyAmmo, _miMountClass, _miDomainOf, _miMayEngage;
        const int CatLargeAir = 0, CatMediumAir = 1, CatSmallAir = 2, CatHeli = 3, CatAsm = 4, CatWeapon = 5, CatShip = 6, CatSurfSub = 7, CatSub = 8, CatLand = 9;
        static readonly int[][] DomainCats =
        {
            new[] { CatLargeAir, CatMediumAir, CatSmallAir, CatHeli },   // DAir
            new[] { CatAsm, CatWeapon },                                  // DMsl
            new[] { CatShip, CatSurfSub },                                // DSur
            new[] { CatSub },                                             // DSub
            new[] { CatLand },                                            // DLnd
        };

        static Type _tObjectBase, _tVessel, _tSubmarine, _tLandUnit, _tTorpedo, _tWeaponBase, _tCiws, _tWeaponStatus, _tLauncher, _tAircraft, _tHelicopter;

        static void InitWeaponTypes(Assembly asm)
        {
            if (_tObjectBase != null || asm == null) return;
            _tObjectBase = asm.GetType("SeaPower.ObjectBase");
            _tVessel = asm.GetType("SeaPower.Vessel");
            _tSubmarine = asm.GetType("SeaPower.Submarine");
            _tLandUnit = asm.GetType("SeaPower.LandUnit");
            _tTorpedo = asm.GetType("SeaPower.Torpedo");
            _tWeaponBase = asm.GetType("SeaPower.WeaponBase");
            _tCiws = asm.GetType("SeaPower.WeaponSystemCIWS");
            _tLauncher = asm.GetType("SeaPower.WeaponSystemLauncher");
            _tAircraft = asm.GetType("SeaPower.Aircraft");
            _tHelicopter = asm.GetType("SeaPower.Helicopter");
            _tWeaponStatus = _tObjectBase == null ? null : _tObjectBase.GetNestedType("WeaponStatus");
            const BindingFlags st = BindingFlags.Static | BindingFlags.Public;
            _tRules = FindGameType(asm, "AutoEngageRules");
            _tAeCtx = FindGameType(asm, "AutoEngageConditionContext");
            _tAeDomain = FindGameType(asm, "AutoEngageShooterDomain");
            _tAeClass = FindGameType(asm, "AutoEngageWeaponClass");
            _tAeCat = FindGameType(asm, "AutoEngageTargetCategory");
            _tAeRule = FindGameType(asm, "AutoEngageRule");
            _tAePolicy = FindGameType(asm, "AutoEngagePolicy");
            if (_tRules != null)
            {
                _miPermits = _tRules.GetMethod("Permits", st);
                _miCanEngage = _tRules.GetMethod("CanEngage", st);
                _miClassifyAmmo = _tRules.GetMethod("ClassifyAmmo", st);
                _miMountClass = _tRules.GetMethod("MountClass", st);
                _miDomainOf = _tRules.GetMethod("DomainOf", st);
                _miMayEngage = _tRules.GetMethod("UnitMayAutoEngage", st);
            }
            var tDoc = asm.GetType("SeaPower.TacticalDoctrine");
            _legacy = tDoc != null && tDoc.GetProperty("AutoAttackSurface") != null && tDoc.GetProperty("AutoEngageRuleSet") == null;
            if (_legacy) Trace("Standing Orders: the game has no auto-engage rules (the release build): the doctrine switches AutoAttackSurface, ShipsAutoUseSAMsAgainstSurfaceTargets, ShipsAutoUseAntiShipMissilesAgainstSurfaceTargets and ShipsOnWeaponsTightEngageHostileAircraft are merged into the Weapons tab");
            else if (_miPermits == null || _miCanEngage == null || _miClassifyAmmo == null || _miMountClass == null || _miDomainOf == null || _tAeRule == null || _tAeCtx == null)
                Warn("The game's auto-engage rules (AutoEngageRules) were not found (not the 0.9 beta, and no doctrine switches of the release build either): Standing Orders are not merged into the Weapons tab. Missing: "
                    + (_tRules == null ? "type AutoEngageRules " : "") + (_tAeRule == null ? "type AutoEngageRule " : "") + (_tAeCtx == null ? "type AutoEngageConditionContext " : "")
                    + (_miPermits == null ? "Permits " : "") + (_miCanEngage == null ? "CanEngage " : "") + (_miClassifyAmmo == null ? "ClassifyAmmo " : "")
                    + (_miMountClass == null ? "MountClass " : "") + (_miDomainOf == null ? "DomainOf " : "") + "(game assembly " + asm.GetName().Name + "). " + AutoEngageTypesInfo(asm));
        }

        /// <summary>For the warning: what the game's assembly holds under "AutoEngage" (names with namespaces), the assembly's location, how many types could not be loaded.</summary>
        static string AutoEngageTypesInfo(Assembly asm)
        {
            try
            {
                Type[] all; int bad = 0;
                try { all = asm.GetTypes(); }
                catch (ReflectionTypeLoadException e) { all = e.Types; foreach (var t in all) if (t == null) bad++; }
                var sb = new StringBuilder("assembly " + asm.GetName().Version + " at " + (asm.IsDynamic ? "(dynamic)" : asm.Location) + ", " + all.Length + " types, " + bad + " not loaded; AutoEngage*:");
                int n = 0;
                foreach (var t in all) if (t != null && t.FullName != null && t.FullName.IndexOf("AutoEngage", StringComparison.OrdinalIgnoreCase) >= 0 && n++ < 12) sb.Append(' ').Append(t.FullName);
                if (n == 0) sb.Append(" none");
                return sb.ToString();
            }
            catch (Exception e) { return "types: " + e.GetType().Name + " " + e.Message; }
        }

        /// <summary>A type of the game's SeaPower namespace: from the game's assembly, else from any loaded assembly (a loader may keep the game's code in more than one).</summary>
        static Type FindGameType(Assembly asm, string name)
        {
            var full = string.Join(".", "SeaPower", name);
            var t = asm.GetType(full);
            if (t != null) return t;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { t = a.GetType(full); } catch { t = null; }
                if (t != null) return t;
            }
            return null;
        }

        /// <summary>The domain of a target object (one of DAir ... DLnd), 0 when none.</summary>
        static int TargetDomain(object t)
        {
            if (t == null) return 0;
            try
            {
                if (R.Is(t, _tWeaponBase)) return DMsl;   // missiles and torpedoes
                if (R.B(R.P(t, "IsAirUnit"))) return DAir;
                if (R.Is(t, _tLandUnit)) return DLnd;
                if (R.Is(t, _tSubmarine)) return R.B(R.Call(t, "isSubmerged")) ? DSub : DSur;
                if (R.Is(t, _tVessel)) return DSur;
                return DSub;   // biologics
            }
            catch { return 0; }
        }

        // ------------------------------------------------------------------ launchers

        public sealed class Launcher
        {
            public object Ws;            // WeaponSystem
            public int Index;            // in _obp._weaponSystems
            public string Name, Kind;    // display name; section
            public int Section;          // order of the section
            public string Loc = "";      // "fore port" ...
            public List<string> Ammo = new List<string>();
            public int Domains;          // domains its ammo can engage
            public int[] AmmoDom;        // per Ammo entry
            public int[] AmmoCls;        // per Ammo entry: the auto-engage weapon class (bit mask, 0 = none)
            public bool HasSam, HasAsm;  // release game (no AutoEngageRules): the Standing Orders switches that cover its ammo
        }

        public static readonly string[] SectionNames = { "SAM", "ANTI-SHIP", "LAND ATTACK", "ASW", "GUNS", "CIWS", "OTHER", "STORES" };

        static int AmmoDomains(object ap)
        {
            if (ap == null) return 0;
            int d = 0;
            Action<string> t = s =>
            {
                if (s == "AAW") d |= DAir | DMsl;
                else if (s == "ASuW") d |= DSur;
                else if (s == "ASW") d |= DSub;
            };
            t(R.S(R.F(ap, "_targetType")));
            if (R.B(R.F(ap, "_hasSecondaryTargetType"))) t(R.S(R.F(ap, "_secondaryTargetType")));
            var la = R.F(ap, "_landAttack") as ICollection;
            if (la != null && la.Count > 0) d |= DLnd;
            // TargetType=ASuW with CanNotAttackTypes=Vessel (land attack Tomahawk, RGM-109C): it cannot attack ships
            if ((d & DLnd) != 0 && (d & DSur) != 0)
            {
                var no = R.F(ap, "_canNotAttackTypes") as IEnumerable;
                if (no != null) foreach (var o in no) if (o != null && o.ToString() == "Vessel") { d &= ~DSur; break; }
            }
            if (R.B(R.F(ap, "_antiTorpedo"))) d |= DMsl;   // torpedoes as targets: MSL (weapons)
            return d;
        }

        static bool IsSam(object ap)
        {
            return R.S(R.F(ap, "_type")) == "Missile" && R.S(R.F(ap, "_targetType")) == "AAW" && R.B(R.F(ap, "_hasSecondaryTargetType")) && R.S(R.F(ap, "_secondaryTargetType")) == "ASuW";
        }

        static bool IsAsm(object ap) { return R.S(R.F(ap, "_type")) == "Missile" && R.S(R.F(ap, "_targetType")) == "ASuW"; }

        /// <summary>The weapon class of the auto-engage rules for an ammunition on this mount (guns and CIWS by the mount, the rest by the ammunition), as a bit.</summary>
        static int AmmoClassBits(object unit, object ws, object ap)
        {
            try
            {
                if (_miClassifyAmmo == null) return 0;
                object c;
                if (R.S(R.F(ap, "_type")) == "Projectile") c = _miMountClass.Invoke(null, new[] { ws });
                else
                {
                    c = _miClassifyAmmo.Invoke(null, new[] { ap, unit });   // Nullable<WeaponClass>: boxed value or null
                }
                return (c == null ? 0 : 1 << Convert.ToInt32(c)) | SecondaryClassBit(ap, unit);
            }
            catch { return 0; }
        }

        /// <summary>Fire/DualRoleRulesPerTarget: the weapon class of a missile's SECOND role (AmmunitionParameters._secondaryTargetType: ASW = ASW missiles, ASuW = anti-ship
        /// missiles, AAW = SAM / AAM) as a bit, when it differs from the class of its first role; 0 otherwise. The game's AutoEngageRules.ClassifyAmmo knows the first role only.</summary>
        internal static int SecondaryClassBit(object ap, object unit)
        {
            try
            {
                var a = Active; if (a == null || !Enabled || a._dualRole == null || !a._dualRole.Value || ap == null) return 0;
                if (R.S(R.F(ap, "_type")) != "Missile" || R.S(R.F(ap, "_guidanceType")) == "AntiRadiationHoming") return 0;
                string sec = R.S(R.F(ap, "_secondaryTargetType")), pri = R.S(R.F(ap, "_targetType"));
                if (string.IsNullOrEmpty(sec) || sec == pri) return 0;
                string cls = sec == "ASW" ? "ASWMissiles" : sec == "ASuW" ? "ASM" : sec == "AAW" ? (unit != null && R.B(R.P(unit, "IsAirUnit")) ? "AAM" : "SAM") : null;
                if (cls == null || _tAeClass == null) return 0;
                return 1 << Convert.ToInt32(Enum.Parse(_tAeClass, cls));
            }
            catch { return 0; }
        }

        /// <summary>The unit's launchers (vessels and submarines; not chaff, noisemakers, hardpoints).</summary>
        public static List<Launcher> Launchers(object unit)
        {
            var res = new List<Launcher>();
            var obp = R.F(unit, "_obp");
            var list = R.F(obp, "_weaponSystems") as IList;
            if (list == null) return res;
            bool air = R.Is(unit, _tAircraft) || R.Is(unit, _tHelicopter);
            for (int i = 0; i < list.Count; i++)
            {
                var ws = list[i];
                if (ws == null) continue;
                var wt = R.S(R.F(ws, "_weaponType"));
                if (wt == null || wt == "UNKNOWN" || wt == "Chaff" || wt == "Noisemaker" || (wt == "Hardpoint" && !air)) continue;
                var l = new Launcher { Ws = ws, Index = i, Name = R.S(R.Rv(R.P(ws, "DisplayName"))) ?? R.S(R.F(ws, "_systemName")) ?? "?" };
                var names = R.F(ws, "_associatedAmmunitionNames") as IList;
                var doms = new List<int>();
                var cls = new List<int>();
                object first = null;
                if (names != null)
                    foreach (var o in names)
                    {
                        var id = o as string;
                        if (string.IsNullOrEmpty(id) || l.Ammo.Contains(id)) continue;
                        object ammo = null;
                        try { ammo = R.Call(unit, "getAmmunitionByName", id); } catch { }
                        var ap = R.F(ammo, "_ap");
                        if (ap == null) continue;
                        int d = AmmoDomains(ap);
                        if (wt == "Hardpoint" && d == 0) continue;   // drop tanks, sonobuoys, ...
                        l.Ammo.Add(id);
                        doms.Add(d);
                        l.Domains |= d;
                        cls.Add(AmmoClassBits(unit, ws, ap));
                        if (IsSam(ap)) l.HasSam = true;
                        if (IsAsm(ap)) l.HasAsm = true;
                        if (first == null) first = ap;
                    }
                l.AmmoDom = doms.ToArray();
                l.AmmoCls = cls.ToArray();
                if (l.Domains == 0) continue;
                if (wt == "Hardpoint") l.Section = 7;   // all the stores of an aircraft: one group, a Fire per ammunition
                else if (wt == "CIWS") l.Section = air ? 4 : 5;   // the cannons and machine guns of aircraft and helicopters (pods too) are CIWS mounts in the game: "GUNS" for them
                else if (wt == "Gun") l.Section = 4;
                else
                {
                    var type = R.S(R.F(first, "_type"));
                    var tt = R.S(R.F(first, "_targetType"));
                    // ASW: anti-submarine weapons only - a torpedo that cannot attack submarines is anti-ship
                    if (tt == "ASW" || type == "RBU" || type == "ASROC" || (type == "Torpedo" && (l.Domains & DSub) != 0)) l.Section = 3;
                    else if (type == "Torpedo" && (l.Domains & DSur) != 0) l.Section = 1;
                    else if (tt == "AAW") l.Section = 0;
                    else if (tt == "ASuW" && ((l.Domains & DSur) != 0 || (l.Domains & DLnd) == 0)) l.Section = 1;
                    else if ((l.Domains & DLnd) != 0) l.Section = 2;
                    else l.Section = 6;
                }
                l.Kind = SectionNames[l.Section];
                res.Add(l);
            }
            // where the mounts are: fore / aft of the middle, port / starboard (relative to the widest mount). Mounts that sit in one
            // point (the torpedo tubes of a submarine: all at the hull's origin) are told apart by their preferred firing arc
            try
            {
                var ut = ((Component)unit).transform;
                var pos = new Vector3[res.Count];
                float maxX = 0f;
                var wpos = new Vector3[res.Count];
                for (int i = 0; i < res.Count; i++)
                {
                    // the first container's own object (a submarine's tubes share one mount: the tube's place is the container's), else the mount
                    GameObject go = null;
                    try { var cs = R.F(res[i].Ws, "_containers") as System.Collections.IList; if (cs != null && cs.Count > 0) go = R.F(cs[0], "_gunObject") as GameObject; } catch { }
                    if (go == null) go = R.F(res[i].Ws, "_mountObject") as GameObject;
                    pos[i] = go == null ? new Vector3(float.NaN, 0f, 0f) : ut.InverseTransformPoint(go.transform.position);
                    wpos[i] = go == null ? Vector3.zero : go.transform.position;
                    if (float.IsNaN(pos[i].x)) continue;
                    maxX = Mathf.Max(maxX, Mathf.Abs(pos[i].x));
                }
                // mounts of one kind that stand within ~2 m of each other (0.03 world unit; 1 unit = 67 m) are in one point: a submarine's tubes
                var together = new bool[res.Count];
                for (int i = 0; i < res.Count; i++)
                {
                    int n = 0; Vector3 lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), hi = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    for (int j = 0; j < res.Count; j++)
                        if (res[j].Name == res[i].Name && !float.IsNaN(pos[j].x)) { n++; lo = Vector3.Min(lo, wpos[j]); hi = Vector3.Max(hi, wpos[j]); }
                    together[i] = n > 1 && (hi - lo).magnitude < 0.03f;
                }
                // the label = the longitudinal part (fore / aft) + the lateral one (port / starboard)
                var lon = new string[res.Count]; var lat = new string[res.Count];
                for (int i = 0; i < res.Count; i++)
                {
                    if (!together[i] && !float.IsNaN(pos[i].x))
                    {
                        lon[i] = pos[i].z >= 0f ? Loc.T("loc.fore") : Loc.T("loc.aft");
                        if (maxX > 0f && Mathf.Abs(pos[i].x) > Mathf.Max(maxX * 0.25f, 0.02f)) lat[i] = pos[i].x < 0f ? Loc.T("loc.port") : Loc.T("loc.starboard");
                    }
                    else
                    {
                        float c;
                        if (ArcCentre(res[i].Ws, out c))
                        {
                            if (Mathf.Abs(c) >= 135f) lon[i] = Loc.T("loc.aft");
                            else if (Mathf.Abs(c) <= 45f) lon[i] = Loc.T("loc.fore");
                            else lat[i] = c < 0f ? Loc.T("loc.port") : Loc.T("loc.starboard");
                        }
                    }
                }
                // a part that is the same for all of a kind says nothing: "Fore port / Fore starboard" -> "Port / Starboard"
                for (int i = 0; i < res.Count; i++)
                {
                    bool lonVar = false, latVar = false;
                    for (int j = 0; j < res.Count; j++)
                    {
                        if (res[j].Name != res[i].Name) continue;
                        if (lon[j] != lon[i]) lonVar = true;
                        if (lat[j] != lat[i]) latVar = true;
                    }
                    string l1 = lon[i], l2 = lat[i];
                    if (latVar && !lonVar && l2 != null) l1 = null;            // only the side tells them apart
                    else if (lonVar && !latVar && l1 != null) l2 = null;       // only fore / aft tells them apart
                    string s = l1 == null ? l2 : l2 == null ? l1 : l1 + " " + l2;
                    if (s != null) res[i].Loc = s;
                }
            }
            catch { }
            return res;
        }

        /// <summary>The system is offline (the game's WeaponSystem._isOffline: a mission trigger disables it): nothing of the mod controls it, neither the player's
        /// controls on the Weapons tab nor the mod's own automatic actions.</summary>
        internal static bool Offline(object ws) { return ws != null && R.B(R.F(ws, "_isOffline")); }
        internal static bool AllOffline(List<Launcher> ls) { if (ls == null || ls.Count == 0) return false; foreach (var l in ls) if (!Offline(l.Ws)) return false; return true; }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, string> _dirLoc = new System.Runtime.CompilerServices.ConditionalWeakTable<object, string>();

        /// <summary>The name of a director (fire-control sensor) with its place on the ship when the unit has more than one of that name, as the launchers have it
        /// ("Yatagan Fore" / "Yatagan Aft"; fore / aft by the sensor's object along the hull, port / starboard by its side; a part that is the same for all of them is left out).
        /// The place is worked out once per sensor.</summary>
        internal static string DirLabel(object s)
        {
            string name = Cap(R.S(R.Rv(R.P(s, "DisplayName"))) ?? R.S(R.F(s, "_systemName")) ?? "director");
            if (s == null) return name;
            string loc;
            if (!_dirLoc.TryGetValue(s, out loc))
            {
                loc = "";
                try
                {
                    var unit = R.F(s, "_baseObject") as Component;
                    var list = unit == null ? null : R.F(R.F(unit, "_obp"), "_sensorSystems") as System.Collections.IEnumerable;
                    var same = new List<object>();
                    if (list != null) foreach (var o in list) if (o != null && (Cap(R.S(R.Rv(R.P(o, "DisplayName"))) ?? R.S(R.F(o, "_systemName")) ?? "director")) == name) same.Add(o);
                    if (same.Count > 1)
                    {
                        var ut = unit.transform;
                        var pos = new Vector3[same.Count]; float maxX = 0f;
                        // the place of a sensor is its mount (SensorSystem: _mountObject = the named model object or a "Dummy Sensor Mount" at MountPosition);
                        // the sensor's own object only when the mounts tell nothing (missing or all in one point)
                        Func<string, Vector3[]> at = f =>
                        {
                            var p0 = new Vector3[same.Count];
                            for (int i = 0; i < same.Count; i++) { var go = R.F(same[i], f) as GameObject; p0[i] = go == null ? new Vector3(float.NaN, 0f, 0f) : ut.InverseTransformPoint(go.transform.position); }
                            return p0;
                        };
                        Func<Vector3[], bool> apart = p0 =>
                        {
                            for (int i = 0; i < p0.Length; i++) for (int j = i + 1; j < p0.Length; j++)
                                if (!float.IsNaN(p0[i].x) && !float.IsNaN(p0[j].x) && (p0[i] - p0[j]).magnitude > 0.005f) return true;
                            return false;
                        };
                        pos = at("_mountObject");
                        if (!apart(pos)) { var p2 = at("_sensorObject"); if (apart(p2)) pos = p2; }
                        for (int i = 0; i < same.Count; i++) if (!float.IsNaN(pos[i].x)) maxX = Mathf.Max(maxX, Mathf.Abs(pos[i].x));
                        var lon = new string[same.Count]; var lat = new string[same.Count];
                        for (int i = 0; i < same.Count; i++)
                        {
                            if (float.IsNaN(pos[i].x)) continue;
                            lon[i] = pos[i].z >= 0f ? "fore" : "aft";   // the keys are kept, the words are taken at every call (the language may change)
                            if (maxX > 0f && Mathf.Abs(pos[i].x) > Mathf.Max(maxX * 0.25f, 0.02f)) lat[i] = pos[i].x < 0f ? "port" : "starboard";
                        }
                        bool lonVar = false, latVar = false;
                        for (int i = 1; i < same.Count; i++) { if (lon[i] != lon[0]) lonVar = true; if (lat[i] != lat[0]) latVar = true; }
                        for (int i = 0; i < same.Count; i++)
                        {
                            string l1 = lonVar ? lon[i] : null, l2 = latVar ? lat[i] : null;
                            string t = l1 == null ? l2 : l2 == null ? l1 : l1 + " " + l2;
                            if (string.IsNullOrEmpty(t)) t = "#" + (i + 1);   // in one place (or no object): the number tells them apart
                            string old; if (!_dirLoc.TryGetValue(same[i], out old)) _dirLoc.Add(same[i], t);
                        }
                        _dirLoc.TryGetValue(s, out loc);
                        loc = loc ?? "";
                    }
                }
                catch { loc = ""; }
                string o2; if (!_dirLoc.TryGetValue(s, out o2)) _dirLoc.Add(s, loc);
            }
            if (loc.Length == 0) return name;
            var parts = loc.Split(' ');
            for (int i = 0; i < parts.Length; i++) if (parts[i].Length > 0 && parts[i][0] != '#') parts[i] = Loc.T("loc." + parts[i]);
            return name + " " + Cap(string.Join(" ", parts));
        }

        /// <summary>The centre of the launcher's first preferred firing arc, degrees from the bow (-180..180; 0 = ahead, 180 = astern); false when it has none.</summary>
        static bool ArcCentre(object ws, out float centre)
        {
            centre = 0f;
            try
            {
                var arcs = R.F(R.F(ws, "_vwp"), "_preferredArcs") as System.Collections.IList;
                if (arcs == null) return false;
                foreach (var o in arcs)
                {
                    var v = (Vector2)o;
                    if (v == Vector2.zero) continue;
                    float c = v.x <= v.y ? (v.x + v.y) / 2f : (v.x + v.y + 360f) / 2f;   // an arc through the stern: 90..-90
                    while (c > 180f) c -= 360f;
                    while (c < -180f) c += 360f;
                    centre = c;
                    return true;
                }
            }
            catch { }
            return false;
        }

        // ------------------------------------------------------------------ per-unit switches

        public sealed class UnitW
        {
            // the player's chip overrides, per weapons status (0 Free, 1 Tight, 2 Hold): launcher index -> domains turned on / off / self-defence over the game's rules (saved with the unit;
            // self-defence - the release game's middle state: the launchers answer the unit's threats and attackers only)
            public readonly Dictionary<int, int>[] OvOn = { new Dictionary<int, int>(), new Dictionary<int, int>(), new Dictionary<int, int>() };
            public readonly Dictionary<int, int>[] OvOff = { new Dictionary<int, int>(), new Dictionary<int, int>(), new Dictionary<int, int>() };
            public readonly Dictionary<int, int>[] OvSd = { new Dictionary<int, int>(), new Dictionary<int, int>(), new Dictionary<int, int>() };
            public int OvCount, OvOnCount, OvSdCount, OvVersion;
            public int PurgeKey = int.MinValue; public double PurgeAgain;   // automatic engagements checked against the rules: the status / overrides / rules seen, and one more check a second later
            // the "on" overrides as the game's rule checks ask them (rebuilt when OvVersion or the launcher list changes): per status, ammunition -> domains, weapon class -> domains
            public int OnSetVersion = -1;
            public readonly Dictionary<string, int>[] OnAmmo = { new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>() };
            public readonly int[][] OnCls = { new int[32], new int[32], new int[32] };
            // the self-defence overrides the same way (release): ammunition -> domains (the doctrine gates let a self-defence ammunition through for the threats only)
            public readonly Dictionary<string, int>[] SdAmmo = { new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>() };
            public readonly Dictionary<int, Launcher> ByIndex = new Dictionary<int, Launcher>();
            public bool SnapInit;
            public volatile bool RulesDirty = true;                                      // the unit's rule set raised PropertyChanged (the game's editor, a parent change, AllowByRules)
            // memo of DocAllowed (beta): the answers of the game's rules for this unit, valid while the rules, the mod's layer and the launcher list stay the same
            public readonly Dictionary<long, bool> DocMemo = new Dictionary<long, bool>();
            public int DocFrame = -1, DocSig, DocOv = -2, DocVersion = 1;
            public volatile int DocEpoch; public int DocSeenEpoch;                         // DocEpoch: the rule set raised PropertyChanged
            public object DocRules, DocLs; public bool DocPlayer;
            public int StFrame = -1; public string StVal;                                    // the unit's weapons status, read once per frame (WeaponStatusOf)
            public int RuleFrame = -1; public readonly int[] RuleDom = { -1, -1, -1 };       // the domains the rules hold a chip on at (per status, RuleAdmitMask): computed once per frame
            public int SdRuleFrame = -1; public readonly int[] RuleSdDom = { -1, -1, -1 };   // the domains the rules hold in SELF-DEFENCE at (per status, RuleSdDomMask - release, Tight): computed once per frame
            public readonly Dictionary<string, int>[] RuleSdAmmo = { new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>() };   // their ammunition (EnsureRuleSdSets, per frame)
            // the deciding rules of the pairs (beta, the Standing Orders' self-defence cells): launcher index * 64 + domain -> the policy masks of the plain and
            // the self-defence rules (bit 1..3 = the policy), computed once per frame and dropped with the DocMemo (the same triggers: the rules, the launcher list)
            public int SdWalkFrame = -1, SdWalkEpoch = -1;
            public readonly Dictionary<int, long> SdWalk = new Dictionary<int, long>();
            public double ClickUntil;                                                        // the last chip click that turned a pair on: until then the unit's targets of ClickDom are not "handled" (AI.CheckIfAlreadyHandled says no, the game runs the unit's own engage decision) and the chip order is placed (OrderRepeat.ChipOrderTick)
            public double ChipTry;                                                           // the next attempt of the chip order (one a second, a refused one after 5 s)
            public readonly int[] ClickDom = { 0, 0, 0 };                                    // the domains of that click, per status
            public readonly HashSet<int>[] ClickPairs = { new HashSet<int>(), new HashSet<int>(), new HashSet<int>() };   // the pairs of that click (launcher index * 64 + domain): only their ammunition is ordered (OrderRepeat.ChipOrderTick) - a launcher already on repeats nothing
            public readonly HashSet<string> ChipPlaced = new HashSet<string>();              // the ammunition the current window's chip order is already placed for
            public readonly List<object> ClickEngaged = new List<object>();                  // the targets the click wake released and the unit engaged at (an automatic missile task was placed, OrderRepeat.AutoOrderPostfix registers it): the wake does not release them again in the same window (the reported stacking: with AA Salvo Size One every tick ordered another single shot)
            public double ClickEngagedStamp;                                                 // the ClickUntil of the window ClickEngaged belongs to (a new window clears the list)
            public int WakeSt = -1, WakeDoc = -1, WakeFrame = -1;                            // the standing orders' state seen last (the status / the doctrine switches) and the frame it was compared on
            public readonly HashSet<int> WakeOn = new HashSet<int>();                        // the pairs the standing orders hold effectively on now (launcher index * 64 + domain): a transition to on wakes the decision like a click (WakeOnTransitions)
            public int AsmFreeFrame = -1; public bool AsmFree;                               // the unit has a launcher whose rules hold it on against surface at Weapons Free (the AShM doctrine): computed once per frame (AsmFreeRuleOn)
            public bool OldRules;                                                        // loaded from a save written by a mod version older than RulesFixedIn: its WeaponsTight surface rules are still to be corrected
            public object Hooked;                                                        // the rule set whose PropertyChanged is subscribed
            public List<int> EmconOff = new List<int>();                            // the radars (indices in _sensorSystems) Strict EMCON turned off: turned on again when it ends
            public int TurnsLevel = 2;                                              // Max-rate turns: the speed floor level of the extra maneuverability out of combat (0 none, 1 low, 2 normal, 3 high; saved)
            public bool MaxTurns;                                                   // Max maneuverability: the unit's two aircraft-turn doctrine values are overridden with Max rate (saved with the unit)
            public int[] TurnsPrev;                                                 // what they were before: out of combat (set 0/1, value), in combat (set 0/1, value)
            public bool StrictEmcon;                                                // Strict EMCON: no radar of the unit may be turned on (saved with the unit)
            public int TightAirSet = -1;                                            // On Tight: engage hostile aircraft (beta, the mod's layer): -1 = the option, 0 / 1 = the player's switch on this unit
            public int FreeAirSet = -1;                                             // On Free: engage approaching fast unidentified aircraft: -1 = the default of the side, 0 / 1 = the player's choice
            public List<Launcher> Cache;                                            // launchers (for the AI hooks)
            public readonly Dictionary<object, int> IndexOf = new Dictionary<object, int>();
        }

        static readonly ConditionalWeakTable<object, UnitW> UnitsW = new ConditionalWeakTable<object, UnitW>();

        /// <summary>On Free: engage approaching fast unidentified aircraft: the player's choice for the unit, else on for the enemy's AI ships, off for the others.</summary>
        public static bool FreeAirOn(object unit)
        {
            UnitW w;
            if (UnitsW.TryGetValue(unit, out w) && w.FreeAirSet >= 0) return w.FreeAirSet == 1;
            var tf = R.V(unit, "_taskforce");
            var side = R.P(tf, "Side");
            var a = Active;
            bool enemy = side != null && side.ToString() == "Enemy";
            return a == null ? enemy : enemy ? a._freeAirEnemy.Value : a._freeAirOwn.Value;
        }

        public static UnitW W(object unit) { return UnitsW.GetOrCreateValue(unit); }

        static List<Launcher> CachedLaunchers(object unit, UnitW w)
        {
            if (w.Cache == null)
            {
                w.Cache = Launchers(unit);
                w.IndexOf.Clear(); w.ByIndex.Clear(); w.OnSetVersion = -1;
                foreach (var l in w.Cache) { w.IndexOf[l.Ws] = l.Index; w.ByIndex[l.Index] = l; }
            }
            return w.Cache;
        }

        // Release game: Standing Orders are the doctrine switches (no AutoEngageRules)
        static bool _legacy;
        const string ItAuto = "AutoAttackSurface", ItSam = "ShipsAutoUseSAMsAgainstSurfaceTargets", ItAsm = "ShipsAutoUseAntiShipMissilesAgainstSurfaceTargets";
        static readonly string[] Items = { ItAuto, ItSam, ItAsm };
        static readonly string[] ItemLabels = { "Auto attack surface", "Ships auto-use SAMs against surface targets", "Ships auto-use anti-ship missiles against surface targets", "On Tight: engage hostile aircraft" };
        const int ItTightAir = 3;   // only a blocker label for the chip tip: the release game admits aircraft at Tight by this doctrine item only

        static object DoctrineItem(object unit, int item) { return R.P(R.P(unit, "TacticalDoctrine"), Items[item]); }

        /// <summary>Does the item apply to this unit at all (the AI checks it for player vessels; AutoAttackSurface for any non-land unit).</summary>
        static bool ItemApplies(object unit, int item)
        {
            if (!R.B(R.P(unit, "IsPlayerObject"))) return false;
            if (item == 0) return !R.Is(unit, _tLandUnit);
            return R.Is(unit, _tVessel);
        }

        static bool ItemValue(object unit, int item)
        {
            var it = DoctrineItem(unit, item);
            return it == null || R.B(R.P(it, "ResolvedValue"));
        }

        /// <summary>Is automatic use of the launcher against the domain allowed by the unit's doctrine switches? blockers: the items saying No.</summary>
        static bool LegacyAllowed(object unit, Launcher l, int d, List<int> blockers)
        {
            bool ok = true;
            if ((d & (DSur | DSub | DLnd)) != 0 && ItemApplies(unit, 0) && !ItemValue(unit, 0)) { ok = false; if (blockers != null) blockers.Add(0); }
            // per ammunition: the domain stays allowed while one of its ammunition types able to engage it is not blocked
            bool sam = l.HasSam && ItemApplies(unit, 1) && !ItemValue(unit, 1) && (d & (DSur | DSub | DLnd)) != 0;
            bool asm = l.HasAsm && ItemApplies(unit, 2) && !ItemValue(unit, 2) && d == DSur;
            if (sam || asm)
            {
                bool any = false;
                for (int i = 0; i < l.Ammo.Count; i++)
                {
                    if ((l.AmmoDom[i] & d) == 0) continue;
                    object ap = null;
                    try { ap = R.F(R.Call(unit, "getAmmunitionByName", l.Ammo[i]), "_ap"); } catch { }
                    if (ap == null) continue;
                    if ((sam && IsSam(ap)) || (asm && IsAsm(ap))) continue;
                    any = true;
                    break;
                }
                if (!any)
                {
                    ok = false;
                    if (blockers != null) { if (sam) blockers.Add(1); if (asm) blockers.Add(2); }
                }
            }
            return ok;
        }

        /// <summary>Release game: "On Tight: engage hostile aircraft" of the doctrine (null when the unit has no such item).</summary>
        public static object TightAirItem(object unit) { return _legacy && R.Is(unit, _tVessel) ? R.P(R.P(unit, "TacticalDoctrine"), "ShipsOnWeaponsTightEngageHostileAircraft") : null; }

        /// <summary>Release: every ammunition of the launcher that can engage the domain is an anti-ship missile. The doctrine item "auto-use AShM against surface targets"
        /// covers Weapons Free only, so such a launcher gets no rule-on at Tight; one non-AShM ammunition (a SAM able to hit the surface, a rocket) keeps the normal rules.</summary>
        static bool LegacyAsmOnly(object unit, Launcher l, int d)
        {
            // the rule binds every unit OF THE PLAYER (ships, aircraft, ground units): at Tight the auto-use of
            // anti-ship missiles stays a Weapons Free feature for them all (the AI's own units keep the vanilla behaviour)
            if (!R.B(R.P(unit, "IsPlayerObject"))) return false;
            for (int i = 0; i < l.Ammo.Count; i++)
            {
                if ((l.AmmoDom[i] & d) == 0) continue;
                object ap = null;
                try { ap = R.F(R.Call(unit, "getAmmunitionByName", l.Ammo[i]), "_ap"); } catch { }
                if (ap == null || !IsAsm(ap)) return false;   // an ammunition the item does not cover keeps the launcher with the normal rules
            }
            return true;
        }

        static bool RulesAvailable { get { return _miPermits != null && _tAeRule != null && _tAeCtx != null && _miDomainOf != null; } }

        /// <summary>Release: does the unit have a launcher the rules hold on against surface at Weapons Free (the doctrine item "auto-use anti-ship missiles
        /// against surface targets" on, or a non-missile ammunition of the launcher keeping it on)? The answer of RulesAt at Free, cached per frame
        /// (the answer feeds the stand-down check of every AI pass).</summary>
        internal static bool AsmFreeRuleOn(object unit, UnitW w)
        {
            int f = UnityEngine.Time.frameCount;
            if (w.AsmFreeFrame == f) return w.AsmFree;
            w.AsmFreeFrame = f; w.AsmFree = false;
            if (_legacy && R.B(R.P(unit, "IsPlayerObject")))
                try
                {
                    var ls = CachedLaunchers(unit, w);
                    for (int i = 0; i < ls.Count; i++)
                        if (ls[i].HasAsm && RulesAt(unit, ls[i], DSur, 0)) { w.AsmFree = true; break; }
                }
                catch { }
            return w.AsmFree;
        }

        const string VersionKey = "AlternativeWeaponsControl_Version", RulesFixedIn = "1.7.0";

        /// <summary>Versions before RulesFixedIn put a WeaponsTight rule for the surface domains (SUR / SUB / LND) on "On" - the ship then fired on Weapons Tight too. A unit loaded from a save
        /// written by such a version (the save has no version of the mod or an older one): its own WeaponsTight rules for the unit's domain whose targets are only surface ones become WeaponsFree,
        /// as "On" puts now. Tried again until the unit's doctrine is there.</summary>
        static void MigrateTightRules(object unit, UnitW w)
        {
            if (!w.OldRules || !RulesAvailable || _tAePolicy == null) return;
            try
            {
                var set = RuleSet(unit);
                if (set == null) return;
                w.OldRules = false;
                if (!R.B(R.P(set, "IsSet"))) return;
                var own = R.P(set, "Rules") as IList;
                if (own == null || own.Count == 0) return;
                int dom = Convert.ToInt32(_miDomainOf.Invoke(null, new[] { unit }));
                int surface = 0;
                for (int i = 2; i < 5; i++) foreach (var c in DomainCats[i]) surface |= 1 << c;   // SUR, SUB, LND
                int changed = 0;
                foreach (var rule in own)
                {
                    int tm = Convert.ToInt32(R.F(rule, "TargetMask"));
                    if (Convert.ToInt32(R.F(rule, "Policy")) != 2 || Convert.ToInt32(R.F(rule, "DomainMask")) != 1 << dom || tm == 0 || (tm & ~surface) != 0) continue;
                    R.SetF(rule, "Policy", Enum.ToObject(_tAePolicy, 1));   // WeaponsFree
                    changed++;
                }
                if (changed > 0) { try { R.Call(set, "NotifyRulesChanged"); } catch { } Trace("rules: " + changed + " WeaponsTight surface rule(s) of a save from an older version became WeaponsFree"); }
            }
            catch (Exception e) { Trace("rules migrate: " + e.Message); }
        }

        static object RuleSet(object unit) { return R.P(R.P(unit, "TacticalDoctrine"), "AutoEngageRuleSet"); }

        /// <summary>Does the unit's rule set let the launcher engage the domain by itself (at Free: only a rule saying Never, or no rule, forbids)? Conditions of a rule count as allowed.</summary>
        internal static int PerfDocHit, PerfDocMiss;   // debug trace (perf lines)

        /// <summary>The answer of the game's rules (beta), remembered per unit: the check goes through the game's reflected methods for every ammunition x category x weapon class, and the tab asks
        /// it for every chip several times each refresh. The memo is dropped when the rule set raises PropertyChanged, when its content (signature, looked at every 30 frames), the mod's
        /// "On Tight" layer, the unit's player state or the launcher list change.</summary>
        static bool DocAllowed(object unit, Launcher l, int d, string status = "Free", bool nothingToEngage = true)
        {
            if (_legacy) return LegacyAllowed(unit, l, d, null);
            if (!RulesAvailable) return true;
            UnitW w = W(unit);
            int frame = UnityEngine.Time.frameCount;
            if (w.DocFrame != frame || w.DocSeenEpoch != w.DocEpoch) DocMemoCheck(unit, w, frame);
            long key = ((long)l.Index * 64 + d) * 8 + (status == "Free" ? 0 : status == "Hold" ? 1 : 2) * 2 + (nothingToEngage ? 1 : 0);
            bool v;
            if (w.DocMemo.TryGetValue(key, out v)) { PerfDocHit++; return v; }
            PerfDocMiss++;
            bool ok;
            v = DocAllowedCompute(unit, l, d, status, nothingToEngage, out ok);
            if (ok) w.DocMemo[key] = v;
            return v;
        }

        static void DocMemoCheck(object unit, UnitW w, int frame)
        {
            bool changed = w.DocSeenEpoch != w.DocEpoch;
            w.DocFrame = frame; w.DocSeenEpoch = w.DocEpoch;
            try
            {
                bool player = R.B(R.P(unit, "IsPlayerObject"));
                object rules = player ? R.P(RuleSet(unit), "ResolvedRules") : null;
                int sig = 0;
                if (rules is IList)
                {
                    var us = RuleSigs.GetOrCreateValue(unit);
                    if (changed) us.Frame = -1000;   // told by the rule set itself: look at the content now
                    if (frame - us.Frame >= 30 || frame < us.Frame) { us.Frame = frame; us.Sig = unchecked(RulesSignature((IList)rules)); }
                    sig = us.Sig;
                }
                int ov = TightOverlay(unit);
                object ls = CachedLaunchers(unit, w);
                if (changed || player != w.DocPlayer || !ReferenceEquals(rules, w.DocRules) || sig != w.DocSig || ov != w.DocOv || !ReferenceEquals(ls, w.DocLs))
                {
                    w.DocMemo.Clear(); w.DocVersion++; w.SdWalk.Clear(); w.SdWalkFrame = -1;   // the walk memo follows the DocMemo: the same triggers
                    w.DocPlayer = player; w.DocRules = rules; w.DocSig = sig; w.DocOv = ov; w.DocLs = ls;
                }
            }
            catch (Exception e) { w.DocMemo.Clear(); w.DocVersion++; w.SdWalk.Clear(); w.SdWalkFrame = -1; TraceLimited("docmemo", 60f, "rules memo: " + e.Message); }
        }

        static bool DocAllowedCompute(object unit, Launcher l, int d, string status, bool nothingToEngage, out bool ok)
        {
            ok = true;
            if (!R.B(R.P(unit, "IsPlayerObject"))) return true;
            try
            {
                var rules = R.P(RuleSet(unit), "ResolvedRules");
                if (rules == null) return true;
                var dom = _miDomainOf.Invoke(null, new[] { unit });
                int di = Array.IndexOf(Domains, d);
                var aeOld = AeEnter(unit);   // the mod's layer over the rules (On Tight: engage hostile aircraft) answers for this unit too
                bool ovOld = _ovSkip; _ovSkip = true;   // ... but not the player's chip overrides: this is the answer of the rules
                try {
                var free = Enum.Parse(_tWeaponStatus, status);   // (WeaponStatus: Tight = 0, Free = 1, Hold = 2)
                bool engageable = false;
                for (int i = 0; i < l.Ammo.Count; i++)
                {
                    if ((l.AmmoDom[i] & d) == 0 || l.AmmoCls[i] == 0) continue;
                    foreach (var c in DomainCats[di])
                        for (int k = 0; k < 12; k++)
                        {
                            if ((l.AmmoCls[i] & (1 << k)) == 0) continue;
                            var cls = Enum.ToObject(_tAeClass, k); var cat = Enum.ToObject(_tAeCat, c);
                            if (!(bool)_miCanEngage.Invoke(null, new[] { cls, cat })) continue;
                            engageable = true;
                            var a = new object[] { rules, dom, cls, cat, free, Activator.CreateInstance(_tAeCtx), true, l.Ammo[i], null };
                            if ((bool)_miPermits.Invoke(null, a)) return true;
                        }
                }
                return engageable ? false : nothingToEngage;   // nothing the rules speak about: not blocked (and not forced either)
                } finally { AeLeave(aeOld); _ovSkip = ovOld; }
            }
            catch (Exception e) { ok = false; TraceLimited("docallowed", 60f, "auto-engage rules: " + e.Message); return true; }
        }

        /// <summary>Do the Standing Orders force automatic use whatever the weapon status is (policy Always: it works even at Weapons Hold)? A cell "Always + self-defence"
        /// counts too: its threats keep being answered at Hold (the ordinary contacts do not).</summary>
        static bool DocForced(object unit, Launcher l, int d)
        {
            if (!RulesAvailable || !R.B(R.P(unit, "IsPlayerObject"))) return false;
            return DocAllowed(unit, l, d, "Hold", false) && !SdOnlyAt(unit, W(unit), l, d, 2) || SdPermitAt(unit, W(unit), l, d, 2);   // at Hold only a rule saying Always permits (a launcher with nothing to engage in the domain, e.g. depth charges vs ships, is not forced)
        }

        /// <summary>The domains (AIR, MSL, ...) where the Standing Orders override the weapon status button: for Hold - rules saying Always keep the fire going,
        /// for Free - there is no rule allowing it (or Never), so Free does not turn it on. Null when nothing is overridden.</summary>
        public static string StatusOverride(object unit, bool hold)
        {
            if (!RulesAvailable || !R.B(R.P(unit, "IsPlayerObject"))) return null;
            var sb = new StringBuilder();
            var ls = CachedLaunchers(unit, W(unit));
            for (int i = 0; i < Domains.Length; i++)
            {
                int d = Domains[i];
                bool hit = false;
                foreach (var l in ls)
                {
                    if ((l.Domains & d) == 0) continue;
                    if (hold ? DocForced(unit, l, d) : !DocAllowed(unit, l, d)) { hit = true; break; }
                }
                if (hit) sb.Append(sb.Length > 0 ? ", " : "").Append(Loc.T("dom." + i)).Append(" (").Append(Loc.T("domName." + i)).Append(')');
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }

        /// <summary>A chip: what the game's rules say (inner dot) and what the unit does (ring) at the unit's current weapons status, and whether the player overrides it. A group's chip is the OR of its launchers'.
        /// SelfDefence (release game): the middle state of the three ON / Self-Defence / OFF - the launchers fire only at the unit's threats (the targets the vanilla Tight self-defence
        /// admits: the weapons in flight at the unit, an aircraft heading at it within the 10 nm window) and at an identified hostile that is attacking the unit right now, at any range
        /// (the same admission the mod restores for the other side, AttackerAdmitsTight); the ordinary contacts of the domain stay untouched. Since 2.3.0 the yellow is also the
        /// RULES' own state at Weapons Tight (RuleSd - the vanilla game self-defends there): no click behind it, RuleSd marks it in the hints.</summary>
        [Flags] public enum Chip { None = 0, RuleOn = 1, RuleOff = 2, On = 4, Off = 8, Ov = 16, Sd = 32, RuleSd = 64 }

        /// <summary>The group has launchers of both kinds (inner or ring).</summary>
        public static bool IsMixed(Chip st)
        {
            if ((st & (Chip.RuleOn | Chip.RuleOff)) == (Chip.RuleOn | Chip.RuleOff)) return true;
            int kinds = ((st & Chip.On) != 0 ? 1 : 0) + ((st & Chip.Off) != 0 ? 1 : 0) + ((st & Chip.Sd) != 0 ? 1 : 0);
            return kinds > 1;
        }

        /// <summary>The weapons statuses in the order of the player's overrides: 0 Free, 1 Tight, 2 Hold.</summary>
        public static readonly string[] StNames = { "Free", "Tight", "Hold" };
        internal static int StIdx(string s) { return s == "Tight" ? 1 : s == "Hold" ? 2 : 0; }
        internal static int CurSt(object unit) { return StIdx(WeaponStatusOf(unit)); }

        /// <summary>The unit's weapons status ("Free" / "Tight" / "Hold"), read once per frame.</summary>
        internal static string WeaponStatusOf(object unit)
        {
            var w = W(unit);
            int f = UnityEngine.Time.frameCount;
            if (w.StFrame != f) { w.StFrame = f; w.StVal = R.S(R.F(unit, "_weaponStatus")); }
            return w.StVal;
        }

        /// <summary>Do the game's rules let the launcher engage the domain by itself at the status (0 Free, 1 Tight, 2 Hold)? Beta: the auto-engage rules (with the mod's "On Tight" layer,
        /// without the player's chip overrides); release: the doctrine switches, and nothing at Weapons Hold (the game's own rules; a chip turned on at Hold works through the mod's search gates, a chip on at Tight admits its targets by itself through the TightAdmit postfix). Release, the AIR domain
        /// at Tight: the game admits aircraft only by the doctrine item "On Tight: engage hostile aircraft" (AI.ShipsOnWeaponsTightCanEngageHostileAircraft), so the rules say yes
        /// only while that item is on - a chip turned on against AIR is then the player's override that admits the aircraft (TightAirChipPostfix).</summary>
        public static bool RulesAt(object unit, Launcher l, int d, int s)
        {
            if ((l.Domains & d) == 0) return false;
            if (_legacy)
            {
                if (s == 2 || !LegacyAllowed(unit, l, d, null)) return false;
                if (s == 1)
                {
                    if (d == DAir)
                    {
                        var it = TightAirItem(unit);
                        // the doctrine item decides: on - the rules hold the pair ON themselves (the vanilla game hunts hostile aircraft at Tight: the green
                        // by the rules, no override; 2.3.1: the item-on case lost its "return true" in the 2.3.0 edit and the AIR chips showed off);
                        // off - the rules hold it in SELF-DEFENCE (RulesSd, the yellow by the rules: the vanilla answers the threats only)
                        if (it != null) return R.B(R.P(it, "ResolvedValue"));
                    }
                    // 2.3.0 (the owner: "выставляй чипы по умолчанию в Self-Defence там где это было так по правилам ванильной игры"): at Weapons Tight
                    // the vanilla release game answers the unit's threats and attackers only (+ the doctrine aircraft for AIR, the branch above) -
                    // the rules hold NO pair on against the other domains there. What the rules say instead is RulesSd (the yellow by the
                    // rules, no click behind it); hunting the ordinary contacts at Tight is the player's chip click, as before. This also
                    // keeps the anti-ship-only launchers off at Tight (the game blocks the AShM auto-use there - the switch covers Free only).
                    return false;
                }
                return true;
            }
            if (!RulesAvailable) return s == 0;   // no rules found: the game's own fallback (only Free engages)
            if (!DocAllowed(unit, l, d, StNames[s], s != 2)) return false;   // at Hold only a rule saying Always permits (a launcher with nothing to engage in the domain is not forced)
            return !R.B(R.P(unit, "IsPlayerObject")) || !SdOnlyAt(unit, W(unit), l, d, s);   // a cell held in self-defence only (the player's units; its rule's own condition answers the threats, the game enforces it at the firing): not "on" - the chip shows the yellow (RulesSd)
        }

        /// <summary>The policy mask of the pair's deciding rules (beta): the plain rules (no conditions) in the low byte, the self-defence rules (the one condition
        /// OnlyIfTargetingUs) in the second byte; the bit of the policy the rule says (1 WeaponsFree, 2 WeaponsTight, 3 Always = the bit 2 / 4 / 8). The first rule that
        /// matches the ammunition x class x category decides; a rule with other conditions is skipped - its condition answers at the firing itself, statically
        /// the walk reads the next one, exactly what the table's own reading (SoResolved) and the game's rule check do when a condition fails.
        /// The game itself enforces the self-defence condition at the firing (Permits sees the real target), the walk only tells the chips what to show.</summary>
        static long SdWalkPair(object unit, UnitW w, Launcher l, int d)
        {
            int f = UnityEngine.Time.frameCount;
            if (w.SdWalkFrame != f || w.SdWalkEpoch != w.DocEpoch)
            {
                w.SdWalk.Clear(); w.SdWalkFrame = f; w.SdWalkEpoch = w.DocEpoch;
            }
            int key = l.Index * 64 + d;
            long v;
            if (w.SdWalk.TryGetValue(key, out v)) return v;
            v = 0;
            try
            {
                if (RulesAvailable && _miMatches == null) _miMatches = _tAeRule.GetMethod("Matches", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                var rules = RulesAvailable ? R.P(RuleSet(unit), "ResolvedRules") as System.Collections.IList : null;
                if (rules != null && _miMatches != null && _tAeRule != null && _tAeCtx != null)
                {
                    var dom = _miDomainOf.Invoke(null, new[] { unit });
                    int di = Array.IndexOf(Domains, d);
                    for (int i = 0; i < l.Ammo.Count; i++)
                    {
                        if ((l.AmmoDom[i] & d) == 0 || l.AmmoCls[i] == 0) continue;
                        foreach (var c in DomainCats[di])
                            for (int k = 0; k < 12; k++)
                            {
                                if ((l.AmmoCls[i] & (1 << k)) == 0) continue;
                                var cls = Enum.ToObject(_tAeClass, k); var cat = Enum.ToObject(_tAeCat, c);
                                if (!(bool)_miCanEngage.Invoke(null, new[] { cls, cat })) continue;
                                foreach (var rule in rules)
                                {
                                    if (rule == null || !RulePlainOrSd(rule) || !(bool)_miMatches.Invoke(rule, new object[] { dom, cls, cat, l.Ammo[i], null })) continue;
                                    int pol = Convert.ToInt32(R.F(rule, "Policy"));
                                    if (pol >= 1 && pol <= 3) v |= (IsModSdCondition(rule) ? 1L << (8 + pol) : 1L << pol);
                                    break;
                                }
                            }
                    }
                }
            }
            catch (Exception e) { TraceLimited("sdwalk", 60f, "sd walk: " + e.Message); }
            w.SdWalk[key] = v;
            return v;
        }

        /// <summary>Does a policy of the mask permit the auto fire at the weapon status (0 Free, 1 Tight, 2 Hold)? Free = the status Free only, Tight = Free and Tight,
        /// Always = at any status, even on Hold (the game's own ladder, so.hint).</summary>
        static bool PolPermitsAt(int pol, int s) { return pol == 3 || (pol == 2 && s <= 1) || (pol == 1 && s == 0); }

        /// <summary>The rules hold the pair PLAINLY on at the status (a rule without conditions whose policy runs there).</summary>
        static bool PlainPermitAt(object unit, UnitW w, Launcher l, int d, int s)
        {
            long m = SdWalkPair(unit, w, l, d) & 0xff;
            for (int pol = 1; pol <= 3; pol++) if ((m & (1 << pol)) != 0 && PolPermitsAt(pol, s)) return true;
            return false;
        }

        /// <summary>The rules hold the pair in SELF-DEFENCE at the status (a rule with the condition OnlyIfTargetingUs whose policy runs there).</summary>
        static bool SdPermitAt(object unit, UnitW w, Launcher l, int d, int s)
        {
            long m = (SdWalkPair(unit, w, l, d) >> 8) & 0xff;
            for (int pol = 1; pol <= 3; pol++) if ((m & (1 << pol)) != 0 && PolPermitsAt(pol, s)) return true;
            return false;
        }

        /// <summary>The rules hold the launcher in self-defence only at the status (the self-defence cells decide, no plain rule permits): the chip shows the
        /// yellow by the rules (the release game's Tight state; in beta the Standing Orders' self-defence cells), and the walk of the cycle counts the pair as sd.</summary>
        static bool SdOnlyAt(object unit, UnitW w, Launcher l, int d, int s) { return SdPermitAt(unit, w, l, d, s) && !PlainPermitAt(unit, w, l, d, s); }

        /// <summary>Do the rules hold a launcher of the unit in self-defence with a policy that runs even at Weapons Hold (the cell "Always + self-defence"):
        /// the unit then keeps looking for targets at Hold (the threats stay exempt from the rules, the ordinary contacts do not).</summary>
        static bool SdAlwaysAny(object unit, UnitW w)
        {
            var ls = CachedLaunchers(unit, w);
            for (int i = 0; i < ls.Count; i++)
                for (int k = 0; k < Domains.Length; k++)
                    if ((ls[i].Domains & Domains[k]) != 0 && SdPermitAt(unit, w, ls[i], Domains[k], 2)) return true;
            return false;
        }

        /// <summary>Release, Weapons Tight: the vanilla game self-defends there - it answers the unit's threats and attackers only (the doctrine aircraft item keeps its
        /// own hunting for AIR), so the rules hold the pair in SELF-DEFENCE, not on (2.3.0, the owner: the chips default to Self-Defence where the vanilla game
        /// self-defended). The domain's doctrine gates must allow the weapon (they gate the threat answer too); the AIR domain counts only while the doctrine
        /// item "engage hostile aircraft at Tight" is OFF (while it is on the rules hunt aircraft themselves); a launcher whose ammunition for the domain is all
        /// anti-ship missile stays OFF (the game blocks the AShM auto-use at Tight - the switch covers Weapons Free only).
        /// Beta: the Standing Orders' self-defence cells (the level with the modifier, the rule's own condition OnlyIfTargetingUs): the same answer at any status
        /// the cell's policy runs at - the yellow chip by the rules, no click behind it (2.4.x, the owner: the self-defence mode of the Standing Orders table).</summary>
        public static bool RulesSd(object unit, Launcher l, int d, int s)
        {
            if (_legacy) return s == 1 && (l.Domains & d) != 0 && LegacyAllowed(unit, l, d, null) && (d == DAir ? TightAirItem(unit) != null && !R.B(R.P(TightAirItem(unit), "ResolvedValue")) : !LegacyAsmOnly(unit, l, d));
            var w = W(unit);
            return (l.Domains & d) != 0 && R.B(R.P(unit, "IsPlayerObject")) && SdOnlyAt(unit, w, l, d, s);
        }

        /// <summary>The domains the rules hold in self-defence at the status (the yellow chips by the rules, no override), computed once per frame like RuleAdmitMask.</summary>
        public static int RuleSdDomMask(object unit, UnitW w, int s)
        {
            int f = UnityEngine.Time.frameCount;
            if (w.SdRuleFrame != f) { w.SdRuleFrame = f; w.RuleSdDom[0] = w.RuleSdDom[1] = w.RuleSdDom[2] = -1; }
            int v = w.RuleSdDom[s];
            if (v >= 0) return v;
            v = 0;
            var ls = CachedLaunchers(unit, w);
            for (int i = 0; i < ls.Count; i++)
                for (int k = 0; k < Domains.Length; k++)
                {
                    int d = Domains[k];
                    if ((v & d) != 0 || (ls[i].Domains & d) == 0 || !RulesSd(unit, ls[i], d, s)) continue;
                    v |= d;
                }
            w.RuleSdDom[s] = v;
            return v;
        }

        /// <summary>The player's override of the pair at the status: 1 on, -1 off, 2 self-defence (release), 0 none.</summary>
        static int Ov(UnitW w, int s, int idx, int d)
        {
            int m;
            if (w.OvOn[s].TryGetValue(idx, out m) && (m & d) != 0) return 1;
            if (w.OvOff[s].TryGetValue(idx, out m) && (m & d) != 0) return -1;
            if (w.OvSd[s].TryGetValue(idx, out m) && (m & d) != 0) return 2;
            return 0;
        }

        static void SetMask(Dictionary<int, int> m, int idx, int d, bool set)
        {
            int v;
            m.TryGetValue(idx, out v);
            v = set ? v | d : v & ~d;
            if (v == 0) m.Remove(idx); else m[idx] = v;
        }

        /// <summary>Sets the player's override of the pair at the status (1 on, -1 off, 2 self-defence (release), 0 none). The three kinds are mutually exclusive.
        /// (2.3.1: the on mask took "v &gt; 0" - a self-defence override landed in OvOn as well, Ov read it back as 1 ("on"): no yellow, the click cycle stuck between
        /// on and self-defence - OFF was unreachable - and every OvOn reader (the gates, the selector, the stand-down) treated the yellow pair as a full on.)</summary>
        static void SetOv(UnitW w, int s, int idx, int d, int v)
        {
            SetMask(w.OvOn[s], idx, d, v == 1);
            SetMask(w.OvOff[s], idx, d, v < 0);
            SetMask(w.OvSd[s], idx, d, v == 2);
            int n = 0, on = 0, sd = 0;
            for (int i = 0; i < 3; i++) { n += w.OvOn[i].Count + w.OvOff[i].Count + w.OvSd[i].Count; on += w.OvOn[i].Count; sd += w.OvSd[i].Count; }
            w.OvCount = n; w.OvOnCount = on; w.OvSdCount = sd; w.OvVersion++;
        }

        /// <summary>The pair's mode at the status: 1 on, -1 off, 2 self-defence (the release game's middle state; fires only at the unit's threats / attackers), 0 = as the rules say.</summary>
        internal static int ModeAt(object unit, UnitW w, Launcher l, int d, int s)
        {
            if ((l.Domains & d) == 0) return 0;
            return Ov(w, s, l.Index, d);
        }

        /// <summary>What the unit does with the pair at the status: the player's override, else the game's rules. A self-defence pair is not "on": it answers the threats
        /// only (the admission and the selector keep the ordinary contacts of the domain away), so the wake / join machinery of a full "on" must not run for it.</summary>
        public static bool EffectiveAt(object unit, UnitW w, Launcher l, int d, int s)
        {
            if ((l.Domains & d) == 0) return false;
            int o = Ov(w, s, l.Index, d);
            return o != 0 ? o == 1 : RulesAt(unit, l, d, s);   // == 1: a self-defence pair (2) is not "on" (it answers the threats only); 2 counted as on made the click cycle stick at self-defence
        }

        /// <summary>The launchers the player turned off at the unit's current weapons status (launcher index -> domains).</summary>
        internal static Dictionary<int, int> OffNow(object unit, UnitW w) { return w.OvOff[CurSt(unit)]; }

        /// <summary>The launchers the player put into self-defence at the unit's current weapons status (launcher index -> domains).</summary>
        internal static Dictionary<int, int> SdNow(object unit, UnitW w) { return w.OvSd[CurSt(unit)]; }

        /// <summary>The player turned the pair off at the current weapons status (an override).</summary>
        internal static bool PlayerOff(object unit, Launcher l, int d) { UnitW w; return UnitsW.TryGetValue(unit, out w) && w.OvCount > 0 && Ov(w, CurSt(unit), l.Index, d) < 0; }

        /// <summary>The chip of one launcher against one domain at the unit's current weapons status.</summary>
        public static Chip State(object unit, Launcher l, int d)
        {
            if ((l.Domains & d) == 0) return Chip.None;
            var w = W(unit);
            int s = CurSt(unit);
            int o = Ov(w, s, l.Index, d);
            bool rsd = o == 0 && RulesSd(unit, l, d, s);   // the rules hold the pair in self-defence themselves (release, Tight): the yellow shows without a click
            bool r = RulesAt(unit, l, d, s);
            bool e = o == 1 || (o == 0 && r);   // a self-defence pair is not "on": it answers the threats only (o > 0 once made Chip.Sd unreachable: no yellow, no cycling)
            return (rsd ? Chip.RuleSd : r ? Chip.RuleOn : Chip.RuleOff) | (e ? Chip.On : (o == 2 || rsd) ? Chip.Sd : Chip.Off) | (o != 0 ? Chip.Ov : Chip.None);
        }

        public static Chip StateShown(object unit, Launcher l, int d) { return State(unit, l, d); }

        /// <summary>The player's overrides that say the same as the game's rules (the rules were changed since) are dropped: the chip follows the rules again. The rules' own
        /// Tight self-defence (2.3.0) makes a stored sd override redundant and KEEPS an off override (off is not self-defence).</summary>
        static void NormalizeOv(object unit, UnitW w)
        {
            if (w.OvCount == 0) return;
            var ls = CachedLaunchers(unit, w);
            List<KeyValuePair<int, int>> drop = null;
            for (int s = 0; s < 3; s++)
                for (int k = 0; k < 3; k++)   // 0 on, 1 off, 2 self-defence (an sd override the rules now hold themselves at Tight is dropped as redundant)
                {
                    var m = k == 0 ? w.OvOn[s] : k == 1 ? w.OvOff[s] : w.OvSd[s];
                    foreach (var kv in m)
                    {
                        Launcher l;
                        if (!w.ByIndex.TryGetValue(kv.Key, out l)) continue;
                        foreach (var d in Domains)
                        {
                            if ((kv.Value & d) == 0) continue;
                            bool redundant = k == 0 ? RulesAt(unit, l, d, s)                                          // the rules hold it on
                                            : k == 1 ? !RulesAt(unit, l, d, s) && !RulesSd(unit, l, d, s)   // the rules hold it OFF (their self-defence is not off)
                                            : RulesSd(unit, l, d, s);                                       // the rules hold it in self-defence themselves
                            if ((l.Domains & d) == 0 || redundant) (drop ?? (drop = new List<KeyValuePair<int, int>>())).Add(new KeyValuePair<int, int>(s * 3 + k, kv.Key * 64 + d));
                        }
                    }
                }
            if (drop == null) return;
            foreach (var p in drop) SetOv(w, p.Key / 3, p.Value / 64, p.Value % 64, 0);
            Trace("chip overrides: " + UidName(unit) + " " + drop.Count + " dropped (the Standing Orders now say the same)");
        }

        /// <summary>The unit's rules changed (the game's rules editor, a parent doctrine, a loaded save) or the tab refreshes: the player's overrides that the rules now match are dropped.
        /// The rule set tells itself when it changes (PropertyChanged), so the AI hooks only look at a flag; full = true (the tab's refresh) checks anyway.</summary>
        public static void SyncDoctrine(object unit, UnitW w, bool full = true)
        {
            if (_legacy) { w.RulesDirty = true; full = true; }   // the doctrine switches tell nothing when they change: compared every time (cheap)
            else if (!RulesAvailable) return;
            MigrateTightRules(unit, w);
            var set = _legacy ? null : RuleSet(unit);
            if (set != null && !ReferenceEquals(set, w.Hooked))
            {
                var npc = set as System.ComponentModel.INotifyPropertyChanged;
                if (npc != null) npc.PropertyChanged += (o, e) => { if (e.PropertyName == "ResolvedRules" || string.IsNullOrEmpty(e.PropertyName)) { w.RulesDirty = true; w.DocEpoch++; } };
                w.Hooked = set; w.RulesDirty = true;
            }
            if (!full && w.SnapInit && !w.RulesDirty) return;
            w.RulesDirty = false;
            if (w.OvCount > 0 && (!_legacy || full)) NormalizeOv(unit, w);
            w.SnapInit = true;
        }

        const double ClickGraceSec = 30.0;   // a click that turns a chip on releases the unit's targets of that domain from the stand-down for this long

        /// <summary>The launcher's ammunition that can engage the domain: the chip's scope for the stop on the chip going off (CeasePairs).
        /// Without per-ammunition domains the whole launcher: the engagement check by the ammunition being fired keeps the other stores.</summary>
        static List<string> AmmoOfDom(Launcher l, int d)
        {
            var r = new List<string>();
            for (int i = 0; i < l.Ammo.Count; i++) if (l.AmmoDom != null && i < l.AmmoDom.Length && (l.AmmoDom[i] & d) != 0) r.Add(l.Ammo[i]);
            if (r.Count == 0) r.AddRange(l.Ammo);
            return r;
        }

        /// <summary>Click on a chip (one launcher, a group's or a section's): at the unit's current weapons status the pairs are switched on, or off when any of them is on now;
        /// where that is what the game's rules say anyway there is no override, otherwise it is the player's override for this status only. A click that ends with a pair
        /// effectively on also wakes the unit's own engage decision for that domain for ClickGraceSec: the game stands a target down while somebody engages it
        /// (AI.CheckIfAlreadyHandled), so without this a chip turned on changed nothing until the current wave ended - the click is an order (trace 22:14: the
        /// Burevestnik's URK-5 got exactly one launcher offer, while the chip was clicked off; the click back on left no override and nothing happened).</summary>
        public static void Cycle(object unit, List<KeyValuePair<Launcher, int>> pairs)
        {
            if (pairs == null || pairs.Count == 0) return;
            var w = W(unit);
            int s = CurSt(unit);
            SyncDoctrine(unit, w);
            // the three-phase click (the release game's own middle state; in the beta game it is the mod's self-defence layer: the OvSd admission
            // and the threat exemption of the AI work there all the same): ON -> Self-Defence -> OFF -> ON. A group goes to the next phase of its
            // most-on launcher: any pair on -> all self-defence, else any self-defence (the player's, or the rules' own - the Standing Orders'
            // self-defence cells in the beta, the Tight rules in the release) -> all off, else all on. A state the rules hold themselves stores no override.
            bool anyOn = false, anySd = false;
            foreach (var p in pairs)
            {
                if (EffectiveAt(unit, w, p.Key, p.Value, s)) { anyOn = true; break; }
                int o0 = Ov(w, s, p.Key.Index, p.Value);
                if (o0 == 2 || (o0 == 0 && RulesSd(unit, p.Key, p.Value, s))) anySd = true;
            }
            int want = anyOn ? 2 : anySd ? -1 : 1;   // 1 on, 2 self-defence, -1 off
            int n = 0, wake = 0;
            var stopped = want == 1 ? null : new List<KeyValuePair<Launcher, List<string>>>();
            var calmed = new List<KeyValuePair<Launcher, List<string>>>();   // on -> self-defence: the offensive engagements end, the defensive ones stay
            foreach (var p in pairs)
            {
                int wasOv = Ov(w, s, p.Key.Index, p.Value);
                bool was = EffectiveAt(unit, w, p.Key, p.Value, s);
                bool wasSd = wasOv == 2 || (wasOv == 0 && RulesSd(unit, p.Key, p.Value, s));   // the click's start state, read before the override is replaced
                bool r = RulesAt(unit, p.Key, p.Value, s);
                bool rsd = !r && RulesSd(unit, p.Key, p.Value, s);   // the rules hold the pair in self-defence themselves (release, Tight)
                int v;   // what the click stores: the state is stored only where it differs from the rules (a self-defence pair the rules hold themselves stores nothing)
                if (want == 2) v = rsd ? 0 : 2;
                else if (want == 1) v = r ? 0 : 1;
                else v = r || rsd ? -1 : 0;
                SetOv(w, s, p.Key.Index, p.Value, v);
                if (!was && EffectiveAt(unit, w, p.Key, p.Value, s)) { w.ClickDom[s] |= p.Value; w.ClickPairs[s].Add(p.Key.Index * 64 + p.Value); wake++; }   // the click turned the pair on
                else if (want == -1 && (was || wasSd)) stopped.Add(new KeyValuePair<Launcher, List<string>>(p.Key, AmmoOfDom(p.Key, p.Value)));   // the click turned the pair off (from on, or from self-defence: its defensive fire ends too)
                else if (want == 2 && was) calmed.Add(new KeyValuePair<Launcher, List<string>>(p.Key, AmmoOfDom(p.Key, p.Value)));   // on -> self-defence: stop firing at the ordinary contacts
                n++;
            }
            if (wake > 0) w.ClickUntil = MissionTime() + ClickGraceSec;
            else if (want == 2)
            {
                // self-defence withdraws the pending chip order of the clicked domains (it is not an order to engage)
                foreach (var p in pairs) w.ClickPairs[s].Remove(p.Key.Index * 64 + p.Value);
                int dom = 0; foreach (var k in w.ClickPairs[s]) dom |= k % 64;
                w.ClickDom[s] = dom;
                if (dom == 0) { w.ClickUntil = 0.0; ChipOrderCancel(unit); }
                // the launchers that were firing at ordinary contacts stop (like the Stop button, threats excepted);
                // the defensive fire (at the unit's threats / attackers) goes on
                CeasePairs(unit, w, calmed, "chip click self-defence at Weapons " + StNames[s], true);
            }
            else if (want == -1)
            {
                // the click off withdraws the wake and the pending chip order of the clicked domains (the order is not wanted any more)
                foreach (var p in pairs) w.ClickPairs[s].Remove(p.Key.Index * 64 + p.Value);
                int dom = 0; foreach (var k in w.ClickPairs[s]) dom |= k % 64;
                w.ClickDom[s] = dom;
                if (dom == 0) { w.ClickUntil = 0.0; ChipOrderCancel(unit); }
                // and it is a Stop order for the launchers it turned off: the game keeps their engagements and waiting orders running otherwise
                // (trace 02:59: the RBU rockets stopped only by a second click on the Stop button) - CeasePairs is the Stop button's core
                CeasePairs(unit, w, stopped, "chip click off at Weapons " + StNames[s]);
            }
            WakeLearn(unit, w);
            var which = new System.Text.StringBuilder();
            foreach (var p in pairs) which.Append(which.Length > 0 ? ", " : "").Append(WpnTag(p.Key.Name)).Append(" #").Append(p.Key.Index).Append(string.IsNullOrEmpty(p.Key.Loc) ? "" : " (" + p.Key.Loc + ")").Append(" dom ").Append(p.Value);
            Trace("chip click: " + UidName(unit) + " " + n + " chip(s) " + (want == 2 ? "self-defence" : want == 1 ? "on" : "off") + " at Weapons " + StNames[s] + ", overrides " + w.OvCount + ": " + which);
        }

        /// <summary>Right click on a chip: the player's overrides of these pairs at the unit's current weapons status are dropped (back to the game's rules).
        /// Pairs that this turns on wake the unit's engage decision for their domain as a click on does (Cycle).</summary>
        public static void ResetToDefault(object unit, List<KeyValuePair<Launcher, int>> pairs)
        {
            if (pairs == null || pairs.Count == 0) return;
            UnitW w;
            if (!UnitsW.TryGetValue(unit, out w) || w.OvCount == 0) return;
            int s = CurSt(unit), n = 0, wake = 0, off = 0;
            var stopped = new List<KeyValuePair<Launcher, List<string>>>();
            foreach (var p in pairs) if (Ov(w, s, p.Key.Index, p.Value) != 0)
            {
                bool wasSd = Ov(w, s, p.Key.Index, p.Value) == 2;
                bool was = EffectiveAt(unit, w, p.Key, p.Value, s);
                SetOv(w, s, p.Key.Index, p.Value, 0);
                bool now = EffectiveAt(unit, w, p.Key, p.Value, s);
                if (!was && now) { w.ClickDom[s] |= p.Value; w.ClickPairs[s].Add(p.Key.Index * 64 + p.Value); wake++; }   // the reset turned the pair on
                else if ((was && !now) || (wasSd && !now)) { w.ClickPairs[s].Remove(p.Key.Index * 64 + p.Value); off++; stopped.Add(new KeyValuePair<Launcher, List<string>>(p.Key, AmmoOfDom(p.Key, p.Value))); }   // the reset turned the pair off (from on, or from self-defence: its defensive fire ends too): the wake of the domain goes with it, the launchers are stopped (CeasePairs)
                n++;
            }
            if (off > 0) { int dom = 0; foreach (var k in w.ClickPairs[s]) dom |= k % 64; w.ClickDom[s] = dom; }
            if (wake > 0) w.ClickUntil = MissionTime() + ClickGraceSec;
            else if (off > 0 && w.ClickDom[s] == 0) { w.ClickUntil = 0.0; ChipOrderCancel(unit); }
            if (stopped.Count > 0) CeasePairs(unit, w, stopped, "chip reset off at Weapons " + StNames[s]);
            WakeLearn(unit, w);
            Trace("chip reset: " + UidName(unit) + " " + n + " override(s) dropped at Weapons " + StNames[s]);
        }

        /// <summary>The pairs the unit's standing orders hold effectively on at its current status (WakeOn), refreshed without waking anything:
        /// once on the first AI pass (WakeOnTransitions) and after every chip click / reset, so the next transition compares against what the click left.</summary>
        static void WakeLearn(object unit, UnitW w)
        {
            try
            {
                var ls = CachedLaunchers(unit, w);
                w.WakeOn.Clear();
                foreach (var l in ls)
                    foreach (var d in Domains)
                    {
                        if ((l.Domains & d) == 0) continue;
                        if (EffectiveAt(unit, w, l, d, CurSt(unit))) w.WakeOn.Add(l.Index * 64 + d);
                    }
            }
            catch (Exception e) { TraceLimited("wake-learn", 60f, "wake learn: " + e.Message); }
        }

        /// <summary>Release: a pair the standing orders turned on WITHOUT a click - the unit's weapons status moved (Tight -&gt; Free releases the AShM
        /// chips) or a doctrine switch flipped (the Wpns tab, a parent doctrine) - wakes the unit's own engage decision for that domain exactly like
        /// a chip click does (ClickDom / ClickUntil): the standing order is the player's order and must not wait on the game's stand-down
        /// (trace 01:03: after the switch to Free the Burevestnik's URK-5 sat behind the in-flight torpedo and the pending SA-N-1 order until a
        /// manual chip click). Player's units only; the beta game runs its own rule machinery (PropertyChanged) and stays untouched. The first
        /// sight only learns the state: a mission load must not wake anything.</summary>
        internal static void WakeOnTransitions(object unit, UnitW w)
        {
            if (!_legacy || !R.B(R.P(unit, "IsPlayerObject"))) return;
            int f = UnityEngine.Time.frameCount;
            if (w.WakeFrame == f) return;
            w.WakeFrame = f;
            int s = CurSt(unit);
            int doc = 0;
            for (int i = 0; i < 3; i++) if (ItemValue(unit, i)) doc |= 1 << i;
            var ta = TightAirItem(unit);
            if (ta != null && R.B(R.P(ta, "ResolvedValue"))) doc |= 8;
            if (w.WakeSt < 0) { w.WakeSt = s; w.WakeDoc = doc; WakeLearn(unit, w); return; }   // the first pass learns the state: no wake
            if (s == w.WakeSt && doc == w.WakeDoc) return;
            string from = StNames[w.WakeSt] + (doc != w.WakeDoc ? " + the rules" : "");
            w.WakeSt = s; w.WakeDoc = doc;
            try
            {
                var ls = CachedLaunchers(unit, w);
                var now = new HashSet<int>();
                foreach (var l in ls)
                    foreach (var d in Domains)
                    {
                        if ((l.Domains & d) == 0) continue;
                        if (EffectiveAt(unit, w, l, d, s)) now.Add(l.Index * 64 + d);
                    }
                int wake = 0; var which = new System.Text.StringBuilder();
                foreach (var key in now)
                {
                    if (w.WakeOn.Contains(key)) continue;
                    Launcher l;
                    if (!w.ByIndex.TryGetValue(key / 64, out l)) continue;
                    if (wake > 0) which.Append(", ");
                    which.Append(WpnTag(l.Name)).Append(" #").Append(l.Index).Append(string.IsNullOrEmpty(l.Loc) ? "" : " (" + l.Loc + ")").Append(" dom ").Append(key % 64);
                    w.ClickDom[s] |= key % 64; w.ClickPairs[s].Add(key); wake++;
                }
                // the falling edge: the pairs the standing orders held on and the transition turned off are a Stop order for their launchers
                // (the owner, 12.12: a chip gone off by any reason resets the attack orders and the intermediate states, the way the Stop button
                // does) - otherwise the mounts the rules no longer admit stay engaging (trace 02:59: the torpedo tubes kept their auto tasks
                // after the status moved back to Tight, and the RBU rockets after the chips were clicked off)
                var offPairs = new List<KeyValuePair<Launcher, List<string>>>();
                foreach (var key in w.WakeOn) if (!now.Contains(key))
                {
                    Launcher l;
                    if (!w.ByIndex.TryGetValue(key / 64, out l)) continue;
                    offPairs.Add(new KeyValuePair<Launcher, List<string>>(l, AmmoOfDom(l, key % 64)));
                }
                w.WakeOn.Clear(); foreach (var key in now) w.WakeOn.Add(key);
                if (wake > 0)
                {
                    w.ClickUntil = MissionTime() + ClickGraceSec;
                    Trace("wake: " + UidName(unit) + " " + which + " turned on by the standing orders at Weapons " + StNames[s] + " (from " + from + "): the unit's own decision wakes for " + ClickGraceSec.ToString("0") + " s");
                }
                if (offPairs.Count > 0) CeasePairs(unit, w, offPairs, "the standing orders at " + StNames[s] + " (from " + from + ")");
            }
            catch (Exception e) { TraceLimited("wake-tr", 60f, "wake on transitions: " + e.Message); }
        }

        /// <summary>The status word of the game ("Free" / "Tight" / "Hold" as the mod's texts give it).</summary>
        static string StWord(int s) { return Loc.T("status." + StNames[s].ToLowerInvariant()); }

        /// <summary>Tooltip text of a chip: what the unit does at its current weapons status, what the rules say (and which rules), the player's override, what a click does (release: the whole cycle and the reset in one line; beta: the next click, the reset when an override stands).</summary>
        public static string ChipTip(object unit, Launcher l, int d, string whom = null)
        {
            int di = Array.IndexOf(Domains, d);
            var w = W(unit);
            int s = CurSt(unit);
            var st = State(unit, l, d);
            if (whom == null) whom = Loc.T("chip.thisLauncher");
            bool on = (st & Chip.On) != 0, rules = (st & Chip.RuleOn) != 0, ov = (st & Chip.Ov) != 0, sd = (st & Chip.Sd) != 0, rsd = (st & Chip.RuleSd) != 0;
            var sb = new StringBuilder(Loc.F("chip2.head", Loc.T("dom." + di), Loc.T("domLong." + di), whom, StWord(s), Loc.T(on ? "chip2.auto" : sd ? "chip2.sd" : "chip2.off")));
            if (rsd) sb.Append('\n').Append(Loc.T("chip2.rulesSd"));   // the rules' own Tight self-defence (2.3.0): the yellow by the rules, no click behind it
            else
            {
                sb.Append('\n').Append(Loc.F("chip2.rules", Loc.T(rules ? "chip2.allow" : "chip2.forbid")));
                if (_legacy)
                {
                    if (!rules && s == 2) sb.Append(' ').Append(Loc.T("chip2.legacyHold"));
                    else if (!rules)
                    {
                        var b = new List<int>();
                        LegacyAllowed(unit, l, d, b);
                        if (s == 1 && d == DAir)
                        {
                            var it = TightAirItem(unit);
                            if (it != null && !R.B(R.P(it, "ResolvedValue"))) b.Add(ItTightAir);
                        }
                        for (int i = 0; i < b.Count; i++) sb.Append(i > 0 ? ", " : " - ").Append(Loc.F("chip.orderItem", ItemLabels[b[i]]));
                    }
                }
                else if (RulesAvailable) sb.Append(rules ? (s == 2 ? RuleRefs(unit, l, d, true) : "") : RuleRefs(unit, l, d, false));
            }
            if (ov) sb.Append('\n').Append(Loc.F("chip2.ov", StWord(s)));
            sb.Append('\n').Append(Loc.T("chip2.cycleRel"));   // the whole three-phase left-click cycle and the right-click reset in one line - the owner asked for the scheme in the hint (2.3.4); in the beta it is the mod's self-defence layer now
            if (!_legacy) sb.Append(RulesNote(unit, l, d));
            return sb.ToString();
        }

        // ------------------------------------------------------------------ the mission save

        const string SaveKey = "AlternativeWeaponsControl_WeaponAuto", OvKey = "AlternativeWeaponsControl_ChipOverrides", SdKey = "AlternativeWeaponsControl_ChipSelfDefence", FreeAirKey = "AlternativeWeaponsControl_FreeUnknownAir", TightAirKey = "AlternativeWeaponsControl_TightHostileAir", EmconKey = "AlternativeWeaponsControl_StrictEmcon", EmconOffKey = "AlternativeWeaponsControl_StrictEmconRadars", MaxTurnsKey = "AlternativeWeaponsControl_MaxTurns", MaxTurnsLevelKey = "AlternativeWeaponsControl_MaxTurnsLevel";

        static void UnitSavePostfix(object __instance, object ini, string sectionName)
        {
            if (ini == null) return;
            try
            {
                UnitW w;
                R.Call(ini, "writeValue", sectionName, VersionKey, AwcPlugin.PluginVersion);
                if (UnitsW.TryGetValue(__instance, out w) && w.FreeAirSet >= 0) R.Call(ini, "writeValue", sectionName, FreeAirKey, w.FreeAirSet.ToString());
                if (UnitsW.TryGetValue(__instance, out w) && w.TightAirSet >= 0) R.Call(ini, "writeValue", sectionName, TightAirKey, w.TightAirSet.ToString());
                if (UnitsW.TryGetValue(__instance, out w) && w.StrictEmcon) R.Call(ini, "writeValue", sectionName, EmconKey, "1");
                if (UnitsW.TryGetValue(__instance, out w) && w.MaxTurns) R.Call(ini, "writeValue", sectionName, MaxTurnsKey, w.TurnsPrev != null ? string.Join(",", Array.ConvertAll(w.TurnsPrev, x => x.ToString())) : "1");
                if (UnitsW.TryGetValue(__instance, out w) && w.TurnsLevel != 2) R.Call(ini, "writeValue", sectionName, MaxTurnsLevelKey, w.TurnsLevel.ToString());
                if (UnitsW.TryGetValue(__instance, out w) && w.StrictEmcon && w.EmconOff.Count > 0) R.Call(ini, "writeValue", sectionName, EmconOffKey, string.Join(",", w.EmconOff.ConvertAll(x => x.ToString()).ToArray()));
                if (UnitsW.TryGetValue(__instance, out w) && w.OvCount > 0)
                {
                    // status:launcher:domains on:domains off
                    var sb = new StringBuilder();
                    for (int st = 0; st < 3; st++)
                    {
                        var idx = new SortedSet<int>(w.OvOn[st].Keys); idx.UnionWith(w.OvOff[st].Keys);
                        foreach (var i in idx)
                        {
                            int on, off; w.OvOn[st].TryGetValue(i, out on); w.OvOff[st].TryGetValue(i, out off);
                            sb.Append(sb.Length > 0 ? "," : "").Append(st).Append(':').Append(i).Append(':').Append(on).Append(':').Append(off);
                        }
                    }
                    R.Call(ini, "writeValue", sectionName, OvKey, sb.ToString());
                }
                if (UnitsW.TryGetValue(__instance, out w))
                {
                    // the self-defence chips (the release game's middle state; in the beta it is the mod's own layer now): their own value, so a save of this
                    // version stays readable by the older ones (they ignore an unknown key)
                    var sb = new StringBuilder();
                    for (int st = 0; st < 3; st++)
                        foreach (var kv in w.OvSd[st])
                            sb.Append(sb.Length > 0 ? "," : "").Append(st).Append(':').Append(kv.Key).Append(':').Append(kv.Value);
                    if (sb.Length > 0) R.Call(ini, "writeValue", sectionName, SdKey, sb.ToString());
                }
            }
            catch (Exception e) { Trace("weapons save: " + e.Message); }
            SavePins(__instance, ini, sectionName);
        }

        static void UnitLoadPostfix(object __instance, object ini, string sectionName)
        {
            try
            {
                if (ini == null) return;
                LoadPins(__instance, ini, sectionName);
                {
                    var sv = R.Call(ini, "readValue", sectionName, VersionKey, "", false) as string;
                    Version v;
                    if (string.IsNullOrEmpty(sv) || !Version.TryParse(sv, out v) || v < new Version(RulesFixedIn)) { var uw = W(__instance); uw.OldRules = true; MigrateTightRules(__instance, uw); }
                }
                { var mt = R.Call(ini, "readValue", sectionName, MaxTurnsKey, "", false) as string; var pp = string.IsNullOrEmpty(mt) ? null : mt.Split(','); int t0, t1, t2, t3;
                  if (pp != null && pp.Length == 4 && int.TryParse(pp[0], out t0) && int.TryParse(pp[1], out t1) && int.TryParse(pp[2], out t2) && int.TryParse(pp[3], out t3)) { var uw = W(__instance); uw.MaxTurns = true; _maxTurnsAny = true; uw.TurnsPrev = new[] { t0, t1, t2, t3 }; }
                  else if (mt == "1") { var uw = W(__instance); uw.MaxTurns = true; _maxTurnsAny = true; } }
                { var ml = R.Call(ini, "readValue", sectionName, MaxTurnsLevelKey, "", false) as string; int lv; if (int.TryParse(ml, out lv) && lv >= 0 && lv <= 3) W(__instance).TurnsLevel = lv; }
                { var fa = R.Call(ini, "readValue", sectionName, FreeAirKey, "", false) as string; if (fa == "1" || fa == "0") W(__instance).FreeAirSet = fa == "1" ? 1 : 0; }
                { var ta = R.Call(ini, "readValue", sectionName, TightAirKey, "", false) as string; if (ta == "1" || ta == "0") { var wl = W(__instance); wl.TightAirSet = ta == "1" ? 1 : 0; wl.DocFrame = -1; } }
                if ((R.Call(ini, "readValue", sectionName, EmconKey, "", false) as string) == "1") { var uw = W(__instance); uw.StrictEmcon = true; _trimAny = true; var rs = R.Call(ini, "readValue", sectionName, EmconOffKey, "", false) as string; if (!string.IsNullOrEmpty(rs)) foreach (var part in rs.Split(',')) { int ix; if (int.TryParse(part, out ix)) uw.EmconOff.Add(ix); } }
                var w = W(__instance);
                for (int st = 0; st < 3; st++) { w.OvOn[st].Clear(); w.OvOff[st].Clear(); w.OvSd[st].Clear(); }
                var s = R.Call(ini, "readValue", sectionName, OvKey, "", false) as string;
                if (!string.IsNullOrEmpty(s))
                {
                    foreach (var part in s.Split(','))
                    {
                        var kv = part.Split(':');
                        int st, i, on, off;
                        if (kv.Length != 4 || !int.TryParse(kv[0], out st) || st < 0 || st > 2 || !int.TryParse(kv[1], out i) || !int.TryParse(kv[2], out on) || !int.TryParse(kv[3], out off)) continue;
                        on &= DAll; off &= DAll & ~on;
                        if (on != 0) w.OvOn[st][i] = on;
                        if (off != 0) w.OvOff[st][i] = off;
                    }
                }
                else
                {
                    // a save of an older version: its switches were "off by the player" at every weapons status
                    s = R.Call(ini, "readValue", sectionName, SaveKey, "", false) as string;
                    if (!string.IsNullOrEmpty(s))
                        foreach (var part in s.Split(','))
                        {
                            var kv = part.Split(':');
                            int i, m;
                            if (kv.Length == 2 && int.TryParse(kv[0], out i) && int.TryParse(kv[1], out m) && (m & DAll) != 0) for (int st = 0; st < 3; st++) w.OvOff[st][i] = m & DAll;
                        }
                }
                // the self-defence chips (release): their own value of this and later versions, an older one ignores it
                var sdv = R.Call(ini, "readValue", sectionName, SdKey, "", false) as string;
                if (!string.IsNullOrEmpty(sdv))
                    foreach (var part in sdv.Split(','))
                    {
                        var kv = part.Split(':');
                        int st, i, m;
                        if (kv.Length != 3 || !int.TryParse(kv[0], out st) || st < 0 || st > 2 || !int.TryParse(kv[1], out i) || !int.TryParse(kv[2], out m)) continue;
                        m &= DAll;
                        if (m != 0) w.OvSd[st][i] = m;
                    }
                // saves of 2.2.0 - 2.3.0 (the SetOv slip): a self-defence pair sat in OvOn as well - the sd bit wins, its on bit goes
                for (int st = 0; st < 3; st++)
                    foreach (var kv in w.OvSd[st]) SetMask(w.OvOn[st], kv.Key, kv.Value, false);
                int n = 0, non = 0, nsd = 0;
                for (int st = 0; st < 3; st++) { n += w.OvOn[st].Count + w.OvOff[st].Count + w.OvSd[st].Count; non += w.OvOn[st].Count; nsd += w.OvSd[st].Count; }
                w.OvCount = n; w.OvOnCount = non; w.OvSdCount = nsd; w.OvVersion++;
                w.OnSetVersion = -1;   // SdAmmo is rebuilt with the On sets on the next use
                w.SnapInit = false;
                if (n > 0 && (object)Active != null) Active.Verbose("weapons: " + n + " chip override(s) loaded for " + UidName(__instance));
            }
            catch (Exception e) { Trace("weapons load: " + e.Message); }
        }
    }
}
