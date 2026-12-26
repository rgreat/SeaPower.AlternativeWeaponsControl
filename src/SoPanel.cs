// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.ComponentModel;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Noesis;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The Standing Orders matrix on the Weapons tab (beta game): rows = the sections of the tab, expandable into ammunition types; columns = AIR / MSL / SUR / SUB / LND, one of them expandable
    /// into the game's target categories; a cell = the level (Off / Free / Tight / Hold) of the scope chosen above (Taskforce / Formation / Unit). The levels are rules of that scope's rule set (SoModel.cs).
    /// A filled circle = set in this scope; an orange ring with the level's icon = comes from the level above; a half-filled circle = a collapsed group whose cells differ.
    /// </summary>
    public partial class AwcPlugin
    {
        sealed class SoRow { public string Ammo, Name, Sub; public int Cls, Section, Dom; public bool[] Cat = new bool[10]; public object Unit; public bool Absent;
            public List<SoRow> Alt;   // the same ammunition in the other groups (dual role): a cell its own class cannot engage is the cell of the class that can, in every group
            public SoRow Native;      // this row with only the cells of its own class: for the group line (the group's rule does not decide the other cells)
        }
        /// <summary>One section of the game's Standing Orders screen (one tab = one rule set): who it speaks for and where it is shown.</summary>
        sealed class SoCtx
        {
            public object Set, Shared, Cur; public List<object> Units = new List<object>(); public ContentControl Slot; public Expander Exp; public object Cvm, Vm, Tab, ExHooked; public IList Items; public bool Fill; public int Tries; public ScrollViewer Scroll; public int FitWait; public Thickness? ExMargin; public Grid SideGrid; public TextBlock SideHead; public string SideText; public UIElement SideSummary; public ScrollViewer SideHelp; public readonly List<UIElement> Hidden = new List<UIElement>(); public FrameworkElement View; public bool Embedded; public PropertyChangedEventHandler OnSet; public string Sig, AboveSig, BuildSig; public float Born; public int Scope, Dom, RowsDom; public object Hooked;
            public List<SoRow> Rows;                                              // the ammunition of the units: read once per opening
            public Dictionary<string, int[]> Own;                                 // ammunition -> own level per category (SoNone), read once per build
            public readonly List<Action> Upd = new List<Action>();   // redraw one cell / the foot in place (a click does not rebuild the table)
            public readonly Dictionary<string, int> Above = new Dictionary<string, int>();   // ammo|cat -> level of the level above (cached while the parent's rules are the same)
            public readonly HashSet<string> Rule = new HashSet<string>();         // ammo|cat: the level above comes from a parent (not by the rules of the game)
            public readonly Dictionary<string, int> RuleNo = new Dictionary<string, int>();   // ammo|cat -> number of the deciding rule in the tab's list (0: none); cleared on every change
        }
        sealed class SoUi
        {
            public readonly HashSet<int> OpenDomains = new HashSet<int>();   // the domains whose categories are shown (any number)
            public int Dom = 0;   // the shooter domain of the table on the Global Standing Orders (the tabs: Aircraft, Helicopter, Ship, Submarine, Land)
            public int View = 1;   // 0 changes only, 1 available (the weapons of the units), 2 everything (+ rules of weapons that are not in these units)
            public readonly HashSet<int> OpenSections = new HashSet<int>();
            public string Preset;   // the preset shown in the drop-down (the last chosen / saved one); null = the default one
            public int Naming;      // 0, 1 = the name of a new preset is being typed, 2 = a new name for Preset
            public string NameText; // what was typed (kept over a rebuild)
        }
        static readonly SoUi So = new SoUi();

        static readonly Color SoFreeC = Color.FromRgb(79, 191, 138), SoTightC = Color.FromRgb(237, 224, 74), SoHoldC = Color.FromRgb(229, 88, 79),
                              SoOffC = Color.FromRgb(138, 144, 153), SoPalmC = Color.FromRgb(208, 224, 244), SoFollowC = Color.FromRgb(232, 135, 43), SoRuleC = Color.FromRgb(95, 103, 114);
        const string IconPalm = "M 6.5 11 L 6.5 5.5 Q 6.5 4 8 4 Q 9.5 4 9.5 5.5 L 9.5 3.5 Q 9.5 2 11 2 Q 12.5 2 12.5 3.5 L 12.5 4 Q 12.5 2.5 14 2.5 Q 15.5 2.5 15.5 4 L 15.5 5.5 Q 15.5 4.5 17 4.5 Q 18.5 4.5 18.5 6 L 18.5 14 Q 18.5 21 12 21 Q 8 21 6 17 L 3.5 12.5 Q 3 11.2 4.4 10.8 Q 5.5 10.6 6.5 12 Z",
                     IconShield = "M 12 2 L 20.5 5 L 20.5 12 Q 20.5 18.5 12 22 Q 3.5 18.5 3.5 12 L 3.5 5 Z";

        static Color SoColor(int level) { return level == SoFree ? SoFreeC : level == SoTight ? SoTightC : level == SoHold ? SoHoldC : SoOffC; }
        /// <summary>The level's name in the game's own words (the Standing Orders rule list: Never / Weapons Free / Weapons Tight / Always (even on Hold)), in the game's language.</summary>
        static string SoName(int level) { return GameText("AutoEngagePolicy", PolicyKeys[level]); }

        // colored words in a tooltip: U+0001 + a letter + text + U+0002 (n never, f free, t tight, a always / hold, w weapon, c target, k source)
        static string Mk(char code, string text) { return "\u0001" + code + text + "\u0002"; }
        static char SoCode(int level) { return level == SoFree ? 'f' : level == SoTight ? 't' : level == SoHold ? 'a' : 'n'; }
        static string SoNameM(int level)
        {
            string t = Mk(SoCode(SoLvlOf(level)), SoName(SoLvlOf(level)));
            return SoIsSd(level) ? t + " " + Mk('k', "[" + Loc.T("so.sdTag") + "]") : t;
        }
        static Color MkColor(char code)
        {
            switch (code)
            {
                case 'f': return SoFreeC; case 't': return SoTightC; case 'a': return SoHoldC; case 'n': return Color.FromRgb(176, 182, 190);
                case 'w': return Color.FromRgb(255, 255, 255); case 'c': return Color.FromRgb(120, 185, 235); case 'k': return Color.FromRgb(232, 150, 70);
                default: return Color.FromRgb(214, 218, 223);
            }
        }

        /// <summary>The game's words for the texts: 0 Never, 1 Weapons Free, 2 Weapons Tight, 3 Always (even on Hold), 4 Weapons Hold, 5-7 Free / Tight / Always (short), 8 the domains.
        /// marked: the words are colored (for tooltips).</summary>
        static object[] SoArgs(bool marked = false)
        {
            string n = GameText("AutoEngagePolicy", "Never"), f = GameText("AutoEngagePolicy", "WeaponsFree"), t = GameText("AutoEngagePolicy", "WeaponsTight"), a = GameText("AutoEngagePolicy", "Always"),
                   h = GameText("BottomRow", "WeaponStatusHold"), sf = GameText("AutoEngagePolicyShort", "WeaponsFree"), st = GameText("AutoEngagePolicyShort", "WeaponsTight"), sa = GameText("AutoEngagePolicyShort", "Always");
            if (marked) { n = Mk('n', n); f = Mk('f', f); t = Mk('t', t); a = Mk('a', a); h = Mk('a', h); sf = Mk('f', sf); st = Mk('t', st); sa = Mk('a', sa); }
            return new object[] { n, f, t, a, h, sf, st, sa, Loc.T("dom.0") + ", " + Loc.T("dom.1") + ", ..." };
        }

        /// <summary>A tooltip that wraps only what is too long for one line (a phrase per line; the lines of the text kept); the colored words of the markup.</summary>
        static void SetTipWrap(DependencyObject e, string s)
        {
            if (s == null) { ToolTipService.SetToolTip(e, null); return; }
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 600f };
            if (s.IndexOf('\u0001') < 0) tb.Text = s;
            else
            {
                int pos = 0;
                while (pos < s.Length)
                {
                    int a = s.IndexOf('\u0001', pos);
                    if (a < 0) { tb.Inlines.Add(new Run(s.Substring(pos))); break; }
                    if (a > pos) tb.Inlines.Add(new Run(s.Substring(pos, a - pos)));
                    int b = s.IndexOf('\u0002', a + 2);
                    if (b < 0) { tb.Inlines.Add(new Run(s.Substring(a + 2))); break; }
                    var r = new Run(s.Substring(a + 2, b - a - 2)); r.Foreground = WC.B(MkColor(s[a + 1]));
                    tb.Inlines.Add(r);
                    pos = b + 1;
                }
            }
            ToolTipService.SetToolTip(e, tb);
            ToolTipService.SetShowDuration(e, int.MaxValue);
        }

        static bool SoAvailable { get { return !_legacy && RulesAvailable; } }

        /// <summary>The level value with the self-defence bit (SoSdBit) decoded: the level (0 Never, 1 Free, 2 Tight, 3 Always) and the modifier.</summary>
        static int SoLvlOf(int v) { return v >= SoSdBit ? v - SoSdBit : v; }
        static bool SoIsSd(int v) { return v >= SoSdBit && v - SoSdBit != SoOff; }

        /// <summary>The icon of a level: Never = the palm; the three levels of auto-fire = the same crosshair (ring, four marks, centre dot) in the level colour: green Free, yellow Tight, red Hold -
        /// in self-defence the crosshair becomes the shield (2.4.x, the owner): the level keeps its colour, the shield says "only the threats".</summary>
        static FrameworkElement SoShape(int level, Color c, float size, bool sd = false)
        {
            if (level == SoOff)
                return new Path { Data = Geometry.Parse(IconPalm), Fill = WC.B(c), Stretch = Stretch.Uniform, Width = size, Height = size,
                                  HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0f, 0f, 1f, 0f), IsHitTestVisible = false };   // the palm's mass lies right of its box centre: moved half a pixel left
            if (sd)
                return new Path { Data = Geometry.Parse(IconShield), Fill = WC.B(Color.FromArgb(77, c.R, c.G, c.B)), Stroke = WC.B(c), StrokeThickness = 1.6f, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                                  Stretch = Stretch.Uniform, Width = size * 1.1f, Height = size * 1.1f, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };   // the shield's inside is the pen colour at 70% transparency (30% opaque; the owner: "прозрачность = 70%")
            float sz = size * 1.15f;
            const string d = "M 12 2 L 12 6 M 12 18 L 12 22 M 2 12 L 6 12 M 18 12 L 22 12 M 6 12 A 6 6 0 1 0 18 12 A 6 6 0 1 0 6 12 Z";   // one crosshair for Free / Tight / Hold: the level is the colour
            var g = new Grid { Width = sz, Height = sz, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            g.Children.Add(new Path { Data = Geometry.Parse(d), Stroke = WC.B(c), StrokeThickness = 1.6f, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                                      Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch });
            g.Children.Add(new Ellipse { Width = sz * 0.14f, Height = sz * 0.14f, Fill = WC.B(c), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return g;
        }

        /// <summary>One cell: state 0 set here, 1 follows the level above, 2 mixed, 3 rule of the game (nothing set anywhere).</summary>
        /// <summary>A mixed cell made of exactly two looks: the left half of the first, the right half of the second.</summary>
        static FrameworkElement SoChipHalves(int vA, int vB)
        {
            // two whole circles, each clipped to its half; the left one a half pixel past the middle and drawn over the right one: no hairline gap from anti-aliasing at the join
            var g = new Grid { Width = 28f, Height = 28f, Background = WC.Clear };
            var b = SoChip(vB / 8, vB % 8 - 1, false, false); b.Clip = Geometry.Parse("M 14 0 L 28 0 L 28 28 L 14 28 Z");
            var a = SoChip(vA / 8, vA % 8 - 1, false, false); a.Clip = Geometry.Parse("M 0 0 L 14.5 0 L 14.5 28 L 0 28 Z");
            g.Children.Add(b); g.Children.Add(a);
            return g;
        }

        static FrameworkElement SoMixedChip(int state, int level, bool anySet, bool anyFollow, List<int> vars)
        {
            if (state == 2 && vars != null && vars.Count == 2) return vars[1] / 8 == 3 ? SoChipHalves(vars[1], vars[0]) : SoChipHalves(vars[0], vars[1]);   // the look by the rules of the game (grey ring) is the left half
            return SoChip(state < 0 ? 3 : state, level == SoNone ? SoOff : level, anySet, anyFollow);
        }

        /// <summary>One circle. Set here = disc tinted with the level colour + a ring of it; from the level above = dashed orange ring; rule of the game = thin grey ring and a dimmed icon.</summary>
        static FrameworkElement SoChip(int state, int level, bool anySet, bool anyFollow)
        {
            var g = new Grid { Width = 28f, Height = 28f, Background = WC.Clear };
            const float D = 22f;
            if (state == 2)
            {
                g.Children.Add(new Ellipse { Width = D, Height = D, Stroke = WC.B(anyFollow ? SoFollowC : SoFreeC), StrokeThickness = 1.6f, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                g.Children.Add(new Path { Data = Geometry.Parse("M 11 0 A 11 11 0 0 0 11 22 Z"), Fill = WC.B(anySet ? SoFreeC : SoFollowC), Width = 11f, Height = 22f, Stretch = Stretch.Fill,
                                          HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0f, 0f, 11f, 0f), IsHitTestVisible = false });
                return g;
            }
            Color c = SoColor(SoLvlOf(level)), ico = SoLvlOf(level) == SoOff ? SoPalmC : c;
            var ring = new Ellipse { Width = D, Height = D, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            if (state == 0) { ring.Fill = WC.B(Color.FromArgb(51, ico.R, ico.G, ico.B)); ring.Stroke = WC.B(c); ring.StrokeThickness = 1.8f; }
            else if (state == 1) { ring.Fill = WC.B(Color.FromArgb(51, ico.R, ico.G, ico.B)); ring.Stroke = WC.B(SoFollowC); ring.StrokeThickness = 1.8f; ring.StrokeDashArray = "2.2 1.6"; }
            else { ring.Fill = WC.B(Color.FromArgb(51, ico.R, ico.G, ico.B)); ring.Stroke = WC.B(SoRuleC); ring.StrokeThickness = 1.4f; }
            g.Children.Add(ring);
            g.Children.Add(SoShape(SoLvlOf(level), state == 3 ? Color.FromArgb(205, ico.R, ico.G, ico.B) : ico, 13f, SoIsSd(level)));
            return g;
        }

        /// <summary>The group of a weapon class of the game: the class itself (the groups of the table are the game's weapon classes, named as in its rule editor).</summary>
        static int SoGroupOf(int k) { return k; }

        /// <summary>The cannons and machine guns of aircraft and helicopters are CIWS mounts in the game: for them the group is Guns (as in the Weapons tab).</summary>
        static int SoGroup(int k, int dm) { return k == 1 && dm != 0 && (dm & ~3) == 0 ? 0 : k; }

        /// <summary>The name of a group: the game's own name of the weapon class (Surface-to-air missiles, Torpedo: Lightweight ...).</summary>
        static string SoSecName(int k)
        {
            try { return AeLabel("WeaponClass", Enum.ToObject(_tAeClass, k)); } catch { return "#" + k; }
        }

        /// <summary>The domains a weapon class can be set against in the table (anti-ship / land attack weapons: no air; ASW weapons: submarines, ships, missiles).</summary>
        static int SoAllow(int k) { return k == 2 || k == 3 || k == 6 || k == 7 ? DSur | DLnd | DSub : k >= 8 ? DSub | DSur | DMsl : DAll; }

        /// <summary>The weapon class of an old rough group (0 SAM, 1 anti-ship, 2 land attack, 3 ASW, 4 guns, else land attack): when the classes of an ammunition are not known without a unit.</summary>
        static int SoClassOfRough(int g) { return g == 0 ? 4 : g == 1 ? 6 : g == 3 ? 11 : g == 4 ? 0 : 2; }

        /// <summary>The view of the tab: Everything (the rules of weapons that are not in the units) only for the Global Standing Orders (Taskforce), else Available.</summary>
        static int SoMode(SoCtx c)
        {
            if (c.Units.Count == 0 && So.View == 1) return c.Scope == ScopeTaskforce ? 2 : 0;   // no units (the main menu): nothing is "available"
            return So.View == 2 && c.Scope != ScopeTaskforce ? 1 : So.View;
        }

        static int SoCompare(SoRow a, SoRow b) { return a.Section != b.Section ? a.Section.CompareTo(b.Section) : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); }

        /// <summary>Ammunition seen in this session (name, section): lets the rules of a weapon that is not in the present units be shown with its name.</summary>
        static readonly Dictionary<string, KeyValuePair<string, int>> SoKnown = new Dictionary<string, KeyValuePair<string, int>>(StringComparer.OrdinalIgnoreCase);

        static System.Reflection.MethodInfo _miGetShared;
        sealed class SoAmmoInfo { public string Name, Sub; public int Section, Dom, Cls; public bool Projectile; }
        static readonly Dictionary<string, SoAmmoInfo> SoAmmoCache = new Dictionary<string, SoAmmoInfo>(StringComparer.OrdinalIgnoreCase);

        /// <summary>What the game knows of an ammunition type without a unit (its shared parameters by name): name, label, group, domains; null when nothing is known.</summary>
        SoAmmoInfo SoAmmoOf(string id, object proxyUnit, bool airTable = false)
        {
            SoAmmoInfo info;
            string ck = proxyUnit == null ? (airTable ? "\u0003" : "\u0001") + id : SoUnitDom(proxyUnit) + "\u0002" + id;   // classified without a unit (main menu, air groups only): rough groups; with a unit: per its shooter domain (classes depend on the carrier)
            if (SoAmmoCache.TryGetValue(ck, out info)) return info;
            try
            {
                if (_miGetShared == null) { var t = GameAssemblyStatic().GetType("SeaPower.AmmunitionParameters"); _miGetShared = t == null ? null : t.GetMethod("GetShared", new[] { typeof(string) }); }
                var ap = _miGetShared == null ? null : _miGetShared.Invoke(null, new object[] { id });
                if (ap != null)
                {
                    int dom = AmmoDomains(ap);
                    string type = R.S(R.F(ap, "_type")) ?? "", tt = R.S(R.F(ap, "_targetType")) ?? "";
                    int sec = type == "Projectile" ? 4
                            : (tt == "ASW" || type == "RBU" || type == "ASROC" || (type == "Torpedo" && (dom & DSub) != 0)) ? 3
                            : type == "Torpedo" && (dom & DSur) != 0 ? 1
                            : tt == "AAW" ? 0
                            : tt == "ASuW" && ((dom & DSur) != 0 || (dom & DLnd) == 0) ? 1
                            : (dom & DLnd) != 0 ? 2 : 6;
                    int cls = 0;
                    if (type == "Projectile") { try { cls = 1 << Convert.ToInt32(Enum.Parse(_tAeClass, "Guns")); } catch { } }
                    else
                    {
                        // the game's own classification (AutoEngageRules.ClassifyAmmo): the carrier matters only for AAW missiles (AAM on an air unit, else SAM);
                        // without a unit (air groups in hangars, main menu) a table of aircraft / helicopters counts as an air carrier
                        cls = AmmoClassBits(proxyUnit, null, ap);
                        if (proxyUnit == null && airTable)
                        {
                            try
                            {
                                int sam = 1 << Convert.ToInt32(Enum.Parse(_tAeClass, "SAM")), aam = 1 << Convert.ToInt32(Enum.Parse(_tAeClass, "AAM"));
                                if (cls == sam) cls = aam;
                            }
                            catch { }
                        }
                    }
                    info = new SoAmmoInfo { Name = AmmoName(ap, id), Sub = R.S(R.F(ap, "_displayedType")) ?? "", Section = sec, Dom = dom, Cls = cls, Projectile = type == "Projectile" };
                }
            }
            catch (Exception e) { TraceLimited("so-ammo", 30f, "so ammo " + id + ": " + e.Message); }
            SoAmmoCache[ck] = info;
            return info;
        }

        /// <summary>The ids of all the weapons of the game's encyclopedia.</summary>
        static List<string> SoAllAmmoIds()
        {
            var res = new List<string>();
            try
            {
                var edm = GameAssemblyStatic().GetType("SeaPower.EncyclopedicDataManager");
                var inst = edm.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.FlattenHierarchy).GetValue(null, null);
                var list = R.P(inst, "WeaponMuseumEntries") as IEnumerable;
                if (list != null) foreach (var e in list) { var id = R.S(R.P(e, "IniRef")); if (!string.IsNullOrEmpty(id)) res.Add(id); }
            }
            catch (Exception e) { TraceLimited("so-ids", 30f, "so ammo ids: " + e.Message); }
            return res;
        }

        /// <summary>Ammunition id -> the shooter domains (mask of AutoEngageShooterDomain bits) of the encyclopedia's units that carry it: the weapons of all their loadouts,
        /// the ammunition of their guns / launchers and the date-based alternatives. Built once from the game's encyclopedia tree (the unit categories Vessels / Submarines /
        /// Aircrafts / Helicopters / LandUnits); empty while the encyclopedia is not loaded yet (then not cached, nothing is filtered).</summary>
        static Dictionary<string, int> _soCarriers;
        /// <summary>Ammunition id -> the nation whose units carry it most often (counted per unit entry of the encyclopedia, filled together with _soCarriers).</summary>
        static Dictionary<string, string[]> _soTopNation; static Dictionary<string, Dictionary<string, int>> _soNatCounts; static readonly Dictionary<string, int> _soNationUnits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, HashSet<string>> _soUnitAmmo = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, ImageSource> _soFlags = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static System.Reflection.MethodInfo _miFlagOf;

        static Dictionary<string, int> SoCarriers()
        {
            if (_soCarriers != null) return _soCarriers;
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var byNation = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);   // ammunition -> nation -> units
            try
            {
                var edm = GameAssemblyStatic().GetType("SeaPower.EncyclopedicDataManager");
                var inst = edm.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.FlattenHierarchy).GetValue(null, null);
                var roots = R.P(inst, "MuseumEntries") as IEnumerable;
                if (roots == null) return map;
                Func<string, int> bit = n => { try { return 1 << Convert.ToInt32(Enum.Parse(_tAeDomain, n)); } catch { return 0; } };
                var byCat = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                    { { "Vessels", bit("Ship") }, { "Submarines", bit("Submarine") }, { "Aircrafts", bit("Aircraft") }, { "Helicopters", bit("Helicopter") }, { "LandUnits", bit("Land") } };
                Action<string, int> add = (id, m) => { if (string.IsNullOrEmpty(id)) return; int o; map.TryGetValue(id, out o); map[id] = o | m; };
                Action<object, int> addWs = (l, m) => { var ws = l as IEnumerable; if (ws != null) foreach (var w in ws) { var refs = R.P(w, "AmmoRefs") as IEnumerable; if (refs != null) foreach (var a in refs) add(a as string, m); } };
                var seen = new HashSet<object>();
                Action<object, int> walk = null;
                walk = (e, m) =>
                {
                    if (e == null || !seen.Add(e)) return;
                    var unitAmmo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    Action<string, int> add0 = add; add = (id, m0) => { add0(id, m0); if (!string.IsNullOrEmpty(id)) unitAmmo.Add(id); };
                    var we = R.P(e, "WeaponEntries") as IEnumerable;
                    if (we != null) foreach (var w in we) add(R.S(R.P(w, "IniRef")), m);
                    addWs(R.P(e, "WeaponSystemEntries"), m);
                    var lw = R.P(e, "LoadoutWeaponSystemEntries") as IDictionary;
                    if (lw != null) foreach (var v in lw.Values) addWs(v, m);
                    var alt = R.P(e, "DateBasedAlternatives") as IDictionary;
                    if (alt != null) foreach (var v in alt.Values) { var l = v as IEnumerable; if (l != null) foreach (var t in l) add(R.F(t, "Item2") as string, m); }
                    add = add0;
                    var nat = R.S(R.P(e, "Nation"));
                    if (!string.IsNullOrEmpty(nat))
                        foreach (var id in unitAmmo)
                        {
                            Dictionary<string, int> n; if (!byNation.TryGetValue(id, out n)) byNation[id] = n = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                            int k; n.TryGetValue(nat, out k); n[nat] = k + 1;
                        }
                    var ch = R.P(e, "MuseumEntries") as IEnumerable;
                    if (ch != null) foreach (var c in ch) walk(c, m);
                };
                foreach (var r in roots)
                {
                    int m; var key = R.S(R.P(r, "CategoryKey"));
                    if (key != null && byCat.TryGetValue(key, out m) && m != 0) walk(r, m);
                }
            }
            catch (Exception e) { TraceLimited("so-carriers", 30f, "so carriers: " + e.Message); }
            int units = 0;
            try { units = SoCarriersFromUnits(map, byNation); }   // the encyclopedia's unit entries miss weapons (magazine ammunition of ships): the game's unit data has them all
            catch (Exception e) { TraceLimited("so-carriers-u", 30f, "so carriers (unit data): " + e.Message); }
            if (map.Count > 0)
            {
                var top = SoTopOf(byNation);
                _soTopNation = top; _soNatCounts = byNation; _soCarriers = map; Trace("so carriers: " + map.Count + " ammunition types with their carrier domains, " + top.Count + " with a nation (encyclopedia + " + units + " units of the game's unit data)");
            }
            return map;
        }

        /// <summary>The second source of SoCarriers: every unit of the game (UnitMetadataProvider.UnitData, the same data the encyclopedia is built from) - its type, its nation (Default Nation of
        /// its variants file) and all its ammunition: the loadouts (magazines, stations, with the date-based alternatives) and the Ammunition key of every weapon system (guns, launchers).
        /// The nations are counted here per unit; for an ammunition that this source has, the counts of the encyclopedia walk are replaced (no unit counted twice).</summary>
        static int SoCarriersFromUnits(Dictionary<string, int> map, Dictionary<string, Dictionary<string, int>> byNation)
        {
            var asm = GameAssemblyStatic();
            var tProv = asm.GetType("SeaPower.UnitMetadataProvider");
            var inst = tProv == null ? null : tProv.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.FlattenHierarchy).GetValue(null, null);
            var data = inst == null ? null : R.P(inst, "UnitData") as IDictionary;
            if (data == null) return 0;
            Func<string, int> bit = n => { try { return 1 << Convert.ToInt32(Enum.Parse(_tAeDomain, n)); } catch { return 0; } };
            var byType = new Dictionary<string, int>(StringComparer.Ordinal) { { "Vessel", bit("Ship") }, { "Submarine", bit("Submarine") }, { "Aircraft", bit("Aircraft") }, { "Helicopter", bit("Helicopter") }, { "LandUnit", bit("Land") } };
            var tUtils = asm.GetType("SeaPower.Utils");
            System.Reflection.MethodInfo resolve = null;
            if (tUtils != null) foreach (var m in tUtils.GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)) if (m.Name == "ResolveDateBasedAmmo" && m.GetParameters().Length == 2) { resolve = m; break; }
            var nations = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            int units = 0, airBit = bit("Aircraft"), heliBit = bit("Helicopter");
            _soNationUnits.Clear();
            _soUnitAmmo.Clear();
            foreach (DictionaryEntry de0 in data)
            {
                var v = de0.Value;
                string file = R.F(de0.Key, "Item2") as string;
                var sop = R.F(v, "Item2");
                if (sop == null) continue;
                int m; if (!byType.TryGetValue(Convert.ToString(R.F(sop, "_objectType")), out m) || m == 0) continue;
                string nat0 = R.S(R.F(sop, "_defaultNation"));
                if (!string.IsNullOrEmpty(nat0)) { int t0; _soNationUnits.TryGetValue(nat0, out t0); _soNationUnits[nat0] = t0 + 1; }   // all the units of a nation: the order of equal counts
                var ammo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var lo = R.F(sop, "_loadouts") as IDictionary;
                if (lo != null) foreach (var l in lo.Values)
                {
                    var aa = R.P(l, "AmmunitionAmounts") as IDictionary;
                    if (aa != null) foreach (var k in aa.Keys) ammo.Add(k as string);
                    var alt = R.P(l, "DateBasedAlternatives") as IDictionary;
                    if (alt != null) foreach (DictionaryEntry de in alt) { ammo.Add(de.Key as string); var li = de.Value as IEnumerable; if (li != null) foreach (var t in li) ammo.Add(R.F(t, "Item2") as string); }
                }
                var ini = R.F(sop, "_ini");
                if (ini != null)
                {
                    int n = 0; try { n = Convert.ToInt32(R.Call(ini, "readValue", "WeaponSystems", "NumberOfWeaponSystems", 0, false)); } catch { }
                    for (int k = 1; k <= n; k++)
                    {
                        Action<string> addRaw = a =>
                        {
                            if (string.IsNullOrEmpty(a)) return;
                            if (resolve != null) { try { a = resolve.Invoke(null, new[] { ini, (object)a }) as string; } catch { } }
                            ammo.Add(a);
                        };
                        string ws = "WeaponSystem" + k, dir = null, mags = null;
                        if (m == airBit || m == heliBit) SoPodGuns(ini, ws, addRaw);   // gun pods: the game's loadouts skip containers without an [Ammunition] section
                        try { dir = R.Call(ini, "readValue", ws, "Ammunition", "", false) as string; } catch { }
                        addRaw(dir);
                        // the magazine of the system (a unit without AvailableLoadouts has no loadouts at all: submarines' torpedo rooms, e.g. the Type 209's SST-4)
                        try { mags = R.Call(ini, "readValue", ws, "AssociatedMagazine", "", false) as string; } catch { }
                        if (!string.IsNullOrEmpty(mags))
                            foreach (var mg0 in mags.Split(','))
                            {
                                var mg = mg0.Trim(); if (mg.Length == 0) continue;
                                int na = 0; try { na = Convert.ToInt32(R.Call(ini, "readValue", mg, "NumberOfAmmunitionTypes", 0, false)); } catch { }
                                for (int q = 1; q <= na; q++) { string x = null; try { x = R.Call(ini, "readValue", mg, "Ammunition" + q, "", false) as string; } catch { } addRaw(x); }
                            }
                    }
                }
                ammo.Remove(null); ammo.Remove("");
                if (!string.IsNullOrEmpty(file)) _soUnitAmmo[file] = ammo;   // everything this unit type can carry (aircraft of the air groups: all their loadouts)
                if (ammo.Count == 0) continue;
                units++;
                string nat = R.S(R.F(sop, "_defaultNation"));
                foreach (var id in ammo)
                {
                    int o; map.TryGetValue(id, out o); map[id] = o | m;
                    if (string.IsNullOrEmpty(nat)) continue;
                    Dictionary<string, int> c; if (!nations.TryGetValue(id, out c)) nations[id] = c = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    int q; c.TryGetValue(nat, out q); c[nat] = q + 1;
                }
            }
            foreach (var kv in nations) byNation[kv.Key] = kv.Value;
            return units;
        }

        static readonly Dictionary<string, int> _soAmmoCats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The target categories an ammunition can attack at all, by its own data (a mask over AutoEngageTargetCategory): aircraft / helicopters / anti-ship missiles
        /// need an air target type (AAW) and no CanNotAttackTypes entry for them; other incoming weapons: AAW (missiles) or anti-torpedo (torpedoes); ships and surfaced submarines:
        /// ASuW (CanNotAttackTypes Vessel / Submarine); submarines: ASW; land: land attack. The game's rule grid is per weapon class and gives every class that may engage incoming
        /// weapons the anti-ship missiles too (an anti-torpedo mortar had a cell against anti-ship missiles): the table's cells are this mask within the grid. Unknown ammunition: all. Cached per id.</summary>
        static int SoAmmoCats(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            int m;
            if (_soAmmoCats.TryGetValue(id, out m)) return m;
            m = -1;
            try
            {
                if (_miGetShared == null) { var t = GameAssemblyStatic().GetType("SeaPower.AmmunitionParameters"); _miGetShared = t == null ? null : t.GetMethod("GetShared", new[] { typeof(string) }); }
                var ap = _miGetShared == null ? null : _miGetShared.Invoke(null, new object[] { id });
                if (ap != null)
                {
                    bool aaw = false, asuw = false, asw = false;
                    Action<string> t = x => { if (x == "AAW") aaw = true; else if (x == "ASuW") asuw = true; else if (x == "ASW") asw = true; };
                    t(R.S(R.F(ap, "_targetType")));
                    if (R.B(R.F(ap, "_hasSecondaryTargetType"))) t(R.S(R.F(ap, "_secondaryTargetType")));
                    var no = new HashSet<string>();
                    var nl = R.F(ap, "_canNotAttackTypes") as IEnumerable;
                    if (nl != null) foreach (var o in nl) if (o != null) no.Add(o.ToString());
                    var la = R.F(ap, "_landAttack") as ICollection;
                    bool antiTorp = R.B(R.F(ap, "_antiTorpedo"));
                    m = 0;
                    if (aaw && !no.Contains("Aircraft")) m |= (1 << CatLargeAir) | (1 << CatMediumAir) | (1 << CatSmallAir);
                    if (aaw && !no.Contains("Helicopter")) m |= 1 << CatHeli;
                    bool msl = aaw && !no.Contains("Missile");
                    if (msl) m |= 1 << CatAsm;
                    if (msl || antiTorp) m |= 1 << CatWeapon;
                    if (asuw && !no.Contains("Vessel")) m |= 1 << CatShip;
                    if (asuw && !no.Contains("Submarine")) m |= 1 << CatSurfSub;
                    if (asw && !no.Contains("Submarine")) m |= 1 << CatSub;
                    if (la != null && la.Count > 0) m |= 1 << CatLand;
                }
            }
            catch { m = -1; }
            _soAmmoCats[id] = m;
            return m;
        }

        static readonly Dictionary<string, bool> _soNotWeapon = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Only weapons are in the table: an ammunition whose warhead power (WarheadData Power) is above 0, or that delivers a submunition with one (Ikara, ASROC: a torpedo);
        /// so chaff, noisemakers, sonobuoys, decoys, designator pods ... are left out. Unknown ammunition (no shared parameters) is kept. Cached per id.</summary>
        static bool SoNotAWeapon(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool r;
            if (_soNotWeapon.TryGetValue(id, out r)) return r;
            try
            {
                if (_miGetShared == null) { var t = GameAssemblyStatic().GetType("SeaPower.AmmunitionParameters"); _miGetShared = t == null ? null : t.GetMethod("GetShared", new[] { typeof(string) }); }
                Func<string, object> shared = n => _miGetShared == null || string.IsNullOrEmpty(n) ? null : _miGetShared.Invoke(null, new object[] { n });
                var ap = shared(id);
                if (ap == null) r = false;
                else
                {
                    bool armed = Convert.ToSingle(R.F(ap, "_warheadPower") ?? 0f) > 0f;
                    if (!armed && R.B(R.F(ap, "_hasSubmunition")))
                    {
                        var sub = shared(R.S(R.F(ap, "_submunitionFileName")));
                        armed = sub != null && Convert.ToSingle(R.F(sub, "_warheadPower") ?? 0f) > 0f;
                    }
                    r = !armed;
                }
            }
            catch { r = false; }
            _soNotWeapon[id] = r;
            return r;
        }

        /// <summary>Ammunition -> the nation with the most units (a tie: the first nation id) and, when the second one is not far behind (the first has less than
        /// three times its units), that one too: the row then shows both flags cut along the diagonal.</summary>
        static Dictionary<string, string[]> SoTopOf(Dictionary<string, Dictionary<string, int>> counts)
        {
            var top = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in counts)
            {
                var l = SoNationsSorted(kv.Value);
                if (l.Count == 0) continue;
                top[kv.Key] = l.Count > 1 && l[1].Value > 0 && l[0].Value < 3 * l[1].Value ? new[] { l[0].Key, l[1].Key } : new[] { l[0].Key };
            }
            return top;
        }

        /// <summary>Nations by their units with the weapon, most first; equal counts: the nation with more units in the game first, then by id.</summary>
        static List<KeyValuePair<string, int>> SoNationsSorted(Dictionary<string, int> counts)
        {
            var l = new List<KeyValuePair<string, int>>(counts);
            l.Sort((x, y) =>
            {
                if (x.Value != y.Value) return y.Value.CompareTo(x.Value);
                int tx, ty; _soNationUnits.TryGetValue(x.Key, out tx); _soNationUnits.TryGetValue(y.Key, out ty);
                return tx != ty ? ty.CompareTo(tx) : string.CompareOrdinal(x.Key, y.Key);
            });
            return l;
        }

        static readonly Dictionary<string, List<string>> _soPodAmmo = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        static System.Reflection.MethodInfo _miOpenIni;

        /// <summary>The guns of the gun pods an aircraft's weapon system can carry (e.g. the Yak-38's UPK-23-250): the stations of every loadout section of the system
        /// (WeaponSystemN + AvailableLoadouts, and Default) name containers; a container (General Type = Container) without an [Ammunition] section is a pod with weapon systems
        /// of its own, whose Ammunition keys are its weapons. The game builds the loadouts without them (SimpleObjectParameters.ReadAmmoFromHardpointSystem). Cached per container.</summary>
        static void SoPodGuns(object ini, string ws, Action<string> addRaw)
        {
            int st = 0; try { st = Convert.ToInt32(R.Call(ini, "readValue", ws, "NumberOfStations", 0, false)); } catch { }
            if (st <= 0) return;
            string lo = null; try { lo = R.Call(ini, "readValue", "WeaponSystems", "AvailableLoadouts", "", false) as string; } catch { }
            var names = new List<string> { "Default" };
            if (!string.IsNullOrEmpty(lo)) foreach (var x in lo.Split(',')) if (x.Trim().Length > 0) names.Add(x.Trim());
            foreach (var ln in names)
                for (int i = 1; i <= st; i++)
                {
                    string v = null; try { v = R.Call(ini, "readValue", ws + ln, "Station" + i, "", false) as string; } catch { }
                    if (string.IsNullOrEmpty(v)) continue;
                    var id = v.Split('|')[0].Trim();
                    if (id.Length == 0) continue;
                    foreach (var a in SoPodWeapons(id)) addRaw(a);
                }
        }

        static List<string> SoPodWeapons(string id)
        {
            List<string> l;
            if (_soPodAmmo.TryGetValue(id, out l)) return l;
            l = new List<string>();
            try
            {
                if (_miOpenIni == null)
                {
                    var t = GameAssemblyStatic().GetType("SeaPower.Utils");
                    if (t != null) foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public))
                        { var ps = m.GetParameters(); if (m.Name == "openIniFile" && ps.Length == 4 && ps[1].ParameterType == typeof(string)) { _miOpenIni = m; break; } }
                }
                var ini = _miOpenIni == null ? null : _miOpenIni.Invoke(null, new object[] { "/ammunition", "/" + id + ".ini", false, true });
                if (ini != null && string.Equals(R.Call(ini, "readValue", "General", "Type", "", false) as string, "Container", StringComparison.OrdinalIgnoreCase)
                    && !Convert.ToBoolean(R.Call(ini, "doesSectionExist", "Ammunition")))
                {
                    int n = Convert.ToInt32(R.Call(ini, "readValue", "WeaponSystems", "NumberOfWeaponSystems", 0, false));
                    for (int k = 1; k <= n; k++) { var a = R.Call(ini, "readValue", "WeaponSystem" + k, "Ammunition", "", false) as string; if (!string.IsNullOrEmpty(a)) l.Add(a.Trim()); }
                }
            }
            catch { }
            _soPodAmmo[id] = l;
            return l;
        }

        /// <summary>The game's own flag texture of a nation (Utils.GetFlagForNation), cached per nation; null when unknown.</summary>
        static ImageSource SoNationFlag(string nat)
        {
            ImageSource img;
            if (string.IsNullOrEmpty(nat)) return null;
            if (_soFlags.TryGetValue(nat, out img)) return img;
            try
            {
                if (_miFlagOf == null) { var t = GameAssemblyStatic().GetType("SeaPower.Utils"); _miFlagOf = t == null ? null : t.GetMethod("GetFlagForNation", new[] { typeof(string) }); }
                img = _miFlagOf == null ? null : _miFlagOf.Invoke(null, new object[] { nat }) as ImageSource;
            }
            catch (Exception e) { TraceLimited("so-flag", 30f, "so flag " + nat + ": " + e.Message); }
            _soFlags[nat] = img;
            return img;
        }

        /// <summary>The flag(s) of an ammunition row, 20 x 13 px: one flag, or two cut along the diagonal (the leading nation top left). A weapon of the table's units takes
        /// the nations of those units (mission), any other all the game's units; null when no nation is known.</summary>
        static FrameworkElement SoFlagOf(string ammo, SoCtx c, bool absent)
        {
            if (string.IsNullOrEmpty(ammo)) return null;
            string[] nat; Dictionary<string, int> counts = null;
            SoCarriers();
            if (_soTopNation == null || !_soTopNation.TryGetValue(ammo, out nat)) return null;
            if (_soNatCounts != null) _soNatCounts.TryGetValue(ammo, out counts);
            bool dim = absent;
            var el = SoFlagPic(nat, dim);
            if (el != null && counts != null) { ToolTipService.SetToolTip(el, SoFlagTip(counts)); ToolTipService.SetShowDuration(el, int.MaxValue); el.Background = WC.Clear; }
            return el;
        }

        /// <summary>The tooltip of a flag: the nations with their flags and number of units, most first, up to 12 (names in the game's language, Nations section).</summary>
        static UIElement SoFlagTip(Dictionary<string, int> counts)
        {
            var l = SoNationsSorted(counts);
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = Loc.T("so.flagTip.all"), Margin = new Thickness(0f, 0f, 0f, 4f) });
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            int shown = 0;
            foreach (var kv in l)
            {
                if (shown >= 12) break;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var img = SoNationFlag(kv.Key);
                if (img != null) { var fi = new Image { Source = img, Width = 20f, Height = 13f, Stretch = Stretch.Uniform, Margin = new Thickness(0f, 2f, 8f, 2f), VerticalAlignment = VerticalAlignment.Center }; Grid.SetRow(fi, shown); grid.Children.Add(fi); }
                var nm = new TextBlock { Text = GameText("Nations", kv.Key), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0f, 0f, 12f, 0f) };
                Grid.SetRow(nm, shown); Grid.SetColumn(nm, 1); grid.Children.Add(nm);
                var n = new TextBlock { Text = kv.Value.ToString(CultureInfo.InvariantCulture), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
                Grid.SetRow(n, shown); Grid.SetColumn(n, 2); grid.Children.Add(n);
                shown++;
            }
            sp.Children.Add(grid);
            if (l.Count > shown) sp.Children.Add(new TextBlock { Text = string.Format(Loc.T("so.flagTip.more"), l.Count - shown), Margin = new Thickness(0f, 4f, 0f, 0f) });
            return sp;
        }

        static Panel SoFlagPic(string[] nat, bool dim)
        {
            var a = SoNationFlag(nat[0]); var b = nat.Length > 1 ? SoNationFlag(nat[1]) : null;
            if (a == null) return null;
            float op = dim ? 0.6f : 1f;
            if (b == null) { var one = new Grid { Width = 20f, Height = 13f, HorizontalAlignment = HorizontalAlignment.Left, Opacity = op }; one.Children.Add(new Image { Source = a, Width = 20f, Height = 13f, Stretch = Stretch.Uniform }); return one; }
            var g = new Grid { Width = 20f, Height = 13f, HorizontalAlignment = HorizontalAlignment.Left, Opacity = op };
            g.Children.Add(new Image { Source = a, Width = 20f, Height = 13f, Stretch = Stretch.Fill, Clip = Geometry.Parse("M 0 0 L 20 0 L 0 13 Z") });
            g.Children.Add(new Image { Source = b, Width = 20f, Height = 13f, Stretch = Stretch.Fill, Clip = Geometry.Parse("M 20 0 L 20 13 L 0 13 Z") });
            return g;
        }

        /// <summary>Weapons that none of the present units has: those with a rule in this tab (another mission) and, in the Everything view, every weapon of the game's encyclopedia
        /// that a unit of the tab's shooter domains carries (SoCarriers; no filter while the encyclopedia is not loaded).
        /// Their data come from the game's shared ammunition parameters; the levels above are resolved as for a present unit of the tab (the first one).</summary>
        /// <summary>The rows of one ammunition that no launcher of the tab holds (absent = not in the units; else a weapon of the air groups): one per weapon group.</summary>
        void SoMakeRows(SoCtx c, string id, object proxy, bool absent, List<SoRow> res)
        {
            int[] own; c.Own.TryGetValue(id, out own);
            int dmc = SoDomMask(c), airDoms = 0;
            try { airDoms = (1 << Convert.ToInt32(Enum.Parse(_tAeDomain, "Aircraft"))) | (1 << Convert.ToInt32(Enum.Parse(_tAeDomain, "Helicopter"))); } catch { }
            var info = SoAmmoOf(id, proxy, dmc != 0 && (dmc & ~airDoms) == 0);
            if (info == null && own == null) return;
            if (info != null && info.Dom == 0 && own == null) return;   // decoys, tanks, ... nothing to attack
            if (!absent && info == null) return;
            KeyValuePair<string, int> k; bool known = SoKnown.TryGetValue(id, out k);
            var ks = new List<int>();
            if (info != null) { for (int k2 = 0; k2 < 12; k2++) if ((info.Cls & (1 << k2)) != 0) ks.Add(k2); if (ks.Count == 0) ks.Add(SoClassOfRough(info.Section)); }
            else ks.Add(known ? k.Value : 0);
            var doneSec = new HashSet<int>(); var made = new List<SoRow>();
            foreach (int kc in ks)
            {
                if (!doneSec.Add(SoGroup(kc, SoDomMask(c)))) continue;   // Guns + CIWS of aircraft: one row
                var row = new SoRow { Ammo = id, Absent = absent, Unit = info != null ? proxy : null };
                row.Name = info != null ? info.Name : known ? k.Key : id;
                row.Sub = info != null && !string.IsNullOrEmpty(info.Sub) ? info.Sub : absent ? Loc.T("so.absent") : AeLabel("WeaponClass", Enum.ToObject(_tAeClass, kc));
                row.Section = SoGroup(kc, SoDomMask(c)); row.Cls = 1 << kc;
                if (info != null)
                {
                    row.Dom = info.Dom;
                    int allow = SoAllow(kc);
                    int cm = SoAmmoCats(id);
                    for (int d = 0; d < 5; d++) if (((row.Dom & allow) & (1 << d)) != 0) foreach (var cat in DomainCats[d]) if ((cm & (1 << cat)) != 0 && ClassCatOk(row.Cls, cat)) row.Cat[cat] = true;   // no cell where the class can never fire by itself (IsValidCell: no rule applies); a pair gets it from the other class
                }
                bool any = false;
                if (own != null) for (int i = 0; i < 10; i++) if (own[i] != SoNone) { row.Cat[i] = true; any = true; }
                if (any || info != null) { res.Add(row); made.Add(row); }
            }
            SoPair(made); SoPrune(c, made);
        }

        List<SoRow> SoAbsent(SoCtx c, List<SoRow> present, bool everything)
        {
            var res = new List<SoRow>();
            if (c.Own == null) c.Own = SoReadOwn(c.Set, SoDomMask(c));
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in present) have.Add(r.Ammo);
            object proxy = present.Count > 0 ? present[0].Unit : SoUnits(c).Count > 0 ? SoUnits(c)[0] : null;
            var ids = new List<string>(); foreach (var k0 in c.Own.Keys) if (!k0.StartsWith("@")) ids.Add(k0);   // "@..." = the rule of a weapon class
            if (everything)
            {
                var car = SoCarriers(); int dmc = SoDomMask(c);
                foreach (var id in SoAllAmmoIds())
                {
                    if (c.Own.ContainsKey(id)) continue;
                    int cm; if (car.Count > 0 && (!car.TryGetValue(id, out cm) || (cm & dmc) == 0)) continue;   // no unit of this domain carries it
                    ids.Add(id);
                }
            }
            foreach (var id in ids)
            {
                if (have.Contains(id) || SoNotAWeapon(id)) continue;
                SoMakeRows(c, id, proxy, true, res);
            }
            return res;
        }

        static int SoUnitDom(object unit) { try { return Convert.ToInt32(_miDomainOf.Invoke(null, new[] { unit })); } catch { return 0; } }

        /// <summary>The shooter domains of the units of the tab (a mask).</summary>
        static int SoUnitDomains(SoCtx c)
        {
            if (c.Units.Count == 0) return AllDomains();   // no units (the main menu): every domain
            int m = 0; foreach (var u in c.Units) m |= 1 << SoUnitDom(u);
            if (c.Scope == ScopeTaskforce) foreach (var t in SoAirGroups(c)) m |= t.Value;   // the aircraft and helicopters on board ships and at air bases
            return m;
        }

        /// <summary>The aircraft types of the air groups of the tab's units (Global only): flight decks of ships and air bases (ObjectBaseParameters._flightDeck,
        /// _vehiclesOnBoard with Numbers > 0): type file -> its shooter domain bit (Aircraft / Helicopter).</summary>
        static List<KeyValuePair<string, int>> SoAirGroups(SoCtx c)
        {
            var res = new List<KeyValuePair<string, int>>();
            if (c.Scope != ScopeTaskforce) return res;
            int air = 0, heli = 0;
            try { air = 1 << Convert.ToInt32(Enum.Parse(_tAeDomain, "Aircraft")); heli = 1 << Convert.ToInt32(Enum.Parse(_tAeDomain, "Helicopter")); } catch { return res; }
            foreach (var u in c.Units)
            {
                try
                {
                    var deck = R.F(R.F(u, "_obp"), "_flightDeck");
                    var vs = deck == null ? null : R.F(deck, "_vehiclesOnBoard") as IEnumerable;
                    if (vs == null) continue;
                    foreach (var v in vs)
                    {
                        if (v == null || Convert.ToInt32(R.P(v, "Numbers") ?? 0) <= 0) continue;
                        string ot = Convert.ToString(R.F(v, "_objectType"));
                        int b = ot == "Helicopter" ? heli : ot == "Aircraft" ? air : 0;
                        var f = R.F(v, "_fileName") as string;
                        if (b != 0 && !string.IsNullOrEmpty(f)) res.Add(new KeyValuePair<string, int>(f, b));
                    }
                }
                catch { }
            }
            return res;
        }

        /// <summary>The weapons of the aircraft of the tab beyond what their launchers hold now (Global only): every type of the air groups (SoAirGroups) and every flying aircraft
        /// or helicopter of the tab, with all the loadouts of the type (the game's unit data, SoCarriers). Only for the domain(s) of the table.</summary>
        static HashSet<string> SoAirAmmo(SoCtx c, out object proxy)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase); proxy = null;
            if (c.Scope != ScopeTaskforce) return ids;
            SoCarriers();
            int dm = SoDomMask(c);
            HashSet<string> set;
            foreach (var t in SoAirGroups(c)) if ((t.Value & dm) != 0 && _soUnitAmmo.TryGetValue(t.Key, out set)) ids.UnionWith(set);
            foreach (var u in SoUnits(c))
            {
                int d = SoUnitDom(u); var dn = Enum.GetName(_tAeDomain, d);
                if (dn != "Aircraft" && dn != "Helicopter") continue;
                if (proxy == null) proxy = u;
                var f = R.S(R.F(R.F(u, "_obp"), "_objectIniName"));
                if (!string.IsNullOrEmpty(f) && _soUnitAmmo.TryGetValue(f, out set)) ids.UnionWith(set);
            }
            return ids;
        }   // no units (the main menu): every domain

        /// <summary>The Global Standing Orders have a table per shooter domain (Firing units of the game's rule editor); Formation and Unit one table for the domains of their units. The domain the table is for.</summary>
        /// <summary>The shooter domains with a tab on the Global level: Available = the domains of the units; Changes only / Everything = all of them (a rule may exist for any domain,
        /// e.g. aircraft rules in a mission with ships only).</summary>
        static int SoTabDomains(SoCtx c)
        {
            int mode = SoMode(c);
            if (mode == 1) return SoUnitDomains(c);
            if (mode == 2) return AllDomains();
            int m = 0;   // Changes only: the domains with a rule set in this tab (none at all: the units' domains, the table says there is nothing)
            for (int d = 0; d < 5; d++)
            {
                try
                {
                    var own = SoReadOwn(c.Set, 1 << d);
                    foreach (var l in own.Values) { foreach (var v in l) if (v != SoNone) { m |= 1 << d; break; } if ((m & (1 << d)) != 0) break; }
                }
                catch { }
            }
            return m != 0 ? m : SoUnitDomains(c);
        }

        static void SoPickDom(SoCtx c)
        {
            if (c.Scope != ScopeTaskforce) return;
            int have = SoTabDomains(c);
            if ((have & (1 << So.Dom)) == 0) for (int d = 0; d < 5; d++) if ((have & (1 << d)) != 0) { So.Dom = d; break; }
        }

        /// <summary>The shooter domains the table reads and writes: the tab's one on Global, the domains of the units otherwise.</summary>
        static int SoDomMask(SoCtx c)
        {
            if (c.Scope == ScopeTaskforce) { SoPickDom(c); return 1 << So.Dom; }
            int m = SoUnitDomains(c); return m == 0 ? AllDomains() : m;
        }

        /// <summary>The units the table speaks about: the ones of the tab's domain on Global, all of them otherwise.</summary>
        static List<object> SoUnits(SoCtx c)
        {
            if (c.Scope != ScopeTaskforce) return c.Units;
            int dm = SoDomMask(c); var l = new List<object>();
            foreach (var u in c.Units) if ((dm & (1 << SoUnitDom(u))) != 0) l.Add(u);
            return l;
        }

        /// <summary>The rows of the matrix: the ammunition types of the units of the tab that the rules speak about, by section.</summary>
        List<SoRow> SoRows(SoCtx c)
        {
            int rdom = c.Scope == ScopeTaskforce ? SoDomMask(c) : -1;
            if (c.Rows != null && c.RowsDom == rdom) return c.Rows;
            c.RowsDom = rdom;
            var rows = new List<SoRow>();
            var seen = new Dictionary<string, SoRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var unit in SoUnits(c))
            {
                foreach (var l in CachedLaunchers(unit, W(unit)))
                    for (int i = 0; i < l.Ammo.Count; i++)
                    {
                        if (SoNotAWeapon(l.Ammo[i])) continue;
                        // the group is the role of the ammunition (its weapon classes), not the launcher it is fired from: RUR-5 from a SAM launcher is ASW;
                        // an ammunition with two kinds of fire (a missile that is SAM and anti-ship) is in both groups, each row with the classes of its group
                        for (int k = 0; k < 12; k++)
                        {
                            if ((l.AmmoCls[i] & (1 << k)) == 0) continue;
                            int g = SoGroup(SoGroupOf(k), 1 << SoUnitDom(unit));
                            SoRow r;
                            string key = g + "|" + l.Ammo[i];
                            if (!seen.TryGetValue(key, out r))
                            {
                                object ap = null; try { ap = R.F(R.Call(unit, "getAmmunitionByName", l.Ammo[i]), "_ap"); } catch { }
                                r = new SoRow { Ammo = l.Ammo[i], Section = g, Unit = unit, Name = AmmoName(ap, l.Ammo[i]) };
                                try { r.Sub = R.S(R.F(ap, "_displayedType")) ?? ""; } catch { }   // the same label as in the Weapons tab (SAM/ASuW, ASW Mortar, Torpedo ...)
                                seen[key] = r; rows.Add(r);
                            }
                            r.Cls |= 1 << k; r.Dom |= l.AmmoDom[i];
                        }
                    }
            }
            foreach (var r in rows)
            {
                var names = new List<string>();
                for (int k = 0; k < 12; k++)
                {
                    if ((r.Cls & (1 << k)) == 0) continue;
                    var clsv = Enum.ToObject(_tAeClass, k);
                    names.Add(AeLabel("WeaponClass", clsv));
                }
                // the cells: what the ammunition can attack by its own data (the same domains as the Weapons tab: target types, land attack, anti-torpedo), limited to the role of the group
                int allow = SoAllow(r.Section);
                int cm = SoAmmoCats(r.Ammo);
                for (int d = 0; d < 5; d++)
                    if (((r.Dom & allow) & (1 << d)) != 0) foreach (var cat in DomainCats[d]) if ((cm & (1 << cat)) != 0 && ClassCatOk(r.Cls, cat)) r.Cat[cat] = true;   // no cell where no class of the row can fire by itself (depth charges against ships); a pair gets it from the other class
                if (string.IsNullOrEmpty(r.Sub)) r.Sub = string.Join(", ", names.ToArray());   // no label in the data: the weapon classes
            }
            // the aircraft of the air groups and every loadout of the tab's aircraft: weapons of these units too, though no launcher holds them now
            object airProxy; var airIds = SoAirAmmo(c, out airProxy);
            if (airIds.Count > 0)
            {
                if (c.Own == null) c.Own = SoReadOwn(c.Set, SoDomMask(c));
                var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (var r in rows) have.Add(r.Ammo);
                var extra = new List<SoRow>();
                foreach (var id in airIds) if (!have.Contains(id) && !SoNotAWeapon(id)) SoMakeRows(c, id, airProxy, false, extra);
                rows.AddRange(extra);
            }
            SoPair(rows); SoPrune(c, rows);
            foreach (var r in rows) SoKnown[r.Ammo] = new KeyValuePair<string, int>(r.Name, r.Section);
            rows.Sort(SoCompare);
            c.Rows = rows;
            return rows;
        }

        /// <summary>The shown state of the cells (rows x categories): 0 set here, 1 from the level above, 2 mixed, 3 by the rules of the game (no level above); -1 no cell.</summary>
        static void SoState(SoCtx c, List<SoRow> rows, int[] cats, out int state, out int level, out bool anySet, out bool anyFollow)
        {
            List<int> v; SoState(c, rows, cats, out state, out level, out anySet, out anyFollow, out v);
        }

        /// <summary>vars: the distinct looks (state * 8 + level + 1) of the cells, in the order found.</summary>
        static void SoState(SoCtx c, List<SoRow> rows, int[] cats, out int state, out int level, out bool anySet, out bool anyFollow, out List<int> vars)
        {
            vars = new List<int>();
            state = -1; level = SoNone; anySet = false; anyFollow = false;
            bool first = true, mixed = false; int s0 = 0, l0 = 0;
            foreach (var r in rows)
                foreach (var cat in cats)
                {
                    if (!r.Cat[cat]) continue;
                    int own = SoOwnCached(c, r, cat), s, lv;
                    if (own != SoNone) { s = 0; lv = own; anySet = true; }
                    else
                    {
                        bool has; lv = SoAboveCached(c, r, cat, out has);
                        s = has ? 1 : 3; if (has) anyFollow = true;
                    }
                    int vk = s * 8 + lv + 1; if (!vars.Contains(vk)) vars.Add(vk);
                    if (first) { s0 = s; l0 = lv; first = false; } else if (s != s0 || lv != l0) mixed = true;
                }
            if (first) return;
            state = mixed ? 2 : s0; level = l0;
        }

        /// <summary>The own level of a cell: the ammunition's own rule (an exception), else the rule of its group (weapon class); SoNone = nothing set in this scope.</summary>
        static int SoOwnCached(SoCtx c, SoRow r, int cat)
        {
            if (c.Own == null) c.Own = SoReadOwn(c.Set, SoDomMask(c));
            int[] l; if (c.Own.TryGetValue(r.Ammo, out l) && l[cat] != SoNone) return l[cat];
            return SoSectionOwn(c.Own, SoCellRow(r, cat).Section, SoDomMask(c), cat);
        }

        static int SoExceptionCached(SoCtx c, SoRow r, int cat)
        {
            if (c.Own == null) c.Own = SoReadOwn(c.Set, SoDomMask(c));
            int[] l; return c.Own.TryGetValue(r.Ammo, out l) ? l[cat] : SoNone;
        }

        /// <summary>The classes of a group: Guns + CIWS are one group in a table of aircraft / helicopters only (SoGroup).</summary>
        static int[] SoSecClasses(int sec, int dm) { return sec == 0 && dm != 0 && (dm & ~3) == 0 ? new[] { 0, 1 } : new[] { sec }; }

        static int SoSectionOwn(Dictionary<string, int[]> map, int sec, int dm, int cat)
        {
            int res = SoNone; bool first = true;
            foreach (var k in SoSecClasses(sec, dm))
            {
                int[] l; int v = map.TryGetValue(SoClsKey(1 << k), out l) ? l[cat] : SoNone;
                if (first) { res = v; first = false; } else if (v != res) return SoNone;
            }
            return res;
        }

        /// <summary>Sets the group's rule (all its classes) for one category and drops the exceptions of the group's ammunition there.</summary>
        static void SoSetSection(Dictionary<string, int[]> map, List<SoRow> secRows, int dm, int cat, int level)
        {
            foreach (var k in SoSecClasses(secRows[0].Section, dm))
            {
                int[] lv; string key = SoClsKey(1 << k);
                if (!map.TryGetValue(key, out lv)) { lv = new int[10]; for (int i = 0; i < 10; i++) lv[i] = SoNone; map[key] = lv; }
                lv[cat] = level;
            }
            foreach (var r in secRows) { int[] a; if (map.TryGetValue(r.Ammo, out a)) a[cat] = SoNone; }
        }

        /// <summary>The number of the rule that decides the cell in the tab's own list of the game (ResolvedRules, numbered from 1 as the game's Standing Orders window does):
        /// the first rule without conditions that matches the shooter domain, the weapon class, the category and the ammunition; 0 when none (the game's default: Never).</summary>
        /// <summary>Some weapon class of the mask can engage the target category (AutoEngageRules.CanEngage).</summary>
        /// <summary>The rows of one ammunition in several groups (dual role: URK-5 is anti-ship and ASW) become a pair: each row shows all the targets of the pair,
        /// a cell is decided by the class that can engage its target (SoCellRow), so a click in one group shows in the other too.</summary>
        static void SoPair(List<SoRow> rows)
        {
            var by = new Dictionary<string, List<SoRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows) { if (r.Native != null) continue; List<SoRow> l; if (!by.TryGetValue(r.Ammo, out l)) by[r.Ammo] = l = new List<SoRow>(); l.Add(r); }
            foreach (var l in by.Values)
            {
                if (l.Count < 2) continue;
                var union = new bool[10];
                foreach (var r in l) for (int i = 0; i < 10; i++) union[i] |= r.Cat[i];
                foreach (var r in l)
                {
                    r.Native = new SoRow { Ammo = r.Ammo, Name = r.Name, Sub = r.Sub, Cls = r.Cls, Section = r.Section, Dom = r.Dom, Unit = r.Unit, Absent = r.Absent, Cat = (bool[])r.Cat.Clone() };
                    r.Alt = new List<SoRow>(); foreach (var o in l) if (o != r) r.Alt.Add(o);
                    for (int i = 0; i < 10; i++) r.Cat[i] = union[i];
                }
                foreach (var r in l) for (int i = 0; i < 10; i++) if (r.Native.Cat[i] && SoCellRow(r, i) != r) r.Native.Cat[i] = false;   // the group line: not the cells another class of the pair decides (URK-5 against submarines is not an anti-ship cell)
            }
        }

        /// <summary>No cell where no weapon class of the row (or of its pair) can engage the target (AutoEngageRules.CanEngage: ASW mortars against ships, anti-ship missiles against submarines):
        /// no rule ever applies there, the game fires at it only by order. A cell with the ammunition's own rule stays, so it can be cleared.</summary>
        void SoPrune(SoCtx c, List<SoRow> rows)
        {
            if (c.Own == null) c.Own = SoReadOwn(c.Set, SoDomMask(c));
            foreach (var r in rows)
            {
                int[] own; c.Own.TryGetValue(r.Ammo, out own);
                for (int i = 0; i < 10; i++)
                {
                    if (own != null && own[i] != SoNone) continue;
                    if (r.Cat[i] && !ClassCatOk(SoCellRow(r, i).Cls, i)) r.Cat[i] = false;
                    if (r.Native != null && r.Native.Cat[i] && !ClassCatOk(r.Cls, i)) r.Native.Cat[i] = false;
                }
            }
        }

        /// <summary>The row whose class decides the cell: the row itself when its class can engage the target, else the paired row (the other group) that can.</summary>
        static SoRow SoCellRow(SoRow r, int cat)
        {
            if (r.Alt == null || ClassCatOk(r.Cls, cat)) return r;
            foreach (var o in r.Alt) if (ClassCatOk(o.Cls, cat)) return o;
            return r;
        }

        /// <summary>The rows of a group line: only the cells of the group's own class.</summary>
        static List<SoRow> SoNativeRows(List<SoRow> rows)
        {
            var res = new List<SoRow>(rows.Count); foreach (var r in rows) res.Add(r.Native ?? r); return res;
        }

        static bool ClassCatOk(int cls, int cat)
        {
            try
            {
                var catv = Enum.ToObject(_tAeCat, cat);
                for (int k = 0; k < 12; k++) if ((cls & (1 << k)) != 0 && (bool)_miCanEngage.Invoke(null, new[] { Enum.ToObject(_tAeClass, k), catv })) return true;
            }
            catch { return true; }
            return false;
        }

        static int SoRuleNoCached(SoCtx c, SoRow r, int cat)
        {
            r = SoCellRow(r, cat);   // a dual-role pair: the class that can engage the target
            string key = r.Ammo + "|" + r.Cls + "|" + cat;   // the class too: one ammunition can be listed under two weapon classes (dual role) with different answers
            int no;
            if (c.RuleNo.TryGetValue(key, out no)) return no;
            no = 0;
            try
            {
                var rules = R.P(c.Set, "ResolvedRules") as IList;
                if (_miMatches == null) _miMatches = _tAeRule.GetMethod("Matches", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                int dm = SoDomMask(c), d = r.Unit != null ? SoUnitDom(r.Unit) : -1;
                if (d < 0 || (dm & (1 << d)) == 0) for (int i = 0; i < 5; i++) if ((dm & (1 << i)) != 0) { d = i; break; }
                if (rules != null && _miMatches != null && d >= 0)
                {
                    var dom = Enum.ToObject(_tAeDomain, d); var catv = Enum.ToObject(_tAeCat, cat);
                    bool valid = false;
                    for (int k = 0; k < 12 && no == 0; k++)
                    {
                        if ((r.Cls & (1 << k)) == 0) continue;
                        var clsv = Enum.ToObject(_tAeClass, k);
                        if (!(bool)_miCanEngage.Invoke(null, new[] { clsv, catv })) continue;
                        valid = true;
                        for (int i = 0; i < rules.Count; i++)
                        {
                            var rule = rules[i];
                            if (rule == null || !RulePlainOrSd(rule) || !(bool)_miMatches.Invoke(rule, new object[] { dom, clsv, catv, r.Ammo, null })) continue;   // a self-defence rule decides too (its condition is the shield)
                            no = i + 1; break;
                        }
                    }
                    if (!valid) no = -1;   // no weapon class of the ammunition can engage this target category at all: no rule can ever apply
                }
            }
            catch (Exception e) { TraceLimited("so-ruleno", 60f, "so rule number: " + e.Message); }
            c.RuleNo[key] = no;
            return no;
        }

        /// <summary>"Rule #3, #12 of the list" for the cells of a tooltip.</summary>
        static string SoRuleNosText(SoCtx c, List<SoRow> rows, int[] cats)
        {
            var nos = new SortedSet<int>(); bool none = false;
            bool cannot = false;
            foreach (var r in rows) foreach (var cat in cats) { if (!r.Cat[cat]) continue; int n = SoRuleNoCached(c, r, cat); if (n > 0) nos.Add(n); else if (n < 0) cannot = true; else none = true; }
            var parts = new List<string>(); foreach (var n in nos) parts.Add("#" + n);
            string t = parts.Count == 0 ? Loc.T("so.ruleNone") : Loc.F(parts.Count == 1 ? "so.ruleNo1" : "so.ruleNos", string.Join(", ", parts.ToArray()));
            if (none && parts.Count > 0) t += "; " + Loc.T("so.ruleNone");
            if (cannot) t = parts.Count == 0 && !none ? Loc.T("so.ruleCannot") : t + "; " + Loc.T("so.ruleCannot");
            return t;
        }

        static int SoAboveCached(SoCtx c, SoRow r, int cat, out bool has)
        {
            var parent = R.P(c.Set, "ParentSetting");
            string sig = c.BuildSig ?? (c.BuildSig = SoSig(parent ?? c.Set));   // once per build
            if (sig != c.AboveSig) { c.Above.Clear(); c.Rule.Clear(); c.AboveSig = sig; }
            r = SoCellRow(r, cat);   // a dual-role pair: the class that can engage the target
            string key = r.Ammo + "|" + r.Cls + "|" + cat;   // the class too: one ammunition can be listed under two weapon classes (dual role) with different answers
            has = parent != null;
            int lv;
            if (!c.Above.TryGetValue(key, out lv)) { bool h; lv = SoAbove(r.Unit, c.Set, r.Ammo, r.Cls, cat, out h); c.Above[key] = lv; }
            return lv;
        }

        /// <summary>Right click on a cell: back to the level above (the rule of this tab goes away). The left click opens the window with all the variants -
        /// the levels and their self-defence (SoPicker, 2.4.x; the old cycle through them is gone there).</summary>
        void SoClick(SoCtx c, List<SoRow> rows, int[] cats, bool clear, bool group)
        {
            SoSetCell(c, rows, cats, group, SoNone);
        }

        /// <summary>Sets the cell(s) to the level (with the self-defence bit, SoNone = reset): a group line - one rule for the whole weapon class (the ammunition's
        /// own rules in it go away), one ammunition - its own rule (an exception to its group's).</summary>
        void SoSetCell(SoCtx c, List<SoRow> rows, int[] cats, bool group, int next)
        {
            int dm = SoDomMask(c);
            SoEdit(c.Set, dm, map =>
            {
                if (group)   // a group line: one rule for the whole weapon class, the ammunition's own rules in it go away
                {
                    foreach (var cat in cats) { bool any = false; foreach (var r in rows) if (r.Cat[cat]) any = true; if (any) SoSetSection(map, rows, dm, cat, next); }
                    return;
                }
                foreach (var r in rows)   // one ammunition: its own rule (an exception to its group's)
                    foreach (var cat in cats)
                    {
                        if (!r.Cat[cat]) continue;
                        int[] lv; if (!map.TryGetValue(r.Ammo, out lv)) { lv = new int[10]; for (int i = 0; i < 10; i++) lv[i] = SoNone; map[r.Ammo] = lv; }
                        lv[cat] = next;
                    }
            });
            SoChanged(c);
        }

        /// <summary>Sets the whole column of a domain heading: every section's class rules of the tab for the domain's categories (the same a click on every
        /// group line would do, one click), the ammunition's own exceptions there go away. SoSetSection works per section: the classes are the section's.</summary>
        void SoSetColumn(SoCtx c, List<SoRow> rows, int[] cats, int next)
        {
            int dm = SoDomMask(c);
            SoEdit(c.Set, dm, map =>
            {
                foreach (var secRows in SoBySection(rows))
                    foreach (var cat in cats)
                    {
                        bool any = false; foreach (var r in secRows) if (r.Cat[cat]) any = true;
                        if (any) SoSetSection(map, secRows, dm, cat, next);
                    }
            });
            SoChanged(c);
        }

        /// <summary>The player's click changed the rules: the cells and the foot are redrawn where they are (no rebuild, the scroll stays); the view "Changes only" lists other rows, so it is rebuilt.</summary>
        void SoChanged(SoCtx c)
        {
            if (c.Slot == null || So.View == 0 || c.Upd.Count == 0) { SoRefill(c); return; }
            c.Own = null; c.BuildSig = null; c.Sig = SoSig(c.Set); c.RuleNo.Clear();
            foreach (var u in c.Upd.ToArray()) { try { u(); } catch (Exception e) { Trace("so update: " + e.Message); } }
        }

        void SoRefill(SoCtx c)
        {
            if (c.Slot == null) return;
            float off = c.Scroll != null ? c.Scroll.VerticalOffset : 0f;   // the rebuilt table keeps the place the player was reading
            c.Own = null; c.BuildSig = null; c.RuleNo.Clear(); c.Upd.Clear(); var el = BuildSoContent(c); c.Slot.Content = el; c.Cur = el; c.Sig = SoSig(c.Set);
            var ns = c.Scroll;
            if (off > 0.5f && ns != null)
            {
                Noesis.EventHandler h = null;   // event-driven: the first layout of the new table that has an extent
                h = (o, e) => { if (ns.ExtentHeight <= 0f) return; ns.LayoutUpdated -= h; ns.ScrollToVerticalOffset(off); };
                ns.LayoutUpdated += h;
            }
        }

        /// <summary>The matrix of one tab of the Standing Orders screen.</summary>
        UIElement BuildSoContent(SoCtx c)
        {
            const float F = 2f;   // the screen's text is larger than the tab's
            var root = new StackPanel { Margin = new Thickness(0f, 2f, 0f, 0f) };
            int vmode = SoMode(c);
            var present = SoRows(c);
            var rows = present;
            if (vmode != 1) { rows = new List<SoRow>(present); rows.AddRange(SoAbsent(c, present, vmode == 2)); rows.Sort(SoCompare); }   // changes only / everything: the rules of weapons that are not in these units too
            SoFitWidths(rows);

            // Global: a table per shooter domain ("Firing units" of the game's rule editor): Available - only the domains of the units, else all
            if (c.Scope == ScopeTaskforce)
            {
                int have = SoTabDomains(c); SoPickDom(c);
                var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 0f, 0f, 8f) };
                for (int d = 0; d < 5; d++)
                {
                    if ((have & (1 << d)) == 0) continue;
                    int dd = d; bool on = So.Dom == d;
                    var tb = new Border { Child = T(AeLabel("Domain", Enum.ToObject(_tAeDomain, d)), on ? WC.Text : WC.Dim, 11.5f + F), Padding = new Thickness(12f, 4f, 12f, 4f), Margin = new Thickness(0f, 0f, 4f, 0f),
                                          Background = WC.B(on ? WC.Sel : WC.BtnBg), BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f) };
                    SetTipWrap(tb, Loc.T("so.domTab"));
                    Hover(tb, on ? (Color?)WC.Sel : WC.BtnBg, on ? WC.SelHover : WC.BtnHover);   // the chosen tab answers the mouse with the lighter colour too
                    Click(tb, () => { So.Dom = dd; c.Rows = null; c.Own = null; c.Above.Clear(); c.Rule.Clear(); c.AboveSig = null; SoRefill(c); });
                    tabs.Children.Add(tb);
                }
                root.Children.Add(tabs);
            }

            // presets and the view
            var bar = new Grid { Margin = new Thickness(0f, 0f, 0f, 8f) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            var view = new StackPanel { Orientation = Orientation.Horizontal };
            string[] viewKeys = { "so.changes", "so.available", "so.everything" };
            for (int k = 0; k < (c.Scope == ScopeTaskforce ? 3 : 2); k++)   // Everything is for the Global Standing Orders only
            {
                if (k == 1 && c.Units.Count == 0) continue;
                int mode = k; bool on = vmode == k;
                var b = new Border { Child = T(Loc.T(viewKeys[k]), on ? WC.Text : WC.Dim, 11f + F), Padding = new Thickness(10f, 3f, 10f, 3f), Background = WC.B(on ? WC.Sel : WC.BtnBg),
                                     BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f) };
                SetTipWrap(b, Loc.T("so.viewTip." + k));
                Click(b, () => { So.View = mode; SoRefill(c); });
                Hover(b, on ? (Color?)WC.Sel : WC.BtnBg, on ? WC.SelHover : WC.BtnHover);   // the chosen one answers the mouse with the lighter colour, as on the Weapons tab
                view.Children.Add(b);
            }
            bar.Children.Add(view);
            var presets = SoPresetBar(c);
            Grid.SetColumn(presets, 1); bar.Children.Add(presets);
            var card = new StackPanel();   // what belongs to the tab (its table); the option for the unlisted weapons is for all the tabs: outside the frame
            if (c.Scope == ScopeTaskforce) root.Children.Insert(0, bar); else card.Children.Add(bar);   // the view and the presets are for all the tabs: above them

            // header row: the domains (or the categories of the open one)
            var head = SoGrid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_soNameW) });
            head.MinHeight = 46f;
            var wt = T(Loc.T("so.weapons"), WC.Dim, 10.5f + F); wt.VerticalAlignment = VerticalAlignment.Center; SetTipWrap(wt, Loc.T("so.weaponsTip")); head.Children.Add(wt);
            int col = 1;
            for (int d = 0; d < 5; d++)
            {
                int dd = d; var all = DomainCats[d]; bool can = all.Length > 1, open = can && So.OpenDomains.Contains(d);
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_soDomW[d]) });
                var hp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (can)
                {
                    // the arrow is a sibling of the heading, not a child inside it (the owner: the two highlight separately - the
                    // arrow's light must not switch the heading on, the heading's light must not cover the arrow). A click folds /
                    // unfolds the domain's target category columns and stays out of the heading's own click (the column picker):
                    // separate elements now, and Click marks the event handled anyway. The border is the click target (padding 4 at
                    // the right + the arrow 7 wide = the same 11 px the column width budget carries for the arrow, the columns do
                    // not move); the path itself is not hit-testable, the whole padded area answers.
                    var tri = new Path { Data = Geometry.Parse("M 0 0 L 7 5 L 0 10 Z"), Fill = WC.B(open ? WC.Text : WC.Sub), Width = 7f, Height = 10f, Stretch = Stretch.None,
                                         RenderTransform = open ? WC.Rot90 : null, RenderTransformOrigin = new Point(0.5f, 0.5f), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                    var tw = new Border { Child = tri, Background = WC.Clear, Padding = new Thickness(0f, 4f, 4f, 4f), VerticalAlignment = VerticalAlignment.Center };
                    Hover(tw, null, WC.RowHover);   // the arrow lights up alone, the heading stays dark while the mouse is on the arrow
                    SetTipWrap(tw, Loc.T("so.pk.triTip"));
                    Click(tw, () => { try { if (!So.OpenDomains.Remove(dd)) So.OpenDomains.Add(dd); SoRefill(c); } catch (Exception ex) { Trace("so dom click: " + ex); } });
                    hp.Children.Add(tw);
                }
                var hb = new Border { Child = T(Loc.T("dom." + d), open ? WC.Text : WC.Dim, 10.5f + F), Background = WC.Clear, Padding = new Thickness(0f, 2f, 0f, 2f), VerticalAlignment = VerticalAlignment.Center };
                if (open) { var band = SoBand(col, 1 + all.Length, 0f); head.Children.Insert(0, band); }
                // left click: the fire rules of the whole column (the owner: set the rules for the entire column at once); the
                // arrow folds / unfolds the target categories; right click: the whole column back to the default - what a right
                // click on a chip does for one cell, here for every weapon of the tab at once (SoSetColumn with SoNone: the
                // sections' class rules and the ammunition's exceptions of these categories go away)
                Click(hb, () => { try { OpenSoPicker(c, AeLabel("Domain", Enum.ToObject(_tAeDomain, dd)) + " (" + Loc.T("so.pk.colWho") + ")", rows, all, true, true, hb); } catch (Exception ex) { Trace("so col click: " + ex); } });
                hb.MouseRightButtonUp += (s, e) => { try { SoSetColumn(c, rows, all, SoNone); } catch (Exception ex) { Trace("so col reset: " + ex); } e.Handled = true; };
                Hover(hb, null, WC.BtnHover);   // the heading lights up under the mouse, as the domain headings of the Weapons tab do
                SetTipWrap(hb, Loc.T("dom.tip." + d) + "\n" + Loc.T(can ? "so.pk.colTip" : "so.pk.colTip1"));
                hp.Children.Add(hb);
                Grid.SetColumn(hp, col++); head.Children.Add(hp);
                if (open)
                    foreach (var cat in all)
                    {
                        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_soCatW[cat]) });
                        var t = T(AeLabel("Target", Enum.ToObject(_tAeCat, cat)), WC.Sub, 10f + F); t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                        // the category heading is its own button (the owner: the unfolded columns answer the mouse too): left click -
                        // the picker for this one target category's column, right click - the column back to the default; the same
                        // the domain heading does for its categories at once, here narrowed to the one category
                        int cc = cat;
                        var cb = new Border { Child = t, Background = WC.Clear, Padding = new Thickness(2f, 2f, 2f, 2f), VerticalAlignment = VerticalAlignment.Center };
                        Click(cb, () => { try { OpenSoPicker(c, AeLabel("Target", Enum.ToObject(_tAeCat, cc)) + " (" + Loc.T("so.pk.colWho") + ")", rows, new[] { cc }, true, true, cb); } catch (Exception ex) { Trace("so cat click: " + ex); } });
                        cb.MouseRightButtonUp += (s, e) => { try { SoSetColumn(c, rows, new[] { cc }, SoNone); } catch (Exception ex) { Trace("so cat reset: " + ex); } e.Handled = true; };
                        Hover(cb, null, WC.BtnHover);
                        SetTipWrap(cb, Loc.T("tgt." + cat) + "\n" + Loc.T("so.pk.catTip"));
                        Grid.SetColumn(cb, col++); head.Children.Add(cb);
                    }
            }
            head.Margin = new Thickness(0f, 2f, 14f, 2f);
            var list = new StackPanel { Margin = new Thickness(0f, 0f, 14f, 0f) };   // the rows scroll under the fixed header (room for the scroll bar kept: columns stay aligned)
            if (c.Embedded)
            {
                c.Scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                c.Scroll.MaxHeight = c.View != null && c.View.ActualHeight > 0f ? Math.Max(120f, 0.8f * c.View.ActualHeight - 230f) : 400f;
                var tbl = new StackPanel(); tbl.Children.Add(head); tbl.Children.Add(c.Scroll);
                var hs = new ScrollViewer { Content = tbl, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };   // too wide: scrolls sideways, header and rows together
                // the sideways scroll bar lies over the content: while it is there the table gets room under it (event-driven: on the scroll viewer's own change)
                hs.ScrollChanged += (s, e) => { float m = hs.ScrollableWidth > 0.5f ? 16f : 0f; if (Math.Abs(tbl.Margin.Bottom - m) > 0.5f) tbl.Margin = new Thickness(0f, 0f, 0f, m); };
                card.Children.Add(hs);
            }
            else { card.Children.Add(head); card.Children.Add(list); }
            if (c.Scope == ScopeTaskforce) root.Children.Add(new Border { Child = card, Padding = new Thickness(8f, 4f, 8f, 6f), BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f), Margin = new Thickness(0f, -8f, 0f, 0f) });
            else root.Children.Add(card);

            // the sections and their ammunition types
            int shown = 0;
            foreach (var secRows in SoBySection(rows))
            {
                int sec = secRows[0].Section;
                bool open = So.OpenSections.Contains(sec), anyOwn = false;
                foreach (var r in SoNativeRows(secRows)) for (int cat = 0; cat < 10; cat++) if (r.Cat[cat] && SoOwnCached(c, r, cat) != SoNone) anyOwn = true;
                if (vmode == 0 && !anyOwn) continue;
                shown++;
                list.Children.Add(SoLine(c, SoNativeRows(secRows), SoSecName(sec), null, true, open, () => { if (!So.OpenSections.Remove(sec)) So.OpenSections.Add(sec); SoRefill(c); }));
                if (!open) continue;
                foreach (var r in secRows)
                {
                    bool own = false; for (int cat = 0; cat < 10; cat++) if (r.Cat[cat] && SoExceptionCached(c, r, cat) != SoNone) own = true;   // "Changes only": the ammunition with a rule of its own (the group line carries the group's rule)
                    if (vmode == 0 && !own) continue;
                    list.Children.Add(SoLine(c, new List<SoRow> { r }, r.Name, r.Sub, false, false, null));
                }
            }
            if (shown == 0) { var e = T(Loc.T("so.none"), WC.Dim, 11.5f + F); e.Margin = new Thickness(0f, 8f, 0f, 8f); list.Children.Add(e); }

            // the foot: the unlisted weapons
            var unl = new StackPanel { Margin = new Thickness(0f, c.Scope == ScopeTaskforce ? 12f : 8f, 0f, 0f) };
            if (c.Scope != ScopeTaskforce) unl.Children.Add(new Border { Height = 1f, Background = WC.B(Color.FromRgb(74, 82, 96)), Margin = new Thickness(0f, 0f, 14f, 8f) });   // a divider where there is no frame around the table
            var ul = T(Loc.T("lbl.Fire/UncoveredWeapons"), WC.Dim, 11f + F); ul.Margin = new Thickness(0f, 0f, 0f, 4f);   
            { int cn = 0; try { var rl = R.P(c.Set, "ResolvedRules") as IList; if (rl != null) for (int i = 0; i < rl.Count; i++) if (rl[i] != null && IsCatchAll(rl[i])) { cn = i + 1; break; } } catch { }
              SetTipWrap(ul, Loc.T("help.Fire/UncoveredWeapons") + "\n" + Mk('k', cn > 0 ? Loc.F("so.ruleNo1", "#" + cn) : Loc.T("so.ruleNone"))); }   // the number of the catch-all rule in the game's list
            unl.Children.Add(ul);
            var opts = new StackPanel { Orientation = Orientation.Horizontal };
            Action fillOpts = () =>
            {
                opts.Children.Clear();
                int curUnc = SoUncovered(c.Set, AllDomains());
                for (int k = 0; k < UncoveredNames.Length; k++)
                {
                    int idx = k; bool on = curUnc == k;
                    int lv = k == 0 ? SoOff : k;   // Hold Fire = Off, Auto-fire on Free / Tight / Hold = Free / Tight / Hold
                    var sp = new StackPanel { Orientation = Orientation.Horizontal };
                    var ic = SoChip(on ? 0 : 3, lv, false, false); ic.Margin = new Thickness(0f, 0f, 6f, 0f); sp.Children.Add(ic);
                    sp.Children.Add(T(Loc.T("pick." + UncoveredNames[k].ToLowerInvariant()), on ? WC.Text : WC.Dim, 11f + F));
                    var bt = new Border { Child = sp, Padding = new Thickness(8f, 3f, 10f, 3f), Margin = new Thickness(0f, 0f, 6f, 0f), Background = WC.B(on ? WC.Sel : WC.BtnBg),
                                          BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f) };
                    SetTip(bt, Loc.T("pick." + UncoveredNames[k].ToLowerInvariant()));
                    Hover(bt, on ? (Color?)WC.Sel : WC.BtnBg, on ? WC.SelHover : WC.BtnHover);   // the chosen one answers the mouse with the lighter colour too
                    Click(bt, () => { SoSetUncovered(c.Set, AllDomains(), idx); SoChanged(c); });
                    opts.Children.Add(bt);
                }
            };
            fillOpts(); c.Upd.Add(fillOpts);
            unl.Children.Add(opts);
            root.Children.Add(unl);
            if (!c.Embedded) root.Children.Add(SoHelp(false));   // the screen shows it in its right panel
            return root;
        }

        /// <summary>The explanations of the table (levels, clicks, marks, unlisted weapons, Shift window): under the table in the window, in the right panel of the screen.</summary>
        static StackPanel SoHelp(bool side)
        {
            var sp = new StackPanel();
            foreach (var hk in new[] { "so.hint", "so.hintClick", "so.hintSd", "so.hintMarks", "so.hintUnlisted", "so.hintShift" })
            {
                var t = T(hk == "so.hint" || hk == "so.hintClick" ? Loc.F(hk, SoArgs()) : Loc.T(hk), side ? WC.Sub : WC.Dim2, side ? 12.5f : 12.5f); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0f, side ? 0f : 3f, 0f, side ? 10f : 0f);
                sp.Children.Add(t);
            }
            if (!side) sp.Margin = new Thickness(0f, 8f, 0f, 0f);
            return sp;
        }

        /// <summary>
        /// While the section is open the right panel of the screen ("Current standing orders summary", the Grid.Column 2 border of the tab) shows the explanations instead of the summary:
        /// its title and its list are swapped for ours and put back when the section is closed.
        /// </summary>
        static void SoSide(SoCtx c, Expander ex, bool open)
        {
            if (c.SideGrid == null || VisualTreeHelper.GetParent(c.SideGrid) == null)
            {
                c.SideGrid = null; c.SideHelp = null; c.SideHead = null; c.SideSummary = null;
                Grid main = null; Grid inner = null;
                DependencyObject up = ex;
                for (int i = 0; i < 60 && up != null && inner == null; i++)
                {
                    up = VisualTreeHelper.GetParent(up);
                    var g = up as Grid;
                    if (g == null || g.ColumnDefinitions.Count != 3) continue;
                    int n = VisualTreeHelper.GetChildrenCount(g);
                    for (int k = 0; k < n; k++)
                    {
                        var b = VisualTreeHelper.GetChild(g, k) as Border;
                        if (b != null && Grid.GetColumn(b) == 2 && b.Child is Grid) { main = g; inner = (Grid)b.Child; break; }
                    }
                }
                if (inner == null) return;
                int m = VisualTreeHelper.GetChildrenCount(inner);
                for (int k = 0; k < m; k++)
                {
                    var ch = VisualTreeHelper.GetChild(inner, k);
                    if (ch is TextBlock && Grid.GetRow((UIElement)ch) == 0 && c.SideHead == null) c.SideHead = (TextBlock)ch;
                    if (ch is ScrollViewer && Grid.GetRow((UIElement)ch) == 1 && c.SideSummary == null) c.SideSummary = (UIElement)ch;
                }
                if (c.SideHead == null || c.SideSummary == null) return;
                c.SideText = c.SideHead.Text;
                var help = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Visibility = Visibility.Collapsed, Content = SoHelp(true) };
                Grid.SetRow(help, 1);
                inner.Children.Add(help);
                c.SideHelp = help; c.SideGrid = inner;
            }
            if (open)
            {
                c.SideSummary.Visibility = Visibility.Collapsed; c.SideHelp.Visibility = Visibility.Visible;
                var title = Loc.T("so.helpTitle"); if (c.SideHead.Text != title) c.SideHead.Text = title;
            }
            else
            {
                c.SideHelp.Visibility = Visibility.Collapsed; c.SideSummary.Visibility = Visibility.Visible;
                if (c.SideText != null && c.SideHead.Text != c.SideText) c.SideHead.Text = c.SideText;
            }
        }

        /// <summary>While the section is open the other categories of the tab (the siblings of its item in the game's list) are hidden, so it can use the room - except the game's
        /// Automatic Engagement (the item with the RulePanel): the table edits those rules, so the two stay together. Put back when it is closed.</summary>
        static void SoOthers(SoCtx c, Expander ex, bool open)
        {
            if (!open)
            {
                if (c.ExMargin.HasValue) { try { ex.Margin = c.ExMargin.Value; } catch { } c.ExMargin = null; }
                foreach (var e in c.Hidden) { try { e.Visibility = Visibility.Visible; } catch { } }
                c.Hidden.Clear();
                return;
            }
            Panel host = null; DependencyObject mine = null, up = ex;
            for (int i = 0; i < 40 && up != null; i++)
            {
                var par = VisualTreeHelper.GetParent(up);
                var pn = par as Panel;
                bool items = false; try { items = pn != null && pn.IsItemsHost; } catch { }
                if (items) { host = pn; mine = up; break; }
                up = par;
            }
            if (host == null) return;
            int n = VisualTreeHelper.GetChildrenCount(host);
            for (int k = 0; k < n; k++)
            {
                var ch = VisualTreeHelper.GetChild(host, k) as UIElement;
                if (ch == null || ReferenceEquals(ch, mine) || c.Hidden.Contains(ch)) continue;
                object dc = null; try { dc = (ch as FrameworkElement) == null ? null : ((FrameworkElement)ch).DataContext; } catch { }
                if (dc != null && R.P(dc, "RulePanel") != null) continue;   // the game's Automatic Engagement stays
                if (ch.Visibility == Visibility.Visible) { ch.Visibility = Visibility.Collapsed; c.Hidden.Add(ch); }
            }
        }

        float _soNameW = 210f; readonly float[] _soDomW = { 54f, 54f, 54f, 54f, 54f }; readonly float[] _soCatW = { 88f, 88f, 88f, 88f, 88f, 88f, 88f, 88f, 88f, 88f };

        static float SoTextW(string text, float size, bool bold = false)
        {
            try
            {
                var t = T(text, WC.Text, size, bold ? (FontWeight?)FontWeights.SemiBold : null);
                t.Measure(new Size(float.PositiveInfinity, float.PositiveInfinity));
                return t.DesiredSize.Width;
            }
            catch { return -1f; }
        }

        /// <summary>The widths of the columns from their texts (headers may wrap onto several lines), so that nothing is cut and no room is wasted.</summary>
        const float SoFlagSlot = 26f;   // flag 20 px + gap

        void SoFitWidths(List<SoRow> rows)
        {
            const float F = 2f;
            float w;
            // names: the widest of the sections and of the ammunition lines (name + label under it)
            float nw = SoTextW(Loc.T("so.weapons"), 10.5f + F);
            for (int sk = 0; sk < 12; sk++) { var n = SoSecName(sk); w = SoTextW(n, 11.5f + F, true); if (w > 0f) nw = Math.Max(nw, w + 12f); }
            foreach (var r in rows)
            {
                w = SoTextW(r.Name, 11.5f + F); if (w > 0f) nw = Math.Max(nw, w + 11f + SoFlagSlot);
                w = SoTextW(r.Sub, 9.5f + F); if (w > 0f) nw = Math.Max(nw, w + 11f + SoFlagSlot);
            }
            _soNameW = Math.Max(110f, Math.Min(270f, nw + 6f));
            for (int d = 0; d < 5; d++)
            {
                w = SoTextW(Loc.T("dom." + d), 10.5f + F);
                _soDomW[d] = w > 0f ? Math.Max(36f, w + (DomainCats[d].Length > 1 ? 11f : 0f) + 10f) : 54f;
            }
            for (int cat = 0; cat < 10; cat++)
            {
                string label = AeLabel("Target", Enum.ToObject(_tAeCat, cat));
                float total = SoTextW(label, 10f + F), longest = 0f;
                string[] words = label.Split(' ');
                foreach (var word in words) longest = Math.Max(longest, SoTextW(word, 10f + F));
                if (total <= 0f) { _soCatW[cat] = 72f; continue; }
                // a header wraps wherever it can, one word per line: the width follows the longest word (a cell is 28 px wide, so not much narrower than that either)
                _soCatW[cat] = Math.Max(46f, longest + 10f);
            }
            SoEqualize(_soDomW);
            SoEqualizeNear(_soCatW, 8f);
        }

        /// <summary>The columns of one kind get the same width (the widest of them), except the ones that are far wider than the typical one: those keep their own.</summary>
        static void SoEqualize(float[] w)
        {
            var sorted = (float[])w.Clone(); Array.Sort(sorted);
            float median = sorted[sorted.Length / 2], common = 0f;
            foreach (var x in w) if (x <= median * 1.25f) common = Math.Max(common, x);
            for (int i = 0; i < w.Length; i++) if (w[i] <= median * 1.25f) w[i] = common;
        }

        /// <summary>Widths that differ by less than tol get the widest of them (a ragged edge is worse than a few pixels); the rest keep their own.</summary>
        static void SoEqualizeNear(float[] w, float tol)
        {
            var idx = new List<int>(); for (int i = 0; i < w.Length; i++) idx.Add(i);
            idx.Sort((x, y) => w[x].CompareTo(w[y]));
            int start = 0;
            for (int k = 1; k <= idx.Count; k++)
            {
                if (k < idx.Count && w[idx[k]] - w[idx[k - 1]] <= tol) continue;
                float mx = w[idx[k - 1]];
                for (int j = start; j < k; j++) w[idx[j]] = mx;
                start = k;
            }
        }

        /// <summary>A faint band behind the columns of an open domain (the whole domain + its categories), in the header and in every row: the group reads as one block.</summary>
        static Border SoBand(int col, int span, float bleed)
        {
            var b = new Border { Background = WC.B(Color.FromArgb(18, 120, 150, 185)), Margin = new Thickness(0f, -bleed, 0f, -bleed), IsHitTestVisible = false };
            Grid.SetColumn(b, col); Grid.SetColumnSpan(b, span);
            return b;
        }

        static Grid SoGrid() { return new Grid { Margin = new Thickness(0f, 2f, 0f, 2f) }; }

        static List<List<SoRow>> SoBySection(List<SoRow> rows)
        {
            var res = new List<List<SoRow>>();
            foreach (var r in rows)
            {
                if (res.Count == 0 || res[res.Count - 1][0].Section != r.Section) res.Add(new List<SoRow>());
                res[res.Count - 1].Add(r);
            }
            return res;
        }

        /// <summary>One line: the name (a section or an ammunition type) and the cells of the five domains (or the categories of the open one).</summary>
        UIElement SoLine(SoCtx c, List<SoRow> rows, string name, string sub, bool section, bool open, Action toggle)
        {
            const float F = 2f;
            var g = SoGrid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_soNameW) });
            var nm = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(section ? 0f : 17f, 0f, 0f, 0f), VerticalAlignment = VerticalAlignment.Center };
            if (section)
            {
                nm.Children.Add(new Path { Data = Geometry.Parse("M 0 0 L 9 6 L 0 12 Z"), Fill = WC.B(WC.Sub), Width = 9f, Height = 12f, Stretch = Stretch.None, Margin = new Thickness(0f, 0f, 8f, 0f),
                                           RenderTransform = open ? WC.Rot90 : null, RenderTransformOrigin = new Point(0.5f, 0.5f) });
                nm.Children.Add(T(name, WC.Text, 11.5f + F, FontWeights.SemiBold));
            }
            else
            {
                var col = new StackPanel();
                // the flag of the nation that has the weapon on most units: a fixed slot, so the names stay aligned
                var flag = rows.Count == 1 ? SoFlagOf(rows[0].Ammo, c, rows[0].Absent) : null;
                var slot = new Border { Width = SoFlagSlot, Height = 13f, VerticalAlignment = VerticalAlignment.Center };
                if (flag != null) slot.Child = flag;
                nm.Children.Add(slot);
                // the name is a link as in the Weapons tab: underlined under the mouse, the encyclopedia's description as the tooltip, a click opens the reference
                var row0 = rows.Count == 1 ? rows[0] : null;
                var absent = row0 != null && row0.Absent;   // not in these units: dimmer, the same link
                var t1 = Link(name, absent ? WC.Dim : WC.Text, 11.5f + F, null, null, () => { if (row0 != null) SoOpenReference(row0); });
                t1.TextTrimming = TextTrimming.CharacterEllipsis;
                string desc = null; try { if (row0 != null) desc = R.S(R.P(MuseumWeapon(row0.Ammo), "Description")); } catch { }
                if (!absent) { ToolTipService.SetToolTip(t1, DescTip(desc, Loc.T("tip.refWeapon"))); ToolTipService.SetShowDuration(t1, int.MaxValue); }
                else { ToolTipService.SetToolTip(t1, DescTip((string.IsNullOrEmpty(desc) ? "" : desc.Replace("\\n", "\n").Trim() + "\n\n") + Loc.T("so.absent"), null)); ToolTipService.SetShowDuration(t1, int.MaxValue); }
                col.Children.Add(t1);
                if (!string.IsNullOrEmpty(sub)) { var t2 = T(sub, WC.Dim2, 9.5f + F); t2.TextTrimming = TextTrimming.CharacterEllipsis; col.Children.Add(t2); }
                nm.Children.Add(col);
            }
            var nb = new Border { Child = nm, Background = WC.Clear };
            if (toggle != null) Click(nb, toggle);
            g.Children.Add(nb);
            int ci = 1;
            // "Changes only": only the circles set in this tab - on a group line a rule of the group or of one of its types, on a type line a rule of that type
            bool onlySet = SoMode(c) == 0;
            Func<int, bool> has = cat =>
            {
                foreach (var r in rows)
                {
                    if (!r.Cat[cat]) continue;
                    if (!onlySet) return true;
                    if ((section ? SoOwnCached(c, r, cat) : SoExceptionCached(c, r, cat)) != SoNone) return true;
                }
                return false;
            };
            for (int d = 0; d < 5; d++)
            {
                var all = DomainCats[d]; bool dOpen = all.Length > 1 && So.OpenDomains.Contains(d);
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_soDomW[d]) });
                if (dOpen) g.Children.Insert(0, SoBand(ci, 1 + all.Length, 2f));
                var vis = new List<int>(); foreach (var cat in all) if (has(cat)) vis.Add(cat);
                if (vis.Count > 0) { var cell = SoCell(c, name, rows, all, section); Grid.SetColumn(cell, ci); g.Children.Add(cell); }   // the whole domain (also while it is open): all its categories; in Changes only shown when one of them is set
                ci++;
                if (dOpen)
                    foreach (var cat in all)
                    {
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_soCatW[cat]) });
                        if (vis.Contains(cat)) { var cell = SoCell(c, name, rows, new[] { cat }, section); Grid.SetColumn(cell, ci); g.Children.Add(cell); }
                        ci++;
                    }
            }
            // the row's own strip: a faint white under the mouse, the way the rows of the Weapons tab read; the transparent rest colour keeps the
            // bands of the open domains visible (the strip lays over them while the mouse is on the row, and gives way when it leaves)
            var row = new Border { Child = g, Background = WC.Clear };
            Hover(row, null, WC.RowHover);
            return row;
        }

        /// <summary>The reference (encyclopedia) of an ammunition type as the Weapons tab opens it: the weapon information window of its museum entry (no unit needed - also for weapons that are not in the mission).</summary>
        static void SoOpenReference(SoRow r)
        {
            try
            {
                var asm = GameAssemblyStatic();
                var entry = MuseumWeapon(r.Ammo);
                if (entry == null) return;
                var tMain = asm.GetType("SeapowerUI.MainGameView"); var tHost = asm.GetType("SeapowerUI.WindowHostCommands"); var tInfo = asm.GetType("SeapowerUI.ViewModels.ObjectWeaponInformationViewModel");
                var main = tMain.GetField("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public).GetValue(null);
                var cmd = tHost.GetProperty("OpenWindowCommand", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public).GetValue(null, null);
                object vm = null;
                foreach (var ci in tInfo.GetConstructors()) if (ci.GetParameters().Length == 2) { vm = ci.Invoke(new object[] { main, entry }); break; }
                if (vm != null) R.Call(cmd, "Execute", vm, main);
            }
            catch (Exception ex) { Trace("so reference: " + ex.Message); }
        }

        static string SoCatNames(int[] cats)
        {
            var l = new List<string>();
            foreach (var cat in cats) l.Add(AeLabel("Target", Enum.ToObject(_tAeCat, cat)));
            return string.Join(", ", l.ToArray());
        }

        static string SoList(List<string> items, int max)
        {
            if (items.Count <= max) return string.Join(", ", items.ToArray());
            return string.Join(", ", items.GetRange(0, max).ToArray()) + " " + Loc.F("so.more", items.Count - max);
        }

        /// <summary>The tooltip of a circle: what it is about (weapon x target), the level in the game's words and what it does, where it comes from; for a mixed one what is mixed (grouped).</summary>
        string SoCellTip(SoCtx c, string who, List<SoRow> rows, int[] cats, int state, int level)
        {
            var a = SoArgs(true);
            string weapon = rows.Count == 1 ? rows[0].Name + (string.IsNullOrEmpty(rows[0].Sub) ? "" : " (" + rows[0].Sub + ")") : who;
            var sb = new StringBuilder();
            sb.Append(Loc.F("so.tipFor", Mk('w', weapon), Mk('c', SoCatNames(cats)))).Append('\n');
            if (state != 2)
            {
                int lv = level == SoNone ? SoOff : level;
                sb.Append('\n').Append(Loc.F("so.lvlDesc." + SoLvlOf(lv), a));
                if (SoIsSd(lv)) sb.Append('\n').Append(Mk('k', Loc.T("so.sdDesc")));
                sb.Append('\n').Append(Mk('k', state == 0 ? Loc.T("so.tipSet") : state == 1 ? Loc.T("so.tipAbove") : Loc.T("so.tipRules")));
                sb.Append('\n').Append(Mk('k', SoRuleNosText(c, rows, cats)));
                sb.Append("\n\n").Append(Loc.F("so.tipClick", a));
                return sb.ToString();
            }
            // mixed: the groups of equal (source, level); in each the target categories and the weapons that have it
            var keys = new List<string>();
            var cellsOf = new Dictionary<string, Dictionary<string, List<string>>>();   // key -> row name -> categories
            var rowOrder = new Dictionary<string, List<string>>();
            foreach (var r in rows)
                foreach (var cat in cats)
                {
                    if (!r.Cat[cat]) continue;
                    int own = SoOwnCached(c, r, cat), st, lv;
                    if (own != SoNone) { st = 0; lv = own; }
                    else { bool has; lv = SoAboveCached(c, r, cat, out has); st = has ? 1 : 3; }
                    string key = st + "|" + lv + "|" + SoRuleNoCached(c, r, cat);
                    if (!cellsOf.ContainsKey(key)) { keys.Add(key); cellsOf[key] = new Dictionary<string, List<string>>(); rowOrder[key] = new List<string>(); }
                    List<string> cl;
                    if (!cellsOf[key].TryGetValue(r.Name, out cl)) { cellsOf[key][r.Name] = cl = new List<string>(); rowOrder[key].Add(r.Name); }
                    cl.Add(AeLabel("Target", Enum.ToObject(_tAeCat, cat)));
                }
            sb.Append('\n').Append(Loc.T("so.tipMixed"));
            foreach (var key in keys)
            {
                var parts = key.Split('|'); int st = int.Parse(parts[0]), lv = int.Parse(parts[1]), no = int.Parse(parts[2]);
                string src = (st == 0 ? Loc.T("so.srcSet") : st == 1 ? Loc.T("so.srcAbove") : Loc.T("so.srcRules")) + ", " + (no > 0 ? Loc.F("so.ruleNo", no) : Loc.T("so.ruleNone"));
                // the weapons with the same categories go together: "Ships: AM39, MM38"
                var byCats = new List<string>(); var weaponsOf = new Dictionary<string, List<string>>();
                foreach (var name in rowOrder[key])
                {
                    string ck = string.Join(", ", cellsOf[key][name].ToArray());
                    if (!weaponsOf.ContainsKey(ck)) { weaponsOf[ck] = new List<string>(); byCats.Add(ck); }
                    weaponsOf[ck].Add(name);
                }
                sb.Append("\n").Append(SoNameM(lv)).Append(" ").Append(Mk('k', "(" + src + ")")).Append(":");
                foreach (var ck in byCats)
                {
                    var ws = weaponsOf[ck];
                    sb.Append("\n   ").Append(Mk('c', ck));
                    if (rows.Count > 1) sb.Append(": ").Append(Mk('w', SoList(ws, 6)));
                }
            }
            sb.Append("\n\n").Append(Loc.F("so.tipMixedClick", a));
            return sb.ToString();
        }

        FrameworkElement SoCell(SoCtx c, string who, List<SoRow> rows, int[] cats, bool group)
        {
            int state, level; bool aS, aF; List<int> vars;
            SoState(c, rows, cats, out state, out level, out aS, out aF, out vars);
            var chip = SoMixedChip(state, level, aS, aF, vars);
            chip.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new Border { Child = chip, Background = WC.Clear, HorizontalAlignment = HorizontalAlignment.Center };
            Hover(b, null, WC.BtnHover);   // the cell lights up under the mouse: the circle reads as the button it is (as the chips of the Weapons tab)
            SetTipWrap(b, SoCellTip(c, who, rows, cats, state, level));
            c.Upd.Add(() =>
            {
                int st, lv; bool s1, s2; List<int> vs;
                SoState(c, rows, cats, out st, out lv, out s1, out s2, out vs);
                var ch = SoMixedChip(st, lv, s1, s2, vs); ch.HorizontalAlignment = HorizontalAlignment.Center;
                b.Child = ch; SetTipWrap(b, SoCellTip(c, who, rows, cats, st, lv));
            });
            b.MouseLeftButtonUp += (s, e) => { try { OpenSoPicker(c, who + " (" + SoCatNames(cats) + ")", rows, cats, group, false, b); } catch (Exception ex) { Trace("so click: " + ex); } e.Handled = true; };
            b.MouseRightButtonUp += (s, e) => { try { SoClick(c, rows, cats, true, group); } catch (Exception ex) { Trace("so click: " + ex); } e.Handled = true; };
            b.Cursor = Cursors.Hand;
            return b;
        }

        static string SoPresetShown(string name) { return name ?? Loc.T("so.presetDefault"); }

        /// <summary>"Presets:" + the drop-down of the presets (a click opens the menu: choose = apply; save, save as new, rename, delete), or the box for a name while one is typed.</summary>
        FrameworkElement SoPresetBar(SoCtx c)
        {
            const float F = 2f;   // the screen's text is larger than the tab's
            var presets = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var pt = T(Loc.T("so.presets"), WC.Dim, 11f + F); pt.VerticalAlignment = VerticalAlignment.Center; pt.Margin = new Thickness(0f, 0f, 6f, 0f); presets.Children.Add(pt);
            if (So.Preset != null && !SoPresetExists(So.Preset)) So.Preset = null;   // deleted or renamed outside the game
            if (So.Naming != 0) { presets.Children.Add(SoPresetNameBox(c)); return presets; }
            var sp = new Grid();   // like a combo box: the name on the left, the arrow at the right edge
            sp.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            sp.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var nt = T(SoPresetShown(So.Preset), WC.Sub, 11f + F); nt.VerticalAlignment = VerticalAlignment.Center; nt.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(nt);
            var arrow = new Path { Data = Geometry.Parse("M 0 0 L 8 0 L 4 5 Z"), Fill = WC.B(WC.Dim), Width = 8f, Height = 5f, Stretch = Stretch.None, Margin = new Thickness(12f, 1f, 0f, 0f),
                                   VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            Grid.SetColumn(arrow, 1); sp.Children.Add(arrow);
            var b = new Border { Child = sp, Padding = new Thickness(10f, 3f, 10f, 3f), Width = 170f, Background = WC.B(WC.BtnBg), BorderBrush = WC.B(WC.BtnLine),
                                 BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f), VerticalAlignment = VerticalAlignment.Center };
            var pm = SoPresetModRules(So.Preset);
            string modLine = (pm.Tight >= 0 ? "\n" + Loc.T("tab.onTight") + ": " + Loc.T(pm.Tight == 1 ? "so.modOn" : "so.modOff") : "") + (pm.Free >= 0 ? "\n" + Loc.T("tab.onFree") + ": " + Loc.T(pm.Free == 1 ? "so.modOn" : "so.modOff") : "")
                           + (!float.IsNaN(pm.Knots) ? "\n" + Loc.T("lbl.Fire/UnknownAirMinKnots") + ": " + pm.Knots.ToString("0.##", CultureInfo.InvariantCulture) + " " + Loc.Or("unit.Fire/UnknownAirMinKnots", "kn") : "")
                           + (!float.IsNaN(pm.Nm) ? "\n" + Loc.T("lbl.Fire/UnknownAirMaxNm") + ": " + pm.Nm.ToString("0.##", CultureInfo.InvariantCulture) + " nm" : "");
            SetTipWrap(b, Mk('w', SoPresetShown(So.Preset)) + (So.Preset == null ? " " + Mk('k', "(" + Loc.T(SoPresetExists(null) ? "so.presetDefaultSaved" : "so.presetDefaultBuiltIn") + ")") : "")
                          + modLine + "\n\n" + Loc.F("so.presetHint", Loc.T("so.presetDefault")));
            Hover(b, WC.BtnBg, WC.BtnHover);
            Click(b, () => { try { SoPresetMenu(c, b); } catch (Exception ex) { Trace("so preset menu: " + ex.Message); } });
            b.MouseRightButtonUp += (s, e) => { try { SoPresetMenu(c, b); } catch (Exception ex) { Trace("so preset menu: " + ex.Message); } e.Handled = true; };
            presets.Children.Add(b);
            return presets;
        }

        /// <summary>The box for the name of a new preset / the new name of one: Enter or the tick = OK, Esc or the cross = cancel; a bad name (empty, taken, characters a file cannot have) turns the box red.</summary>
        FrameworkElement SoPresetNameBox(SoCtx c)
        {
            const float F = 2f;   // the screen's text is larger than the tab's
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var box = new TextBox { Text = So.NameText ?? "", Width = 160f, Height = 24f, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4f, 0f, 4f, 0f),
                                    Background = WC.B(WC.BtnBg), Foreground = WC.B(WC.Text), BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f) };
            SetTipWrap(box, Loc.T(So.Naming == 1 ? "so.presetNameNew" : "so.presetNameRename") + "\n" + Mk('k', Loc.T("so.presetNameKeys")));
            Action done = () => { So.Naming = 0; So.NameText = null; SettingsWindow.TypingOff(); SoRefill(c); };
            Action ok = () =>
            {
                string name = SoPresetNameOk(box.Text, So.Naming == 2 ? So.Preset : null);
                if (name == null) { box.BorderBrush = WC.B(SoHoldC); SetTipWrap(box, Loc.T("so.presetNameBad")); return; }
                bool good = So.Naming == 1 ? SoPresetSave(c.Set, SoDomMask(c), name, SoModRulesNow(c)) : SoPresetRename(So.Preset, name);
                if (good) So.Preset = name;
                done();
            };
            box.TextChanged += (s, e) => { So.NameText = box.Text; box.BorderBrush = WC.B(WC.BtnLine); };
            box.GotFocus += (s, e) => SettingsWindow.TypingOn();
            box.LostFocus += (s, e) => SettingsWindow.TypingOff();
            box.KeyDown += (s, e) =>
            {
                try
                {
                    if (e.Key == Key.Enter) { e.Handled = true; ok(); }
                    else if (e.Key == Key.Escape) { e.Handled = true; done(); }
                }
                catch (Exception ex) { Trace("so preset name: " + ex.Message); }
            };
            box.Loaded += (s, e) => { try { box.Focus(); box.SelectAll(); } catch { } };
            row.Children.Add(box);
            Func<string, Color, Action, Border> btn = (geo, col, a) =>
            {
                var ic = new Path { Data = Geometry.Parse(geo), Stroke = WC.B(col), StrokeThickness = 2f, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                                    StrokeLineJoin = PenLineJoin.Round, Width = 12f, Height = 12f, Stretch = Stretch.Uniform, IsHitTestVisible = false };
                var bb = new Border { Child = ic, Padding = new Thickness(8f, 5f, 8f, 5f), Margin = new Thickness(4f, 0f, 0f, 0f), Background = WC.B(WC.BtnBg),
                                      BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f), VerticalAlignment = VerticalAlignment.Center };
                Hover(bb, WC.BtnBg, WC.BtnHover);
                Click(bb, () => { try { a(); } catch (Exception ex) { Trace("so preset name: " + ex.Message); } });
                return bb;
            };
            row.Children.Add(btn("M 1 6 L 4.5 10 L 11 2", SoFreeC, ok));   // a tick
            row.Children.Add(btn("M 2 2 L 10 10 M 10 2 L 2 10", WC.Sub, done));   // a cross
            return row;
        }

        /// <summary>The menu of the presets: the default one and the player's ones (a click applies it to the tab and shows it in the drop-down); then for the shown one:
        /// save the current settings into it, save as a new preset, rename, delete (the default one: back to its built-in values, when it was saved over).</summary>
        void SoPresetMenu(SoCtx c, FrameworkElement at)
        {
            var menu = new ContextMenu();
            try { menu.MinWidth = at.ActualWidth; } catch { }   // at least as wide as the drop-down
            var names = new List<string> { null }; names.AddRange(SoPresetNames());
            foreach (var n in names)
            {
                string name = n;
                var mi = new MenuItem { Header = SoPresetShown(name), IsCheckable = true, IsChecked = string.Equals(name, So.Preset, StringComparison.OrdinalIgnoreCase) };
                mi.Click += (s, e) => { try { So.Preset = name; SoPreset(c, name); } catch (Exception ex) { Trace("so preset: " + ex.Message); } };
                menu.Items.Add(mi);
            }
            menu.Items.Add(new Separator());
            string cur = So.Preset, shown = SoPresetShown(cur);
            var save = new MenuItem { Header = Loc.F("so.presetSaveTo", shown) };
            save.Click += (s, e) => { try { if (SoPresetSave(c.Set, SoDomMask(c), cur, SoModRulesNow(c))) SoRefill(c); } catch (Exception ex) { Trace("so preset save: " + ex.Message); } };
            menu.Items.Add(save);
            var add = new MenuItem { Header = Loc.T("so.presetNew") };
            add.Click += (s, e) => { So.Naming = 1; So.NameText = ""; SoRefill(c); };
            menu.Items.Add(add);
            if (cur != null)
            {
                var ren = new MenuItem { Header = Loc.F("so.presetRename", shown) };
                ren.Click += (s, e) => { So.Naming = 2; So.NameText = cur; SoRefill(c); };
                menu.Items.Add(ren);
            }
            if (cur != null || SoPresetExists(null))
            {
                var del = new MenuItem { Header = Loc.F(cur != null ? "so.presetDelete" : "so.presetReset", shown) };
                var yes = new MenuItem { Header = Loc.T("so.presetSure") };
                yes.Click += (s, e) => { try { if (SoPresetDelete(cur)) { So.Preset = null; SoRefill(c); } } catch (Exception ex) { Trace("so preset delete: " + ex.Message); } };
                del.Items.Add(yes);
                menu.Items.Add(del);
            }
            menu.PlacementTarget = at;
            menu.Placement = PlacementMode.Bottom;
            at.ContextMenu = menu;
            menu.IsOpen = true;
        }

        /// <summary>Applies a preset to the tab: its rules per shooter domain (the default one: for a domain it has no section for, one rule per group: Tight against aircraft,
        /// Free against missiles, Off against the rest), "weapons that no rule covers" and the mod's fire rules. A player's preset leaves the domains it has no section for as they are.</summary>
        void SoPreset(SoCtx c, string name)
        {
            var rows = SoRows(c); int dm = SoDomMask(c);
            int unc; var saved = SoPresetLoad(name, out unc);
            SoEdit(c.Set, dm, (d, map) =>
            {
                Dictionary<string, int[]> sm;
                if (saved != null && saved.TryGetValue(d, out sm))
                {
                    map.Clear();
                    foreach (var kv in sm) map[kv.Key] = (int[])kv.Value.Clone();
                    return;
                }
                if (name != null) return;
                map.Clear();
                foreach (var secRows in SoBySection(rows))
                    for (int k = 0; k < 10; k++)
                    {
                        bool any = false; foreach (var r in secRows) if (r.Cat[k]) any = true;
                        bool airCat = Array.IndexOf(DomainCats[0], k) >= 0;
                        if (any) SoSetSection(map, secRows, dm, k, k <= 5 ? (airCat ? SoTight : SoFree) : SoOff);
                    }
            });
            if (unc >= 0) SoSetUncovered(c.Set, AllDomains(), unc);   // "weapons that no rule covers" is part of a preset
            SoApplyModRules(c, SoPresetModRules(name));
            Trace("so preset applied: " + SoPresetShown(name));
            SoChanged(c);
            SoRefill(c);
        }

        /// <summary>The ships of the tab (Global: all of them; Formation; Unit) whose mod fire rules a preset sets.</summary>
        static List<object> SoModShips(SoCtx c)
        {
            var l = new List<object>();
            foreach (var u in c.Units) if (u != null && R.Is(u, _tVessel)) l.Add(u);
            return l;
        }

        /// <summary>The mod's fire rules as they are now for the preset file: the switches as most ships of the tab have them (without ships, the main menu: the options), and the
        /// speed / distance of the unidentified aircraft (options).</summary>
        static SoModSet SoModRulesNow(SoCtx c)
        {
            var ships = SoModShips(c);
            var a = Active; var m = new SoModSet();
            if (a != null && a._freeAirKnots != null) m.Knots = a._freeAirKnots.Value;
            if (a != null && a._freeAirNm != null) m.Nm = a._freeAirNm.Value;
            if (ships.Count == 0)
            {
                m.Tight = a == null || a._tightAirOwn == null ? -1 : a._tightAirOwn.Value ? 1 : 0;
                m.Free = a == null || a._freeAirOwn == null ? -1 : a._freeAirOwn.Value ? 1 : 0;
                return m;
            }
            int t = 0, f = 0;
            foreach (var u in ships) { if (TightOverlay(u) == 1) t++; if (FreeAirOn(u)) f++; }
            m.Tight = t * 2 >= ships.Count ? 1 : 0; m.Free = f * 2 >= ships.Count ? 1 : 0;
            return m;
        }

        /// <summary>A preset sets the mod's fire rules: on every ship of the tab its own switches (On Tight: engage hostile aircraft, On Free: engage unidentified aircraft),
        /// without ships (the main menu) the options for your ships; the speed / distance of the unidentified aircraft are options (for every ship). Unset values are left.</summary>
        static void SoApplyModRules(SoCtx c, SoModSet m)
        {
            if (m == null) return;
            var a = Active;
            if (a != null && !float.IsNaN(m.Knots) && a._freeAirKnots != null) a._freeAirKnots.Value = m.Knots;
            if (a != null && !float.IsNaN(m.Nm) && a._freeAirNm != null) a._freeAirNm.Value = m.Nm;
            if (m.Tight < 0 && m.Free < 0) return;
            var ships = SoModShips(c);
            if (ships.Count == 0)
            {
                if (a != null && m.Tight >= 0 && a._tightAirOwn != null) a._tightAirOwn.Value = m.Tight == 1;
                if (a != null && m.Free >= 0 && a._freeAirOwn != null) a._freeAirOwn.Value = m.Free == 1;
                Trace("so preset: mod fire rules -> options (On Tight " + m.Tight + ", On Free " + m.Free + ", " + m.Knots + " kn, " + m.Nm + " nm)");
                return;
            }
            foreach (var u in ships)
            {
                var w = W(u);
                if (m.Tight >= 0) { w.TightAirSet = m.Tight; w.DocFrame = -1; }   // (the table and its presets exist only with the beta's rules)
                if (m.Free >= 0) w.FreeAirSet = m.Free;
                w.SnapInit = false; SyncDoctrine(u, w);
            }
            Trace("so preset: mod fire rules on " + ships.Count + " ship(s) (On Tight " + m.Tight + ", On Free " + m.Free + ", " + m.Knots + " kn, " + m.Nm + " nm)");
        }
    }
}
