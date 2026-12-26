// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The beta game: the Standing Orders as levels of aggression per ammunition x target category, kept in the rule sets of the game (Taskforce / Formation / Unit).
    /// A cell the player sets is one rule of the scope's own rule list: IncludeAmmo = { the ammunition }, DomainMask = all, WeaponMask = 0, TargetMask = the category bits of the
    /// cells that have the same level, Policy = the level (Never = Off, WeaponsFree = Free, WeaponsTight = Tight, Always = Hold). The mod's rules are put first, so they win in their scope;
    /// the rest of the list (the game's own rules, the player's own) is not touched. A cell with no such rule follows the level above (the parent's rules), the game decides about the rest.
    /// </summary>
    public partial class AwcPlugin
    {
        /// <summary>The levels: the game's AutoEngagePolicy numbers (Never = 0 ... Always = 3). -1 = nothing set (follows the level above).
        /// The level values of the own maps carry the SELF-DEFENCE modifier as +4 (5 Free+SD, 6 Tight+SD, 7 Always+SD; 4 would be Never+SD and is never written -
        /// it reads back as plain Never): a cell in self-defence is the same rule with the game's own condition OnlyIfTargetingUs set (the rule then lets only the
        /// unit's threats through, the game's rule engine answers the rest) - it lives in the rule set like every level, so the game saves it with the doctrine.</summary>
        public const int SoOff = 0, SoFree = 1, SoTight = 2, SoHold = 3, SoNone = -1, SoSdBit = 4;

        /// <summary>The rule holds the pair in self-defence: the mod's signature - the one condition OnlyIfTargetingUs and nothing else (no closing, no range, no saturation).
        /// The game's own rules with the same condition read as self-defence too (they mean the same; the table just edits them as its own cells then).</summary>
        static bool IsModSdCondition(object rule)
        {
            if (!R.B(R.F(rule, "OnlyIfTargetingUs"))) return false;
            if (R.B(R.F(rule, "OnlyIfClosing")) || R.B(R.F(rule, "OnlyInWeaponRange")) || R.Fl(R.F(rule, "MaxRangeNm")) > 0f) return false;
            return true;
        }

        /// <summary>A rule the table may edit as its own: without conditions, or with the one self-defence condition (IsModSdCondition).</summary>
        static bool RulePlainOrSd(object rule)
        {
            if (!R.B(R.P(rule, "HasConditions"))) return true;
            return IsModSdCondition(rule) && !R.B(R.P(rule, "HasSaturation")) && !R.B(R.P(rule, "HasShotRange"));
        }

        /// <summary>The level value of a rule: the policy + the self-defence bit (a Never rule loses it: it makes no difference there).</summary>
        static int RuleLevel(object rule)
        {
            int pol = Convert.ToInt32(R.F(rule, "Policy"));
            if (pol != SoOff && IsModSdCondition(rule)) return pol + SoSdBit;
            return pol;
        }

        public const int ScopeTaskforce = 0, ScopeFormation = 1, ScopeUnit = 2;

        static int CountOf(object set)
        {
            int n = 0; var e = set as IEnumerable;
            if (e != null) foreach (var x in e) n++;
            return n;
        }

        /// <summary>A rule of the mod: some ammunition included, no weapon class, no excluded ammunition, no conditions but the one self-defence one (the HashSets of the game are not ICollection: counted by walking).</summary>
        static bool IsModRule(object rule)
        {
            if (rule == null) return false;
            if (CountOf(R.F(rule, "IncludeAmmo")) < 1 || Convert.ToInt32(R.F(rule, "WeaponMask")) != 0) return false;
            if (CountOf(R.F(rule, "ExcludeAmmo")) > 0) return false;
            return RulePlainOrSd(rule);
        }

        /// <summary>A class rule of the mod: a weapon class (or the two classes of a merged group) and nothing else - no ammunition lists, no conditions, no range limits, no saturation, no shot range; not the catch-all.</summary>
        static bool IsModClassRule(object rule)
        {
            if (rule == null || IsCatchAll(rule)) return false;
            int w = Convert.ToInt32(R.F(rule, "WeaponMask"));
            if (w == 0 || w >= (1 << 12)) return false;
            if (CountOf(R.F(rule, "IncludeAmmo")) > 0 || CountOf(R.F(rule, "ExcludeAmmo")) > 0 || CountOf(R.F(rule, "RangeLimits")) > 0) return false;
            return RulePlainOrSd(rule) && !R.B(R.P(rule, "HasSaturation")) && !R.B(R.P(rule, "HasShotRange"));
        }

        static bool IsModAny(object rule) { return IsModRule(rule) || IsModClassRule(rule); }

        /// <summary>The key of a weapon class in the level maps (SoReadOwn / SoEdit): '@' + the class bit; ammunition ids are the other keys.</summary>
        public static string SoClsKey(int bit) { return "@" + bit; }

        /// <summary>The rule of the option "weapons that no rule covers": any domain, every weapon class, any target, no ammunition lists, no conditions. The game takes the first rule that matches, so it is kept last.</summary>
        static int AllClasses() { return (1 << Enum.GetValues(_tAeClass).Length) - 1; }

        static bool IsCatchAll(object rule)
        {
            if (rule == null || CountOf(R.F(rule, "IncludeAmmo")) > 0 || CountOf(R.F(rule, "ExcludeAmmo")) > 0 || R.B(R.P(rule, "HasConditions"))) return false;
            return Convert.ToInt32(R.F(rule, "WeaponMask")) == AllClasses() && Convert.ToInt32(R.F(rule, "TargetMask")) == 1023 && Convert.ToInt32(R.F(rule, "DomainMask")) != 0;
        }

        /// <summary>Weapons that no rule of the Standing Orders covers never fire by themselves in the beta (the end of AutoEngageRules.PermitsFrom is "return false" = Never). The table's
        /// option for them is an ordinary rule of the game, the last one, "any domain, any weapon, any target" (SoSetUncovered): nothing is patched. The captions of the four values
        /// (pick.* in the language files); the index is the game's AutoEngagePolicy: Hold Fire = Never 0 (no such rule), Auto-fire on Free / Tight / Hold = WeaponsFree 1 / WeaponsTight 2 / Always 3.</summary>
        internal static readonly string[] UncoveredNames = { "HoldFire", "AutoFree", "AutoTight", "AutoHold" };

        /// <summary>The level the set gives to the weapons no rule covers, for the shooter domains in dm: the policy of its first catch-all rule that covers one of them (the rules it uses, its parent's when it is not its own); none = Off (Never: the game's own).</summary>
        public static int SoUncovered(object set, int dm)
        {
            try
            {
                var rules = set == null ? null : R.P(set, "ResolvedRules") as IList;
                if (rules != null) foreach (var r in rules) if (IsCatchAll(r) && (Convert.ToInt32(R.F(r, "DomainMask")) & dm) != 0) return Convert.ToInt32(R.F(r, "Policy"));
            }
            catch (Exception e) { TraceLimited("so-uncovered", 60f, "so uncovered: " + e.Message); }
            return SoOff;
        }

        /// <summary>Sets the level of the weapons no rule covers for the domains in dm: they leave the catch-all rules of the set's own list, and one rule at the end takes them (Off: none). One notification.</summary>
        public static void SoSetUncovered(object set, int dm, int level)
        {
            if (set == null || _tAeRule == null || _tAePolicy == null) return;
            try
            {
                if (!R.B(R.P(set, "IsSet"))) R.SetP(set, "IsSet", true);
                var own = R.P(set, "Rules") as IList;
                if (own == null) return;
                for (int i = own.Count - 1; i >= 0; i--)
                {
                    if (!IsCatchAll(own[i])) continue;
                    int m = Convert.ToInt32(R.F(own[i], "DomainMask")) & ~dm;
                    if (m == 0) own.RemoveAt(i); else R.SetF(own[i], "DomainMask", m);
                }
                if (level > SoOff && level <= SoHold)
                {
                    var rule = Activator.CreateInstance(_tAeRule);
                    R.SetF(rule, "DomainMask", dm);
                    R.SetF(rule, "WeaponMask", AllClasses());   // a rule with no weapon class matches only the ammunition it lists
                    R.SetF(rule, "TargetMask", 1023);
                    R.SetF(rule, "Policy", Enum.ToObject(_tAePolicy, level));
                    own.Add(rule);
                }
                SoNotify(set);
            }
            catch (Exception e) { Trace("so set uncovered: " + e.Message); }
        }

        public static int AllDomains() { return (1 << Enum.GetValues(_tAeDomain).Length) - 1; }

        /// <summary>The own levels of the set for the shooter domains in dm: ammunition -> level per category (SoNone), from the mod's rules that cover one of them (the first rule wins). Nothing when the set is not its own copy.</summary>
        public static Dictionary<string, int[]> SoReadOwn(object set, int dm)
        {
            var map = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            if (set == null || !R.B(R.P(set, "IsSet"))) return map;
            var own = R.P(set, "Rules") as IList;
            if (own == null) return map;
            foreach (var rule in own)
            {
                bool cr = IsModClassRule(rule);
                if ((!cr && !IsModRule(rule)) || (Convert.ToInt32(R.F(rule, "DomainMask")) & dm) == 0) continue;
                int tm = Convert.ToInt32(R.F(rule, "TargetMask")), pol = RuleLevel(rule);
                var keys = new List<string>();
                if (cr) { int w = Convert.ToInt32(R.F(rule, "WeaponMask")); for (int k = 0; k < 12; k++) if ((w & (1 << k)) != 0) keys.Add(SoClsKey(1 << k)); }
                else foreach (var x in (IEnumerable)R.F(rule, "IncludeAmmo")) { var a = x as string; if (a != null) keys.Add(a); }
                foreach (var a in keys)
                {
                    int[] lv; if (!map.TryGetValue(a, out lv)) { lv = new int[10]; for (int i = 0; i < 10; i++) lv[i] = SoNone; map[a] = lv; }
                    for (int i = 0; i < 10; i++) if ((tm & (1 << i)) != 0 && lv[i] == SoNone) lv[i] = pol;
                }
            }
            return map;
        }

        /// <summary>Changes the levels of the set for the shooter domains in dm in one go: edit(map) changes the own levels (called once per domain); the mod's rules are written again as few as possible -
        /// one rule for every level + category mask + domain mask, with all the ammunition that has them (a preset is a few rules, not one per ammunition). The levels of the other domains are kept
        /// (a rule that covered several domains is split). The other rules stay. One notification.</summary>
        public static void SoEdit(object set, int dm, Action<Dictionary<string, int[]>> edit) { SoEdit(set, dm, (d, map) => edit(map)); }

        /// <summary>The same, the edit also gets the index of the shooter domain whose levels it changes.</summary>
        public static void SoEdit(object set, int dm, Action<int, Dictionary<string, int[]>> edit)
        {
            if (set == null || _tAeRule == null || _tAePolicy == null) return;
            try
            {
                if (!R.B(R.P(set, "IsSet"))) R.SetP(set, "IsSet", true);   // an own copy of the inherited rules
                var own = R.P(set, "Rules") as IList;
                if (own == null) return;
                int nd = Enum.GetValues(_tAeDomain).Length;
                var maps = new Dictionary<string, int[]>[nd];
                for (int d = 0; d < nd; d++) { maps[d] = SoReadOwn(set, 1 << d); if ((dm & (1 << d)) != 0) edit(d, maps[d]); }
                for (int i = own.Count - 1; i >= 0; i--) if (IsModAny(own[i])) own.RemoveAt(i);
                var dmOf = new Dictionary<string, int>();   // key|level|category mask -> the domains that have it (key = ammunition id or a class key)
                for (int d = 0; d < nd; d++)
                    foreach (var kv in maps[d])
                    {
                        var byLevel = new int[8];   // 0..3 the plain levels, 4..7 the self-defence ones (4 unused: Never keeps no modifier)
                        for (int c = 0; c < 10; c++) if (kv.Value[c] >= 0 && kv.Value[c] <= 7) byLevel[kv.Value[c]] |= 1 << c;
                        for (int lv = 0; lv < 8; lv++)
                        {
                            if (byLevel[lv] == 0) continue;
                            string key = kv.Key + "|" + lv + "|" + byLevel[lv]; int m; dmOf.TryGetValue(key, out m); dmOf[key] = m | (1 << d);
                        }
                    }
                // ammunition: one rule per level + category mask + domain mask with all the ammunition that has it (exceptions, first);
                // classes: one rule per level + category mask + domain mask with all the classes that have it (WeaponMask = their bits; no ammunition list)
                var groups = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);   // kind|level|category mask|domain mask -> ammunition ids / class bits
                foreach (var kv in dmOf)
                {
                    var f = kv.Key.Split('|');   // ammo ids have no '|' (IsStorableAmmoName)
                    string g = (f[0].StartsWith("@") ? "1|" : "0|") + f[1].PadLeft(2, '0') + "|" + f[2].PadLeft(5, '0') + "|" + kv.Value.ToString().PadLeft(3, '0');
                    List<string> l; if (!groups.TryGetValue(g, out l)) groups[g] = l = new List<string>();
                    l.Add(f[0]);
                }
                int at = 0;
                foreach (var g in groups)
                {
                    var f = g.Key.Split('|');
                    var chunks = new List<int>();   // class rules: the WeaponMask of each rule (all classes + all targets would read as the catch-all: split off one class)
                    if (f[0] == "1")
                    {
                        int w = 0; foreach (var k in g.Value) w |= int.Parse(k.Substring(1));
                        if (w == AllClasses() && int.Parse(f[2]) == 1023) { int low = w & -w; chunks.Add(low); chunks.Add(w & ~low); } else chunks.Add(w);
                    }
                    else chunks.Add(0);
                    foreach (var w in chunks)
                    {
                        var rule = Activator.CreateInstance(_tAeRule);
                        int lv = int.Parse(f[1]);
                        R.SetF(rule, "DomainMask", int.Parse(f[3]));
                        R.SetF(rule, "WeaponMask", w);
                        R.SetF(rule, "TargetMask", int.Parse(f[2]));
                        R.SetF(rule, "Policy", Enum.ToObject(_tAePolicy, lv & 3));
                        if (lv >= SoSdBit && (lv & 3) != 0) R.SetF(rule, "OnlyIfTargetingUs", true);   // the self-defence modifier: the game's own condition answers the threats only
                        if (f[0] == "0") { var inc = R.F(rule, "IncludeAmmo"); foreach (var a in g.Value) R.Call(inc, "Add", a); }
                        own.Insert(at++, rule);
                    }
                }
                SoNotify(set);
            }
            catch (Exception e) { Trace("so edit: " + e.Message); }
        }

        /// <summary>The level the rule list gives the ammunition (of the weapon classes in 'cls') against the category, with the self-defence bit (SoSdBit):
        /// the first matching rule without conditions but the one self-defence one; the catch-all rule (listed = false) or Never when none.
        /// A rule with other conditions is skipped (its condition decides at the firing itself, the table cannot read it statically).</summary>
        public static int SoResolved(object unit, object set, string ammo, int cls, int cat, out bool listed)
        {
            listed = false;
            try
            {
                var rules = set == null ? null : R.P(set, "ResolvedRules") as IList;
                if (_miMatches == null) _miMatches = _tAeRule.GetMethod("Matches", BindingFlags.Instance | BindingFlags.Public);
                if (rules != null && _miMatches != null)
                {
                    var dom = _miDomainOf.Invoke(null, new[] { unit });
                    var catv = Enum.ToObject(_tAeCat, cat);
                    for (int k = 0; k < 12; k++)
                    {
                        if ((cls & (1 << k)) == 0) continue;
                        var clsv = Enum.ToObject(_tAeClass, k);
                        if (!(bool)_miCanEngage.Invoke(null, new[] { clsv, catv })) continue;
                        foreach (var rule in rules)
                        {
                            if (rule == null || !RulePlainOrSd(rule) || !(bool)_miMatches.Invoke(rule, new object[] { dom, clsv, catv, ammo, null })) continue;
                            if (IsCatchAll(rule)) return Convert.ToInt32(R.F(rule, "Policy"));   // the option for the unlisted weapons: not "listed", no modifier of its own
                            listed = true;
                            return RuleLevel(rule);
                        }
                        break;
                    }
                }
            }
            catch (Exception e) { TraceLimited("so-resolved", 60f, "so resolved: " + e.Message); }
            return SoOff;   // no rule decides: Never (the game's own)
        }

        /// <summary>The level one step above the set: what its parent's rules give (the same set's own rules when it has no parent: "by the rules of the game").</summary>
        public static int SoAbove(object unit, object set, string ammo, int cls, int cat, out bool hasParent)
        {
            var p = set == null ? null : R.P(set, "ParentSetting");
            hasParent = p != null;
            bool listed;
            return SoResolved(unit, p ?? set, ammo, cls, cat, out listed);
        }

        public static void SoNotify(object set) { try { R.Call(set, "NotifyRulesChanged"); } catch { } }
    }
}
