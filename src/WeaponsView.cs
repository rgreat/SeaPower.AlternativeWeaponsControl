// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx.Configuration;
using Noesis;
using Mathf = UnityEngine.Mathf;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The "Weapons" tab of Unit Status (Noesis UI built in code): the unit's weapons status (Free / Tight / Hold) and "On Free: engage
    /// unidentified aircraft"; its launchers by kind (SAM, ANTI-SHIP, LAND ATTACK, ASW, GUNS, CIWS), launchers of the same
    /// system in one group row (×N) with summary state and stock and the automatic-use chips AIR / MSL / SUR / SUB / LND
    /// (a group's chip sets all its launchers); a row opens to its ammunition (type, characteristics, reference, the fire menu
    /// of the bottom panel) and, for a group, its launchers one per line with their own chips. All open when everything fits,
    /// else all closed; what is open is kept per unit for the session.
    /// </summary>
    public partial class AwcPlugin
    {

        static readonly ConditionalWeakTable<object, Dictionary<string, bool>> OpenGroups = new ConditionalWeakTable<object, Dictionary<string, bool>>();

        static class WC
        {
            public static readonly Color Ground = Color.FromRgb(30, 33, 38), Card = Color.FromRgb(38, 42, 48), Line = Color.FromRgb(53, 59, 68),
                                         Line2 = Color.FromRgb(47, 52, 60), Text = Color.FromRgb(230, 232, 235), Dim = Color.FromRgb(150, 156, 162),
                                         Dim2 = Color.FromRgb(127, 134, 142), Sub = Color.FromRgb(194, 199, 204), Ammo = Color.FromRgb(27, 30, 35),
                                         Badge = Color.FromRgb(58, 65, 75), Ok = Color.FromRgb(79, 191, 138), Amber = Color.FromRgb(217, 164, 65),
                                         Sd = Color.FromRgb(237, 224, 74),   // the self-defence chip: the same yellow the Standing Orders panel uses for Weapons Tight (the game's own self-defence status)
                                         Red = Color.FromRgb(224, 103, 90), Grey = Color.FromRgb(138, 144, 153), Ring = Color.FromRgb(107, 116, 128),
                                         Engage = Color.FromRgb(79, 179, 217), Sel = Color.FromRgb(58, 111, 134), FireBg = Color.FromRgb(51, 64, 42),
                                         FireLine = Color.FromRgb(91, 106, 74), FireText = Color.FromRgb(223, 233, 207), FireHover = Color.FromRgb(70, 88, 56),
                                         FireActive = Color.FromRgb(112, 40, 36), FireActiveLine = Color.FromRgb(224, 103, 90), BtnBg = Color.FromRgb(43, 48, 56),
                                         BtnLine = Color.FromRgb(70, 76, 86), None = Color.FromRgb(63, 69, 78),
                                         BtnHover = Color.FromRgb(58, 66, 77),
                                         CeaseBg = Color.FromRgb(70, 34, 32), CeaseHover = Color.FromRgb(112, 46, 42), CeaseLine = Color.FromRgb(140, 64, 58), CeaseInk = Color.FromRgb(240, 176, 166),
                                         ReloadBg = Color.FromRgb(30, 50, 68), ReloadHover = Color.FromRgb(42, 76, 104), ReloadLine = Color.FromRgb(62, 108, 140), ReloadInk = Color.FromRgb(168, 212, 240), BandBg = Color.FromArgb(22, 79, 179, 217), BandLine = Color.FromArgb(70, 79, 179, 217),
                                         SelHover = Color.FromRgb(72, 130, 156),   // the lighter hover of the chosen button (the pattern of the tab's chosen status buttons): the mouse on it still answers
                                         RowHover = Color.FromArgb(22, 255, 255, 255);   // the faint white strip of a table row under the mouse (a list row, not a button)
            static readonly List<KeyValuePair<Color, SolidColorBrush>> _brushes = new List<KeyValuePair<Color, SolidColorBrush>>();
            // one brush per colour: the tab is refreshed every 0.3 s and made a native Noesis brush for every call (nothing changes a brush after it is set)
            public static SolidColorBrush B(Color c)
            {
                for (int i = 0; i < _brushes.Count; i++) if (_brushes[i].Key == c) return _brushes[i].Value;
                var b = new SolidColorBrush(c); _brushes.Add(new KeyValuePair<Color, SolidColorBrush>(c, b)); return b;
            }
            static RotateTransform _rot90;
            public static RotateTransform Rot90 { get { return _rot90 ?? (_rot90 = new RotateTransform(90f)); } }
            public static readonly SolidColorBrush Clear = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        }

        const float ColFire = 128f, ColChip = 26f;

        sealed class ChipUI
        {
            public Grid G; public Ellipse Outer, OuterR, Dot, DotL, DotR; public TextBlock None; public int Domain; public float Size; public bool Painted; public Chip Last; public bool Locked; public int TipStamp = int.MinValue;
        }

        sealed class MemberRow { public Launcher L; public TextBlock State; public StackPanel Fc; public string FcSig; public StockUI Stock; public Ellipse Dot; public ChipUI[] Chips; public Grid G; public List<string> Ids; }
        sealed class AmmoCardUI { public string Id; public Grid G; public Border B; public Ellipse Dot; }
        /// <summary>The characteristics part of an ammunition line (FillSpecs): Refresh rebuilds it when the ammunition data version has moved.</summary>
        sealed class SpecLineUI { public Border Clip; public string Id; public float Size; public int Ver; }
        /// <summary>Bumped by every Apply of the settings window (AmmoCommit): the ammunition lines' characteristics and hints can change
        /// (the table's accuracy / power, the shell accuracy multiplier) - Refresh rebuilds the spec lines whose version is behind.</summary>
        internal static int AmmoDataVer;
        static readonly List<WeakReference> SpecViews = new List<WeakReference>();   // the open Weapons tabs: an Apply rebuilds their ammunition lines at once (AmmoSpecsApplied)

        /// <summary>The switches of one ammunition card: copies of the group's - they switch the whole group.</summary>
        sealed class AmmoChipsUI { public string Id; public int Dom; public ChipUI[] Chips; }

        /// <summary>The common controls in a section's title row: Fire / Stop / Reload and the target switches for the ammunition that ALL the section's launchers have.</summary>
        sealed class SecCtl { public List<Launcher> Ls; public List<string> Common; public List<GroupRow> Groups; public FireUI Fire; public List<int> LDom = new List<int>(); public int Dom; public ChipUI[] Chips = new ChipUI[5]; public GroupRow Tmp = new GroupRow(); }

        sealed class StockUI { public StackPanel P; public TextBlock Cur, Max, RailLab, RailCur, RailMax; public StackPanel Rail; }

        sealed class FireUI { public List<string> Ids; public Launcher Pin; public List<Launcher> Scope; public Border Box, Main, Arrow; public bool OverMain, OverArrow, Active, Locked; }

        sealed class IconBtn { public Border B; public bool Enabled = true, Over, Cease; public string Tip; }

        /// <summary>SAM readiness button of one launcher: a missile icon, tinted by the state, with the time left under it.</summary>
        sealed class WarmUI { public object Ws; public Border B; public StackPanel Icons; public TextBlock Timer; public bool Over; public int St = -1; public string TimerText = "", Tip, Sig; public List<bool> Rails; }

        /// <summary>The control slots of a row: fire (split), cease fire, reload - for a set of launchers.</summary>
        sealed class CtrlUI { public List<Launcher> Scope; public List<string> Ammo; public IconBtn Cease, Reload; }

        sealed class GroupRow
        {
            public string Key; public List<Launcher> Ls = new List<Launcher>(); public bool Open; public string StateTip; public string Suffix = "";
            public StackPanel Fc; public string FcSig;
            public bool StatesBuilt; public Ellipse[] SDot; public TextBlock[] SText; public StackPanel[] SPair; public string[] SLabel;
            public FrameworkElement SOne; public Ellipse SOneDot; public TextBlock SOneText; public FrameworkElement SMulti;
            public Path Chevron; public Border ChevronHit; public StockUI Stock; public Grid States; public ChipUI[] Chips; public StackPanel Detail;
            public List<MemberRow> Members = new List<MemberRow>(); public bool DetailBuilt, Expandable; public List<string> Ammo = new List<string>();
            public List<KeyValuePair<string, StockUI>> AmmoStocks = new List<KeyValuePair<string, StockUI>>();
            public List<AmmoChipsUI> AmmoChips = new List<AmmoChipsUI>();
            public List<string> FireIds; public string ActiveAmmo; public List<AmmoCardUI> Cards = new List<AmmoCardUI>();   // several ammunition types and several launchers: the chosen (active) ammunition, the launchers are listed under it
            public TextBlock Chan; public Border ChanBox; public string ChanTip; public List<object> Dirs = new List<object>(); public bool GuidedAmmo, Wires;
        }

        sealed class WeaponsView
        {
            public AwcPlugin P;
            public object Unit;
            public readonly List<TitleUI> Titles = new List<TitleUI>();
            public int DomMask;
            public float StockW = 80f;   // the AMMO column: fits the widest "max/max" of the tab (StockWidth)
            public readonly List<ColumnDefinition> StockCols = new List<ColumnDefinition>();   // the target domains the unit's launchers can engage: the AIR..LND columns shown
            public Grid Root;
            public ScrollViewer Scroll;
            public StackPanel Body;
            public readonly List<GroupRow> Groups = new List<GroupRow>();
            public Border[] Status = new Border[3];
            public TextBlock[] StatusText = new TextBlock[3];
            public Border EmconBtn, TurnsBtn, GBox; public TextBlock EmconText, TurnsText, TurnsArrowText, GText;   // Strict EMCON: no radar of the unit is turned on
            public Border TightBox; public Rectangle TightMark; public StackPanel TightRow;   // "On Tight: engage hostile aircraft" (a rule of the unit)
            public Border FreeBox; public Rectangle FreeMark; public StackPanel FreeRow;
            public TextBlock ExpandText;
            public float NextRefresh;
            public bool Fitting;   // the first opening for the unit: groups are closed one by one until the tab fits
            public readonly Dictionary<string, object> Entries = new Dictionary<string, object>();
            public readonly List<FireUI> Fires = new List<FireUI>();
            public readonly List<CtrlUI> Ctrls = new List<CtrlUI>();
            public readonly List<SecCtl> SecCtls = new List<SecCtl>();
            public readonly List<WarmUI> Warms = new List<WarmUI>();
            public readonly List<SpecLineUI> SpecLines = new List<SpecLineUI>();   // the ammunition lines' characteristics (FillSpecs), rebuilt after an Apply
            // the fire-control directors window: opens while the mouse is over a group's T/W badge, stays while it is over it or the window
               // frames left to re-measure the scroll area after it is shown (its extent could stay stale)
            public Canvas Overlay; public Border DirCard; public GroupRow DirFor, DirHover; public float DirOpenAt = -1f, DirCloseAt = -1f;
            public readonly List<KeyValuePair<object, TextBlock[]>> DirLines = new List<KeyValuePair<object, TextBlock[]>>();
        }

        // ------------------------------------------------------------------ building

        static TextBlock T(string s, Color c, float size = 13f, FontWeight? w = null)
        {
            var t = new TextBlock { Text = s ?? "", Foreground = WC.B(c), FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, Background = WC.Clear };
            if (w.HasValue) t.FontWeight = w.Value;
            t.MouseEnter += (o, e) => { try { AutoTip(t); } catch (Exception ex) { Trace("auto tooltip: " + ex.Message); } };
            return t;
        }

        sealed class AutoBox { public string S; public object O; }
        static readonly ConditionalWeakTable<TextBlock, AutoBox> AutoTips = new ConditionalWeakTable<TextBlock, AutoBox>();

        /// <summary>Tooltip content for a text: lines only where the text has them. The game's tooltip style wraps text at 300 px
        /// (an implicit TextBlock style: Wrap, MaxWidth 300) - local values on our own TextBlock override it.</summary>
        static object TipOf(string s)
        {
            return s == null ? null : new TextBlock { Text = s, TextWrapping = TextWrapping.NoWrap, MaxWidth = float.PositiveInfinity };
        }

        /// <summary>The tooltip stays while the mouse is over the element (the game's default duration is a few seconds: a long text cannot be read).</summary>
        static void SetTip(DependencyObject e, string s) { ToolTipService.SetToolTip(e, TipOf(s)); if (s != null) ToolTipService.SetShowDuration(e, int.MaxValue); }

        /// <summary>A text that does not fit its place (trimmed, cut by its column or a clipping parent, more lines than shown) gets its
        /// whole text as the tooltip when the mouse comes over it - unless it or an element around it has a tooltip of its own.</summary>
        static void AutoTip(TextBlock t)
        {
            var cur = t.ToolTip;
            AutoBox box;
            bool had = AutoTips.TryGetValue(t, out box);
            if (cur != null && !(had && ReferenceEquals(cur, box.O))) return;   // a tooltip of its own
            string want = !string.IsNullOrEmpty(t.Text) && !OuterTip(t) && Cut(t) ? t.Text : null;
            if (cur != null ? want == box.S : want == null) return;
            if (had) AutoTips.Remove(t);
            var o = TipOf(want);
            if (want != null) AutoTips.Add(t, new AutoBox { S = want, O = o });
            t.ToolTip = o;
            if (o != null) ToolTipService.SetShowDuration(t, int.MaxValue);
        }

        static bool OuterTip(TextBlock t)
        {
            DependencyObject p = VisualTreeHelper.GetParent(t);
            for (int i = 0; i < 8 && p != null; i++, p = VisualTreeHelper.GetParent(p))
                if (p is FrameworkElement && ((FrameworkElement)p).ToolTip != null) return true;
            return false;
        }

        /// <summary>Is the text not shown whole?</summary>
        static bool Cut(TextBlock t)
        {
            float w = t.ActualWidth, h = t.ActualHeight;
            if (w <= 0f || h <= 0f) return false;
            bool wrap = t.TextWrapping != TextWrapping.NoWrap;
            // its natural size: a copy with the same text and font, measured unconstrained (width kept when it wraps)
            var m = new TextBlock { Text = t.Text, FontSize = t.FontSize, FontWeight = t.FontWeight, FontStyle = t.FontStyle, FontFamily = t.FontFamily, TextWrapping = t.TextWrapping };
            m.Measure(new Size(wrap ? w : float.PositiveInfinity, float.PositiveInfinity));
            float nw = m.DesiredSize.Width, nh = m.DesiredSize.Height;
            if (nw <= 0f) return false;
            if (!wrap && nw > w + 0.5f) return true;
            if (nh > h + 0.5f) return true;
            // a clipping parent cutting it
            DependencyObject p = VisualTreeHelper.GetParent(t);
            for (int i = 0; i < 10 && p != null; i++, p = VisualTreeHelper.GetParent(p))
            {
                var fe = p as FrameworkElement;
                if (fe == null || !fe.ClipToBounds) continue;
                var at = t.TranslatePoint(new Point(0f, 0f), fe);
                if (at.X + Math.Min(nw, w) > fe.ActualWidth + 0.5f || at.Y + h > fe.ActualHeight + 0.5f) return true;
            }
            return false;
        }

        /// <summary>A button's colour while the mouse is on it: the solid lighter colour of its state, as the Fire button's hover (a white overlay looked ugly).</summary>
        sealed class Hv { public Color? Base; public Color Over; public bool In; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Border, Hv> _hv = new System.Runtime.CompilerServices.ConditionalWeakTable<Border, Hv>();

        static void HvPaint(Border b, Hv h)
        {
            b.Background = h.In ? WC.B(h.Over) : h.Base.HasValue ? WC.B(h.Base.Value) : WC.Clear;
        }

        /// <summary>Sets the resting colour of the button (null: transparent) and the colour under the mouse; the first call hooks the mouse.</summary>
        static void Hover(Border b, Color? rest, Color over)
        {
            Hv h;
            if (!_hv.TryGetValue(b, out h))
            {
                h = new Hv(); _hv.Add(b, h);
                b.MouseEnter += (s, e) => { h.In = true; HvPaint(b, h); };
                b.MouseLeave += (s, e) => { h.In = false; HvPaint(b, h); };
            }
            h.Base = rest; h.Over = over;
            HvPaint(b, h);
        }

        /// <summary>A tick box lights up while the mouse is on its row.</summary>
        static void BoxHover(UIElement row, Border box)
        {
            row.MouseEnter += (s, e) => box.Background = WC.B(Color.FromArgb(48, 255, 255, 255));
            row.MouseLeave += (s, e) => box.Background = WC.Clear;
        }

        static void Click(UIElement e, Action a, bool sound = true)
        {
            e.MouseLeftButtonUp += (s, ev) =>
            {
                try { if (sound && (object)Active != null) Active.ClickSound(); a(); } catch (Exception ex) { Trace("weapons tab click: " + ex); }
                ev.Handled = true;
            };
            var fe = e as FrameworkElement;
            if (fe != null) fe.Cursor = Cursors.Hand;
        }

        /// <summary>A row's columns: [chevron] name | state | stock | FIRE | 5 chips; the last six are the control block (a band behind).</summary>
        static Grid Columns(bool lead, WeaponsView v)
        {
            int mask = v.DomMask;
            var g = new Grid();
            if (lead) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22f) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Star) });   // launcher 60%
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2f, GridUnitType.Star) });   // state 40%
            var sc = new ColumnDefinition { Width = new GridLength(v.StockW) };
            v.StockCols.Add(sc);
            g.ColumnDefinitions.Add(sc);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColFire) });
            ChipColumns(g, mask);
            Band(g, lead ? 4 : 3);
            Sep(g, lead ? 2 : 1); Sep(g, lead ? 3 : 2);
            return g;
        }

        /// <summary>Member / ammunition rows (indented by the chevron's column): label | state, 60/40 as the group's | stock | FIRE | 5 chips.</summary>
        static Grid MemberColumns(WeaponsView v)
        {
            int mask = v.DomMask;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2f, GridUnitType.Star) });
            var sc = new ColumnDefinition { Width = new GridLength(v.StockW) };
            v.StockCols.Add(sc);
            g.ColumnDefinitions.Add(sc);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColFire) });
            ChipColumns(g, mask);
            Band(g, 3);
            Sep(g, 1); Sep(g, 2);
            return g;
        }

        /// <summary>The AIR..LND columns: a domain none of the unit's launchers can engage gets no column (width 0, its chips collapsed).</summary>
        static void ChipColumns(Grid g, int mask)
        {
            for (int i = 0; i < 5; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((mask & Domains[i]) != 0 ? ColChip : 0f) });
        }

        /// <summary>A faint line on the left of a column: WEAPONS | STATE | AMMO.</summary>
        static void Sep(Grid g, int col)
        {
            var b = new Border { BorderBrush = WC.B(Color.FromArgb(70, 140, 150, 165)), BorderThickness = new Thickness(1f, 0f, 0f, 0f), IsHitTestVisible = false };
            Grid.SetColumn(b, col);
            g.Children.Add(b);
        }

        static void ChipVisible(WeaponsView v, UIElement e, int i) { if ((v.DomMask & Domains[i]) == 0) e.Visibility = Visibility.Collapsed; }

        /// <summary>The control block (fire + automatic-use switches): a faint band behind those columns, with a line on its left.</summary>
        static void Band(Grid g, int firstCol)
        {
            var b = new Border { Background = WC.B(WC.BandBg), BorderBrush = WC.B(WC.BandLine), BorderThickness = new Thickness(1f, 0f, 0f, 0f), IsHitTestVisible = false };
            Grid.SetColumn(b, firstCol); Grid.SetColumnSpan(b, 6);
            g.Children.Add(b);
        }

        static void At(Grid g, UIElement e, int col) { Grid.SetColumn(e, col); g.Children.Add(e); }

        static ChipUI MakeChip(float size, int domain)
        {
            var c = new ChipUI { Domain = domain, Size = size, G = new Grid { Width = ColChip, Height = size > 12f ? 28f : 22f, Background = WC.Clear } };
            // the ring: green automatic by the Standing Orders, grey off, yellow their own self-defence at Tight, orange the player's
            // override (any state, self-defence included); a mixed on + off group: the left half green, the right half grey.
            // Proportional render (the owner, 12.12: the current look, but with a proportional render and anti-aliasing): the stroke
            // and the dot grow with the chip, the ratios are those of the 14 px chip - the ring = 2/14 of the diameter (2 px there,
            // 1.4 px at the 10 px section chip, 1.6 px at the 11 px legend chip), the dot = 8/14 (8 / 5.7 / 6.3 px); the fractions
            // are smoothed by the game's own UI anti-aliasing (Noesis renders the shapes with it)
            float sw = 2f * size / 14f;
            c.Outer = new Ellipse { Width = size, Height = size, Fill = WC.Clear, StrokeThickness = sw, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            c.OuterR = new Ellipse { Width = size, Height = size, Fill = WC.Clear, StrokeThickness = sw, Stroke = WC.B(WC.Ring), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                     Clip = new RectangleGeometry(new Rect(size / 2f, 0f, size / 2f, size)) };
            // the inner dot: automatic fire is allowed (green) or self-defence only (yellow) or not (empty), by the rules or the player's override; a group of
            // both kinds: the left half (green when some fire automatically, else yellow) and, with self-defence among them, the right half in yellow;
            // the left half's clip runs half a pixel past the middle and the right one is drawn over it: no hairline seam from the anti-aliasing at the join
            float ds = 8f * size / 14f;
            c.Dot = new Ellipse { Width = ds, Height = ds, Fill = WC.B(WC.Ok), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            c.DotL = new Ellipse { Width = ds, Height = ds, Fill = WC.B(WC.Ok), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                   Clip = new RectangleGeometry(new Rect(0f, 0f, ds / 2f + 0.5f, ds)) };
            c.DotR = new Ellipse { Width = ds, Height = ds, Fill = WC.B(WC.Sd), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                   Clip = new RectangleGeometry(new Rect(ds / 2f, 0f, ds / 2f, ds)) };
            c.None = T("·", WC.None, 13f);
            c.None.HorizontalAlignment = HorizontalAlignment.Center;
            c.G.Children.Add(c.Outer); c.G.Children.Add(c.OuterR); c.G.Children.Add(c.Dot); c.G.Children.Add(c.DotL); c.G.Children.Add(c.DotR); c.G.Children.Add(c.None);
            return c;
        }

        static void Paint(ChipUI c, Chip st)
        {
            if (c.Painted && c.Last == st) return;
            c.Painted = true; c.Last = st;
            bool none = st == AwcPlugin.Chip.None;
            c.None.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
            c.Outer.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
            bool rOn = (st & AwcPlugin.Chip.RuleOn) != 0, rOff = (st & AwcPlugin.Chip.RuleOff) != 0;
            bool on = (st & AwcPlugin.Chip.On) != 0, off = (st & AwcPlugin.Chip.Off) != 0, ov = (st & AwcPlugin.Chip.Ov) != 0, sd = (st & AwcPlugin.Chip.Sd) != 0,
                 rsd = (st & AwcPlugin.Chip.RuleSd) != 0;
            // the dot: what the launchers do (green automatic, yellow self-defence only, empty off); a mixed group: the halves
            // full: green when everything is on, yellow when everything (or all the rest with some off) is self-defence
            c.Dot.Fill = WC.B(sd ? WC.Sd : WC.Ok);
            c.DotL.Fill = WC.B(on ? WC.Ok : WC.Sd);
            c.Dot.Visibility = !none && ((on && !off && !sd) || (sd && !on && !off)) ? Visibility.Visible : Visibility.Collapsed;
            c.DotL.Visibility = !none && off && (on || sd) ? Visibility.Visible : Visibility.Collapsed;
            c.DotR.Visibility = !none && sd && on && !off ? Visibility.Visible : Visibility.Collapsed;   // the mixed green + yellow group: the right half in yellow
            bool split = !none && !ov && !sd && on && off;
            // the ring: orange = the player's override (self-defence included - the owner's word 12.12: the outer ring at Self-Defence
            // is always yellow but must be orange when it is an override); yellow = the Standing Orders' own Tight self-defence
            // (RuleSd, no click behind it); green = automatic by the Standing Orders; grey = off
            c.Outer.Stroke = WC.B(ov ? WC.Amber : rsd && !on ? WC.Sd : on ? WC.Ok : WC.Ring);
            c.OuterR.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
            c.G.Cursor = none || c.Locked ? null : Cursors.Hand;
        }

        /// <summary>A chip of launchers that are all offline (the game's WeaponSystem._isOffline): dimmed, no hand, its clicks do nothing.</summary>
        static void Lock(ChipUI c, bool locked)
        {
            if (c.Locked == locked) return;
            c.Locked = locked;
            c.G.Opacity = locked ? 0.35f : 1f;
            c.G.Cursor = locked || c.Last == AwcPlugin.Chip.None ? null : Cursors.Hand;
        }

        /// <summary>The hint of a locked chip: the game's word "Offline" and that the system cannot be controlled.</summary>
        static string OfflineTip() { return Loc.F("tip.offline", GameText("BottomRow", "Offline")); }

        WeaponsView BuildWeaponsView(object unit)
        {
            var v = new WeaponsView { P = this, Unit = unit };
            lock (SpecViews) { SpecViews.RemoveAll(w => !w.IsAlive); SpecViews.Add(new WeakReference(v)); }   // an Apply refreshes this tab's ammunition lines at once
            var w = W(unit);
            w.Cache = null;   // fresh: ammunition may have changed
            var ls = CachedLaunchers(unit, w);
            foreach (var l in ls) v.DomMask |= l.Domains;

            v.Root = new Grid { Background = WC.B(WC.Ground) };
            v.Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            v.Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            v.Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1f, GridUnitType.Star) });

            // header: weapons status, On Tight, expand all
            var head = new Grid { Background = WC.B(Color.FromRgb(38, 42, 48)) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });   // the switches: in a row, wrapped only when they do not fit
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var hb = new Border { Child = head, BorderBrush = WC.B(WC.Line), BorderThickness = new Thickness(0f, 0f, 0f, 1f), Padding = new Thickness(10f, 6f, 10f, 6f) };
            var seg = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var lbl = T(Loc.T("tab.weapons"), WC.Dim, 11f); lbl.Margin = new Thickness(0f, 0f, 12f, 0f);
            seg.Children.Add(lbl);
            var segBox = new Border { BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f) };
            var segRow = new StackPanel { Orientation = Orientation.Horizontal };
            segBox.Child = segRow;
            string[] sn = { Loc.T("status.free"), Loc.T("status.tight"), Loc.T("status.hold") };
            int[] sv = { 1, 0, 2 };   // ObjectBase.WeaponStatus: Tight, Free, Hold
            for (int i = 0; i < 3; i++)
            {
                int status = sv[i];
                var t = T(sn[i], WC.Dim, 12f);
                var b = new Border { Child = t, Padding = new Thickness(10f, 2f, 10f, 2f), Background = WC.Clear,
                                     BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(i == 0 ? 0f : 1f, 0f, 0f, 0f) };
                Click(b, () => SetWeaponStatus(v, status));
                Hover(b, null, WC.BtnHover);
                v.Status[i] = b; v.StatusText[i] = t;
                segRow.Children.Add(b);
            }
            seg.Children.Add(segBox);
            v.EmconText = T(Loc.T("tab.emcon"), WC.Dim, 12f);
            v.EmconBtn = new Border { Child = v.EmconText, Padding = new Thickness(10f, 2f, 10f, 2f), Margin = new Thickness(8f, 0f, 0f, 0f), Background = WC.Clear,
                                      BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f), VerticalAlignment = VerticalAlignment.Center };
            SetTip(v.EmconBtn, Loc.T("tab.emconTip"));
            Hover(v.EmconBtn, null, WC.BtnHover);
            Click(v.EmconBtn, () => { var uw = W(v.Unit); uw.StrictEmcon = !uw.StrictEmcon; if (uw.StrictEmcon) RadarsOff(v.Unit); else RadarsOn(v.Unit); RetrimStations(v.Unit); Refresh(v, false); });
            seg.Children.Add(v.EmconBtn);
            v.TurnsText = T(Loc.T("tab.maxTurns"), WC.Dim, 12f);
            var tMain = new Border { Child = v.TurnsText, Padding = new Thickness(10f, 2f, 7f, 2f), Background = WC.Clear };
            v.TurnsArrowText = T("▾", WC.Dim, 11f);
            var tArrow = new Border { Child = v.TurnsArrowText, Padding = new Thickness(6f, 2f, 6f, 2f), Background = WC.Clear, BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f, 0f, 0f, 0f) };
            var tg = new Grid();
            tg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(tArrow, 1);
            tg.Children.Add(tMain); tg.Children.Add(tArrow);
            v.TurnsBtn = new Border { Child = tg, Margin = new Thickness(8f, 0f, 0f, 0f), Background = WC.Clear,
                                      BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f), VerticalAlignment = VerticalAlignment.Center };
            SetTip(tMain, Loc.T("tab.maxTurnsTip"));
            SetTip(tArrow, Loc.T("tab.turnsLvlTip"));
            Hover(v.TurnsBtn, null, WC.BtnHover);
            Click(tMain, () => { SetMaxTurns(v.Unit, !MaxTurnsActive(v.Unit)); Refresh(v, false); });
            Click(tArrow, () => OpenTurnsMenu(v, v.TurnsBtn));
            seg.Children.Add(v.TurnsBtn);
            v.GText = T("+1.0G", WC.Dim, 12f); v.GText.FontFamily = new FontFamily("Consolas");
            v.GBox = new Border { Child = v.GText, Padding = new Thickness(6f, 2f, 6f, 2f), Margin = new Thickness(4f, 0f, 0f, 0f), Background = WC.Clear, MinWidth = 52f,
                                  BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f), VerticalAlignment = VerticalAlignment.Center };
            v.GText.HorizontalAlignment = HorizontalAlignment.Center;
            SetTip(v.GBox, Loc.T("tab.gTip"));
            seg.Children.Add(v.GBox);
            Grid.SetColumn(seg, 0); head.Children.Add(seg);
            v.TightRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16f, 0f, 0f, 0f), Background = WC.Clear, VerticalAlignment = VerticalAlignment.Center };
            v.TightBox = new Border { Width = 14f, Height = 14f, BorderBrush = WC.B(WC.Ring), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(2f), Margin = new Thickness(0f, 0f, 6f, 0f) };
            v.TightMark = new Rectangle { Width = 6f, Height = 6f, Fill = WC.B(WC.Ok), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            v.TightBox.Child = v.TightMark;
            v.TightRow.Children.Add(v.TightBox);
            v.TightRow.Children.Add(T(Loc.T("tab.onTight"), WC.Sub, 12f));
            Click(v.TightRow, () => ToggleTightAir(v));
            v.TightRow.MouseRightButtonUp += (s, e) => { try { if (RulesAvailable && !_legacy) { ResetTightAir(v.Unit); Refresh(v, false); } } catch (Exception ex) { Trace("on tight reset: " + ex.Message); } e.Handled = true; };   // beta: back to the option
            BoxHover(v.TightRow, v.TightBox);
            // the switch under the status: On Free: engage approaching fast unidentified aircraft (the mod's own, saved with the unit); the tick is orange-red
            var orange = Color.FromRgb(240, 96, 40);
            v.FreeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16f, 0f, 0f, 0f), Background = WC.Clear, VerticalAlignment = VerticalAlignment.Center };
            v.FreeBox = new Border { Width = 14f, Height = 14f, BorderBrush = WC.B(WC.Ring), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(2f), Margin = new Thickness(0f, 0f, 6f, 0f) };
            v.FreeMark = new Rectangle { Width = 6f, Height = 6f, Fill = WC.B(orange), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            v.FreeBox.Child = v.FreeMark;
            v.FreeRow.Children.Add(v.FreeBox);
            v.FreeRow.Children.Add(T(Loc.T("tab.onFree"), WC.Sub, 12f));
            Click(v.FreeRow, () => { W(v.Unit).FreeAirSet = FreeAirOn(v.Unit) ? 0 : 1; Refresh(v, false); });
            BoxHover(v.FreeRow, v.FreeBox);
            { var ai = AwcPlugin.Instance; SetTip(v.FreeRow, Loc.F("tab.onFreeTip", Num(ai != null && ai._freeAirKnots != null ? ai._freeAirKnots.Value : 500f), Num(ai != null && ai._freeAirNm != null ? ai._freeAirNm.Value : 50f))); }
            var sw = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f), VerticalAlignment = VerticalAlignment.Center };
            sw.Children.Add(v.TightRow); sw.Children.Add(v.FreeRow);
            Grid.SetColumn(sw, 1); head.Children.Add(sw);
            // Expand / Collapse all: at the left of the WEAPONS column title, centred in its height
            v.ExpandText = T(Loc.T("tab.expandAll"), WC.Sub, 11f);
            var exp = new Border { Child = v.ExpandText, Padding = new Thickness(8f, 2f, 8f, 3f), Margin = new Thickness(2f, 0f, 0f, 0f), Background = WC.B(WC.BtnBg), BorderBrush = WC.B(WC.BtnLine),
                                   BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f), VerticalAlignment = VerticalAlignment.Center,
                                   HorizontalAlignment = HorizontalAlignment.Left };
            Click(exp, () => { bool any = v.Groups.Exists(gr => gr.Expandable && !gr.Open); foreach (var gr in v.Groups) SetOpen(v, gr, any); Refresh(v, true); });
            Hover(exp, WC.BtnBg, WC.BtnHover);
            Grid.SetRow(hb, 0); v.Root.Children.Add(hb);

            // column titles
            var ch = Columns(true, v);
            ch.Margin = new Thickness(10f, 6f, 10f, 6f);
            var lh = T(Loc.T("tab.weapons"), WC.Dim, 10.5f); lh.HorizontalAlignment = HorizontalAlignment.Center; At(ch, lh, 1);
            Grid.SetColumnSpan(exp, 2); At(ch, exp, 0);
            var sth = T(Loc.T("tab.state"), WC.Dim, 10.5f); sth.HorizontalAlignment = HorizontalAlignment.Center; At(ch, sth, 2);
            var stk = T(Loc.T("tab.ammo"), WC.Dim, 10.5f); stk.HorizontalAlignment = HorizontalAlignment.Center;
            At(ch, stk, 3);
            var fh = T(Loc.T("tab.fire"), WC.Dim, 10.5f); fh.HorizontalAlignment = HorizontalAlignment.Center;
            SetTip(fh, Loc.T("tab.fireTip"));
            At(ch, fh, 4);
            for (int i = 0; i < 5; i++)
            {
                var t = T(Loc.T("dom." + i), WC.Dim, 10.5f); t.HorizontalAlignment = HorizontalAlignment.Center;
                // a click: the chips of every weapon of the unit against this domain at once (as a section chip, over all sections); right click: back to the rules
                // the border fills the chip column and pads 2 (was centred with 4): "MSL" + 2 x 4 padding is wider than ColChip = 26, the border overhung the
                // column by a pixel and a half each side and the grid clipped the M (the owner); stretched, it can never be wider than the column itself
                var hb2 = new Border { Child = t, Background = WC.Clear, Padding = new Thickness(2f, 1f, 2f, 1f), CornerRadius = new CornerRadius(3f), HorizontalAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand };
                SetTip(hb2, Loc.F("tab.autoAgainst", Loc.T("domLong." + i)) + "\n\n" + Loc.T("tab.domClickTip"));
                Hover(hb2, null, WC.BtnHover);
                int dd = Domains[i];
                Click(hb2, () => ClickDomain(v, dd, false));
                Rmb(hb2, () => ClickDomain(v, dd, true));
                ChipVisible(v, hb2, i);
                At(ch, hb2, 5 + i);
            }
            Grid.SetRow(ch, 1); v.Root.Children.Add(ch);

            // sections
            v.Body = new StackPanel { Margin = new Thickness(10f, 0f, 10f, 0f) };   // no empty room at the end: the scroll bar shows only when something is hidden
            v.Scroll = new ScrollViewer { Content = v.Body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Grid.SetRow(v.Scroll, 2); v.Root.Children.Add(v.Scroll);
            // a layer over the tab for the directors window (in the tab's own tree: same scale, clickable)
            v.Overlay = new Canvas();
            Grid.SetRowSpan(v.Overlay, 3);
            Panel.SetZIndex(v.Overlay, 100);
            v.Root.Children.Add(v.Overlay);

            Dictionary<string, bool> mem;
            v.Fitting = !OpenGroups.TryGetValue(unit, out mem);
            if (v.Fitting) mem = OpenGroups.GetOrCreateValue(unit);
            var bySection = new SortedDictionary<int, List<GroupRow>>();
            foreach (var l in ls)
            {
                List<GroupRow> list;
                if (!bySection.TryGetValue(l.Section, out list)) bySection[l.Section] = list = new List<GroupRow>();
                var key = l.Section + "|" + l.Name + "|" + string.Join(",", l.Ammo.ToArray());
                var gr = list.Find(x => x.Key == key);
                if (gr == null) { gr = new GroupRow { Key = key }; list.Add(gr); v.Groups.Add(gr); }
                gr.Ls.Add(l);
            }
            // groups of one launcher that share a name with another group of the section (the same mount with another ammunition load): the position tells them apart
            foreach (var kv0 in bySection)
                foreach (var gr in kv0.Value)
                {
                    if (gr.Ls.Count != 1) continue;
                    var same = kv0.Value.FindAll(x => x.Ls[0].Name == gr.Ls[0].Name);
                    if (same.Count < 2) continue;
                    var loc = gr.Ls[0].Loc;
                    gr.Suffix = !string.IsNullOrEmpty(loc) ? Cap(loc) : "#" + (same.IndexOf(gr) + 1);
                }
            var secOrder = new List<KeyValuePair<int, List<GroupRow>>>(bySection);
            { var so = SectionOrder(); secOrder.Sort((x, y) => { int a = so.IndexOf(x.Key), b = so.IndexOf(y.Key); return (a < 0 ? 1000 + x.Key : a).CompareTo(b < 0 ? 1000 + y.Key : b); }); }
            foreach (var kv in secOrder)
            {
                var card = new StackPanel();
                var cb = new Border { Child = card, Background = WC.B(WC.Card), BorderBrush = WC.B(WC.Line), BorderThickness = new Thickness(1f),
                                      CornerRadius = new CornerRadius(3f), Margin = new Thickness(0f, 0f, 0f, 6f) };
                var sh = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f), Background = WC.Clear };
                sh.Margin = new Thickness(10f, 4f, 10f, 3f);
                sh.Children.Add(MakeTitle(v, kv.Key, kv.Value).Tb);
                // "2 turrets", "2 launchers, 2 tubes": counted by what they are
                var counts = new List<KeyValuePair<string, int>>();
                int count = 0;
                foreach (var gr in kv.Value)
                    foreach (var l in gr.Ls)
                    {
                        count++;
                        var nn = Noun(l);
                        int at = counts.FindIndex(x => x.Key == nn);
                        if (at < 0) counts.Add(new KeyValuePair<string, int>(nn, 1)); else counts[at] = new KeyValuePair<string, int>(nn, counts[at].Value + 1);
                    }
                var subText = new StringBuilder();
                if (count > 1) foreach (var c in counts) subText.Append(subText.Length > 0 ? ", " : "").Append(Loc.F("count.format", c.Value, Loc.T("noun." + c.Key + (c.Value == 1 ? "" : "s"))));
                var sub = T(subText.ToString(), WC.Dim2, 11f); sub.Margin = new Thickness(8f, 0f, 0f, 0f);
                sh.Children.Add(sub);
                var secLs = new List<Launcher>();
                foreach (var gr in kv.Value) secLs.AddRange(gr.Ls);
                // several groups (launchers that differ): the ammunition they all have gets controls in the title row
                List<string> common = null;
                if (secLs.Count > 1 && kv.Value.Count > 1)
                {
                    common = new List<string>(secLs[0].Ammo);
                    common.RemoveAll(id => !secLs.TrueForAll(l => l.Ammo.Contains(id)));
                    if (common.Count == 0) common = null;
                }
                card.Children.Add(common == null ? (UIElement)sh : SectionControls(v, sh, secLs, common, kv.Value));
                MakeDraggable(v, cb, sh, kv.Key);
                foreach (var gr in kv.Value)
                {
                    bool o;
                    gr.Open = mem.TryGetValue(gr.Key, out o) ? o : true;
                    card.Children.Add(BuildGroup(v, gr));
                }
                v.Body.Children.Add(cb);
            }
            if (v.Groups.Count == 0) v.Body.Children.Add(T(Loc.T("tab.noWeapons"), WC.Dim, 12f));
            else
            {
                // the last card: no gap below it (6 px between cards), nor below its last group's open rows
                var last = v.Body.Children[v.Body.Children.Count - 1] as Border;
                if (last != null) last.Margin = new Thickness(0f, 0f, 0f, 1f);
            }


            Refresh(v, true);
            StockWidth(v);
            return v;
        }

        /// <summary>The section's title row as a table row: the title in the name columns, Fire / Stop / Reload and the switches (only the target
        /// types of the common ammunition) in the control columns.</summary>
        Grid SectionControls(WeaponsView v, FrameworkElement sh, List<Launcher> ls, List<string> common, List<GroupRow> groups)
        {
            var row = Columns(true, v);
            Grid.SetColumnSpan(sh, 4);
            At(row, sh, 0);
            At(row, Controls(v, ls, common, true, true, null), 4);
            var sc = new SecCtl { Ls = ls, Common = common, Groups = groups, Fire = v.Fires[v.Fires.Count - 1] };
            var cu = v.Ctrls[v.Ctrls.Count - 1];
            if (cu.Reload != null) { cu.Reload.Tip = Loc.F("tip.reloadCurrent", cu.Reload.Tip); SetTip(cu.Reload.B, cu.Reload.Tip); }
            sc.Tmp.Ls = ls;
            foreach (var l in ls)
            {
                int ld = 0;
                foreach (var id in common) { int ix = l.Ammo.IndexOf(id); if (ix >= 0 && ix < l.AmmoDom.Length) ld |= l.AmmoDom[ix]; }
                sc.LDom.Add(ld); sc.Dom |= ld;
            }
            for (int i = 0; i < 5; i++)
            {
                var c = MakeChip(10f, Domains[i]);
                int d = Domains[i];
                Click(c.G, () => { if ((sc.Dom & d) != 0) ClickSection(v, sc, d); });
                Rmb(c.G, () => { if ((sc.Dom & d) != 0) { var ps = new List<KeyValuePair<Launcher, int>>(); Chip st0; SecPairs(v.Unit, sc, d, ps, out st0); ps.RemoveAll(p => Offline(p.Key.Ws)); if (ps.Count > 0) { ResetToDefault(v.Unit, ps); Refresh(v, false); } } });
                sc.Chips[i] = c;
                ChipVisible(v, c.G, i);
                At(row, c.G, 5 + i);
            }
            v.SecCtls.Add(sc);
            return row;
        }

        static void SecPairs(object unit, SecCtl sc, int d, List<KeyValuePair<Launcher, int>> pairs, out Chip st)
        {
            st = AwcPlugin.Chip.None;
            for (int k = 0; k < sc.Ls.Count; k++)
            {
                if ((sc.LDom[k] & d) == 0) continue;
                var s = StateShown(unit, sc.Ls[k], d);
                if (s == AwcPlugin.Chip.None) continue;
                if (pairs != null) pairs.Add(new KeyValuePair<Launcher, int>(sc.Ls[k], d));
                st |= s;
            }
        }

        /// <summary>A click on a domain title (AIR, MSL, SUR, SUB, LND): the chips of all the unit's weapons against the domain, as a section chip does for its section
        /// (on, or off when any is on; reset = back to the rules). Offline systems are left out. The source is the groups of the view, not the section controls:
        /// a section only gets controls (and a SecCtl) when several of its groups share an ammunition, so for most units SecCtls is empty and a click on the title
        /// found no pairs and did nothing (the domain columns of the tab follow the launchers, not the common ammunition of the sections).</summary>
        void ClickDomain(WeaponsView v, int d, bool reset)
        {
            var pairs = new List<KeyValuePair<Launcher, int>>(); var seen = new HashSet<int>();
            foreach (var gr in v.Groups)
                foreach (var l in gr.Ls)
                    if ((l.Domains & d) != 0 && !Offline(l.Ws) && seen.Add(l.Index)) pairs.Add(new KeyValuePair<Launcher, int>(l, d));
            if (pairs.Count == 0) return;
            if (reset) ResetToDefault(v.Unit, pairs); else Cycle(v.Unit, pairs);
            Refresh(v, false);
        }

        void ClickSection(WeaponsView v, SecCtl sc, int d)
        {
            var pairs = new List<KeyValuePair<Launcher, int>>(); Chip st;
            SecPairs(v.Unit, sc, d, pairs, out st);
            pairs.RemoveAll(p => Offline(p.Key.Ws));   // an offline system cannot be controlled
            if (pairs.Count == 0) return;
            Cycle(v.Unit, pairs);
            Refresh(v, false);
        }

        // ------------------------------------------------------------------ the order of the sections (drag a section's title)
        static List<int> SectionOrder()
        {
            var res = new List<int>();
            var a = Active; if (a == null || a._secOrder == null) return res;
            foreach (var n in a._secOrder.Value.Split(','))
            {
                int i = Array.IndexOf(SectionNames, n.Trim());
                if (i >= 0 && !res.Contains(i)) res.Add(i);
            }
            return res;
        }

        static readonly ConditionalWeakTable<Border, object> CardSec = new ConditionalWeakTable<Border, object>();

        /// <summary>The section card follows the mouse by its title; on release it goes to the place it was dragged to; the order is kept for all units.</summary>
        /// <summary>Where the dragged card goes: the place whose top edge is the nearest to the card's top edge (not the centres: a tall card
        /// would have to be dragged far). The places' tops are those of the list without the card, the card put in at each index.</summary>
        static int DropIndex(float[] tops, float[] hs, int from, float dragTop)
        {
            int best = from; float bd = float.MaxValue, t = 0f; int j = 0;
            for (int i = 0; i <= tops.Length; i++)
            {
                // slot j: the card goes in front of the j-th of the other cards (t = their heights above)
                if (i == from) continue;
                float dist = Math.Abs(dragTop - t);
                if (dist < bd) { bd = dist; best = j; }
                if (i < tops.Length) t += hs[i];
                j++;
            }
            return best;
        }

        static void MakeDraggable(WeaponsView v, Border card, FrameworkElement handle, int sec)
        {
            CardSec.Add(card, sec);
            handle.Cursor = Cursors.Hand;
            SetTip(handle, Loc.T("tab.dragOrder"));
            bool drag = false; float startY = 0f, dy = 0f;
            // the layout at the start of the drag (tops / heights of the cards): the other cards slide aside while the card is dragged
            float[] tops = null, hs = null; int from = -1;
            Action<float> slide = d =>
            {
                var kids = v.Body.Children;
                if (tops == null || from < 0 || kids.Count != tops.Length) return;
                int to = DropIndex(tops, hs, from, tops[from] + d);
                for (int i = 0; i < kids.Count; i++)
                {
                    if (i == from) continue;
                    float shift = 0f;
                    if (from < to && i > from && i <= to) shift = -hs[from];
                    else if (from > to && i >= to && i < from) shift = hs[from];
                    var el = kids[i] as UIElement;
                    if (el != null) el.RenderTransform = Math.Abs(shift) < 0.01f ? null : new TranslateTransform(0f, shift);
                }
            };
            Action clearAll = () =>
            {
                var kids = v.Body.Children;
                for (int i = 0; i < kids.Count; i++) { var el = kids[i] as UIElement; if (el != null && !ReferenceEquals(el, card)) el.RenderTransform = null; }
                tops = null; hs = null; from = -1;
            };
            handle.MouseLeftButtonDown += (s, e) =>
            {
                try
                {
                    if (v.Body.Children.Count < 2) return;
                    drag = handle.CaptureMouse();
                    startY = e.GetPosition(v.Body).Y; dy = 0f;
                    var kids0 = v.Body.Children;
                    tops = new float[kids0.Count]; hs = new float[kids0.Count]; from = -1;
                    float top0 = 0f;
                    for (int i = 0; i < kids0.Count; i++)
                    {
                        if (ReferenceEquals(kids0[i], card)) from = i;
                        var fe = kids0[i] as FrameworkElement;
                        tops[i] = top0; hs[i] = fe == null ? 0f : fe.ActualHeight + fe.Margin.Top + fe.Margin.Bottom;
                        top0 += hs[i];
                    }
                    if (drag) { Panel.SetZIndex(card, 50); e.Handled = true; }
                }
                catch (Exception ex) { drag = false; Trace("section drag: " + ex.Message); }
            };
            handle.MouseMove += (s, e) =>
            {
                if (!drag) return;
                try { dy = e.GetPosition(v.Body).Y - startY; card.RenderTransform = new TranslateTransform(0f, dy); slide(dy); }
                catch (Exception ex) { Trace("section drag move: " + ex.Message); }
            };
            handle.MouseLeftButtonUp += (s, e) =>
            {
                if (!drag) return;
                drag = false;
                try
                {
                    handle.ReleaseMouseCapture();
                    card.RenderTransform = null;
                    clearAll();
                    Panel.SetZIndex(card, 0);
                    e.Handled = true;
                    if (Math.Abs(dy) < 6f) return;   // a click, not a drag
                    // the new place: the one whose top is the nearest to the dragged card's top
                    var kids = v.Body.Children;
                    int from = -1;
                    for (int i = 0; i < kids.Count; i++) if (ReferenceEquals(kids[i], card)) from = i;
                    if (from < 0) return;
                    float top = 0f;
                    var tops = new float[kids.Count]; var hs = new float[kids.Count];
                    for (int i = 0; i < kids.Count; i++)
                    {
                        var fe = kids[i] as FrameworkElement;
                        tops[i] = top; hs[i] = fe == null ? 0f : fe.ActualHeight + fe.Margin.Top + fe.Margin.Bottom;
                        top += hs[i];
                    }
                    int to = DropIndex(tops, hs, from, tops[from] + dy);
                    if (to == from) return;
                    kids.RemoveAt(from);
                    kids.Insert(to, card);
                    // margins: 6 px between cards, none below the last
                    for (int i = 0; i < kids.Count; i++) { var b = kids[i] as Border; if (b != null) b.Margin = new Thickness(0f, 0f, 0f, i == kids.Count - 1 ? 1f : 6f); }
                    var names = new List<string>();
                    foreach (var k in kids) { var b = k as Border; object o; if (b != null && CardSec.TryGetValue(b, out o)) names.Add(SectionNames[(int)o]); }
                    var a = Active; if (a != null && a._secOrder != null) a._secOrder.Value = string.Join(",", names.ToArray());
                }
                catch (Exception ex) { Trace("section drag end: " + ex.Message); }
            };
            handle.LostMouseCapture += (s, e) => { if (drag) { drag = false; card.RenderTransform = null; Panel.SetZIndex(card, 0); clearAll(); } };
        }

        /// <summary>The AMMO column's width: the widest "max/max" of the tab's groups, ammunition and launchers (and the title), measured
        /// in the stock's font; set on every row's column (rows built later take it from v.StockW).</summary>
        void StockWidth(WeaponsView v)
        {
            float w = Measure(Loc.T("tab.ammo"), 10.5f);
            Action<int> fit = max => { if (max > 0) { var s = Fmt(max); w = Math.Max(w, Measure(s + "/" + s, 12f)); } };
            foreach (var gr in v.Groups)
            {
                fit(StockMax(gr.Ls));
                foreach (var a in gr.Ammo) fit(StockMax(gr.Ls, a));
                if (gr.Ls.Count > 1) foreach (var l in gr.Ls) fit(Cap(l.Ws));
                // the "On launcher 2/2" line under the stock of a single launcher (font 10)
                if (gr.Ls.Count == 1 && !gr.Ls.TrueForAll(IsGun))
                {
                    try
                    {
                        var rails = Rails(gr.Ls[0].Ws);
                        if (rails != null && rails.Count > 0 && rails.Count < 10000)
                        {
                            var n = Fmt(rails.Count);
                            w = Math.Max(w, Measure(Loc.F("stock.rail", n, n), 10f));
                        }
                    }
                    catch { }
                }
            }
            v.StockW = (float)Math.Ceiling(w) + 16f;
            foreach (var c in v.StockCols) c.Width = new GridLength(v.StockW);
        }

        static float Measure(string s, float size)
        {
            try
            {
                var t = new TextBlock { Text = s, FontSize = size };
                t.Measure(new Size(float.PositiveInfinity, float.PositiveInfinity));
                if (t.DesiredSize.Width > 0f) return t.DesiredSize.Width;
            }
            catch { }
            return s.Length * size * 0.6f;
        }

        /// <summary>The legend of the tab: the tooltip of (i) on the "Weapons" tab button.</summary>
        public static FrameworkElement Legend()
        {
            var sp = new StackPanel { Orientation = Orientation.Vertical, Width = 420f };
            Action<string, Color, float> line = (t, c, size) =>
            {
                var tb = T(t, c, size); tb.TextWrapping = TextWrapping.Wrap; tb.Margin = new Thickness(0f, 0f, 0f, 4f);
                sp.Children.Add(tb);
            };
            Action<UIElement, string> item = (mark, t) =>
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 0f, 0f, 3f) };
                var box = new Border { Child = mark, Width = 22f, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(box);
                var tb = T(t, WC.Sub, 12.5f); tb.TextWrapping = TextWrapping.Wrap; tb.MaxWidth = 390f;
                row.Children.Add(tb);
                sp.Children.Add(row);
            };
            Func<Chip, UIElement> chip = st => { var c = MakeChip(11f, 0); Paint(c, st); c.G.Width = 16f; c.G.Height = 16f; c.G.Cursor = null; return c.G; };
            Func<Color, UIElement> dot = c => new Ellipse { Width = 7f, Height = 7f, Fill = WC.B(c), HorizontalAlignment = HorizontalAlignment.Left };

            line(Loc.T("legend.dom"), WC.Text, 13f);
            line(Loc.T("legend.chip"), WC.Sub, 12.5f);
            item(chip(Chip.RuleOn | Chip.On), Loc.T("legend.ruleOn"));
            item(chip(Chip.RuleOff | Chip.Off), Loc.T("legend.ruleOff"));
            item(chip(Chip.RuleSd | Chip.Sd), Loc.T("legend.ruleSd"));
            item(chip(Chip.RuleOff | Chip.Sd | Chip.Ov), Loc.T("legend.sd"));
            item(chip(Chip.RuleOff | Chip.On | Chip.Ov), Loc.T("legend.ovOn"));
            item(chip(Chip.RuleOn | Chip.Off | Chip.Ov), Loc.T("legend.ovOff"));
            item(chip(Chip.RuleOn | Chip.RuleOff | Chip.On | Chip.Off), Loc.T("legend.mixed"));
            line(Loc.T("legend.click"), WC.Dim, 12f);   // the three-phase click everywhere now: in the beta it is the mod's self-defence layer (2.4.x)
            line(Loc.T("legend.manual"), WC.Dim, 12f);

            var gap = new Border { Height = 6f }; sp.Children.Add(gap);
            line(Loc.T("legend.state"), WC.Text, 13f);
            item(dot(WC.Ok), Loc.T("legend.ready"));
            item(dot(WC.Engage), Loc.T("legend.engaging"));
            item(dot(WC.Amber), Loc.T("legend.waiting"));
            item(dot(WC.Red), Loc.T("legend.damaged"));
            item(dot(WC.Grey), Loc.T("legend.empty"));
            line(Loc.T("legend.local"), WC.Dim, 12f);

            gap = new Border { Height = 6f }; sp.Children.Add(gap);
            line(Loc.T("legend.fire"), WC.Sub, 12.5f);
            line(Loc.T("legend.channels"), WC.Sub, 12.5f);
            line(Loc.T("legend.ammo"), WC.Sub, 12.5f);
            return sp;
        }

        UIElement BuildGroup(WeaponsView v, GroupRow gr)
        {
            foreach (var l in gr.Ls) foreach (var a in l.Ammo) if (!gr.Ammo.Contains(a)) gr.Ammo.Add(a);
            gr.Expandable = gr.Ammo.Count > 1 || gr.Ls.Count > 1;
            var box = new StackPanel();
            var row = Columns(true, v);
            row.MinHeight = 40f;
            row.Background = WC.Clear;
            gr.Chevron = new Path { Data = Geometry.Parse("M 0 0 L 9 6 L 0 12 Z"), Fill = WC.B(WC.Sub), Width = 9f, Height = 12f, Stretch = Stretch.None,
                                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5f, 0.5f),
                                    Margin = new Thickness(0f, 0f, 4f, 0f) };   // 2 px left of the column's centre
            gr.ChevronHit = new Border { Child = gr.Chevron, Background = WC.Clear, Width = 22f, Height = 28f, VerticalAlignment = VerticalAlignment.Center };
            if (!gr.Expandable) gr.ChevronHit.Visibility = Visibility.Hidden;
            bool warmInline = false;
            if (gr.Ls.Count == 1 && _samButton != null && _samButton.Value && CanWarm(gr.Ls[0].Ws))
            {
                // one launcher: the button is in the name line (below)
                warmInline = true;
            }
            At(row, gr.ChevronHit, 0);
            // name cell: the launcher and its ammunition (one type: its name, type and characteristics; several: their names)
            var cell = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0f, 3f, 6f, 3f), Background = WC.Clear };
            GunTip(cell, () => gr.Ls[0].Ws);
            cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var l0 = gr.Ls[0];
            var top = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // an aircraft's stores (the game's "Yak-38_Hardpoint") of one type: the weapon is the title (its name and type), the hardpoint's name says nothing; the characteristics are the second line
            bool store1 = l0.Section == 7 && gr.Ls.Count == 1 && gr.Ammo.Count == 1;
            if (store1) top.Children.Add(AmmoLine(v, gr.Ammo[0], 13f, 1));
            else
            {
                var sysLink = Link(Cap(l0.Name) + (gr.Suffix.Length > 0 ? " " + gr.Suffix : ""), WC.Text, 13f, FontWeights.Medium, null, () => OpenSystemReference(v, l0));
                ToolTipService.SetToolTip(sysLink, DescTip(R.S(R.P(SystemEntry(l0), "Description")), "Reference of " + Cap(l0.Name))); ToolTipService.SetShowDuration(sysLink, int.MaxValue);
                top.Children.Add(sysLink);
            }
            if (gr.Ls.Count > 1)
            {
                var badge = new Border { Child = T("×" + gr.Ls.Count, Color.FromRgb(214, 218, 223), 11f, FontWeights.SemiBold), Background = WC.B(WC.Badge),
                                         CornerRadius = new CornerRadius(2f), Padding = new Thickness(4f, 0f, 4f, 0f), Margin = new Thickness(6f, 0f, 0f, 0f), VerticalAlignment = VerticalAlignment.Center };
                top.Children.Add(badge);
            }
            if (warmInline) top.Children.Add(WarmButton(v, gr.Ls[0].Ws, true));
            // fire-control channels: a framed badge at the end of the first line
            Directors(v, gr);
            if (gr.Dirs.Count > 0 || gr.Wires)
            {
                gr.Chan = T("", WC.Sub, 10.5f);
                gr.ChanBox = new Border { Child = gr.Chan, BorderBrush = WC.B(Color.FromRgb(74, 82, 96)), BorderThickness = new Thickness(1f), Background = WC.Clear,
                                          CornerRadius = new CornerRadius(2f), Padding = new Thickness(4f, 0f, 4f, 0f), Margin = new Thickness(8f, 0f, 0f, 0f), VerticalAlignment = VerticalAlignment.Center };
                top.Children.Add(gr.ChanBox);
                if (gr.Dirs.Count > 0)
                {
                    gr.ChanBox.Cursor = Cursors.Hand;
                    gr.ChanBox.MouseEnter += (o, e) => { v.DirHover = gr; v.DirOpenAt = UnityEngine.Time.unscaledTime + 0.25f; };
                }
            }
            // the director the group's mounts fire with (blue), or local control (orange)
            gr.Fc = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8f, 0f, 0f, 0f) };
            top.Children.Add(gr.Fc);
            cell.Children.Add(top);
            UIElement second;
            if (gr.Ammo.Count == 1)
            {
                second = AmmoLine(v, gr.Ammo[0], 11.5f, store1 ? 2 : 0);
            }
            else
            {
                var names = new WrapPanel();
                for (int i = 0; i < gr.Ammo.Count; i++)
                {
                    var id = gr.Ammo[i];
                    var ap = AmmoParams(v, id);
                    var lk = Link(AmmoName(ap, id), WC.Dim, 11.5f, null, "Reference of the weapon", () => OpenWeaponReference(v, id));
                    lk.Margin = new Thickness(0f, 0f, 2f, 0f);
                    names.Children.Add(lk);
                    if (i < gr.Ammo.Count - 1) names.Children.Add(T(", ", WC.Dim, 11.5f));
                }
                second = names;
            }
            var sf = second as FrameworkElement;
            if (sf != null) sf.Margin = new Thickness(0f, 4f, 0f, 0f);
            Grid.SetRow(second, 1);
            cell.Children.Add(second);
            At(row, cell, 1);
            gr.States = new Grid { VerticalAlignment = VerticalAlignment.Center, Background = WC.Clear, Margin = new Thickness(8f, 2f, 6f, 2f), ClipToBounds = true };
            gr.States.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gr.States.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            At(row, gr.States, 2);
            gr.Stock = MakeStock(12f, WC.Text);
            At(row, gr.Stock.P, 3);
            gr.FireIds = new List<string>(gr.Ammo); OrderFireIds(v, gr);
            At(row, Controls(v, gr.Ls, gr.FireIds, true, true, gr.Ls.Count == 1 ? gr.Ls[0] : null), 4);   // several ammunition types: Fire takes the first one, Stop / Reload act on all; each ammunition's card has its own
            gr.Chips = new ChipUI[5];
            for (int i = 0; i < 5; i++)
            {
                var c = MakeChip(14f, Domains[i]);
                int d = Domains[i];
                Click(c.G, () => ClickGroup(v, gr, d));
                Rmb(c.G, () => ResetGroup(v, gr, d));
                gr.Chips[i] = c;
                ChipVisible(v, c.G, i);
                At(row, c.G, 5 + i);
            }
            // the chevron, the state and the stock open / close it
            if (gr.Expandable)
                foreach (UIElement e in new UIElement[] { gr.ChevronHit, gr.States, gr.Stock.P }) Click(e, () => { SetOpen(v, gr, !gr.Open); Refresh(v, true); });
            var rb = new Border { Child = row, BorderBrush = WC.B(WC.Line2), BorderThickness = new Thickness(0f, 1f, 0f, 0f), Padding = new Thickness(4f, 0f, 0f, 0f) };
            box.Children.Add(rb);
            gr.Detail = new StackPanel { Margin = new Thickness(26f, 0f, 0f, 6f) };   // = the row's padding (4) + the chevron column (22): the columns line up
            box.Children.Add(gr.Detail);
            return box;
        }

        /// <summary>Text that opens something when clicked; underlined under the mouse.</summary>
        static TextBlock Link(string text, Color c, float size, FontWeight? w, string tip, Action a)
        {
            var t = T(text, c, size, w);
            t.Background = WC.Clear;
            t.MouseEnter += (s, e) => t.TextDecorations = TextDecorations.Underline;
            t.MouseLeave += (s, e) => t.TextDecorations = TextDecorations.None;
            if (tip != null) SetTip(t, tip);
            Click(t, a, false);
            return t;
        }

        static object AmmoParams(WeaponsView v, string id)
        {
            try { return R.F(R.Call(v.Unit, "getAmmunitionByName", id), "_ap"); } catch { return null; }
        }

        /// <summary>The ammunition's name for the screen; the game's "MISSING TEXT" (no text for its name) is replaced by the ammunition's id.</summary>
        static string AmmoName(object ap, string id)
        {
            var n = ap == null ? null : R.S(R.P(ap, "_displayedName"));
            return string.IsNullOrEmpty(n) || n.StartsWith("MISSING TEXT", StringComparison.Ordinal) ? id : n;
        }

        /// <summary>One line about an ammunition type: its name (a link to its reference), type and characteristics.</summary>
        /// <summary>part 0: the whole line (name, type, characteristics); 1: the name and the type only (a title); 2: the characteristics only.</summary>
        UIElement AmmoLine(WeaponsView v, string id, float size, int part = 0)
        {
            var ap = AmmoParams(v, id);
            var g = new Grid();
            for (int i = 0; i < 4; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 3 ? new GridLength(1f, GridUnitType.Star) : GridLength.Auto });
            var name = AmmoName(ap, id);
            var type = R.S(R.F(ap, "_displayedType")) ?? "";
            var mw = MuseumWeapon(id);
            var nl = Link(name, size > 12f ? WC.Text : WC.Sub, size, part == 1 ? FontWeights.Medium : size > 12f ? FontWeights.SemiBold : FontWeights.Medium, null, () => OpenWeaponReference(v, id));
            if (part != 2) At(g, nl, 0);
            if (type.Length > 0 && part != 2)
            {
                var tb = new Border { Child = T(type, WC.Sub, 10.5f), BorderBrush = WC.B(Color.FromRgb(74, 82, 96)), BorderThickness = new Thickness(1f), Background = WC.Clear,
                                      CornerRadius = new CornerRadius(2f), Padding = new Thickness(4f, 0f, 4f, 0f), Margin = new Thickness(6f, 0f, 0f, 0f), VerticalAlignment = VerticalAlignment.Center };
                SetTip(tb, Loc.T("tip.weaponType"));
                At(g, tb, 2);
            }
            var clip = new Border { ClipToBounds = true, Margin = new Thickness(part == 2 ? 0f : 8f, 0f, 0f, 0f), Background = WC.Clear };
            if (part != 1) { v.SpecLines.Add(new SpecLineUI { Clip = clip, Id = id, Size = size }); FillSpecs(v, v.SpecLines[v.SpecLines.Count - 1]); }
            else FillSpecs(v, new SpecLineUI { Clip = clip, Id = id, Size = size });   // a title line: the element is not attached, nothing to remember
            if (part != 1) At(g, clip, 3);
            var desc = R.S(R.P(mw, "Description"));
            ToolTipService.SetToolTip(nl, DescTip(desc, Loc.T("tip.refWeapon"))); ToolTipService.SetShowDuration(nl, int.MaxValue);
            return g;
        }

        /// <summary>The characteristics part of an ammunition line: the short texts on the line (an EMPTY text = the value lives in the
        /// tooltip only: the shell's speed and accuracy) and one common tooltip with the whole sentences, wrapped. The line remembers itself
        /// in the view: Refresh rebuilds the stale ones after an Apply of the ammunition settings - the applied accuracy / power live in the
        /// ammunition objects, and the already built lines kept the old values until the unit changed.</summary>
        static void FillSpecs(WeaponsView v, SpecLineUI s)
        {
            var specs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var parts = Specs(AmmoParams(v, s.Id), MuseumWeapon(s.Id), s.Id);
            var all = new StringBuilder();
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].Key.Length > 0)
                {
                    if (specs.Children.Count > 0) specs.Children.Add(T(" · ", WC.Dim, s.Size));
                    specs.Children.Add(T(parts[i].Key, WC.Dim, s.Size));
                }
                all.Append(i > 0 ? "\n" : "").Append(parts[i].Value);
            }
            s.Clip.Child = specs;
            if (all.Length > 0)
            {
                ToolTipService.SetToolTip(s.Clip, new TextBlock { Text = all.ToString(), TextWrapping = TextWrapping.Wrap, MaxWidth = 420f });
                ToolTipService.SetShowDuration(s.Clip, int.MaxValue);
            }
            else ToolTipService.SetToolTip(s.Clip, null);
            s.Ver = AmmoDataVer;
        }

        /// <summary>
        /// The control slots: Fire (split: the button picks the target on the map as the weapon's button in the bottom panel,
        /// the arrow opens the salvo / launch options; for one launcher the order is tied to it), cease fire, reload.
        /// Empty slots keep their room so the rows line up.
        /// </summary>
        Grid Controls(WeaponsView v, List<Launcher> scope, List<string> ammo, bool fire, bool more, Launcher pin)
        {
            var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64f) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28f) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28f) });
            if (fire && ammo.Count > 0) At(g, FireButton(v, ammo, pin, scope), 0);
            if (!more) return g;
            var cu = new CtrlUI { Scope = scope, Ammo = ammo };
            cu.Cease = IconButton(true, Loc.T("btn.cease"), () => Cease(v, cu));
            At(g, cu.Cease.B, 1);
            bool mag = scope.Exists(l => { try { return R.B(R.Call(l.Ws, "hasAMagazine")); } catch { return false; } });
            if (mag)
            {
                cu.Reload = IconButton(false, Loc.T("btn.reload"), () => Reload(v, cu));
                At(g, cu.Reload.B, 2);
            }
            v.Ctrls.Add(cu);
            return g;
        }

        const string MissileIcon = "M 5 0 L 7.2 3.2 L 7.2 9 L 10 12 L 10 13 L 5 11.4 L 0 13 L 0 12 L 2.8 9 L 2.8 3.2 Z";

        /// <summary>
        /// SAM readiness button: one missile per rail (bright = loaded), grey = nothing loaded, amber = loading / partly loaded,
        /// green = all rails loaded, with the time left under it.
        /// </summary>
        FrameworkElement WarmButton(WeaponsView v, object ws, bool inline = false)
        {
            var wu = new WarmUI { Ws = ws };
            wu.Icons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            wu.B = new Border { Height = 20f, MinWidth = 22f, Child = wu.Icons, BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f),
                                Padding = new Thickness(3f, 0f, 3f, 0f), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            wu.Timer = T("", WC.Ok, 9f); wu.Timer.HorizontalAlignment = HorizontalAlignment.Center; wu.Timer.Visibility = Visibility.Collapsed;
            wu.B.MouseEnter += (s, e) => { wu.Over = true; PaintWarm(wu); };
            wu.B.MouseLeave += (s, e) => { wu.Over = false; PaintWarm(wu); };
            Click(wu.B, () => { if (Offline(ws)) return; if ((object)Active != null) Active.ClickSound(); WarmToggle(ws); Refresh(v, false); }, false);
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (inline)
            {
                // in the launcher's name line (the rails' icons do not fit the narrow chevron column): the time left beside the button
                sp.Orientation = Orientation.Horizontal; sp.Margin = new Thickness(8f, 1f, 0f, 0f);
                wu.Timer.Margin = new Thickness(5f, 0f, 0f, 0f);
            }
            sp.Children.Add(wu.B); sp.Children.Add(wu.Timer);
            v.Warms.Add(wu);
            RefreshWarm(wu);
            return sp;
        }

        static void PaintWarm(WarmUI wu)
        {
            Color bg, hover, line, ink;
            switch (wu.St)
            {
                case 1: case 2: bg = Color.FromRgb(66, 52, 24); hover = Color.FromRgb(92, 72, 30); line = Color.FromRgb(150, 116, 48); ink = Color.FromRgb(240, 205, 130); break;
                case 3: bg = Color.FromRgb(30, 62, 48); hover = Color.FromRgb(42, 88, 66); line = Color.FromRgb(62, 140, 104); ink = Color.FromRgb(170, 235, 205); break;
                default: bg = WC.BtnBg; hover = WC.BtnHover; line = WC.BtnLine; ink = WC.Dim; break;
            }
            wu.B.Background = WC.B(wu.Over ? hover : bg);
            wu.B.BorderBrush = WC.B(line);
            var br = WC.B(ink);
            for (int i = 0; i < wu.Icons.Children.Count; i++)
            {
                var p = (Path)wu.Icons.Children[i];
                p.Fill = br;
                p.Opacity = wu.Rails != null && i < wu.Rails.Count && wu.Rails[i] ? 1f : (wu.St == 1 ? 0.55f : 0.3f);
            }
            wu.Timer.Foreground = WC.B(WC.Ok);
        }

        static string Mmss(float s) { int t = (int)Math.Ceiling(s); return (t / 60) + ":" + (t % 60).ToString("00"); }

        static void RefreshWarm(WarmUI wu)
        {
            var wi = WarmState(wu.Ws);
            var rails = wi.Rails;
            if (rails.Count == 0) rails.Add(false);
            string sig = wi.St + ":"; foreach (var r in rails) sig += r ? "1" : "0";
            if (rails.Count != wu.Icons.Children.Count)
            {
                wu.Icons.Children.Clear();
                bool one = rails.Count == 1;
                for (int i = 0; i < rails.Count; i++)
                    wu.Icons.Children.Add(new Path { Data = Geometry.Parse(MissileIcon), Stretch = Stretch.Uniform, Width = one ? 10f : 8f, Height = one ? 13f : 10.5f,
                                                     Margin = new Thickness(i == 0 ? 0f : 2f, 0f, 0f, 0f) });
            }
            string tx = wi.Left >= 0f ? Mmss(wi.Left) : "";
            if (sig != wu.Sig) { wu.Sig = sig; wu.St = wi.St; wu.Rails = rails; PaintWarm(wu); }
            if (tx != wu.TimerText)
            {
                wu.TimerText = tx; wu.Timer.Text = tx;
                wu.Timer.Visibility = tx.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            int loaded = 0; foreach (var r in rails) if (r) loaded++;
            string tip = wi.St == 0 ? Loc.T("sam.away")
                       : wi.St == 1 ? Loc.T("sam.loading")
                       : (wi.St == 2 ? Loc.F("sam.railsLoaded", loaded, rails.Count) : Loc.T("sam.ready"))
                         + (wi.Left >= 0f ? Loc.F("sam.putAwayIn", Mmss(wi.Left)) : "")
                         + Loc.T("sam.putAway");
            bool off = Offline(wu.Ws);
            if (off) tip = OfflineTip();
            float op = off ? 0.35f : 1f;
            if (wu.B.Opacity != op) { wu.B.Opacity = op; wu.B.Cursor = off ? null : Cursors.Hand; }
            if (tip != wu.Tip) { wu.Tip = tip; Tip(wu.B, tip); }
        }

        /// <summary>A small square button with a drawn icon: cease fire (red tones: a square) or reload (blue tones: a circular arrow).</summary>
        IconBtn IconButton(bool cease, string tip, Action a)
        {
            var ib = new IconBtn { Tip = tip, Cease = cease };
            var ink = WC.B(cease ? WC.CeaseInk : WC.ReloadInk);
            var icon = new Grid { Width = 12f, Height = 12f, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (cease) icon.Children.Add(new Rectangle { Width = 8f, Height = 8f, Fill = ink, RadiusX = 1f, RadiusY = 1f, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            else
            {
                // an arc clockwise from 1 o'clock round to 11 o'clock (centre 6,6, radius 4.2) and its arrow head
                icon.Children.Add(new Path { Data = Geometry.Parse("M 8.1 2.36 A 4.2 4.2 0 1 1 3.9 2.36"), Stroke = ink, StrokeThickness = 1.6f, Stretch = Stretch.None,
                                             HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
                icon.Children.Add(new Path { Data = Geometry.Parse("M 6.6 0.8 L 4.4 4.2 L 2.6 0.6 Z"), Fill = ink, Stretch = Stretch.None,
                                             HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
            }
            ib.B = new Border { Width = 24f, Height = 22f, Child = icon, BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f),
                                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            PaintIcon(ib);
            SetTip(ib.B, tip);
            ib.B.MouseEnter += (s, e) => { ib.Over = true; PaintIcon(ib); };
            ib.B.MouseLeave += (s, e) => { ib.Over = false; PaintIcon(ib); };
            Click(ib.B, () => { if (!ib.Enabled) return; if ((object)Active != null) Active.ClickSound(); a(); }, false);
            return ib;
        }

        static void PaintIcon(IconBtn ib)
        {
            bool hot = ib.Enabled && ib.Over;
            ib.B.Opacity = ib.Enabled ? 1f : 0.35f;
            ib.B.Background = WC.B(ib.Cease ? (hot ? WC.CeaseHover : WC.CeaseBg) : (hot ? WC.ReloadHover : WC.ReloadBg));
            ib.B.BorderBrush = WC.B(ib.Cease ? WC.CeaseLine : WC.ReloadLine);
            ib.B.Cursor = ib.Enabled ? Cursors.Hand : null;
        }

        static void SetEnabled(IconBtn ib, bool on) { if (ib == null || ib.Enabled == on) return; ib.Enabled = on; PaintIcon(ib); }

        /// <summary>Cease fire: the launchers drop what they engage, and the unit's waiting orders for them go.</summary>
        void Cease(WeaponsView v, CtrlUI cu)
        {
            _stopWatchUntil = UnityEngine.Time.realtimeSinceStartup + 4f;
            if (_debug) { try { Trace("Stop clicked: " + string.Join("/", cu.Ammo.ToArray()) + ", " + cu.Scope.Count + " launcher(s), engaged before: " + CeaseState(cu)); } catch { } }
            foreach (var l in cu.Scope)
            {
                if (Offline(l.Ws)) continue;   // an offline system cannot be controlled
                if (R.B(R.F(l.Ws, "_executingEngageTask")) || R.B(R.F(l.Ws, "_isAutoEngaging")) || R.F(l.Ws, "_takenEngageTask") != null)
                {
                    // one ammunition of a multi-ammunition system (aircraft stores): only when it is the one being fired
                    if (cu.Ammo.Count < l.Ammo.Count)
                    {
                        var cur = R.S(R.F(R.F(R.F(l.Ws, "_ammoForEngage"), "_ap"), "_ammunitionFileName"));
                        if (cur != null && !cu.Ammo.Contains(cur)) continue;
                    }
                    try { R.Call(l.Ws, "EndEngageTask", true); } catch (Exception e) { Trace("cease: " + e.Message); }
                    if (R.Is(l.Ws, _tCiws)) { try { R.Call(l.Ws, "StopEngage"); } catch { } }
                }
            }
            ForgetTargets(v.Unit, cu.Ammo);
            var tasks = R.F(v.Unit, "_currentEngageTasks") as IList;
            if (tasks != null)
                for (int i = tasks.Count - 1; i >= 0; i--)
                {
                    var t = tasks[i];
                    if (t == null) continue;
                    var pin = PinOf(t);
                    bool mine = pin != null ? cu.Scope.Exists(l => ReferenceEquals(l.Ws, pin)) : cu.Scope.Count > 1 || IsWholeAmmo(v, cu, R.S(R.F(t, "_ammoId")));
                    if (mine && cu.Ammo.Contains(R.S(R.F(t, "_ammoId")))) { try { R.Call(v.Unit, "RemoveEngageTask", t); } catch { tasks.RemoveAt(i); } }
                }
            if (_debug) { try { Trace("Stop done: still engaged: " + CeaseState(cu) + "; unit orders left: " + (tasks == null ? 0 : tasks.Count)); } catch { } }
            Refresh(v, false);
        }

        static float _stopWatchUntil;   // trace only: for a few seconds after a Stop click, every cease button's state is written

        /// <summary>The Stop core without the view, shared with the chip-off reset (a chip gone off by click, reset or a standing-orders transition
        /// is a Stop order for its launchers). reqs: one entry per stopped launcher with the ammunition of the domain(s) that turned off; entries
        /// of the same launcher are merged. The launchers drop what they engage (EndEngageTask, StopEngage for the CIWS) - a multi-ammunition
        /// system (aircraft stores) only when the engagement runs on the ammunition of the gone-off domain, the other stores' engagement stays -
        /// the remembered targets of the ammunition go, and the unit's waiting orders for the stopped launchers and ammunition are removed (an
        /// unpinned order only when every carrier of its ammunition stopped: the launchers still on keep theirs). Always traced.
        /// onlyNonThreat (the self-defence click): a launcher engaged at a threat of the unit (its weapons in flight at it, an aircraft heading
        /// at it, the ship attacking it) keeps firing - only the offensive engagements end, the waiting orders at a threat stay.</summary>
        internal static void CeasePairs(object unit, UnitW w, List<KeyValuePair<Launcher, List<string>>> reqs, string why, bool onlyNonThreat = false)
        {
            if (unit == null || w == null || reqs == null || reqs.Count == 0) return;
            var merged = new List<KeyValuePair<Launcher, List<string>>>();
            foreach (var r in reqs)
            {
                if (r.Key == null || r.Value == null || r.Value.Count == 0) continue;
                int mi = merged.FindIndex(x => ReferenceEquals(x.Key, r.Key));
                if (mi < 0) merged.Add(new KeyValuePair<Launcher, List<string>>(r.Key, new List<string>(r.Value)));
                else foreach (var a in r.Value) if (!merged[mi].Value.Contains(a)) merged[mi].Value.Add(a);
            }
            if (merged.Count == 0) return;
            var all = new List<string>();
            foreach (var r in merged) foreach (var a in r.Value) if (!all.Contains(a)) all.Add(a);
            int ended = 0; var who = new System.Text.StringBuilder();
            foreach (var r in merged)
            {
                var l = r.Key;
                if (Offline(l.Ws)) continue;   // an offline system cannot be controlled
                if (!R.B(R.F(l.Ws, "_executingEngageTask")) && !R.B(R.F(l.Ws, "_isAutoEngaging")) && R.F(l.Ws, "_takenEngageTask") == null) continue;
                // one ammunition of a multi-ammunition system (aircraft stores): only when it is the one being fired
                if (r.Value.Count < l.Ammo.Count)
                {
                    var cur = R.S(R.F(R.F(R.F(l.Ws, "_ammoForEngage"), "_ap"), "_ammunitionFileName"));
                    if (cur != null && !r.Value.Contains(cur)) continue;
                }
                if (onlyNonThreat)
                {
                    var tgt = R.F(l.Ws, "_targetObject") ?? R.F(R.F(l.Ws, "_takenEngageTask"), "_targetObject");
                    if (tgt != null && IsThreatFor(unit, tgt)) continue;   // the defensive fire goes on
                }
                try { R.Call(l.Ws, "EndEngageTask", true); } catch (Exception e) { Trace("cease: " + e.Message); }
                if (R.Is(l.Ws, _tCiws)) { try { R.Call(l.Ws, "StopEngage"); } catch { } }
                ended++;
                if (ended <= 8) { if (ended > 1) who.Append(", "); who.Append(WpnTag(l.Name)).Append(" #").Append(l.Index).Append(string.IsNullOrEmpty(l.Loc) ? "" : " (" + l.Loc + ")"); }
            }
            if (!onlyNonThreat) ForgetTargets(unit, all);   // the self-defence click keeps the remembered targets (the defensive ones included)
            int orders = 0;
            var tasks = R.F(unit, "_currentEngageTasks") as IList;
            if (tasks != null)
                for (int i = tasks.Count - 1; i >= 0; i--)
                {
                    var t = tasks[i]; if (t == null) continue;
                    var id = R.S(R.F(t, "_ammoId")); if (id == null || !all.Contains(id)) continue;
                    var pin = PinOf(t);
                    bool mine = pin != null ? merged.Exists(x => ReferenceEquals(x.Key.Ws, pin)) : StoppedCarriesAll(unit, w, merged, id);
                    if (!mine) continue;
                    if (onlyNonThreat && R.B(R.F(t, "_isAutoAttack")) && IsThreatFor(unit, R.F(t, "_targetObject"))) continue;   // a waiting automatic order at a threat stays
                    try { R.Call(unit, "RemoveEngageTask", t); } catch { tasks.RemoveAt(i); }
                    orders++;
                }
            Trace("chip off stop (" + why + "): " + UidName(unit) + (ended == 0 ? " nothing engaged" : " stopped " + who) + ", order(s) removed " + orders);
        }

        /// <summary>Does the stopped set hold every launcher of the unit that carries the ammunition (so the unit's open order for it is the stopped set's own)?</summary>
        static bool StoppedCarriesAll(object unit, UnitW w, List<KeyValuePair<Launcher, List<string>>> merged, string id)
        {
            foreach (var l in CachedLaunchers(unit, w)) if (l.Ammo.Contains(id) && !merged.Exists(x => ReferenceEquals(x.Key, l))) return false;
            return true;
        }

        static string CeaseState(CtrlUI cu)
        {
            var sb = new StringBuilder(); int n = 0;
            foreach (var l in cu.Scope)
            {
                bool ex = R.B(R.F(l.Ws, "_executingEngageTask")), au = R.B(R.F(l.Ws, "_isAutoEngaging")), tk = R.F(l.Ws, "_takenEngageTask") != null;
                if (!ex && !au && !tk) continue;
                n++; if (n <= 8) sb.Append(WpnTag(l.Name)).Append(" #").Append(l.Index).Append(ex ? " exec" : "").Append(au ? " auto" : "").Append(tk ? " task" : "").Append("; ");
            }
            return n == 0 ? "none" : n + " (" + sb + ")";
        }

        /// <summary>Does this scope hold every launcher of the unit with the ammunition (so the unit's open orders for it are its own)?</summary>
        bool IsWholeAmmo(WeaponsView v, CtrlUI cu, string ammo)
        {
            foreach (var l in CachedLaunchers(v.Unit, W(v.Unit))) if (l.Ammo.Contains(ammo) && !cu.Scope.Exists(x => ReferenceEquals(x.Ws, l.Ws))) return false;
            return true;
        }

        void Reload(WeaponsView v, CtrlUI cu)
        {
            foreach (var l in cu.Scope)
            {
                if (Offline(l.Ws)) continue;   // an offline system cannot be controlled
                if (CanWarm(l.Ws)) { Recharge(l.Ws); continue; }
                object prev = null; bool swapped = false;
                try
                {
                    // the game's ForceReload works with the gun's current ammunition (_ammoForEngage): the button of ONE ammunition reloads that one (a group button: as before)
                    if (cu.Ammo.Count == 1 && l.Ammo.Contains(cu.Ammo[0]))
                    {
                        var want = R.Call(v.Unit, "getAmmunitionByName", cu.Ammo[0]);
                        prev = R.F(l.Ws, "_ammoForEngage");
                        if (want != null && !ReferenceEquals(want, prev) && !Engaging(l)) { R.SetF(l.Ws, "_ammoForEngage", want); swapped = true; }
                    }
                    if (R.B(R.Call(l.Ws, "CanForceReload"))) R.Call(l.Ws, "ForceReload");
                }
                catch (Exception e) { Trace("reload: " + e.Message); }
                finally { if (swapped) R.SetF(l.Ws, "_ammoForEngage", prev); }
            }
            Refresh(v, false);
        }

        static bool Engaging(Launcher l) { return R.B(R.F(l.Ws, "_executingEngageTask")) || R.B(R.F(l.Ws, "_isAutoEngaging")); }

        void RefreshCtrls(WeaponsView v)
        {
            foreach (var wu in v.Warms) RefreshWarm(wu);
            foreach (var fu in v.Fires)
            {
                bool lk = fu.Pin != null ? Offline(fu.Pin.Ws) : fu.Scope != null && fu.Scope.Count > 0 && AllOffline(fu.Scope);
                if (lk == fu.Locked) continue;
                fu.Locked = lk;
                fu.Box.Opacity = lk ? 0.35f : 1f;
                fu.Main.Cursor = fu.Arrow.Cursor = lk ? null : Cursors.Hand;
                Tip(fu.Box, lk ? OfflineTip() : null);
            }
            var tasks = R.F(v.Unit, "_currentEngageTasks") as IList;
            foreach (var cu in v.Ctrls)
            {
                bool cease = cu.Scope.Exists(l => Engaging(l) && !Offline(l.Ws));
                bool allOff = AllOffline(cu.Scope);
                if (!cease && tasks != null)
                    foreach (var t in tasks)
                    {
                        if (t == null || !cu.Ammo.Contains(R.S(R.F(t, "_ammoId")))) continue;
                        var pin = PinOf(t);
                        if (pin != null ? cu.Scope.Exists(l => ReferenceEquals(l.Ws, pin)) : (cu.Scope.Count > 1 || IsWholeAmmo(v, cu, R.S(R.F(t, "_ammoId"))))) { cease = true; break; }
                    }
                SetEnabled(cu.Cease, cease && !allOff);
                if (_debug && UnityEngine.Time.realtimeSinceStartup < _stopWatchUntil)
                    TraceLimited("sw" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(cu), 0.5f,
                        "after Stop: " + string.Join("/", cu.Ammo.ToArray()) + " x" + cu.Scope.Count + " cease button " + (cease ? "ON" : "off") + "; " + CeaseState(cu) + "; unit orders " + (tasks == null ? 0 : tasks.Count));
                if (cu.Reload != null)
                {
                    bool can = cu.Scope.Exists(l => { try { if (Offline(l.Ws)) return false; return CanWarm(l.Ws) ? !IsEngaging(l.Ws) && !ReloadBusy(l.Ws) : R.B(R.Call(l.Ws, "CanForceReload")); } catch { return false; } });
                    SetEnabled(cu.Reload, can);
                    Tip(cu.Reload.B, can ? cu.Reload.Tip : Loc.F("btn.nothingToReload", cu.Reload.Tip));
                }
            }
        }

        FrameworkElement FireButton(WeaponsView v, List<string> ids, Launcher pin, List<Launcher> scope = null)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var main = new Border { Child = T(Loc.T("btn.fire"), WC.FireText, 12f, FontWeights.Medium), Padding = new Thickness(9f, 0f, 7f, 0f), Background = WC.Clear };
            SetTip(main, pin != null && v.Groups.Exists(x => x.Ls.Count > 1 && x.Ls.Contains(pin)) ? "Fire this launcher: pick the target on the map" : "Fire: pick the target on the map");
            var arrow = new Border { Child = T("▾", WC.FireText, 11f), Padding = new Thickness(6f, 0f, 6f, 0f), Background = WC.Clear,
                                     BorderBrush = WC.B(WC.FireLine), BorderThickness = new Thickness(1f, 0f, 0f, 0f) };
            SetTip(arrow, Loc.T("btn.salvoTip"));
            Grid.SetColumn(arrow, 1);
            g.Children.Add(main); g.Children.Add(arrow);
            var fire = new Border { Height = 22f, Background = WC.B(WC.FireBg), BorderBrush = WC.B(WC.FireLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f),
                                    Child = g, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var fu = new FireUI { Ids = ids, Pin = pin, Scope = scope, Box = fire, Main = main, Arrow = arrow };
            v.Fires.Add(fu);
            main.MouseEnter += (s, e) => { fu.OverMain = true; PaintFire(fu); };
            main.MouseLeave += (s, e) => { fu.OverMain = false; PaintFire(fu); };
            arrow.MouseEnter += (s, e) => { fu.OverArrow = true; PaintFire(fu); };
            arrow.MouseLeave += (s, e) => { fu.OverArrow = false; PaintFire(fu); };
            Click(main, () =>
            {
                if (fu.Locked) return;   // offline: the system cannot be controlled
                if (_debug) { try { var all = R.F(R.F(v.Unit, "_obp"), "_weaponSystems") as IList; Trace("Fire clicked: " + PickAmmo(ids, pin, scope) + ", launcher " + (pin == null ? "none (any)" : "#" + (all == null ? -1 : all.IndexOf(pin.Ws)))); } catch { } }
                SetPending(v, pin, ids); FireNow(v, PickAmmo(ids, pin, scope)); CheckTargeting(v);
            });
            Click(arrow, () => { if (fu.Locked) return; SetPending(v, pin, ids); OpenFireMenu(v, ids, fire); });
            return fire;
        }

        static void SetPending(WeaponsView v, Launcher pin, List<string> ids)
        {
            Pending = pin == null ? null : new PendingPin { Unit = v.Unit, Ws = pin.Ws, Ammos = new List<string>(ids), Since = MissionTime() };
        }

        /// <summary>The ammunition a launcher's Fire uses: the one it holds ready, else its first.</summary>
        static string PickAmmo(List<string> ids, Launcher pin, List<Launcher> scope = null)
        {
            if (pin == null)
            {
                // the chosen ammunition (first); when none of the launchers has any left, the first type that still has some
                if (scope != null && ids.Count > 1)
                    foreach (var a in ids)
                        foreach (var l in scope)
                            try { if (l.Ammo.Contains(a) && (R.I(R.Call(l.Ws, "getLoadedAmmoCount", a)) > 0 || R.I(R.Call(l.Ws, "getMagazineAmmoCount", a)) > 0)) return a; } catch { }
                return ids[0];
            }
            if (ids.Count == 1) return ids[0];
            var cur = R.S(R.F(R.F(R.F(pin.Ws, "_ammoForEngage"), "_ap"), "_ammunitionFileName"));
            if (cur != null && ids.Contains(cur)) return cur;
            foreach (var a in ids) { try { if (R.I(R.Call(pin.Ws, "getLoadedAmmoCount", a)) > 0) return a; } catch { } }
            return ids[0];
        }

        static void PaintFire(FireUI f)
        {
            f.Box.Background = WC.B(f.Active ? WC.FireActive : WC.FireBg);
            f.Box.BorderBrush = WC.B(f.Active ? WC.FireActiveLine : WC.FireLine);
            f.Main.Background = f.OverMain ? WC.B(f.Active ? WC.FireActiveLine : WC.FireHover) : WC.Clear;
            f.Arrow.Background = f.OverArrow ? WC.B(f.Active ? WC.FireActiveLine : WC.FireHover) : WC.Clear;
            f.Arrow.BorderBrush = WC.B(f.Active ? WC.FireActiveLine : WC.FireLine);
        }

        /// <summary>The fire button whose ammunition the game is picking a target for (AttackingState of this unit) is red until the state ends.</summary>
        static System.Reflection.FieldInfo _fMgvm;   // (looked up once: this runs every frame)
        static void CheckTargeting(WeaponsView v)
        {
            string id = null; bool ours = false;   // ours: the targeting was started by this mod's Fire (the zones are shown only for it)
            try
            {
                if (_fMgvm == null) { var globals = GameAssemblyStatic().GetType("SeaPower.Globals"); if (globals != null) _fMgvm = globals.GetField("_mainGameViewModel", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic); }
                var mgvm = _fMgvm == null ? null : _fMgvm.GetValue(null);
                var st = R.Rv(R.P(R.P(mgvm, "StateManager"), "CurrentState"));
                if (st != null && st.GetType().Name == "AttackingState" && ReferenceEquals(R.P(st, "Source"), v.Unit)) { id = R.S(R.P(st, "Ammunition")); ours = IsOurState(st); if (!ours && _debug) TraceLimited("notours", 5f, "zones: targeting of " + id + " is not ours (no mark from the mod's Fire)"); }
            }
            catch { }
            // the launcher tie of a Fire ends 3 s after the game's target picking for that unit is over (30 s if it never began)
            var pp = Pending;
            if (pp != null && ReferenceEquals(pp.Unit, v.Unit))
            {
                float now = UnityEngine.Time.unscaledTime;
                if (id != null) { pp.Seen = true; pp.EndAt = -1f; }
                else if (pp.EndAt < 0f) pp.EndAt = now + (pp.Seen ? 3f : 30f);
                else if (now > pp.EndAt) { Pending = null; pp = null; }
            }
            else pp = null;
            {
                object zpin = null;
                if (id != null && pp != null && ReferenceEquals(pp.Unit, v.Unit) && pp.Ws != null && pp.Ammos.Contains(id)) zpin = pp.Ws;
                var we = id == null ? null : WeaponEntryFor(v, id);
                ZonesUpdate(v.Unit, ours ? id : null, zpin, we == null ? null : R.P(we, "WeaponSystems") as IEnumerable);
            }
            foreach (var f in v.Fires)
            {
                bool a = id != null && f.Ids.Contains(id) && (f.Pin == null ? pp == null : pp != null && ReferenceEquals(pp.Ws, f.Pin.Ws));
                if (a == f.Active) continue;
                f.Active = a;
                PaintFire(f);
            }
        }

        void FireNow(WeaponsView v, string id)
        {
            var cmd = R.P(WeaponEntryFor(v, id), "Command");
            if (cmd != null) OurFireExecute(cmd);
        }

        void BuildDetail(WeaponsView v, GroupRow gr)
        {
            gr.DetailBuilt = true;
            bool pick = gr.Ammo.Count > 1 && gr.Ls.Count > 1;   // choose the active ammunition: the launchers are listed under it
            if (pick) { gr.ActiveAmmo = RememberedActive(v, gr) ?? DefaultActive(gr); OrderFireIds(v, gr); }
            if (gr.Ammo.Count > 1) foreach (var id in gr.Ammo) gr.Detail.Children.Add(AmmoCard(v, gr, id));
            if (gr.Ls.Count < 2) return;
            var names = new Dictionary<string, int>();
            foreach (var l in gr.Ls)
            {
                var m = new MemberRow { L = l, Chips = new ChipUI[5] };
                // label | state (all the room up to the stock: the game's states can be long) | stock | chips
                var g = MemberColumns(v);
                g.MinHeight = 24f;
                var label = Cap(string.IsNullOrEmpty(l.Loc) ? l.Name : l.Loc);
                int k; names[label] = names.TryGetValue(label, out k) ? k + 1 : 1;
                int same = 0; foreach (var x in gr.Ls) if (Cap(string.IsNullOrEmpty(x.Loc) ? x.Name : x.Loc) == label) same++;
                if (same > 1) label += " #" + names[label];
                var lab = new StackPanel { Orientation = Orientation.Horizontal };
                lab.Children.Add(T(label, WC.Sub, 12f));
                m.Fc = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8f, 0f, 0f, 0f) };
                lab.Children.Add(m.Fc);
                var nb = new Border { Child = lab, BorderBrush = WC.B(WC.Badge), BorderThickness = new Thickness(2f, 0f, 0f, 0f),
                                      Padding = new Thickness(6f, 0f, 0f, 0f), Margin = new Thickness(8f, 0f, 0f, 0f) };
                nb.Background = WC.Clear; GunTip(nb, () => l.Ws);
                At(g, nb, 0);
                if (_samButton != null && _samButton.Value && CanWarm(l.Ws))
                {
                    var wb = WarmButton(v, l.Ws);
                    wb.HorizontalAlignment = HorizontalAlignment.Left; wb.VerticalAlignment = VerticalAlignment.Center;
                    wb.Margin = new Thickness(-20f, 0f, 0f, 0f);   // in the chevron's column, left of the member rows
                    At(g, wb, 0);
                }
                // state: wraps to a second line when long, centred
                var st = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8f, 2f, 6f, 2f), Background = WC.Clear };
                m.Dot = new Ellipse { Width = 6f, Height = 6f, Margin = new Thickness(0f, 0f, 5f, 0f), VerticalAlignment = VerticalAlignment.Center };
                m.State = T("", WC.Ok, 12f); m.State.TextTrimming = TextTrimming.CharacterEllipsis;   // one line: the row keeps its height
                st.Children.Add(Centred(m.Dot, m.State));
                FitWidth(st, m.State);
                At(g, st, 1);
                m.Stock = MakeStock(12f, WC.Sub);
                At(g, m.Stock.P, 2);
                m.G = g;
                m.Ids = pick ? new List<string>(l.Ammo.Contains(gr.ActiveAmmo) ? new[] { gr.ActiveAmmo } : l.Ammo.ToArray()) : l.Ammo;
                At(g, Controls(v, new List<Launcher> { l }, m.Ids, true, true, l), 3);
                if (pick && v.Ctrls.Count > 0) v.Ctrls[v.Ctrls.Count - 1].Ammo = new List<string>(l.Ammo);   // Stop ends the launcher's engagements with any of its ammunition
                for (int i = 0; i < 5; i++)
                {
                    var c = MakeChip(10f, Domains[i]);
                    int d = Domains[i];
                    var lm = l;
                    Click(c.G, () => ClickOne(v, lm, d));
                    Rmb(c.G, () => { if (State(v.Unit, lm, d) != AwcPlugin.Chip.None && !Offline(lm.Ws)) { ResetToDefault(v.Unit, new List<KeyValuePair<Launcher, int>> { new KeyValuePair<Launcher, int>(lm, d) }); Refresh(v, false); } });
                    m.Chips[i] = c;
                    ChipVisible(v, c.G, i);
                    At(g, c.G, 4 + i);
                }
                gr.Members.Add(m);
                if (!pick) gr.Detail.Children.Add(g);
            }
            if (pick) LayoutDetail(gr);
        }

        // the choice of the active ammunition is kept for the unit while the game runs (not in the saves)
        static readonly ConditionalWeakTable<object, Dictionary<string, string>> ActiveMemory = new ConditionalWeakTable<object, Dictionary<string, string>>();

        static string RememberedActive(WeaponsView v, GroupRow gr)
        {
            Dictionary<string, string> d; string a;
            return v.Unit != null && ActiveMemory.TryGetValue(v.Unit, out d) && d.TryGetValue(gr.Key, out a) && gr.Ammo.Contains(a) ? a : null;
        }

        /// <summary>The ammunition a group starts with: the one a launcher holds ready, else one loaded in a launcher, else the first.</summary>
        static string DefaultActive(GroupRow gr)
        {
            foreach (var l in gr.Ls)
            {
                try { var cur = R.S(R.F(R.F(R.F(l.Ws, "_ammoForEngage"), "_ap"), "_ammunitionFileName")); if (cur != null && gr.Ammo.Contains(cur)) return cur; } catch { }
            }
            foreach (var l in gr.Ls)
                foreach (var a in gr.Ammo) { try { if (l.Ammo.Contains(a) && R.I(R.Call(l.Ws, "getLoadedAmmoCount", a)) > 0) return a; } catch { } }
            return gr.Ammo[0];
        }

        /// <summary>The ammunition cards in order; the launchers that can use the active one are under its card, the others (dimmed) at the end.</summary>
        static void LayoutDetail(GroupRow gr)
        {
            gr.Detail.Children.Clear();
            foreach (var c in gr.Cards)
            {
                gr.Detail.Children.Add(c.G);
                if (c.Id != gr.ActiveAmmo) continue;
                foreach (var m in gr.Members) if (m.L.Ammo.Contains(c.Id)) { m.G.Opacity = 1f; gr.Detail.Children.Add(m.G); }
            }
            foreach (var m in gr.Members) if (!m.L.Ammo.Contains(gr.ActiveAmmo)) { m.G.Opacity = 0.5f; gr.Detail.Children.Add(m.G); }
        }

        /// <summary>The group's own Fire uses the chosen ammunition: it goes first (not chosen yet: the one the launchers hold ready, else the first).</summary>
        static void OrderFireIds(WeaponsView v, GroupRow gr)
        {
            if (gr.FireIds == null || gr.FireIds.Count < 2) return;
            var a = gr.ActiveAmmo ?? RememberedActive(v, gr) ?? DefaultActive(gr);
            if (a != null && gr.FireIds.Remove(a)) gr.FireIds.Insert(0, a);
        }

        void SetActive(WeaponsView v, GroupRow gr, string id)
        {
            if (gr.ActiveAmmo == id) return;
            gr.ActiveAmmo = id;
            OrderFireIds(v, gr);
            if (v.Unit != null) ActiveMemory.GetOrCreateValue(v.Unit)[gr.Key] = id;
            foreach (var m in gr.Members)
            {
                m.Ids.Clear();
                if (m.L.Ammo.Contains(id)) m.Ids.Add(id); else m.Ids.AddRange(m.L.Ammo);
            }
            foreach (var c in gr.Cards) PaintCard(c, c.Id == id);
            LayoutDetail(gr);
            Refresh(v, true);
        }

        static void PaintCard(AmmoCardUI c, bool on)
        {
            c.B.BorderBrush = WC.B(on ? WC.Engage : WC.Line);
            c.B.Background = WC.B(on ? Color.FromRgb(28, 38, 46) : WC.Ammo);
            c.Dot.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        }

        /// <summary>One of several ammunition types of a group: its line in a frame, its stock, its fire button (in the control block).</summary>
        UIElement AmmoCard(WeaponsView v, GroupRow gr, string id)
        {
            var g = MemberColumns(v);
            g.MinHeight = 28f;
            var line = AmmoLine(v, id, 12f);
            bool pick = gr.Ammo.Count > 1 && gr.Ls.Count > 1;
            AmmoCardUI cardUi = null;
            UIElement inner = line;
            if (pick)
            {
                // the selector of the active ammunition before the name
                var rg = new Grid();
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                var ring = new Border { Width = 16f, Height = 16f, CornerRadius = new CornerRadius(8f), BorderBrush = WC.B(WC.Engage), BorderThickness = new Thickness(1.5f),
                                        Background = WC.Clear, Margin = new Thickness(0f, 0f, 8f, 0f), VerticalAlignment = VerticalAlignment.Center };
                var dot = new Ellipse { Width = 8f, Height = 8f, Fill = WC.B(WC.Engage), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                ring.Child = dot;
                SetTip(ring, Loc.T("ammo.activeTip"));
                rg.Children.Add(ring);
                Grid.SetColumn((UIElement)line, 1); rg.Children.Add((UIElement)line);
                inner = rg;
                cardUi = new AmmoCardUI { Id = id, Dot = dot };
                Click(ring, () => SetActive(v, gr, id));
            }
            var b = new Border { Child = inner, Background = WC.B(WC.Ammo), BorderBrush = WC.B(WC.Line), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f),
                                 Padding = new Thickness(8f, 2f, 6f, 2f), Margin = new Thickness(0f, 2f, 8f, 2f), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumnSpan(b, 2);
            g.Children.Add(b);
            if (cardUi != null)
            {
                cardUi.B = b; cardUi.G = g;
                gr.Cards.Add(cardUi);
                Click(b, () => SetActive(v, gr, id));
                PaintCard(cardUi, id == gr.ActiveAmmo);
            }
            var stock = MakeStock(12f, WC.Sub);
            At(g, stock.P, 2);
            gr.AmmoStocks.Add(new KeyValuePair<string, StockUI>(id, stock));
            var scope = gr.Ls.FindAll(x => x.Ammo.Contains(id));
            At(g, Controls(v, scope, new List<string> { id }, true, true, scope.Count == 1 ? scope[0] : null), 3);   // one launcher: the order is tied to it
            // copies of the group's switches (they switch the whole group), for the domains this ammunition can engage
            var ac = new AmmoChipsUI { Id = id, Chips = new ChipUI[5] };
            foreach (var l in scope) { int ix = l.Ammo.IndexOf(id); if (ix >= 0 && ix < l.AmmoDom.Length) ac.Dom |= l.AmmoDom[ix]; }
            for (int i = 0; i < 5; i++)
            {
                var c = MakeChip(10f, Domains[i]);
                int d = Domains[i];
                Click(c.G, () => { if ((ac.Dom & d) != 0) ClickGroup(v, gr, d); });
                Rmb(c.G, () => { if ((ac.Dom & d) != 0) ResetGroup(v, gr, d); });
                ac.Chips[i] = c;
                ChipVisible(v, c.G, i);
                At(g, c.G, 4 + i);
            }
            gr.AmmoChips.Add(ac);
            return g;
        }

        /// <summary>What a weapon system is called in counts: turret (gun), mount (CIWS, torpedo), launcher (the rest).</summary>
        static string Noun(Launcher l)
        {
            switch (R.S(R.F(l.Ws, "_weaponType")))
            {
                case "Gun": return "turret";
                case "CIWS": return "mount";
                case "Torpedo": return "mount";
                default: return "launcher";
            }
        }

        static string Cap(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        static object MuseumWeapon(string id)
        {
            try
            {
                var edm = GameAssemblyStatic().GetType("SeaPower.EncyclopedicDataManager");
                var inst = edm == null ? null : edm.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.FlattenHierarchy).GetValue(null, null);
                var list = R.P(inst, "WeaponMuseumEntries") as IEnumerable;
                if (list != null) foreach (var e in list) if (R.S(R.P(e, "IniRef")) == id) return e;
            }
            catch { }
            return null;
        }

        static System.Reflection.Assembly GameAssemblyStatic() { return _tObjectBase == null ? null : _tObjectBase.Assembly; }

        /// <summary>The game's guidance name (parts joined by ", "): when the whole text is longer than 15 characters each part is shown as the short form of the language
        /// (lang file, keys guid.&lt;GuidanceType&gt;: SARH, ПАРГСН ...); an empty / missing entry keeps the game's name. The full name is in the tooltip.</summary>
        static string ShortGuidance(string g, object mw)
        {
            var names = new List<string>();
            var prim = R.P(mw, "GuidanceType"); if (prim != null) names.Add(prim.ToString());
            var sec = R.P(mw, "SecondaryPassiveRadarGuidanceType");
            if (sec != null && sec.ToString() != "None") names.Add("HomeOnJam");
            var texts = g.Split(new[] { ", " }, StringSplitOptions.None);
            if (texts.Length != names.Count) return g;
            if (g.Length <= 15) return g;   // the whole text counts: a second type (Home on Jam) makes it long
            for (int k = 0; k < texts.Length; k++) texts[k] = Loc.Or("guid." + names[k], texts[k]);
            return string.Join(", ", texts);
        }

        /// <summary>The characteristics shown in a line: (text, tooltip). An EMPTY text = the value lives in the tooltip only, the line
        /// does not show it. The shell's own accuracy goes last: briefly "Accuracy: 25 m", its description follows on the next lines
        /// of the tooltip.</summary>
        static List<KeyValuePair<string, string>> Specs(object ap, object mw, string id)
        {
            var parts = new List<KeyValuePair<string, string>>();
            var g = R.S(R.P(mw, "GuidanceTypeText"));
            if (!string.IsNullOrEmpty(g) && g != "None") parts.Add(new KeyValuePair<string, string>(ShortGuidance(g, mw), Loc.F("spec.guidance", g)));   // the full name is in the tooltip
            float min = R.Fl(R.P(R.P(mw, "MinLaunchRange"), "InNauticalMiles")), max = R.Fl(R.P(R.P(mw, "MaxLaunchRange"), "InNauticalMiles"));
            if (max > 0f && !float.IsNaN(max))
            {
                bool hasMin = min > 0.01f && !float.IsNaN(min);
                parts.Add(new KeyValuePair<string, string>((hasMin ? Num(min) + "–" : Loc.T("spec.upTo") + " ") + Num(max) + " " + Loc.T("spec.nm"),
                                                           Loc.F("spec.range", (hasMin ? Num(min) + "–" : "") + Num(max))));
            }
            var type = R.S(R.F(ap, "_type"));
            float kt = R.Fl(R.F(ap, "_maxVelocityInKnots"));
            if (kt > 0f && type != "Projectile") parts.Add(new KeyValuePair<string, string>(Num(kt) + " " + Loc.T("spec.kt"), Loc.F("spec.speed", Num(kt))));
            else if (type == "Projectile")
            {
                // a shell has no Guidance MaxVelocity (that ini section is for missiles): its speed is the muzzle velocity, in m/s as the game
                // stores it - the hint only, not on the line (the chips of a shell stay short: the range and the warhead power)
                float mv = R.Fl(R.F(ap, "_muzzleVelocityInMeterPerSecond"));
                if (mv > 0f) parts.Add(new KeyValuePair<string, string>("", Loc.F("spec.speedGun", Num(mv))));
            }
            float wh = ShellPowerShown(ap, id);
            if (wh > 0f) parts.Add(new KeyValuePair<string, string>(Loc.T("spec.pwr") + " " + Num(wh), Loc.F("spec.warhead", Num(wh))));
            // the shell's own accuracy goes last (after the warhead power), briefly "Accuracy: 25 m"; the tooltip adds the description on the
            // following lines. It is separate from the director's aiming error (the gun's hint), and the value shown is the one in effect:
            // the ammunition table's one while Custom accuracy is on (the hint follows the setting, not the older value of the already loaded
            // shells). Like the muzzle velocity: the hint only, not on the line.
            if (type == "Projectile")
            {
                float cep = ShellCepShown(ap, id);
                if (cep > 0f) parts.Add(new KeyValuePair<string, string>("", Loc.F("spec.accShort", Num(cep)) + "\n" + Loc.T("spec.acc")));
            }
            return parts;
        }

        /// <summary>The shell's accuracy in metres as it is in effect now: the ammunition table's value while Custom accuracy is on, otherwise
        /// the game's own value divided by the shell accuracy multiplier (as the ammunition's constructor does it). The already loaded
        /// ammunition can carry an older value - it takes the new one on the next load - the hint follows the setting instead.</summary>
        static float ShellCepShown(object ap, string id)
        {
            try
            {
                var a = Active;
                if (a != null && a._ammoFixAcc != null && a._ammoFixAcc.Value)
                {
                    float v = AmmoEffective(id, 0);
                    if (!float.IsNaN(v)) return v;   // the table's value applies as it is
                }
                float inst = R.Fl(R.F(ap, "_circularErrorProbable")) * UnityToM;
                float m = a == null || a._accuracyMult == null ? 1f : a._accuracyMult.Value;
                if (m <= 0.0001f || Math.Abs(m - 1f) < 1e-4f) return inst;
                float game = AmmoGameValues(id).Cep;
                return float.IsNaN(game) ? inst : game / m;   // the constructor has divided the game's own value by the multiplier
            }
            catch { return R.Fl(R.F(ap, "_circularErrorProbable")) * UnityToM; }
        }

        /// <summary>The warhead power as it is in effect now: the ammunition table's value while Custom power is on, otherwise the loaded
        /// ammunition's own - like ShellCepShown, the hint follows the setting, not the older value of the already loaded shells.</summary>
        static float ShellPowerShown(object ap, string id)
        {
            try
            {
                var a = Active;
                if (a != null && a._ammoFixPower != null && a._ammoFixPower.Value)
                {
                    float v = AmmoEffective(id, 1);
                    if (!float.IsNaN(v)) return v;   // the table's value applies as it is
                }
            }
            catch { }
            return R.Fl(R.F(ap, "_warheadPower"));
        }

        static string Num(float f)
        {
            return f >= 100f ? f.ToString("0", CultureInfo.InvariantCulture) : f >= 10f ? f.ToString("0.#", CultureInfo.InvariantCulture) : f.ToString("0.##", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ state

        /// <summary>Not a gun and nothing left in it (rails and magazine): the game sets _isEmpty only for guns, chaff and hardpoints.</summary>
        static bool NoAmmo(Launcher l)
        {
            return l != null && !IsGun(l) && Stock(new List<Launcher> { l }) == 0;
        }

        static int Cat(object ws, Launcher l = null)
        {
            if (R.B(R.Rv(R.P(ws, "Inoperable")))) return 3;
            if (R.B(R.F(ws, "_isOffline")) || R.B(R.F(ws, "_isEmpty"))) return 4;
            if (NoAmmo(l) && !R.B(R.F(ws, "_executingEngageTask"))) return 4;
            if (PinWait(ws) != null || OrientWait(ws) != null) return 5;
            if (R.B(R.F(ws, "_isReloading")) || R.Fl(R.F(ws, "_remainingReloadTime")) > 0f) return 2;
            if (SamBusy(ws)) return 2;
            if (l == null || NeedsSensors(l))
            {
                if (SensorsLost(ws) || SearchLost(ws) != null) return 7;
                if (SensorsOff(ws)) return 6;
            }
            if (R.B(R.F(ws, "_executingEngageTask")) || R.B(R.F(ws, "_isAutoEngaging"))) return 1;
            return 0;
        }

        // ---- the shared weapon status (Rgreat.Hub.StatusHub, StatusHub.cs is the same file in the mods that show it): the categories above
        // ARE the protocol's numbers (0 ready ... 7 sensors lost); the Damage Model asks them for the game's bottom panel and its tooltips.

        /// <summary>The hub's palette: CatColor of every category, 0xAARRGGBB; the hub's PartlyDamaged (a group with some damaged systems) gets the amber.</summary>
        internal static uint[] StatusPalette()
        {
            var p = new uint[Rgreat.Hub.StatusHub.Count];
            for (int c = 0; c < p.Length; c++)
            {
                var k = c < NCat ? CatColor(c) : WC.Amber;
                p[c] = ((uint)k.A << 24) | ((uint)k.R << 16) | ((uint)k.G << 8) | k.B;
            }
            return p;
        }

        static float _statusOrientAt;
        static object _statusOrientUnit;

        /// <summary>The launcher of a weapon system as the tab knows it; null for one the tab does not list.</summary>
        static Launcher StatusLauncher(object sys)
        {
            var unit = R.F(sys, "_baseObject");
            if (unit == null) return null;
            foreach (var l in CachedLaunchers(unit, W(unit))) if (ReferenceEquals(l.Ws, sys)) return l;
            return null;
        }

        /// <summary>The hub asks the category of a system: a launcher of the tab - Cat (its queues, warm-up, magazines, directors); anything else
        /// (a sensor, chaff, a hardpoint) - the game's own state, so this mod alone covers every line. The player's waiting orders are refreshed
        /// for the unit at most every 0.3 s here too: the tab does it only while it is shown.</summary>
        internal static int StatusCategory(object sys)
        {
            if (!Enabled || sys == null) return -1;
            var l = StatusLauncher(sys);
            int c;
            if (l == null) c = Rgreat.Hub.StatusHub.GameCategory(sys);
            else
            {
                var unit = R.F(sys, "_baseObject");
                float now = UnityEngine.Time.unscaledTime;
                if (!ReferenceEquals(unit, _statusOrientUnit) || now >= _statusOrientAt)
                {
                    _statusOrientUnit = unit; _statusOrientAt = now + 0.3f;
                    OrientPrepare(unit);
                }
                c = Cat(sys, l);
            }
            _stSys = sys; _stFrame = UnityEngine.Time.frameCount; _stCat = c; _stL = l;
            return c;
        }

        // the last answer to the hub: its text right after (StatusHub.Line asks the category, then the text) needs no second lookup and Cat
        static object _stSys; static int _stFrame = -1, _stCat; static Launcher _stL;

        /// <summary>The tab's own text of the state (queued, waiting for a channel, warming up, empty) with the target as in the tab's tooltip
        /// ("state → target"); null for a system the tab does not list (the game's text stays).</summary>
        internal static string StatusText(object sys)
        {
            if (!Enabled || sys == null) return null;
            bool same = ReferenceEquals(sys, _stSys) && _stFrame == UnityEngine.Time.frameCount;
            var l = same ? _stL : StatusLauncher(sys);
            if (l == null) return null;
            string st, tgt;
            StatusParts(sys, same ? _stCat : StatusCategory(sys), out st, out tgt, l);
            return string.IsNullOrEmpty(tgt) ? st : st + " → " + tgt;
        }

        const int NCat = 8;
        static readonly string[] CatKeys = { "ready", "engaging", "reload", "damaged", "off", "waiting", "sensorsOff", "sensorBad" };
        static string CatName(int c) { return Loc.T("cat." + CatKeys[c]); }
        /// <summary>The colour of a status: its category's, "Target too close" in amber (a warning, not "Ready").</summary>
        static Color StColor(int c, string st) { return st != null && st == Loc.T("st.tooClose") ? WC.Amber : CatColor(c); }
        /// <summary>The explanation of "Target too close" of this launcher (null when it does not show it).</summary>
        static string TooCloseTip(object ws) { TcNote n; return ws != null && _tooClose.TryGetValue(ws, out n) && n.Text != null ? n.Tip : null; }
        static Color CatColor(int c) { return c == 0 ? WC.Ok : c == 1 ? WC.Engage : c == 2 ? WC.Amber : c == 3 || c == 7 ? WC.Red : c == 5 ? WC.Amber : WC.Grey; }

        /// <summary>No director of the launcher can work: all switched off (the game's status "Sensors Offline": WeaponSystem.GetStatus,
        /// it has directors, none IsOn) or the ones that are on are destroyed (Inoperable).</summary>
        // ---- the state of a launcher's directors: by events (the game's own ReactiveProperty IsOn / Inoperable of each director), not by a timer
        static int _sensEpoch;
        sealed class BoolObs : IObserver<bool>
        {
            public void OnNext(bool v) { _sensEpoch++; }
            public void OnError(Exception e) { }
            public void OnCompleted() { }
        }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> _watched = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();

        sealed class WsCache { public int Epoch = -1; public bool Watched, Poll, Lost, Off, NeedKnown, Needs; public string SearchDown; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, WsCache> _wsCache = new System.Runtime.CompilerServices.ConditionalWeakTable<object, WsCache>();

        /// <summary>The first time a launcher is seen, its directors' IsOn / Inoperable are subscribed to: a change counts the epoch up.</summary>
        static bool WatchSensors(object ws)
        {
            bool ok = true;
            var sens0 = R.F(R.F(ws, "_vwp"), "_associatedSensors") as IList;
            if (sens0 == null) return false;
            var sens = new List<object>(); foreach (var x in sens0) sens.Add(x);
            var srch = R.F(R.F(ws, "_vwp"), "_associatedSearchSensors") as IList;   // the search sensors the launcher's guidance needs to see the target (Require vision to engage)
            if (srch != null) foreach (var x in srch) sens.Add(x);
            foreach (var x in sens)
            {
                if (x == null) continue;
                object dummy;
                if (_watched.TryGetValue(x, out dummy)) continue;
                _watched.Add(x, x);
                try
                {
                    var a = R.P(x, "IsOn") as IObservable<bool>; if (a != null) a.Subscribe(new BoolObs()); else ok = false;
                    var b = R.P(x, "Inoperable") as IObservable<bool>; if (b != null) b.Subscribe(new BoolObs()); else ok = false;
                }
                catch (Exception e) { ok = false; Trace("sensor watch: " + e.Message); }
            }
            return ok;
        }

        static WsCache WsState(object ws)
        {
            var c = _wsCache.GetOrCreateValue(ws);
            if (!c.Watched) { c.Watched = true; c.Poll = !WatchSensors(ws); }   // Poll: the state could not be subscribed to - looked at on every call
            if (c.Poll || c.Epoch != _sensEpoch)
            {
                c.Epoch = _sensEpoch;
                c.Lost = SensorsLostRaw(ws);
                c.Off = SensorsOffRaw(ws);
                c.SearchDown = SearchSensorsDownRaw(ws);
            }
            return c;
        }

        /// <summary>Whether the launcher cannot use its ammunition without a working director, by the game's own rule (ObjectBase.DoesEngageRequiresSensor: a projectile,
        /// semi-active radar homing or radio command ammunition). Decided once per launcher and kept. A gun is not one: with no working director it aims on local
        /// control (FireControlMode.Manual). Everything else that needs no director (RBU, bombs, depth charges, torpedoes, fire-and-forget missiles) shows no sensor status.</summary>
        static bool NeedsSensors(Launcher l)
        {
            var c = _wsCache.GetOrCreateValue(l.Ws);
            if (c.NeedKnown) return c.Needs;
            bool needs = true;
            try
            {
                if (R.S(R.F(l.Ws, "_weaponType")) == "Gun") needs = false;
                else if (l.Ammo.Count > 0)
                {
                    var unit = R.F(l.Ws, "_baseObject");
                    needs = false;
                    for (int i = 0; i < l.Ammo.Count && !needs; i++)
                    {
                        var ap = R.F(R.Call(unit, "getAmmunitionByName", l.Ammo[i]), "_ap"); if (ap == null) continue;
                        if (R.B(R.Call(unit, "DoesEngageRequiresSensor", ap, null))) needs = true;
                        else foreach (var f in new[] { "_vesselAttackGuidanceType", "_landAttackGuidanceType" })
                            if (R.S(R.F(ap, f)) == "SemiActiveRadarHoming") needs = true;
                    }
                }
            }
            catch (Exception e) { needs = true; Trace("needs sensors: " + e.Message); }
            c.NeedKnown = true; c.Needs = needs;
            return needs;
        }

        static bool SensorsLost(object ws) { return WsState(ws).Lost; }

        /// <summary>The launcher's search sensors (VesselWeaponParameters._associatedSearchSensors) are all Inoperable and the game's option Require vision to engage is
        /// "Associated sensors": the game then cancels every engagement of a radio command / semi-active guided missile from it (WeaponSystem.IsVisionRequirementMet; only
        /// another unit's radar could still see for it). Their names, or null.</summary>
        static string SearchLost(object ws) { var d = WsState(ws).SearchDown; return d != null && VisionMode() == 2 ? d : null; }

        static System.Reflection.PropertyInfo _piOptInst, _piVision;
        /// <summary>The game's option Require vision to engage: 0 None, 1 Any sensor, 2 Associated sensors (-1 unknown).</summary>
        internal static int VisionModeOf() { return VisionMode(); }
        static int VisionMode()
        {
            try
            {
                if (_piOptInst == null)
                {
                    var t = _tObjectBase.Assembly.GetType("SeaPower.OptionsManager");
                    _piOptInst = t.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.FlattenHierarchy);
                    _piVision = t.GetProperty("RequireVisionToEngage");
                }
                var o = _piOptInst.GetValue(null, null);
                return o == null || _piVision == null ? -1 : Convert.ToInt32(_piVision.GetValue(o, null));
            }
            catch { return -1; }
        }

        static string SearchSensorsDownRaw(object ws)
        {
            var srch = R.F(R.F(ws, "_vwp"), "_associatedSearchSensors") as IList;
            if (srch == null || srch.Count == 0) return null;
            var names = new List<string>();
            foreach (var x in srch)
            {
                if (x == null) continue;
                if (!R.B(R.Rv(R.P(x, "Inoperable")))) return null;
                string n = R.S(R.Rv(R.P(x, "DisplayName"))) ?? R.S(R.F(x, "_systemName"));
                if (n != null && !names.Contains(n)) names.Add(n);
            }
            return names.Count == 0 ? "?" : string.Join(", ", names.ToArray());
        }
        static bool SensorsOff(object ws) { return WsState(ws).Off; }

        static bool SensorsOffRaw(object ws)
        {
            var sens = R.F(R.F(ws, "_vwp"), "_associatedSensors") as IList;
            if (sens == null || sens.Count == 0) return false;
            foreach (var x in sens) if (x != null && R.B(R.Rv(R.P(x, "IsOn"))) && !R.B(R.Rv(R.P(x, "Inoperable")))) return false;
            return true;
        }

        /// <summary>Every director of the launcher is Inoperable (the game's own status still says "Ready" then, but HasFreeGuidingSensors
        /// skips an Inoperable sensor, so the launcher cannot fire).</summary>
        static bool SensorsLostRaw(object ws)
        {
            var sens = R.F(R.F(ws, "_vwp"), "_associatedSensors") as IList;
            if (sens == null || sens.Count == 0) return false;
            foreach (var x in sens) if (x != null && !R.B(R.Rv(R.P(x, "Inoperable")))) return false;
            return true;
        }

        // ---- the player's orders that wait for the crew: found once per refresh of the unit's tab, not per launcher
        public sealed class OrientRec { public object Target, Task, Pin; public string Ammo; public int Pct; }   // Pct -1: the ship's own sensors do not hold the target yet
        static readonly List<OrientRec> _orders = new List<OrientRec>();
        static object _ordersUnit;

        /// <summary>The unit's non-automatic engage tasks whose target the unit has not "processed" (AI.IsProcessedForEngagement: the game's reaction time,
        /// orient phase). Pct: how far the assessment is, -1 when it has not begun (the unit's own sensors do not hold the target).</summary>
        static void OrientPrepare(object unit)
        {
            _orders.Clear(); _ordersUnit = unit;
            try
            {
                var tasks = R.F(unit, "_currentEngageTasks") as IList;
                if (tasks == null || tasks.Count == 0) return;
                var ai = R.F(unit, "_ai");
                if (ai == null) return;
                IList list = null;
                foreach (var t in tasks)
                {
                    var tgt = t == null ? null : R.F(t, "_targetObject");
                    if (tgt == null || R.B(R.Call(unit, "IsAutomaticEngagement", t)) || R.B(R.Call(ai, "IsProcessedForEngagement", tgt))) continue;
                    var rec = new OrientRec { Target = tgt, Task = t, Pin = PinOf(t), Ammo = R.S(R.F(t, "_ammoId")), Pct = -1 };
                    if (list == null) list = R.F(ai, "_objectsBeingProcessed") as IList;
                    if (list != null)
                        foreach (var e in list)
                        {
                            if (e == null || !ReferenceEquals(R.F(e, "Item1"), tgt)) continue;
                            double start = Convert.ToDouble(R.F(e, "Item2"));
                            float cost = R.Fl(R.Call(ai, "GetOrientCost", tgt));
                            rec.Pct = R.B(R.Call(ai, "IsOrientQueued", tgt)) || cost <= 0f ? 0 : Math.Max(0, Math.Min(99, (int)((MissionTime() - start) / cost * 100.0)));
                            break;
                        }
                    _orders.Add(rec);
                }
            }
            catch (Exception e) { Trace("orient wait: " + e.Message); }
        }

        /// <summary>The waiting order of this launcher's ammunition (null when none).</summary>
        static OrientRec OrientWait(object ws)
        {
            if (_orders.Count == 0) return null;
            try
            {
                if (!ReferenceEquals(R.F(ws, "_baseObject"), _ordersUnit) || R.B(R.F(ws, "_executingEngageTask"))) return null;
                foreach (var r in _orders)
                {
                    if (r.Pin != null && !ReferenceEquals(r.Pin, ws)) continue;
                    if (Loaded(ws, new List<string> { r.Ammo }) > 0 || R.I(R.Call(ws, "getMagazineAmmoCount", r.Ammo)) > 0) return r;
                }
            }
            catch { }
            return null;
        }

        static int Loaded(object ws, List<string> ammo)
        {
            int n = 0;
            foreach (var a in ammo) { try { n += R.I(R.Call(ws, "getLoadedAmmoCount", a)); } catch { } }
            return n;
        }

        static readonly List<string> _noAmmo = new List<string>(), _oneAmmo = new List<string> { "" };   // scratch lists of Stock / StockMax (used at once, never kept)
        static List<string> AmmoOf(Launcher l, string only)
        {
            if (only == null) return l.Ammo;
            if (!l.Ammo.Contains(only)) return _noAmmo;
            _oneAmmo[0] = only; return _oneAmmo;
        }

        static int Stock(List<Launcher> ls, string only = null)
        {
            int n = 0;
            List<object> mags = null;
            foreach (var l in ls)
            {
                var ammo = AmmoOf(l, only);
                var mag = R.F(R.F(l.Ws, "_vwp"), "_associatedMagazine");
                // a Gun with a magazine: the rounds in the mount (_sharedLoadedAmmoCount) are part of the magazine's count, not extra.
                // A CIWS (aircraft cannon too) moves them out of the magazine at init (decreaseMagazineAmmoCount) and holds them in _loadedAmmunitionCount: they are extra
                if (mag == null || R.S(R.F(l.Ws, "_weaponType")) != "Gun") n += Loaded(l.Ws, ammo);
                if (mag == null) continue;
                if (mags == null) mags = new List<object>();
                if (mags.Contains(mag)) continue;
                mags.Add(mag);
                foreach (var a in ammo) { try { n += R.I(R.Call(mag, "getAmmunitionCount", a)); } catch { } }
            }
            return n;
        }

        sealed class TitleUI { public TextBlock Tb; public int Section; public List<int> Always = new List<int>(), SamExtra = new List<int>(); }

        /// <summary>The title of a group card (a section): its name, and after it "/" the other purposes of the ammunition of its launchers
        /// ("ANTI-SHIP/ASW": URK-5 hits ships and submarines). What a SAM can also hit ("SAM/ANTI-SHIP") is added only with [UI] SectionTargetTypes.
        /// A torpedo has one purpose. Updated with the option in Refresh (TitleText).</summary>
        TitleUI MakeTitle(WeaponsView v, int section, List<GroupRow> groups)
        {
            var t = new TitleUI { Section = section };
            if (section <= 3)
                foreach (var gr in groups)
                {
                    var l = gr.Ls[0];
                    if (l.AmmoDom == null) continue;
                    foreach (var id in l.Ammo)   // (gr.Ammo is filled when the group row is built, later)
                    {
                        int ix = l.Ammo.IndexOf(id); if (ix < 0 || ix >= l.AmmoDom.Length) continue;
                        int d = l.AmmoDom[ix];
                        bool missile = R.S(R.F(AmmoParams(v, id), "_type")) == "Missile";
                        Action<List<int>, int> add = (lst, k) => { if (!lst.Contains(k)) lst.Add(k); };
                        if ((d & DAir) != 0)
                        {
                            add(t.Always, 0);
                            if (missile) { if ((d & DSur) != 0) add(t.SamExtra, 1); if ((d & DLnd) != 0) add(t.SamExtra, 2); if ((d & DSub) != 0) add(t.SamExtra, 3); }
                        }
                        else if (!missile) { if ((d & DSub) != 0) add(t.Always, 3); else if ((d & DSur) != 0) add(t.Always, 1); else if ((d & DLnd) != 0) add(t.Always, 2); }
                        else { if ((d & DSur) != 0) add(t.Always, 1); if ((d & DLnd) != 0) add(t.Always, 2); if ((d & DSub) != 0) add(t.Always, 3); }
                    }
                }
            t.Tb = T(TitleText(t), WC.Sub, 11.5f, FontWeights.SemiBold);
            v.Titles.Add(t);
            return t;
        }

        static string TitleText(TitleUI t)
        {
            var title = Loc.T("section." + t.Section);
            var a = Active;
            var kinds = new List<int>(t.Always);
            if (a != null && a._secTargets != null && a._secTargets.Value) foreach (var k in t.SamExtra) if (!kinds.Contains(k)) kinds.Add(k);
            kinds.Remove(t.Section);
            kinds.Sort();
            foreach (var k in kinds) title += "/" + Loc.T("section." + k);
            return title;
        }

        static StockUI MakeStock(float size, Color c)
        {
            var u = new StockUI { P = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                                                       Background = WC.Clear } };
            u.Cur = T("", c, size); u.Max = T("", WC.Dim, size);
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            line.Children.Add(u.Cur); line.Children.Add(u.Max);
            u.P.Children.Add(line);
            u.RailLab = T("", WC.Dim, 10f); u.RailCur = T("", c, 10f); u.RailMax = T("", WC.Dim, 10f);
            u.Rail = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0f, 3f, 0f, 0f), Visibility = Visibility.Collapsed };
            u.Rail.Children.Add(u.RailLab); u.Rail.Children.Add(u.RailCur); u.Rail.Children.Add(u.RailMax);
            u.P.Children.Add(u.Rail);
            u.Cur.Tag = c;
            return u;
        }

        /// <summary>"current/max", the current coloured by what is left (more than half green, more than a quarter amber, else red); a single plain number for gun mounts holding fewer than 10.</summary>
        static void SetStock(StockUI u, int cur, int max, bool plain)
        {
            if ((plain && max < 10) || max <= 0) { SetText(u.Cur, Fmt(cur), u.Cur.Tag is Color ? (Color)u.Cur.Tag : WC.Text); if (u.Max.Text != "") u.Max.Text = ""; return; }
            if (cur > max) max = cur;
            var mx = "/" + Fmt(max);
            if (u.Max.Text != mx) u.Max.Text = mx;
            float r = cur / (float)max;
            SetText(u.Cur, Fmt(cur), r > 0.5f ? WC.Ok : r > 0.25f ? WC.Amber : WC.Red);
        }

        static bool IsGun(Launcher l) { var t = R.S(R.F(l.Ws, "_weaponType")); return t == "Gun" || t == "CIWS"; }

        /// <summary>The stock at the start: the magazines' initial counts (each once), the launcher's own rounds where it has no magazine.</summary>
        /// <summary>What a launcher holds at most: its own capacity; the game's launchers with none (Mk 141: _maxAmmoCount 0, no reload) hold what their rails do.</summary>
        static int Cap(object ws)
        {
            var vwp = R.F(ws, "_vwp");
            int n = R.I(R.F(vwp, "_maxAmmoCount"));
            // A gun / CIWS without a magazine is refilled to its own rounds (_internalAmmoCount = RoundsLoaded of its ini), not to _maxAmmoCount. A gun pod takes the gun from the
            // game's library (GSh-23L: 10000 rounds) and its own ini sets only RoundsLoaded (250): _maxAmmoCount stays 10000, the capacity is the 250.
            try
            {
                var t = R.S(R.F(ws, "_weaponType"));
                if ((t == "Gun" || t == "CIWS") && R.F(vwp, "_associatedMagazine") == null)
                {
                    int own = R.I(R.F(vwp, "_internalAmmoCount"));
                    if (own > 1) return own;
                }
            }
            catch { }
            if (n > 0) return n;
            try { return Rails(ws).Count; } catch { return 0; }
        }

        static int StockMax(List<Launcher> ls, string only = null)
        {
            int n = 0;
            List<object> mags = null;
            foreach (var l in ls)
            {
                var ammo = AmmoOf(l, only);
                if (ammo.Count == 0) continue;
                var vwp = R.F(l.Ws, "_vwp");
                var mag = R.F(vwp, "_associatedMagazine");
                if (mag == null) { n += Cap(l.Ws); continue; }
                if (mags == null) mags = new List<object>();
                if (mags.Contains(mag)) continue;
                mags.Add(mag);
                var init = R.F(mag, "_initialAmmoCount") as IDictionary;
                if (init != null) foreach (DictionaryEntry kv in init) if (ammo.Contains(R.S(R.F(R.F(kv.Key, "_ap"), "_ammunitionFileName")))) n += R.I(kv.Value);
            }
            return n;
        }

        /// <summary>A target as the player knows it: "Track N" (and its name when identified).</summary>
        static string TrackLabel(object target)
        {
            if (target == null) return null;
            try
            {
                if (R.B(R.P(target, "IsPlayerObject")))
                {
                    // an own unit: its own track number (as the game's messages give it) and name
                    string own = null;
                    try { own = R.S(R.Call(target, "GetMapContactID")); } catch { }
                    var nm = R.S(R.P(target, "DisplayNameShort"));
                    return string.IsNullOrEmpty(own) ? nm : Loc.F("target.track", own, nm);
                }
                var globals = GameAssemblyStatic().GetType("SeaPower.Globals");
                var tf = globals.GetField("_playerTaskforce", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).GetValue(null);
                var veh = R.Call(target, "GetMapVehicle", tf);
                if (veh == null) return Loc.T("target.unknown");
                var id = R.S(R.P(veh, "Id"));
                return R.B(R.Rv(R.P(veh, "Identified"))) ? "Track " + id + " (" + R.S(R.Rv(R.P(target, "Name"))) + ")" : "Track " + id;
            }
            catch { return null; }
        }

        /// <summary>The game's status of a launcher, and its target while it engages one.</summary>
        static string StatusText(object ws, int c)
        {
            string st, tgt;
            StatusParts(ws, c, out st, out tgt);
            return string.IsNullOrEmpty(tgt) ? st : st + " → " + tgt;
        }

        /// <summary>The status ("Reloading: mm:ss" - the game's English text has no word before the time) and the target
        /// (engaging, aiming, reloading between shots of a salvo; null without one).</summary>
        static void StatusParts(object ws, int c, out string st, out string tgt, Launcher l = null)
        {
            st = null; tgt = null;
            if (c == 5)
            {
                // an order for this launcher's ammunition waits for the crew: it has not assessed the target yet
                var ow = OrientWait(ws);
                if (ow != null) { st = ow.Pct < 0 ? Loc.T("st.waitSensor") : Loc.F("st.assessing", ow.Pct); tgt = TrackLabel(ow.Target); return; }
                // a task of this launcher waits: for the launcher, or for a fire-control channel
                var pw = PinWait(ws);
                st = pw.Wait == 1 ? Loc.T("st.queued") : Loc.T("st.waitFcr");
                tgt = TrackLabel(pw.Target);
                return;
            }
            try { st = R.S(R.Call(ws, "GetStatus")); } catch { }
            st = string.IsNullOrEmpty(st) ? Cap(CatName(c)) : st;
            if (st.IndexOf("/10000)", StringComparison.Ordinal) > 0) st = System.Text.RegularExpressions.Regex.Replace(st, @"\((\d+)/10000\)", "($1)");   // the game's default capacity of a mount that has none of its own
            if (c == 2 && st.Length > 0 && !char.IsLetter(st[0])) st = Loc.F("st.reloading", st);
            if (c == 0 || c == 2) { var sx = SamStatus(ws); if (sx != null) st = sx; }
            if (c == 0 && l != null) { object tt; var tc = TooCloseNote(ws, l, out tt); if (tc != null) { st = tc; tgt = TrackLabel(tt); return; } }
            // the game adds the loaded count " (ready/max)" to "Ready" and "Reloading" only, not to "Engaging": a weapon with a turret/rails store (a gun with a magazine, a launcher) shows it while it fires too
            if (c == 1) { var ra = ReadyAmmo(ws); if (ra != null && !System.Text.RegularExpressions.Regex.IsMatch(st, @"\(\d+/\d+\)\s*$")) st += ra; }
            if (c == 7) { var sl = SensorsLost(ws) ? null : SearchLost(ws); st = sl != null ? Loc.F("st.searchLost", sl) : Loc.T("st.sensorsLost"); }
            // the game's status of a launcher whose directors are all off is "Sensors Offline", also for one that needs none (a gun, RBU, bombs): not shown for it
            if ((c == 0 || c == 1) && l != null && WsState(ws).Off && !NeedsSensors(l)) { st = Cap(CatName(c)); if (c == 0) { try { st += R.S(R.Call(ws, "GetLoadedAmmoSuffix")); } catch { } } }
            // not a gun, nothing left (rails and magazine): the game keeps saying "Ready" / "Reloading" for such a launcher
            if (c == 4 && l != null && !R.B(R.F(ws, "_isOffline")) && !R.B(R.F(ws, "_isEmpty")) && NoAmmo(l)) st = Loc.T("st.empty");   // the game says "Ready" for a launcher whose rails are empty (it loads them at the next order)
            if (c != 3 && c != 4)
            {
                var t = R.F(ws, "_targetObject");
                bool busy = R.B(R.F(ws, "_executingEngageTask")) || R.B(R.F(ws, "_isAutoEngaging")) || R.F(ws, "_takenEngageTask") != null;
                if (t == null && R.Is(ws, _tCiws) && R.B(R.F(ws, "_isAutoEngaging"))) t = R.F(ws, "_currentClosestTarget");
                if (t != null && busy)
                {
                    tgt = TrackLabel(t);
                }
            }
        }

        // A missile launcher that stays ready while the unit has a target for it: the nearest target the rules let it engage is inside the missile's minimum
        // launch range (AmmunitionParameters._minLaunchRangeInMiles). The game's automatic engagement skips such a target when it is more than 5 nm inside
        // that range (AI: x > 5 nm and x - dist > 5 nm), so no task is made and the ship does not open the range either. Checked once a second per launcher.
        sealed class TcNote { public double At; public string Text, Tip; public object Target; }
        static readonly ConditionalWeakTable<object, TcNote> _tooClose = new ConditionalWeakTable<object, TcNote>();
        const float UnityPerNm = 27.559496f;
        static string TooCloseNote(object ws, Launcher l, out object target)
        {
            target = null;
            try
            {
                if (R.B(R.F(ws, "_executingEngageTask")) || R.F(ws, "_takenEngageTask") != null) return null;
                double now = MissionTime();
                var n = _tooClose.GetOrCreateValue(ws);
                if (now - n.At < 1.0 && now >= n.At) { target = n.Target; return n.Text; }
                n.At = now; n.Text = null; n.Target = null; n.Tip = null;
                var unit = R.F(ws, "_baseObject"); if (unit == null) return null;
                var pt = R.F(R.F(unit, "_ai"), "_possibleTargetsWithPriorities") as IDictionary; if (pt == null || pt.Count == 0) return null;
                var w = W(unit); int s = CurSt(unit);
                var own = ((UnityEngine.Transform)R.P(unit, "transform")).position;
                float bestDist = float.MaxValue, bestMin = 0f; object best = null; bool reachable = false;
                foreach (var key in pt.Keys)
                {
                    if (key == null || R.B(R.P(key, "IsDestroyed"))) continue;
                    int d = TargetDomain(key);
                    if (d == 0 || (l.Domains & d) == 0) continue;
                    int pm2 = Ov(w, s, l.Index, d);
                    if (!EffectiveAt(unit, w, l, d, s) && !((pm2 == 2 || (pm2 == 0 && RulesSd(unit, l, d, s))) && IsThreatFor(unit, key))) continue;   // a self-defence launcher (the player's or the rules'): its threats stay in the note
                    float dist = (((UnityEngine.Transform)R.P(key, "transform")).position - own).magnitude / UnityPerNm;
                    for (int i = 0; i < l.Ammo.Count; i++)
                    {
                        if (i < l.AmmoDom.Length && (l.AmmoDom[i] & d) == 0) continue;
                        var ap = R.F(R.Call(unit, "getAmmunitionByName", l.Ammo[i]), "_ap"); if (ap == null || R.S(R.F(ap, "_type")) != "Missile") continue;
                        float mn = R.Fl(R.F(ap, "_minLaunchRangeInMiles"));
                        if (mn <= 0f || dist >= mn) { reachable = true; continue; }
                        if (dist < bestDist) { bestDist = dist; bestMin = mn; best = key; }
                    }
                }
                if (reachable || bestDist == float.MaxValue) return null;
                n.Text = Loc.T("st.tooClose"); n.Target = best; target = best;
                n.Tip = Loc.F("tip.tooClose", bestDist.ToString("0.#", CultureInfo.InvariantCulture), bestMin.ToString("0.#", CultureInfo.InvariantCulture));   // the game's own wording (ui.ini Weapon_TargetTooClose)
                return n.Text;
            }
            catch { return null; }
        }

        /// <summary>" (ready/max)" of the game's GetLoadedAmmoReadout (what it adds to "Ready" / "Reloading"; null for a weapon that has none).</summary>
        static string ReadyAmmo(object ws)
        {
            try
            {
                var o = R.Call(ws, "GetLoadedAmmoReadout");
                if (o == null) return null;
                var t = o.GetType();
                var f1 = t.GetField("Item1"); var f2 = t.GetField("Item2");
                if (f1 == null || f2 == null) return null;
                return " (" + Convert.ToInt32(f1.GetValue(o), CultureInfo.InvariantCulture) + "/" + Convert.ToInt32(f2.GetValue(o), CultureInfo.InvariantCulture) + ")";
            }
            catch { return null; }
        }

        /// <summary>The text with its timer ("mm:ss") taken out, and the timer in seconds (-1: none).</summary>
        static string NoTimer(string s, out float sec)
        {
            sec = -1f;
            if (string.IsNullOrEmpty(s)) return s;
            var m = System.Text.RegularExpressions.Regex.Match(s, @"(\d+):(\d\d)");
            if (!m.Success) return s;
            sec = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            return s.Substring(0, m.Index) + "#" + s.Substring(m.Index + m.Length);
        }

        /// <summary>"Track 1004 (Name)" → "1004".</summary>
        static string TrackNumber(string tl)
        {
            if (string.IsNullOrEmpty(tl) || !tl.StartsWith("Track ", StringComparison.Ordinal)) return tl;
            var r = tl.Substring(6);
            int sp = r.IndexOf(' ');
            return sp > 0 ? r.Substring(0, sp) : r;
        }

        /// <summary>The status with its target when that fits the text's place in the given lines; else the status alone.</summary>
        sealed class ShownMemo { public string St, Tgt, Result; public int Lines; public float W, Size; public FontWeight Weight; }
        static readonly ConditionalWeakTable<TextBlock, ShownMemo> ShownMemos = new ConditionalWeakTable<TextBlock, ShownMemo>();
        static TextBlock _shOne, _shText;   // the measuring texts, made once (a new native text for every measure of every refresh was the cost)
        internal static int PerfShownMeasure;

        static string Shown(TextBlock t, string st, string tgt, int lines)
        {
            if (string.IsNullOrEmpty(tgt)) return st;
            float w = t.MaxWidth > 0f && !float.IsInfinity(t.MaxWidth) ? t.MaxWidth : t.ActualWidth;   // centred texts: the room they may take
            if (w <= 0f) return st + " → " + tgt;
            // the same status, target, room and font as the last time: the same answer
            ShownMemo me;
            if (!ShownMemos.TryGetValue(t, out me)) { me = new ShownMemo(); ShownMemos.Add(t, me); }
            else if (me.Result != null && me.Lines == lines && me.W == w && me.Size == t.FontSize && me.Weight == t.FontWeight && me.St == st && me.Tgt == tgt) return me.Result;
            var res = ShownMeasure(t, st, tgt, lines, w);
            me.St = st; me.Tgt = tgt; me.Lines = lines; me.W = w; me.Size = t.FontSize; me.Weight = t.FontWeight; me.Result = res;
            return res;
        }

        static string ShownMeasure(TextBlock t, string st, string tgt, int lines, float w)
        {
            PerfShownMeasure++;
            var full = st + " → " + tgt;
            // the whole target, else its number only ("Track 1004 (Name)" → "1004"), else none
            var shortT = TrackNumber(tgt);
            var cands = shortT != tgt ? new[] { full, st + " → " + shortT } : new[] { full };
            try
            {
                var one = _shOne ?? (_shOne = new TextBlock { Text = "Xg" });
                one.FontSize = t.FontSize; one.FontWeight = t.FontWeight; one.FontFamily = t.FontFamily;
                one.Measure(new Size(float.PositiveInfinity, float.PositiveInfinity));
                var m = _shText ?? (_shText = new TextBlock());
                m.FontSize = t.FontSize; m.FontWeight = t.FontWeight; m.FontFamily = t.FontFamily; m.TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap;
                foreach (var c in cands)
                {
                    m.Text = c;
                    m.Measure(new Size(lines > 1 ? w : float.PositiveInfinity, float.PositiveInfinity));
                    bool fits = lines > 1 ? m.DesiredSize.Height <= one.DesiredSize.Height * lines + 0.5f : m.DesiredSize.Width <= w + 0.5f;
                    if (fits) return c;
                }
                return st;
            }
            catch { return full; }
        }

        // ------------------------------------------------------------------ the director a mount fires with
        // While a mount has a target: a gun - the director the game aims it with (WeaponSystemGun.GetFireControlSensor, with
        // GunChannelLimit only one holding the target); a CIWS - FireControl.ResolveBestDirector; a launcher - the director
        // holding its target. A gun / CIWS with directors but none working: "local control". Shown at the weapon's name:
        // the director in blue, local control in orange (amber).

        static Type _tFireControl;

        /// <summary>(name, local) of the director a busy mount fires with; null when it has no target or no director.</summary>
        static KeyValuePair<string, bool>? FcOf(object ws)
        {
            try
            {
                var tgt = R.F(ws, "_targetObject");
                bool busy = R.B(R.F(ws, "_executingEngageTask")) || R.B(R.F(ws, "_isAutoEngaging")) || R.F(ws, "_takenEngageTask") != null;
                if (tgt == null && R.Is(ws, _tCiws) && R.B(R.F(ws, "_isAutoEngaging"))) tgt = R.F(ws, "_currentClosestTarget");
                if (tgt == null || !busy) return null;
                var sens = R.F(R.F(ws, "_vwp"), "_associatedSensors") as IList;
                if (sens == null || sens.Count == 0) return null;
                var wt = R.S(R.F(ws, "_weaponType"));
                object dir = null;
                if (wt == "Gun" || wt == "CIWS")
                {
                    if (LocalControl(ws)) return new KeyValuePair<string, bool>(Loc.T("st.localControl"), true);
                    if (wt == "Gun") dir = R.Call(ws, "GetFireControlSensor");
                    else
                    {
                        if (_tFireControl == null) _tFireControl = GameAssemblyStatic().GetType("SeaPower.FireControl");
                        var m = _tFireControl == null ? null : _tFireControl.GetMethod("ResolveBestDirector", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                        if (m != null) dir = m.Invoke(null, new object[] { sens, true, false });
                    }
                }
                else foreach (var s in sens) if (s != null && Holds(s, tgt)) { dir = s; break; }
                if (dir == null) return null;
                var lab = DirLabel(dir); _fcDir[lab] = dir;
                return new KeyValuePair<string, bool>(lab, false);
            }
            catch { return null; }
        }

        /// <summary>The mark at a weapon's name: directors in blue, local control in amber; rebuilt only when it changes.</summary>
        // the director object of a label FcOf gave last (read by SetFc right after, for the click on the name)
        static readonly Dictionary<string, object> _fcDir = new Dictionary<string, object>();

        static void SetFc(StackPanel t, ref string sig, List<KeyValuePair<string, bool>> parts)
        {
            var sb = new StringBuilder();
            foreach (var p in parts) sb.Append(p.Value ? "!" : "").Append(p.Key).Append('|');
            var ns = sb.ToString();
            if (ns == sig) return;
            sig = ns;
            t.Children.Clear();
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) t.Children.Add(T(", ", WC.Dim, 11f));
                var p = parts[i];
                object dir; object entry = null;
                if (!p.Value && _fcDir.TryGetValue(p.Key, out dir)) entry = SensorEntry(dir);
                if (entry != null)
                {
                    var e = entry;   // a click opens the director's reference, as in the directors window
                    t.Children.Add(Link(p.Key, WC.Engage, 11f, null, Loc.T("tip.refDirector"), () => OpenEntry(e)));
                }
                else t.Children.Add(T(p.Key, p.Value ? WC.Amber : WC.Engage, 11f));
            }
            if (_fcDir.Count > 200) _fcDir.Clear();
        }

        /// <summary>A gun / CIWS with directors, none of them working (on, intact, giving contacts) - or, with GunChannelLimit,
        /// none holding the gun's target: it aims on local control (Manual, solution gain Globals._gunLocalControlGainRate,
        /// error × darkness).</summary>
        static bool LocalControl(object ws)
        {
            var wt = R.S(R.F(ws, "_weaponType"));
            if (wt != "Gun" && wt != "CIWS") return false;
            var sens = R.F(R.F(ws, "_vwp"), "_associatedSensors") as IList;
            if (sens == null) return false;
            bool any = false;
            foreach (var x in sens)
            {
                if (x == null) continue;
                any = true;
                if (Working(x) && (wt != "Gun" || !GunChannelsOn() || Holds(x, R.F(ws, "_targetObject")))) return false;
            }
            return any;
        }

        static string Fmt(int n) { return n.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " "); }

        /// <summary>What a chip's tooltip is made of (the state, the lock, the states of the group's launchers, the rules, the language): the text is built again only when it changes.</summary>
        static int TipStamp(UnitW w, Chip st, bool lk, int fold)
        {
            unchecked { return (((((((int)st * 31 + (lk ? 1 : 0)) * 31 + fold) * 31 + w.DocVersion) * 31 + Loc.Epoch) * 31 + (RulesAvailable ? 1 : 0)) * 31 + StIdx(w.StVal)) * 31 + w.OvVersion; }
        }

        static int StateFold(object unit, List<Launcher> ls, int d)
        {
            unchecked
            {
                int h = ls.Count;
                for (int i = 0; i < ls.Count; i++) h = h * 7 + (int)StateShown(unit, ls[i], d);
                return h;
            }
        }

        static readonly List<KeyValuePair<string, bool>> _fcParts = new List<KeyValuePair<string, bool>>();   // scratch of Refresh (the lists are only read at once)
        static readonly List<Launcher> _oneL = new List<Launcher>();

        /// <summary>An Apply of the settings happened (AmmoCommit calls this after saving): the open Weapons tabs rebuild their stale
        /// ammunition lines at once, in the click itself. The tab's own rebuild runs on its 0.3 s tick, which can sit idle while the
        /// settings window is over the game - without this the open tab kept the old accuracy in the hint until the active unit changed.</summary>
        internal static void AmmoSpecsApplied()
        {
            var views = new List<WeaponsView>();
            lock (SpecViews)
            {
                SpecViews.RemoveAll(w => !w.IsAlive);
                foreach (var w in SpecViews) { var v = w.Target as WeaponsView; if (v != null) views.Add(v); }
            }
            foreach (var v in views)
                try
                {
                    if (!v.SpecLines.Exists(s => s.Ver != AmmoDataVer)) continue;
                    foreach (var s in v.SpecLines.ToArray()) { try { FillSpecs(v, s); } catch (Exception e) { s.Ver = AmmoDataVer; Trace("ammo specs refresh: " + e.Message); } }
                }
                catch (Exception e) { Trace("ammo specs apply: " + e.Message); }
        }

        void Refresh(WeaponsView v, bool structure)
        {
            var unit = v.Unit;
            var w = W(unit);
            SyncDoctrine(unit, w);
            OrientPrepare(unit);
            foreach (var tt in v.Titles) { var txt = TitleText(tt); if (tt.Tb.Text != txt) tt.Tb.Text = txt; }
            // header
            var ws = R.S(R.F(unit, "_weaponStatus"));
            string[] sn = { "Free", "Tight", "Hold" };
            for (int i = 0; i < 3; i++)
            {
                bool on = ws == sn[i];
                Hover(v.Status[i], on ? (Color?)WC.Sel : null, on ? Color.FromRgb(72, 130, 156) : WC.BtnHover);
                v.StatusText[i].Foreground = WC.B(on ? Color.FromRgb(255, 255, 255) : WC.Dim);
                v.StatusText[i].FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                // Free / Hold that the Standing Orders may override: amber, with the hint saying where
                string ov = i == 0 ? StatusOverride(unit, false) : i == 2 ? StatusOverride(unit, true) : null;
                if (ov != null) v.StatusText[i].Foreground = WC.B(WC.Amber);
                Tip(v.Status[i], ov == null ? null : Loc.F(i == 0 ? "status.freeWarn" : "status.holdWarn", ov) + StatusRulesNote(unit, i == 2));
            }
            v.EmconBtn.Visibility = HasRadar(unit) ? Visibility.Visible : Visibility.Collapsed;
            Hover(v.EmconBtn, w.StrictEmcon ? (Color?)Color.FromRgb(96, 34, 34) : null, w.StrictEmcon ? Color.FromRgb(124, 46, 46) : WC.BtnHover);
            v.EmconBtn.BorderBrush = WC.B(w.StrictEmcon ? WC.Red : WC.BtnLine);
            v.EmconText.Foreground = WC.B(w.StrictEmcon ? Color.FromRgb(255, 255, 255) : WC.Dim);
            v.EmconText.FontWeight = w.StrictEmcon ? FontWeights.SemiBold : FontWeights.Normal;
            bool mt = CanMaxTurns(unit), mtOn = mt && MaxTurnsActive(unit);
            v.TurnsBtn.Visibility = mt ? Visibility.Visible : Visibility.Collapsed;
            Hover(v.TurnsBtn, mtOn ? (Color?)Color.FromRgb(34, 84, 52) : null, mtOn ? Color.FromRgb(46, 110, 68) : WC.BtnHover);
            v.TurnsBtn.BorderBrush = WC.B(mtOn ? WC.Ok : WC.BtnLine);
            v.TurnsText.Foreground = WC.B(mtOn ? Color.FromRgb(255, 255, 255) : WC.Dim);
            v.TurnsText.FontWeight = mtOn ? FontWeights.SemiBold : FontWeights.Normal;
            v.TurnsArrowText.Foreground = WC.B(mtOn ? Color.FromRgb(255, 255, 255) : WC.Dim);
            v.GBox.Visibility = mt ? Visibility.Visible : Visibility.Collapsed;
            if (mt) { float g; bool ok = CurrentG(unit, out g); v.GText.Text = ok ? g.ToString("+0.0;-0.0;+0.0", System.Globalization.CultureInfo.InvariantCulture) + "G" : "--G"; v.GText.Foreground = WC.B(ok && Math.Abs(g) > 4f ? WC.Amber : WC.Dim); }
            var tight = TightAirItem(unit);
            bool tightShown = TightAirShown(unit);
            v.TightRow.Visibility = tightShown ? Visibility.Visible : Visibility.Collapsed;
            if (tight != null)
            {
                bool t = R.B(R.P(tight, "ResolvedValue"));
                v.TightMark.Visibility = t ? Visibility.Visible : Visibility.Hidden;
                v.TightBox.BorderBrush = WC.B(t ? WC.Ok : WC.Ring);
            }
            else if (tightShown)
            {
                // the beta: what the rules say; amber while the box's own rule overrides the others (or only some weapons engage)
                int ts = TightAirState(unit);
                bool over = TightAirOverrides(unit), amber = ts == 1 || over;
                v.TightMark.Visibility = ts > 0 ? Visibility.Visible : Visibility.Hidden;
                v.TightMark.Fill = WC.B(amber ? WC.Amber : WC.Ok);
                v.TightBox.BorderBrush = WC.B(ts <= 0 ? WC.Ring : amber ? WC.Amber : WC.Ok);
                TipWrapped(v.TightRow, Loc.T("tab.onTightTip") + (ts == 1 ? Loc.T("tab.onTightPart") : over ? Loc.T("tab.onTightOver") : "") + TightRulesNote(v.Unit));
            }
            v.FreeRow.Visibility = R.Is(unit, _tVessel) ? Visibility.Visible : Visibility.Collapsed;
            if (R.Is(unit, _tVessel))
            {
                bool fa = FreeAirOn(unit);
                v.FreeMark.Visibility = fa ? Visibility.Visible : Visibility.Hidden;
                v.FreeBox.BorderBrush = WC.B(fa ? Color.FromRgb(240, 96, 40) : WC.Ring);
            }
            v.ExpandText.Text = v.Groups.Exists(g => g.Expandable && !g.Open) ? Loc.T("tab.expandAll") : Loc.T("tab.collapseAll");
            // the characteristics of the ammunition lines follow the settings: an Apply bumps AmmoDataVer, the stale lines rebuild once
            // (the values live in the ammunition objects: the shells take a new accuracy on the next load, the hint shows it at once)
            if (v.SpecLines.Exists(s => s.Ver != AmmoDataVer))
                foreach (var s in v.SpecLines.ToArray()) { try { FillSpecs(v, s); } catch (Exception e) { s.Ver = AmmoDataVer; Trace("ammo specs refresh: " + e.Message); } }
            RefreshCtrls(v);
            foreach (var sc in v.SecCtls)
            {
                // Fire uses the ammunition chosen as active in the groups (if it is a common one), else the first common
                string act = null;
                foreach (var g in sc.Groups) if (g.ActiveAmmo != null && sc.Common.Contains(g.ActiveAmmo)) { act = g.ActiveAmmo; break; }
                if (act != null && sc.Common[0] != act) { sc.Common.Remove(act); sc.Common.Insert(0, act); }
                Tip(sc.Fire.Main, Loc.T("btn.fire") + ": " + AmmoName(AmmoParams(v, sc.Common[0]), sc.Common[0]));
                for (int i = 0; i < 5; i++)
                {
                    Chip st; SecPairs(v.Unit, sc, Domains[i], null, out st);
                    Paint(sc.Chips[i], st);
                    bool lk = st != AwcPlugin.Chip.None && AllOffline(sc.Ls); Lock(sc.Chips[i], lk);
                    int stp = TipStamp(w, st, lk, StateFold(unit, sc.Tmp.Ls, Domains[i]));
                    if (_legacy || sc.Chips[i].TipStamp != stp)
                    {
                        sc.Chips[i].TipStamp = stp;
                        Tip(sc.Chips[i].G, st == AwcPlugin.Chip.None ? null : lk ? OfflineTip() : Loc.F("tip.switchesSection", GroupTip(v.Unit, sc.Tmp, Domains[i], st)));
                    }
                }
            }

            foreach (var gr in v.Groups)
            {
                bool open = gr.Open && gr.Expandable;
                var rot = open ? WC.Rot90 : null; if (!ReferenceEquals(gr.Chevron.RenderTransform, rot)) gr.Chevron.RenderTransform = rot;
                if (open && !gr.DetailBuilt) BuildDetail(v, gr);
                gr.Detail.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                // open with a row per launcher: those rows show the states - the group's own would repeat them
                var stVis = open && gr.Ls.Count > 1 ? Visibility.Hidden : Visibility.Visible;
                if (gr.States.Visibility != stVis) gr.States.Visibility = stVis;
                RefreshStates(gr);
                if (gr.Chan != null) RefreshChannels(v, gr);
                {
                    var parts = _fcParts; parts.Clear();
                    foreach (var l in gr.Ls) { var f = FcOf(l.Ws); if (f != null && !parts.Exists(x => x.Key == f.Value.Key)) parts.Add(f.Value); }
                    SetFc(gr.Fc, ref gr.FcSig, parts);
                }
                bool plain = gr.Ls.TrueForAll(IsGun);
                SetStock(gr.Stock, Stock(gr.Ls), StockMax(gr.Ls), plain);
                // the ammunition cards of the group: the stock of each type (the maximum only where a magazine tells it: a launcher's own capacity is for all of its types)
                foreach (var kv in gr.AmmoStocks)
                {
                    bool any = false, mags = true;
                    foreach (var x in gr.Ls)
                    {
                        if (!x.Ammo.Contains(kv.Key)) continue;
                        any = true;
                        if (R.F(R.F(x.Ws, "_vwp"), "_associatedMagazine") == null) { mags = false; break; }
                    }
                    mags = any && mags;
                    SetStock(kv.Value, Stock(gr.Ls, kv.Key), mags ? StockMax(gr.Ls, kv.Key) : 0, plain);
                }
                {
                    // one launcher: what is on its rails (the stock above is all that the launcher holds, the magazine behind it included)
                    var rails = gr.Ls.Count == 1 && !plain ? Rails(gr.Ls[0].Ws) : null;
                    int on = 0;
                    if (rails != null) foreach (var x in rails) if (x) on++;
                    // not when it only repeats the stock above (Mk 141: all it holds is on the rails)
                    if (rails != null && rails.Count > 0 && rails.Count < 10000 && !(on == Stock(gr.Ls) && rails.Count == StockMax(gr.Ls)))
                    {
                        // "On launcher " + current (coloured by what is left, as the stock above) + "/max"
                        var rt = Loc.T("stock.rail"); int p0 = rt.IndexOf("{0}"), p1 = rt.IndexOf("{1}");
                        string pre = p0 > 0 ? rt.Substring(0, p0) : "", mid = p0 >= 0 && p1 > p0 ? rt.Substring(p0 + 3, p1 - p0 - 3) : "/", post = p1 >= 0 ? rt.Substring(p1 + 3) : "";
                        float rr = on / (float)rails.Count;
                        SetText(gr.Stock.RailLab, pre, WC.Dim);
                        SetText(gr.Stock.RailCur, Fmt(on), rr > 0.5f ? WC.Ok : rr > 0.25f ? WC.Amber : WC.Red);
                        SetText(gr.Stock.RailMax, mid + Fmt(rails.Count) + post, WC.Dim);
                        if (gr.Stock.Rail.Visibility != Visibility.Visible) gr.Stock.Rail.Visibility = Visibility.Visible;
                    }
                    else if (gr.Stock.Rail.Visibility != Visibility.Collapsed) gr.Stock.Rail.Visibility = Visibility.Collapsed;
                }
                for (int i = 0; i < 5; i++)
                {
                    var d = Domains[i];
                    Chip st = AwcPlugin.Chip.None;
                    foreach (var l in gr.Ls)
                    {
                        var s = StateShown(unit, l, d);
                        if (s == AwcPlugin.Chip.None) continue;
                        st |= s;
                    }
                    Paint(gr.Chips[i], st);
                    bool lk = AllOffline(gr.Ls); Lock(gr.Chips[i], lk);
                    int gstp = TipStamp(w, st, lk, StateFold(unit, gr.Ls, d));
                    if (_legacy || gr.Chips[i].TipStamp != gstp)
                    {
                        gr.Chips[i].TipStamp = gstp;
                        Tip(gr.Chips[i].G, st == AwcPlugin.Chip.None ? null : lk ? OfflineTip() : GroupTip(unit, gr, d, st));
                    }
                    foreach (var ac in gr.AmmoChips)
                    {
                        var ast = (ac.Dom & d) != 0 ? st : AwcPlugin.Chip.None;
                        Paint(ac.Chips[i], ast); Lock(ac.Chips[i], lk);
                        int astp = TipStamp(w, ast, lk, gstp);
                        if (_legacy || ac.Chips[i].TipStamp != astp)
                        {
                            ac.Chips[i].TipStamp = astp;
                            Tip(ac.Chips[i].G, ast == AwcPlugin.Chip.None ? null : lk ? OfflineTip() : Loc.F("tip.switchesGroup", GroupTip(unit, gr, d, ast)));
                        }
                    }
                }
                foreach (var m in gr.Members)
                {
                    int c = Cat(m.L.Ws, m.L);
                    string mst, mtgt;
                    StatusParts(m.L.Ws, c, out mst, out mtgt, m.L);
                    var full = string.IsNullOrEmpty(mtgt) ? mst : mst + " → " + mtgt;
                    var s = Shown(m.State, mst, mtgt, 1);
                    SetText(m.State, s, StColor(c, mst));
                    { var tct = mst == Loc.T("st.tooClose") ? TooCloseTip(m.L.Ws) : null; Tip(m.State, tct != null ? full + "\n" + tct : s != full ? full : null); }
                    SetFill(m.Dot, StColor(c, mst));
                    var mf = FcOf(m.L.Ws);
                    var mp = _fcParts; mp.Clear(); if (mf != null) mp.Add(mf.Value);
                    SetFc(m.Fc, ref m.FcSig, mp);
                    {
                        int mmax = Cap(m.L.Ws);
                        var one = _oneL; one.Clear(); one.Add(m.L);
                        // the game's default capacity of 10000 (a mount that has none of its own, e.g. an aircraft's guns): the magazine's
                        // a mount with a magazine shows the magazine's rest, not the rounds in the mount (a gun: always; another launcher: unless
                        // the magazine is shared with the group's other launchers - then only its own rounds can be told)
                        var mgz = R.F(R.F(m.L.Ws, "_vwp"), "_associatedMagazine");
                        bool own = mgz != null && (IsGun(m.L) || !gr.Members.Exists(o => o != m && R.F(R.F(o.L.Ws, "_vwp"), "_associatedMagazine") == mgz));
                        if (mgz != null && (mmax >= 10000 || own)) SetStock(m.Stock, Stock(one), StockMax(one), IsGun(m.L));
                        else SetStock(m.Stock, Loaded(m.L.Ws, m.L.Ammo), mmax, IsGun(m.L));
                    }
                    for (int i = 0; i < 5; i++)
                    {
                        var st = StateShown(unit, m.L, Domains[i]);
                        Paint(m.Chips[i], st);
                        bool lk = Offline(m.L.Ws); Lock(m.Chips[i], lk);
                        int mstp = TipStamp(w, st, lk, 0);
                        if (_legacy || m.Chips[i].TipStamp != mstp)
                        {
                            m.Chips[i].TipStamp = mstp;
                            Tip(m.Chips[i].G, st == AwcPlugin.Chip.None ? null : lk ? OfflineTip() : ChipTip(unit, m.L, Domains[i]));
                        }
                    }
                }
            }
        }

        /// <summary>The group's radar directors that guide (or aim) its ammunition: they limit the targets and guided weapons at a time.</summary>
        void Directors(WeaponsView v, GroupRow gr)
        {
            var aps = new List<object>();
            foreach (var id in gr.Ammo)
            {
                var ap = AmmoParams(v, id);
                if (ap == null) continue;
                bool guided = R.B(R.F(ap, "_requiresGuidance"));
                if (guided) gr.GuidedAmmo = true;
                if (guided || R.S(R.F(ap, "_type")) == "Projectile") aps.Add(ap);
                if (R.B(R.P(R.F(ap, "_midCourseCorrection"), "IsWireGuided")) && R.I(R.F(v.Unit, "_maxWireCount")) < int.MaxValue) gr.Wires = true;
            }
            foreach (var l in gr.Ls)
            {
                var sens = R.F(R.F(l.Ws, "_vwp"), "_associatedSensors") as IList;
                if (sens == null) continue;
                foreach (var s in sens)
                {
                    if (s == null || gr.Dirs.Contains(s) || !R.Is(s, _tRadar)) continue;
                    foreach (var ap in aps) { bool ok = false; try { ok = R.B(R.Call(s, "CanGuideAmmo", ap)); } catch { } if (ok) { gr.Dirs.Add(s); break; } }
                }
            }
        }

        /// <summary>"T used/total · W used/total" over the group's directors (amber when one is full); wires for wire-guided torpedoes.</summary>
        static void RefreshChannels(WeaponsView v, GroupRow gr)
        {
            string text, tip;
            bool full;
            if (gr.Dirs.Count > 0)
            {
                int tw = 0, uw = 0, tt = 0, ut = 0;
                var sb = new StringBuilder(Loc.T("chan.head"));
                foreach (var s in gr.Dirs)
                {
                    int w = R.I(R.P(s, "EffectiveWeaponChannels")), w0 = Count(R.F(s, "_associatedWeapons"));
                    int t = R.I(R.F(s, "_targetChannels")), t0 = Count(R.F(s, "_associatedTargets"));
                    tw += w; uw += w0; tt += t; ut += t0;
                    bool on = R.B(R.Rv(R.P(s, "IsOn"))), bad = R.B(R.Rv(R.P(s, "Inoperable")));
                    sb.Append("\n").Append(DirLabel(s))
                      .Append(bad ? Loc.T("chan.damaged") : on ? "" : Loc.T("chan.off")).Append(Loc.F("chan.targets", t0, t));
                    if (gr.GuidedAmmo) sb.Append(Loc.F("chan.guidedWeapons", w0, w));
                }
                text = Loc.F("chan.tracked", ut, tt) + (gr.GuidedAmmo ? Loc.F("chan.guided", uw, tw) : "");
                full = ut >= tt || (gr.GuidedAmmo && uw >= tw);
                sb.Append(Loc.T("chan.foot"));
                tip = sb.ToString();
            }
            else
            {
                int used = 0;
                try { used = R.I(R.Call(v.Unit, "WiresInUse")); } catch { }
                int max = R.I(R.F(v.Unit, "_maxWireCount"));
                text = Loc.F("chan.wires", used, max);
                full = used >= max;
                tip = Loc.T("chan.wiresTip");
            }
            if (gr.Chan.Text != text) gr.Chan.Text = text;
            gr.Chan.Foreground = WC.B(full ? WC.Amber : WC.Sub);
            gr.ChanBox.BorderBrush = WC.B(full ? WC.Amber : Color.FromRgb(74, 82, 96));
            if (gr.Dirs.Count == 0) { if (tip != gr.ChanTip) { gr.ChanTip = tip; SetTip(gr.ChanBox, tip); } }
            else if (v.DirCard != null && v.DirFor == gr) RefreshDirLines(v);
        }

        // ------------------------------------------------------------------ the fire-control directors window
        // Over a group's T/W badge: a small window (in the tab's overlay layer) with each director - its name (a link to its
        // reference in the game's encyclopedia: SensorMuseumEntries by system name), state, channels in use, and its main
        // figures from the encyclopedia (type, fire-control grade and solution gain, ranges, band). It stays while the mouse is
        // over the badge or the window, so the links can be clicked.

        /// <summary>Each frame: open after a short hover on a badge, close a moment after the mouse left both badge and window.</summary>
        void DirWindowTick(WeaponsView v, float now)
        {
            if (v.Overlay == null) return;
            var h = v.DirHover;
            if (h != null && h.ChanBox != null && h.ChanBox.IsMouseOver && now >= v.DirOpenAt && v.DirFor != h) ShowDirs(v, h);
            if (v.DirCard == null) return;
            bool over = v.DirCard.IsMouseOver || (v.DirFor != null && v.DirFor.ChanBox != null && v.DirFor.ChanBox.IsMouseOver);
            if (over) { v.DirCloseAt = -1f; return; }
            if (v.DirCloseAt < 0f) { v.DirCloseAt = now + 0.35f; return; }
            if (now >= v.DirCloseAt) HideDirs(v);
        }

        static void HideDirs(WeaponsView v)
        {
            if (v.DirCard != null) v.Overlay.Children.Remove(v.DirCard);
            v.DirCard = null; v.DirFor = null; v.DirHover = null; v.DirCloseAt = -1f;
            v.DirLines.Clear();
        }

        void ShowDirs(WeaponsView v, GroupRow gr)
        {
            HideDirs(v);
            var sp = new StackPanel();
            sp.Children.Add(T(Loc.T("dir.title"), WC.Dim, 10.5f));
            foreach (var s in gr.Dirs)
            {
                var box = new StackPanel { Margin = new Thickness(0f, 6f, 0f, 0f) };
                var name = DirLabel(s);
                var entry = SensorEntry(s);
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(entry != null ? (UIElement)DescLink(name, R.S(R.P(entry, "Description")), Loc.T("tip.refDirector"), () => OpenEntry(entry))
                                                : T(name, WC.Text, 12.5f, FontWeights.SemiBold));
                var state = T("", WC.Ok, 11.5f); state.Margin = new Thickness(8f, 0f, 0f, 0f);
                head.Children.Add(state);
                box.Children.Add(head);
                var chan = T("", WC.Sub, 11.5f);
                box.Children.Add(chan);
                var facts = DirFacts(s, entry);
                if (facts.Length > 0)
                {
                    var ft = T(facts, WC.Dim, 11f); ft.TextWrapping = TextWrapping.Wrap; ft.MaxWidth = 380f;
                    box.Children.Add(ft);
                }
                v.DirLines.Add(new KeyValuePair<object, TextBlock[]>(s, new[] { state, chan }));
                sp.Children.Add(box);
            }
            var foot = T(Loc.T("dir.foot"), WC.Dim2, 10.5f);
            foot.Margin = new Thickness(0f, 8f, 0f, 0f);
            sp.Children.Add(foot);
            v.DirCard = new Border { Child = sp, Background = WC.B(Color.FromRgb(24, 27, 31)), BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f),
                                     CornerRadius = new CornerRadius(3f), Padding = new Thickness(10f, 8f, 10f, 8f) };
            v.DirFor = gr; v.DirHover = null; v.DirCloseAt = -1f;
            RefreshDirLines(v);
            // under the badge (above it when there is no room), kept inside the tab
            try
            {
                v.DirCard.Measure(new Size(float.PositiveInfinity, float.PositiveInfinity));
                float w = v.DirCard.DesiredSize.Width, h = v.DirCard.DesiredSize.Height;
                var at = gr.ChanBox.TranslatePoint(new Point(0f, 0f), v.Overlay);
                float x = at.X, y = at.Y + gr.ChanBox.ActualHeight + 2f;
                if (x + w > v.Overlay.ActualWidth - 4f) x = Math.Max(4f, v.Overlay.ActualWidth - 4f - w);
                if (y + h > v.Overlay.ActualHeight - 4f) y = Math.Max(4f, at.Y - 2f - h);
                Canvas.SetLeft(v.DirCard, x); Canvas.SetTop(v.DirCard, y);
            }
            catch (Exception e) { Trace("directors window: " + e.Message); }
            v.Overlay.Children.Add(v.DirCard);
        }

        /// <summary>State and channels of each director in the window (live).</summary>
        static void RefreshDirLines(WeaponsView v)
        {
            bool guided = v.DirFor != null && v.DirFor.GuidedAmmo;
            foreach (var kv in v.DirLines)
            {
                var s = kv.Key;
                bool on = R.B(R.Rv(R.P(s, "IsOn"))), bad = R.B(R.Rv(R.P(s, "Inoperable")));
                SetText(kv.Value[0], bad ? Loc.T("dir.damaged") : on ? Loc.T(Trimmed(s) ? "dir.optical" : "dir.on") : Loc.T("dir.off"), bad ? WC.Red : on ? WC.Ok : WC.Amber);
                int w = R.I(R.P(s, "EffectiveWeaponChannels")), w0 = Count(R.F(s, "_associatedWeapons"));
                int t = R.I(R.F(s, "_targetChannels")), t0 = Count(R.F(s, "_associatedTargets"));
                bool full = t0 >= t || (guided && w0 >= w);
                SetText(kv.Value[1], Loc.F("dir.targets", t0, t) + (guided ? Loc.F("dir.guided", w0, w) : ""), full ? WC.Amber : WC.Sub);
            }
        }

        /// <summary>The director's main figures: type, fire-control grade and solution gain, the encyclopedia's facts (ranges, band...).</summary>
        static string DirFacts(object s, object entry)
        {
            var parts = new List<string>();
            if (entry != null)
            {
                var ty = R.S(R.P(entry, "TypeText")); if (!string.IsNullOrEmpty(ty)) parts.Add(ty);
                var gr = R.S(R.P(entry, "FireControlGradeText")); if (!string.IsNullOrEmpty(gr)) parts.Add(Loc.F("spec.grade", gr));
                var facts = R.P(entry, "DetailFacts") as IEnumerable;
                if (facts != null)
                    foreach (var f in facts)
                    {
                        var lab = R.S(R.P(f, "Label")); var val = R.S(R.P(f, "Value"));
                        if (string.IsNullOrEmpty(val) || (lab != null && lab.IndexOf("hannel", StringComparison.OrdinalIgnoreCase) >= 0)) continue;   // channels: shown live above
                        parts.Add(string.IsNullOrEmpty(lab) ? val : lab.TrimEnd(':') + " " + val);
                    }
            }
            float gain = R.Fl(R.F(s, "_fcSolutionGainRate"));
            if (gain > 0f) parts.Add(Loc.F("spec.gain", gain.ToString("0.0#", CultureInfo.InvariantCulture)));
            return string.Join(" · ", parts.ToArray());
        }

        static object SensorEntry(object s)
        {
            try
            {
                var edm = GameAssemblyStatic().GetType("SeaPower.EncyclopedicDataManager");
                var inst = edm.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.FlattenHierarchy).GetValue(null, null);
                var sys = R.S(R.F(s, "_systemName"));
                var list = R.P(inst, "SensorMuseumEntries") as IEnumerable;
                if (list != null && !string.IsNullOrEmpty(sys)) foreach (var e in list) if (R.S(R.P(e, "IniRef")) == sys) return e;
            }
            catch (Exception e) { Trace("director reference: " + e.Message); }
            return null;
        }

        /// <summary>Opens a museum entry as the Unit Reference opens it.</summary>
        static void OpenEntry(object entry)
        {
            try
            {
                var asm = GameAssemblyStatic();
                var mgv = asm.GetType("SeapowerUI.MainGameView").GetField("Instance").GetValue(null);
                var vm = Activator.CreateInstance(asm.GetType("SeapowerUI.ViewModels.ObjectInformationViewModel"), mgv, entry);
                var cmd = asm.GetType("SeapowerUI.WindowHostCommands").GetProperty("OpenWindowCommand").GetValue(null, null);
                R.Call(cmd, "Execute", vm, mgv);
            }
            catch (Exception e) { Trace("open reference: " + (e.InnerException ?? e).Message); }
        }


        /// <summary>The STATE cell of a group row, built once and updated in place (rebuilding it every refresh makes its tooltips flicker):
        /// one launcher - its state; two - a line each; more - counts by state, on two lines when there are several kinds.</summary>
        static void RefreshStates(GroupRow gr)
        {
            int n = gr.Ls.Count;
            if (!gr.StatesBuilt)
            {
                gr.StatesBuilt = true;
                // labels of the launchers for the tooltip: place (or name), numbered where they repeat
                gr.SLabel = new string[n];
                for (int i = 0; i < n; i++) gr.SLabel[i] = Cap(string.IsNullOrEmpty(gr.Ls[i].Loc) ? gr.Ls[i].Name : gr.Ls[i].Loc);
                for (int i = 0; i < n; i++)
                {
                    int dup = 0, nr = 0;
                    for (int j = 0; j < n; j++) if (gr.SLabel[j] == gr.SLabel[i] || gr.SLabel[j].StartsWith(gr.SLabel[i] + " #", StringComparison.Ordinal)) { dup++; if (j < i) nr++; }
                    if (dup > 1) gr.SLabel[i] += " #" + (nr + 1);
                }
                // one line (wraps to two): one launcher, or all of them with the same state
                gr.SOneDot = new Ellipse { Width = 7f, Height = 7f, Margin = new Thickness(0f, 0f, 5f, 0f), VerticalAlignment = VerticalAlignment.Center };
                gr.SOneText = T("", WC.Ok, 12f); gr.SOneText.TextWrapping = TextWrapping.Wrap;
                gr.SOne = Centred(gr.SOneDot, gr.SOneText);
                FitWidth(gr.States, gr.SOneText);
                Grid.SetColumnSpan(gr.SOne, 2);
                gr.States.Children.Add(gr.SOne);
                if (n == 2)
                {
                    gr.SDot = new Ellipse[n]; gr.SText = new TextBlock[n];
                    var sp = new StackPanel();
                    for (int i = 0; i < n; i++)
                    {
                        gr.SDot[i] = new Ellipse { Width = 7f, Height = 7f, Margin = new Thickness(0f, 0f, 5f, 0f), VerticalAlignment = VerticalAlignment.Center };
                        gr.SText[i] = T("", WC.Ok, 12f);
                        gr.SText[i].TextTrimming = TextTrimming.CharacterEllipsis;
                        FitWidth(gr.States, gr.SText[i]);
                        sp.Children.Add(Centred(gr.SDot[i], gr.SText[i]));
                    }
                    Grid.SetColumnSpan(sp, 2);
                    gr.States.Children.Add(sp);
                    gr.SMulti = sp;
                }
                else if (n > 2)
                {
                    // a pair (dot + "N state") per kind on each of the two lines; only the shown ones are visible
                    gr.SDot = new Ellipse[2 * NCat]; gr.SText = new TextBlock[2 * NCat]; gr.SPair = new StackPanel[2 * NCat];
                    var sp = new StackPanel();
                    for (int ln = 0; ln < 2; ln++)
                    {
                        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
                        for (int c = 0; c < NCat; c++)
                        {
                            int i = ln * NCat + c;
                            gr.SDot[i] = new Ellipse { Width = 7f, Height = 7f, Fill = WC.B(CatColor(c)), Margin = new Thickness(0f, 0f, 5f, 0f), VerticalAlignment = VerticalAlignment.Center };
                            gr.SText[i] = T("", CatColor(c), 12f); gr.SText[i].Margin = new Thickness(0f, 0f, 8f, 0f);
                            gr.SPair[i] = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
                            gr.SPair[i].Children.Add(gr.SDot[i]); gr.SPair[i].Children.Add(gr.SText[i]);
                            line.Children.Add(gr.SPair[i]);
                        }
                        sp.Children.Add(line);
                    }
                    Grid.SetColumnSpan(sp, 2);
                    gr.States.Children.Add(sp);
                    gr.SMulti = sp;
                }
            }
            // each launcher: category, state, target (whole and short); the same short text everywhere → one line for the group
            var cs = new int[n]; var sts = new string[n]; var tgts = new string[n];
            bool same = true;
            int lo = 0;   // the one shown when they are the same: the shortest timer
            float t0, tMin = float.MaxValue, tMax = float.MinValue;
            string n0 = null;
            for (int i = 0; i < n; i++)
            {
                cs[i] = Cat(gr.Ls[i].Ws, gr.Ls[i]);
                StatusParts(gr.Ls[i].Ws, cs[i], out sts[i], out tgts[i], gr.Ls[i]);
                float ti;
                var ni = NoTimer(sts[i], out ti);
                if (i == 0) { n0 = ni; t0 = ti; }
                else if (cs[i] != cs[0] || ni != n0 || TrackNumber(tgts[i]) != TrackNumber(tgts[0])) same = false;
                if (ti >= 0f) { if (ti < tMin) { tMin = ti; lo = i; } tMax = Math.Max(tMax, ti); }
            }
            // texts differing only in a timer ("Reloading: 00:12" / "00:14") are the same when the timers are less than 3 s apart
            if (same && tMax > float.MinValue && tMax - tMin >= 3f) same = false;
            var tipB = new StringBuilder();
            for (int i = 0; i < n; i++)
            {
                var whole = string.IsNullOrEmpty(tgts[i]) ? sts[i] : sts[i] + " → " + tgts[i];   // the tooltip: the whole target
                if (n == 1) tipB.Append(whole); else tipB.Append(i > 0 ? "\n" : "").Append(gr.SLabel[i]).Append(": ").Append(whole);
            }
            for (int i = 0; i < n; i++) if (sts[i] == Loc.T("st.tooClose")) { var tct = TooCloseTip(gr.Ls[i].Ws); if (tct != null) { tipB.Append("\n").Append(tct); break; } }
            var tip0 = tipB.ToString();
            if (tip0 != gr.StateTip) { gr.StateTip = tip0; SetTip(gr.States, tip0); }
            var oneVis = same ? Visibility.Visible : Visibility.Collapsed;
            if (gr.SOne.Visibility != oneVis) gr.SOne.Visibility = oneVis;
            if (gr.SMulti != null)
            {
                var mVis = same ? Visibility.Collapsed : Visibility.Visible;
                if (gr.SMulti.Visibility != mVis) gr.SMulti.Visibility = mVis;
            }
            if (same)
            {
                SetText(gr.SOneText, Shown(gr.SOneText, sts[lo], TrackNumber(tgts[lo]), 2), StColor(cs[lo], sts[lo]));
                SetFill(gr.SOneDot, StColor(cs[0], sts[0]));
                return;
            }
            if (n == 2)
            {
                for (int i = 0; i < 2; i++)
                {
                    SetText(gr.SText[i], Shown(gr.SText[i], sts[i], TrackNumber(tgts[i]), 1), StColor(cs[i], sts[i]));
                    SetFill(gr.SDot[i], StColor(cs[i], sts[i]));
                }
            }
            else
            {
                var cnt = new int[NCat];
                foreach (var c0 in cs) cnt[c0]++;
                int kinds = 0;
                for (int c = 0; c < NCat; c++) if (cnt[c] > 0) kinds++;
                int k = 0, first = (kinds + 1) / 2;
                for (int c = 0; c < NCat; c++)
                {
                    int ln = cnt[c] > 0 && k++ >= first ? 1 : 0;
                    for (int l2 = 0; l2 < 2; l2++)
                    {
                        int i = l2 * NCat + c;
                        bool show = cnt[c] > 0 && l2 == ln;
                        var vis = show ? Visibility.Visible : Visibility.Collapsed;
                        if (gr.SPair[i].Visibility != vis) gr.SPair[i].Visibility = vis;
                        if (show) SetText(gr.SText[i], cnt[c] + " " + CatName(c), CatColor(c));
                    }
                }
            }
        }

        /// <summary>A dot and its text side by side, at the left of the cell.</summary>
        static StackPanel Centred(Ellipse dot, TextBlock t)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            sp.Children.Add(dot); sp.Children.Add(t);
            return sp;
        }

        /// <summary>A centred text may take the cell's width less its dot: it wraps / is trimmed there (MaxWidth follows the cell).</summary>
        static void FitWidth(FrameworkElement cell, TextBlock t)
        {
            cell.SizeChanged += (o, e) => { try { var w = Math.Max(20f, cell.ActualWidth - 14f); if (Math.Abs(t.MaxWidth - w) > 0.5f) t.MaxWidth = w; } catch { } };
        }

        /// <summary>Text and colour, set only when they change.</summary>
        static void SetText(TextBlock t, string s, Color c)
        {
            if (t.Text != s) t.Text = s;
            var b = t.Foreground as SolidColorBrush;
            if (b == null || b.Color != c) t.Foreground = WC.B(c);
        }

        static void SetFill(Shape e, Color c)
        {
            var b = e.Fill as SolidColorBrush;
            if (b == null || b.Color != c) e.Fill = WC.B(c);
        }

        static readonly ConditionalWeakTable<DependencyObject, string> TipCache = new ConditionalWeakTable<DependencyObject, string>();

        /// <summary>A long tooltip in paragraphs: wrapped at 480 px (Tip keeps lines unwrapped), cached like Tip.</summary>
        static void TipWrapped(DependencyObject e, string tip)
        {
            string last;
            if (TipCache.TryGetValue(e, out last)) { if (last == tip) return; TipCache.Remove(e); }
            TipCache.Add(e, tip);
            ToolTipService.SetToolTip(e, tip == null ? null : new TextBlock { Text = tip, TextWrapping = TextWrapping.Wrap, MaxWidth = 480f });
            if (tip != null) ToolTipService.SetShowDuration(e, int.MaxValue);
        }

        /// <summary>A tooltip set only when it changes (setting it again every refresh makes it flicker).</summary>
        static void Tip(DependencyObject e, string tip)
        {
            string last;
            if (TipCache.TryGetValue(e, out last))
            {
                if (last == tip) return;
                TipCache.Remove(e);
            }
            TipCache.Add(e, tip);
            SetTip(e, tip);
        }

        static string GroupTip(object unit, GroupRow gr, int d, Chip st)
        {
            if (gr.Ls.Count == 1) return ChipTip(unit, gr.Ls[0], d);
            int di = Array.IndexOf(Domains, d);
            if (!IsMixed(st) && (st & AwcPlugin.Chip.Ov) == 0) return ChipTip(unit, gr.Ls[0], d, Loc.F("chip.allOf", gr.Ls.Count, Loc.T("noun." + Noun(gr.Ls[0]) + "s")));
            int s0 = CurSt(unit);
            var sb = new StringBuilder(Loc.F("chip2.mixed", Loc.T("dom." + di), Loc.T("domLong." + di), StWord(s0)));
            bool anyOv = false;
            foreach (var l in gr.Ls)
            {
                var s = StateShown(unit, l, d);
                if (s == AwcPlugin.Chip.None) continue;
                bool ov = (s & AwcPlugin.Chip.Ov) != 0; anyOv |= ov;
                sb.Append("\n").Append(string.IsNullOrEmpty(l.Loc) ? l.Name : l.Loc).Append(": ").Append(Loc.T((s & AwcPlugin.Chip.On) != 0 ? "chip2.auto" : (s & AwcPlugin.Chip.Sd) != 0 ? "chip2.sd" : "chip2.off"))
                  .Append(" (").Append(Loc.T((s & AwcPlugin.Chip.RuleOn) != 0 ? "chip2.rulesYes" : "chip2.rulesNo")).Append(ov ? ", " + Loc.T("chip2.yours") : "").Append(')');
            }
            sb.Append("\n").Append(Loc.T(_legacy ? "chip2.clickGroupRel" : "chip2.clickGroup"));
            if (!_legacy || anyOv) sb.Append("\n").Append(Loc.T("chip2.rmb"));   // release: the reset is part of the scheme, named even where there is nothing to reset yet (2.3.4); beta: the old form - only where an override stands (word of the owner, the beta hints were not to be touched)
            return sb.ToString();
        }

        // ------------------------------------------------------------------ actions

        void SetOpen(WeaponsView v, GroupRow gr, bool open)
        {
            gr.Open = open;
            OpenGroups.GetOrCreateValue(v.Unit)[gr.Key] = open;
            if (!ReferenceEquals(gr, null) && v.Fitting && open) v.Fitting = false;   // the player opened one: no more automatic closing
        }

        void ClickGroup(WeaponsView v, GroupRow gr, int d)
        {
            var pairs = new List<KeyValuePair<Launcher, int>>();
            foreach (var l in gr.Ls)
            {
                if (State(v.Unit, l, d) == AwcPlugin.Chip.None || Offline(l.Ws)) continue;   // an offline system cannot be controlled
                pairs.Add(new KeyValuePair<Launcher, int>(l, d));
            }
            if (pairs.Count == 0) return;
            Cycle(v.Unit, pairs);
            Refresh(v, false);
        }

        void ResetGroup(WeaponsView v, GroupRow gr, int d)
        {
            var pairs = new List<KeyValuePair<Launcher, int>>();
            foreach (var l in gr.Ls) if (State(v.Unit, l, d) != AwcPlugin.Chip.None && !Offline(l.Ws)) pairs.Add(new KeyValuePair<Launcher, int>(l, d));
            if (pairs.Count == 0) return;
            ResetToDefault(v.Unit, pairs);
            Refresh(v, false);
        }

        /// <summary>Right click on an element (a chip: back to the default).</summary>
        static void Rmb(UIElement e, Action a)
        {
            e.MouseRightButtonUp += (s, ev) => { try { var p = Active; if ((object)p != null) p.ClickSound(); a(); } catch (Exception ex) { Trace("right click: " + ex.Message); } ev.Handled = true; };
        }

        void ClickOne(WeaponsView v, Launcher l, int d)
        {
            var s = State(v.Unit, l, d);
            if (s == AwcPlugin.Chip.None || Offline(l.Ws)) return;
            Cycle(v.Unit, new List<KeyValuePair<Launcher, int>> { new KeyValuePair<Launcher, int>(l, d) });
            Refresh(v, false);
        }

        void ToggleTightAir(WeaponsView v)
        {
            var it = TightAirItem(v.Unit);
            if (it == null) { ToggleTightRules(v.Unit); Refresh(v, false); return; }
            bool val = R.B(R.P(it, "ResolvedValue"));
            R.SetP(it, "IsSet", true);
            R.SetP(it, "Value", !val);
            try { R.Call(it, "Refresh"); } catch { }
            Refresh(v, false);
        }

        void SetWeaponStatus(WeaponsView v, int status)
        {
            if (_tWeaponStatus == null) return;
            if (status == 2) { try { R.Call(v.Unit, "CeaseFire", false); } catch (Exception e) { Trace("CeaseFire: " + e.Message); } }
            R.Call(v.Unit, "SetWeaponStatus", Enum.ToObject(_tWeaponStatus, status), true);
            W(v.Unit).StFrame = -1;
            Refresh(v, false);
        }

        static object WeaponEntryFor(WeaponsView v, string id)
        {
            object e;
            if (v.Entries.TryGetValue(id, out e)) return e;
            var obp = R.F(v.Unit, "_obp");
            var g = (R.F(obp, "_launcherAmmunitionGroups") as IDictionary);
            object grp = g != null && g.Contains(id) ? g[id] : null;
            if (grp == null) { var gg = R.F(obp, "_gunAmmunitionGroups") as IDictionary; grp = gg != null && gg.Contains(id) ? gg[id] : null; }
            if (grp == null) return null;
            var t = GameAssemblyStatic().GetType("SeapowerUI.ViewModels.WeaponEntry");
            e = Activator.CreateInstance(t, v.Unit, grp, false);
            v.Entries[id] = e;
            return e;
        }

        void OpenWeaponReference(WeaponsView v, string id)
        {
            var e = WeaponEntryFor(v, id);
            var cmd = R.P(e, "OpenReferenceCommand");
            if (cmd != null) R.Call(cmd, "Execute", (object)null);
        }

        /// <summary>A reference link's tooltip: the encyclopedia's description (wrapped at 420 px), else the plain "Reference of ...".</summary>
        static object DescTip(string desc, string fallback)
        {
            if (string.IsNullOrEmpty(desc)) return TipOf(fallback);
            return new TextBlock { Text = desc.Replace("\\n", "\n").Trim(), TextWrapping = TextWrapping.Wrap, MaxWidth = 420f };
        }

        static TextBlock DescLink(string name, string desc, string fallback, Action a)
        {
            var t = Link(name, WC.Text, 12.5f, FontWeights.SemiBold, null, a);
            ToolTipService.SetToolTip(t, DescTip(desc, fallback)); ToolTipService.SetShowDuration(t, int.MaxValue);
            return t;
        }

        /// <summary>The museum entry of a launcher / gun (Gun / LauncherMuseumEntries by system name); null when there is none.</summary>
        static object SystemEntry(Launcher l)
        {
            try
            {
                var edm = GameAssemblyStatic().GetType("SeaPower.EncyclopedicDataManager");
                var inst = edm.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.FlattenHierarchy).GetValue(null, null);
                var sys = R.S(R.F(l.Ws, "_systemName"));
                foreach (var listName in new[] { "GunMuseumEntries", "LauncherMuseumEntries" })
                {
                    var list = R.P(inst, listName) as IEnumerable;
                    if (list != null) foreach (var e in list) if (R.S(R.P(e, "IniRef")) == sys) return e;
                }
            }
            catch (Exception e) { Trace("system entry: " + e.Message); }
            return null;
        }

        /// <summary>The reference of a launcher / gun (its museum entry by system name, opened as the Unit Reference opens it); else its first ammunition's.</summary>
        void OpenSystemReference(WeaponsView v, Launcher l)
        {
            object entry = null;
            try
            {
                var asm = GameAssemblyStatic();
                var edm = asm.GetType("SeaPower.EncyclopedicDataManager");
                var inst = edm.GetProperty("Instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.FlattenHierarchy).GetValue(null, null);
                var sys = R.S(R.F(l.Ws, "_systemName"));
                foreach (var listName in new[] { "GunMuseumEntries", "LauncherMuseumEntries" })
                {
                    var list = R.P(inst, listName) as IEnumerable;
                    if (list != null) foreach (var e in list) if (R.S(R.P(e, "IniRef")) == sys) { entry = e; break; }
                    if (entry != null) break;
                }
                if (entry != null)
                {
                    var mgv = asm.GetType("SeapowerUI.MainGameView").GetField("Instance").GetValue(null);
                    var vmT = asm.GetType("SeapowerUI.ViewModels.ObjectInformationViewModel");
                    var vm = Activator.CreateInstance(vmT, mgv, entry);
                    var cmd = asm.GetType("SeapowerUI.WindowHostCommands").GetProperty("OpenWindowCommand").GetValue(null, null);
                    R.Call(cmd, "Execute", vm, mgv);
                    return;
                }
            }
            catch (Exception e) { Trace("weapons tab: system reference: " + (e.InnerException ?? e).Message); }
            if (l.Ammo.Count > 0) OpenWeaponReference(v, l.Ammo[0]);
        }

        // ------------------------------------------------------------------ the click sound
        // The game's own buttons make no sound, so the mod has its own: a short click made in code (a decaying 1.9 kHz tone
        // over a few milliseconds of noise), played through a 2D AudioSource on the plugin's object (Unity's audio module by
        // reflection: the mod does not reference it). Volume: [UI] ClickVolume (0 = no sound).
        object _clickClip, _clickSource; bool _clickFailed;

        void ClickSound()
        {
            float vol = _clickVolume == null ? 0f : Mathf.Clamp01(_clickVolume.Value);
            if (vol <= 0f || _clickFailed) return;
            try
            {
                if (_clickSource == null)
                {
                    var clipT = Type.GetType("UnityEngine.AudioClip, UnityEngine.AudioModule");
                    var srcT = Type.GetType("UnityEngine.AudioSource, UnityEngine.AudioModule");
                    if (clipT == null || srcT == null) { _clickFailed = true; Trace("click sound: Unity audio module not found"); return; }
                    const int rate = 44100;
                    int n = rate * 45 / 1000;
                    var data = new float[n];
                    var rnd = new System.Random(7);
                    for (int k = 0; k < n; k++)
                    {
                        float t = k / (float)rate;
                        float tone = Mathf.Sin(2f * Mathf.PI * 1900f * t) * Mathf.Exp(-t / 0.006f);
                        float body = Mathf.Sin(2f * Mathf.PI * 620f * t) * Mathf.Exp(-t / 0.012f) * 0.5f;
                        float noise = ((float)rnd.NextDouble() * 2f - 1f) * Mathf.Exp(-t / 0.0015f) * 0.6f;
                        data[k] = Mathf.Clamp((tone + body + noise) * 0.55f, -1f, 1f);
                    }
                    var create = clipT.GetMethod("Create", new[] { typeof(string), typeof(int), typeof(int), typeof(int), typeof(bool) });
                    _clickClip = create.Invoke(null, new object[] { "AwcClick", n, 1, rate, false });
                    clipT.GetMethod("SetData", new[] { typeof(float[]), typeof(int) }).Invoke(_clickClip, new object[] { data, 0 });
                    var src = gameObject.AddComponent(srcT);
                    srcT.GetProperty("playOnAwake").SetValue(src, false, null);
                    srcT.GetProperty("spatialBlend").SetValue(src, 0f, null);
                    srcT.GetProperty("ignoreListenerPause").SetValue(src, true, null);
                    _clickSource = src;
                }
                _clickSource.GetType().GetMethod("PlayOneShot", new[] { _clickClip.GetType(), typeof(float) }).Invoke(_clickSource, new object[] { _clickClip, vol });
            }
            catch (Exception e) { _clickFailed = true; Trace("click sound: " + (e.InnerException ?? e).Message); }
        }

        /// <summary>The drop-down of Max-rate turns: the level of the speed floor of the extra maneuverability out of combat.</summary>
        void OpenTurnsMenu(WeaponsView v, FrameworkElement at)
        {
            var menu = new ContextMenu();
            int cur = TurnsLevel(v.Unit);
            float[] kt; bool known = TurnsFloorsKt(v.Unit, out kt);
            for (int i = 0; i < 4; i++)
            {
                int lvl = i;
                var mi = new MenuItem { Header = Loc.F("tab.turnsLvl" + i, known ? Math.Round(kt[i]).ToString("0") : "?"), IsCheckable = true, IsChecked = i == cur };
                mi.Click += (s, e) => { try { SetTurnsLevel(v.Unit, lvl); Refresh(v, false); } catch (Exception ex) { Trace("max turns menu: " + ex.Message); } };
                menu.Items.Add(mi);
            }
            menu.PlacementTarget = at;
            menu.Placement = PlacementMode.Bottom;
            at.ContextMenu = menu;
            menu.IsOpen = true;
        }

        void OpenFireMenu(WeaponsView v, List<string> ids, FrameworkElement at)
        {
            var menu = new ContextMenu();
            foreach (var id in ids)
            {
                var items = R.P(WeaponEntryFor(v, id), "Items") as IEnumerable;
                if (items == null) continue;
                if (ids.Count == 1) { AddMenu(menu.Items, items); continue; }
                // several ammunition types: one submenu each
                var ap = AmmoParams(v, id);
                var mi = new MenuItem { Header = AmmoName(ap, id) };
                AddMenu(mi.Items, items);
                if (mi.Items.Count > 0) menu.Items.Add(mi);
            }
            if (menu.Items.Count == 0) { Trace("weapons tab: no fire menu for " + string.Join(",", ids.ToArray())); return; }
            menu.PlacementTarget = at;
            menu.Placement = PlacementMode.Bottom;
            at.ContextMenu = menu;
            menu.IsOpen = true;
        }

        static void AddMenu(ItemCollection target, IEnumerable src)
        {
            foreach (var ci in src)
            {
                if (ci == null) continue;
                var label = R.P(ci, "Label");
                var mi = new MenuItem { Header = label as string ?? R.S(label) ?? "" };
                var en = R.P(ci, "IsEnabled");
                if (en != null) mi.IsEnabled = R.B(R.Rv(en));
                var chk = R.P(ci, "IsChecked");
                if (chk != null && R.B(R.Rv(chk))) { mi.IsCheckable = true; mi.IsChecked = true; }
                var sub = R.P(ci, "Items") as IEnumerable;
                bool hasSub = false;
                if (sub != null) foreach (var x in sub) { hasSub = true; break; }
                if (hasSub) AddMenu(mi.Items, sub);
                else
                {
                    var cmd = R.P(ci, "Command");
                    if (cmd != null) mi.Click += (s, ev) => { try { if (_debug) Trace("fire menu item: " + (mi.Header as string)); OurFireExecute(cmd); } catch (Exception ex) { Trace("fire menu: " + ex.Message); } };
                }
                target.Add(mi);
            }
        }

        /// <summary>Each refresh of a shown tab: the first time, all open if it fits, else all closed.</summary>
        // ---- debug trace "perf:" (only with the debug trace on): where the time of an open Weapons tab goes
        static double _pmRefSum, _pmRefMax, _pmTgtMax; static int _pmRefN, _pmFrames, _pmSlow; static float _pmNext; static int _pmGc0, _pmGc1, _pmGc2, _pmDocHit, _pmDocMiss, _pmShown;
        static double _pmLastRef; static int _pmLastRefFrame = -1;
        static int PfLaunchers(WeaponsView v) { int n = 0; foreach (var g in v.Groups) n += g.Ls.Count; return n; }
        static double PfMs(long t0) { return (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; }

        static void PerfFrame(WeaponsView v, float now, double tgtMs)
        {
            int frame = UnityEngine.Time.frameCount;
            float dt = UnityEngine.Time.unscaledDeltaTime;
            _pmFrames++; if (tgtMs > _pmTgtMax) _pmTgtMax = tgtMs;
            int gc0 = GC.CollectionCount(0);
            if (dt > 0.045f)
            {
                _pmSlow++;
                bool ran = _pmLastRefFrame == frame - 1 || _pmLastRefFrame == frame;   // the frame before is the one whose time the delta shows
                TraceLimited("perfFrame", 1f, "perf: slow frame " + (dt * 1000f).ToString("0") + " ms with the Weapons tab open; the tab's refresh in this or the previous frame: " + (ran ? _pmLastRef.ToString("0.0") + " ms" : "none") +
                    "; GC runs since the last summary: " + (gc0 - _pmGc0) + "; open groups " + v.Groups.FindAll(g => g.Open && g.Expandable).Count + "/" + v.Groups.Count);
            }
            if (now >= _pmNext)
            {
                if (_pmNext > 0f)
                    Trace("perf: last " + (now - (_pmNext - 10f)).ToString("0") + " s: tab ticks " + _pmFrames + ", slow frames (>45 ms) " + _pmSlow + "; refreshes " + _pmRefN + " avg " + (_pmRefN == 0 ? 0 : _pmRefSum / _pmRefN).ToString("0.00") + " ms max " + _pmRefMax.ToString("0.00") +
                        " ms; targeting max " + _pmTgtMax.ToString("0.00") + " ms; rule checks: memo hits " + (PerfDocHit - _pmDocHit) + ", evaluated " + (PerfDocMiss - _pmDocMiss) + "; status texts measured " + (PerfShownMeasure - _pmShown) +
                        "; GC runs gen0/1/2 +" + (gc0 - _pmGc0) + "/" + (GC.CollectionCount(1) - _pmGc1) + "/" + (GC.CollectionCount(2) - _pmGc2) + "; launchers " + PfLaunchers(v) + ", groups " + v.Groups.Count);
                _pmNext = now + 10f; _pmRefSum = 0; _pmRefMax = 0; _pmTgtMax = 0; _pmRefN = 0; _pmFrames = 0; _pmSlow = 0;
                _pmGc0 = gc0; _pmGc1 = GC.CollectionCount(1); _pmGc2 = GC.CollectionCount(2); _pmDocHit = PerfDocHit; _pmDocMiss = PerfDocMiss; _pmShown = PerfShownMeasure;
            }
        }

        void WeaponsTick(WeaponsView v, float now)
        {
            long pt = _debug ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            CheckTargeting(v);
            if (_debug) PerfFrame(v, now, PfMs(pt));
            try { DirWindowTick(v, now); } catch (Exception e) { Trace("directors window: " + e.Message); }
            // the first opening for the unit: all open; while the tab does not fit, the open group taking the most room is
            // closed (one per frame, after the layout of the previous one)
            if (v.Fitting && v.Scroll.ViewportHeight > 1f && v.Scroll.ExtentHeight > 0f)
            {
                if (v.Scroll.ExtentHeight <= v.Scroll.ViewportHeight + 1f) v.Fitting = false;
                else
                {
                    GroupRow big = null;
                    foreach (var gr in v.Groups)
                        if (gr.Open && gr.Expandable && gr.Detail != null && gr.Detail.ActualHeight > 0f && (big == null || gr.Detail.ActualHeight > big.Detail.ActualHeight)) big = gr;
                    if (big == null) v.Fitting = false;
                    else { SetOpen(v, big, false); Refresh(v, true); v.NextRefresh = now + 0.3f; return; }
                }
            }
            if (now < v.NextRefresh) return;
            v.NextRefresh = now + 0.3f;
            long rt = _debug ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            Refresh(v, false);
            if (_debug)
            {
                double ms = PfMs(rt);
                _pmRefN++; _pmRefSum += ms; if (ms > _pmRefMax) _pmRefMax = ms; _pmLastRef = ms; _pmLastRefFrame = UnityEngine.Time.frameCount;
                if (ms > 8.0) TraceLimited("perfRef", 2f, "perf: slow refresh of the tab " + ms.ToString("0.0") + " ms (launchers " + PfLaunchers(v) + ", open groups " + v.Groups.FindAll(g => g.Open && g.Expandable).Count + ")");
            }
        }
    }
}
