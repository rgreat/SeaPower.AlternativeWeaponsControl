// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using Noesis;
using Rgreat.Kit;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// Left click on a cell of the Standing Orders table opens this window (2.4.x, the owner: instead of the click cycle through the levels).
    /// The main table is 3 x 2: the rows are the levels of automatic fire (Free / Tight / Always), the left column "Fire at will" is them against
    /// everything, the right column "Self-defence" is the same levels with the shield (only the unit's threats and attackers); Never and Default sit
    /// in their own row under the table. No small captions: everything a row does is in its tooltip. A click sets the cell (a group line sets its whole
    /// class, a domain heading sets its whole column) and closes the window; the right click on the cell resets to the level above as before.
    /// </summary>
    public partial class AwcPlugin
    {
        static readonly WinFrame SoPkWin = MakePkFrame();
        static SoCtx _pkCtx;
        static List<SoRow> _pkRows;
        static int[] _pkCats;
        static bool _pkGroup, _pkCol;

        static WinFrame MakePkFrame()
        {
            var f = new WinFrame(520f, 340f);   // the start size in screen pixels; the exact size comes from PkFit below: the content is measured and the window grows to it, so the scale of the game's UI (px per unit) cannot cut it
            f.MinW = 430f; f.MinH = 300f;
            f.Id = "alternative-weapons-control-so-picker";
            f.Trace = s => Trace(s);
            f.ResizeTip = () => Loc.T("set.resizeTip");
            return f;
        }

        static void CloseSoPicker()
        {
            try { SoPkWin.Root.LayoutUpdated -= PkFit; } catch { }
            try { SoPkWin.Unmount(); } catch { }
            _pkCtx = null; _pkRows = null; _pkCats = null; _pkCol = false;
        }

        /// <summary>The window of the cell's (or the column's) variants; the current setting (SoState) is highlighted, a click applies and closes.</summary>
        void OpenSoPicker(SoCtx c, string target, List<SoRow> rows, int[] cats, bool group, bool col, UIElement anchor)
        {
            CloseSoPicker();   // a window open for another cell closes first (one at a time)
            try
            {
                var panel = SoPkWin.Locate(anchor, null);
                _pkCtx = c; _pkRows = rows; _pkCats = cats; _pkGroup = group; _pkCol = col;
                SoPkWin.NewRoot();
                var win = SoPkWin.Window();
                var parts = new List<UIElement>();
                parts.Add(PkTitle(Loc.F("so.pk.title", target), CloseSoPicker));   // the kit's TitleBar swaps the text for the common "Alternative Mods" when several mod windows are up (SettingsHub.WindowTitle) - the owner saw that instead of "Set rules for ..."; the picker's own title bar takes the text as it is
                var body = PickerBody(c);
                PkMeasure(body);   // the natural size of the body in UI units, for PkFit
                var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                var area = SoPkWin.Card(scroll);
                area.Margin = new Thickness(12f, 10f, 12f, 10f);   // the frame's own bottom margin is 0: evened out (the owner: the margins are not symmetric)
                parts.Add(area);
                SoPkWin.Assemble(win, parts, area);
                SoPkWin.Mount(panel);
                SoPkWin.Root.LayoutUpdated -= PkFit; SoPkWin.Root.LayoutUpdated += PkFit;   // the fit runs on the first layout, when the game's UI scale is known
            }
            catch (Exception e) { Trace("so picker: " + e); CloseSoPicker(); }
        }

        /// <summary>The apply of a variant: a cell (a group line sets its whole class) or the whole column of a domain heading.</summary>
        void PkApply(int v)
        {
            if (_pkCol) SoSetColumn(_pkCtx, _pkRows, _pkCats, v);
            else SoSetCell(_pkCtx, _pkRows, _pkCats, _pkGroup, v);
            CloseSoPicker();
        }

        /// <summary>The two columns over the three levels, Never and Default in a row of their own under the table; the current one (of this cell) marked.</summary>
        UIElement PickerBody(SoCtx c)
        {
            int state, level; bool aS, aF;
            SoState(c, _pkRows, _pkCats, out state, out level, out aS, out aF);
            bool live = state != -1 && state != 2;   // mixed (a column, a group line): no one value is "the current one", nothing is highlighted
            var args = SoArgs();
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16f) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new StackPanel();
            var right = new StackPanel();
            var lh = PickerHead(Loc.T("so.pk.levels"), Loc.T("so.pk.headPlain"));
            var rh = PickerHead(Loc.T("so.pk.sdHead"), Loc.T("so.pk.headSd"));
            left.Children.Add(lh); right.Children.Add(rh);
            for (int lv = SoFree; lv <= SoHold; lv++)   // the main table: the three levels of automatic fire, plain and self-defence
            {
                int v = lv;
                left.Children.Add(PickerRow(SoChip(0, v, false, false), SoName(lv), Loc.F("so.lvlDesc." + lv, args),
                                            live && level == v, () => PkApply(v)));
                int sd = lv + SoSdBit;
                right.Children.Add(PickerRow(SoChip(0, sd, false, false), SoName(lv), Loc.F("so.lvlDesc." + lv, args) + "\n" + Loc.T("so.pk.sdTip"),   // two short sentences: the level's condition, then the self-defence restriction - the old hint also carried so.sdDesc and so.hintSd, a third paragraph that repeated the second (the owner: too much text)
                                            live && level == sd, () => PkApply(sd), Loc.F("so.pk.sdRow", SoName(lv))));   // the hint's header names the variant: plain and SD rows of the same level showed the same "Weapons Free"
            }
            Grid.SetColumn(left, 0); Grid.SetColumn(right, 2);
            g.Children.Add(left); g.Children.Add(right);
            var sp = new StackPanel { Margin = new Thickness(10f, 10f, 10f, 10f) };   // the body's own padding: even on all four sides
            sp.Children.Add(g);
            sp.Children.Add(new Border { Height = 1f, Background = WC.B(WC.BtnLine), Margin = new Thickness(0f, 10f, 0f, 10f) });   // the row of its own: Never and Default under the table
            var g2 = new Grid();
            g2.ColumnDefinitions.Add(new ColumnDefinition());
            g2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16f) });
            g2.ColumnDefinitions.Add(new ColumnDefinition());
            int defLv; string defName;
            var def = PickerRow(PkDefault(c, out defLv, out defName), Loc.T("so.pk.def"),
                                Loc.T("so.tipAbove") + (defName.Length > 0 ? "\n" + Mk('w', Loc.T("so.pk.def")) + ": " + defName : ""),
                                live && level == SoNone, () => PkApply(SoNone));
            var never = PickerRow(SoChip(0, SoOff, false, false), SoName(SoOff), Loc.F("so.lvlDesc.0", args),
                                  live && level == SoOff, () => PkApply(SoOff));
            Grid.SetColumn(def, 0); Grid.SetColumn(never, 2);
            g2.Children.Add(def); g2.Children.Add(never);
            sp.Children.Add(g2);
            return sp;
        }

        // ---- the window fits its content at any scale of the game's UI

        // The kit sizes a window in screen pixels (WinFrame: W = PixW / k units, k = the game's px per UI unit), while the content is authored
        // in units. The owner's game runs at k ~ 1.33: the window is 391 x 310 units and the body (~270 units) plus the chrome needs more -
        // the scrollbar came up, Default/Never fell below the fold and "Always (even on Hold)" clipped (the owner's example). So the body is
        // measured in units and the window is grown to it on the first layout (k is measurable then): needW/natH + the title (32) + the card's
        // margins (20) and border (2). The player's larger window and the screen's limit win; a manual resize keeps working (only grows here).
        static float _pkNatW = 490f, _pkNatH = 260f;   // the measured natural size of the body in units; the fallback is the last known look

        static void PkMeasure(UIElement body)
        {
            try { body.Measure(new Size(10000f, 10000f)); float w = body.DesiredSize.Width, h = body.DesiredSize.Height;
                  if (w > 50f && h > 50f) { _pkNatW = w; _pkNatH = h; } }   // a failed measure keeps the previous values
            catch { }
        }

        static void PkFit(object sender, Noesis.EventArgs e)
        {
            var root = SoPkWin.Root;
            if (root == null || !SoPkWin.Attached || root.ActualWidth <= 0f) return;
            try
            {
                var a = root.PointToScreen(new Point(0f, 0f)); var b = root.PointToScreen(new Point(100f, 0f));   // as WinFrame.OnLayout: screen px per UI unit
                float k = (float)Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)) / 100f;
                if (k <= 0.01f || float.IsNaN(k)) return;
                float sw = UnityEngine.Screen.width, sh = UnityEngine.Screen.height;
                float needH = _pkNatH + 32f + 20f + 2f + 2f;   // the title bar, the card's margins and border, a hairline of slack for the scrollbar's Auto
                float needW = _pkNatW + 26f + (needH > (sh - 40f) / k ? 14f : 0f);   // the card's margins and border; when the screen caps the height, the scrollbar eats the width
                float w = Math.Min(Math.Max(SoPkWin.W, Math.Max(needW, SoPkWin.MinW)), (sw - 40f) / k);
                float h = Math.Min(Math.Max(SoPkWin.H, Math.Max(needH, SoPkWin.MinH)), (sh - 40f) / k);
                if (Math.Abs(w - root.Width) < 0.5f && Math.Abs(h - root.Height) < 0.5f) return;
                SoPkWin.W = w; SoPkWin.H = h;   // kept for the next opens and the drag's base
                root.Width = w; root.Height = h;   // the next OnLayout pass places the grown window: centred, no move of our own
            }
            catch { }
        }

        /// <summary>The picker's own title bar: the text as given (the kit's one routes through SettingsHub.WindowTitle, which replaces it with the common
        /// "Alternative Mods" when several mod windows are up - the target of the rules would be lost); drag to move, ✕ to close, the kit's look.</summary>
        static FrameworkElement PkTitle(string text, Action close)
        {
            var title = new Grid { Background = WC.B(WC.BtnBg), Height = 32f };
            title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tt = T(text, WC.Text, 14f); tt.Margin = new Thickness(10f, 0f, 0f, 0f); tt.VerticalAlignment = VerticalAlignment.Center;
            title.Children.Add(tt);
            var x = new Button { Content = WinStyle.Cross(10f), Width = 28f, Height = 24f, Padding = new Thickness(0f), Margin = new Thickness(0f, 0f, 4f, 0f),
                                 HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            x.Click += (o, e) => close();
            Grid.SetColumn(x, 1);
            title.Children.Add(x);
            SoPkWin.Draggable(title);
            return title;
        }

        static FrameworkElement PickerHead(string text, string tip)
        {
            var t = T(text, WC.Text, 12f, FontWeights.SemiBold);
            t.Margin = new Thickness(10f, 2f, 10f, 8f);   // the row's own left padding: the heading sits over the row's text
            SetTipWrap(t, tip);
            return t;
        }

        /// <summary>The icon of the Default row and the level it names: what the cell really falls back to without the override -
        /// the level above (the dashed ring, the shape and colour of that level); the game's own rules when there is no level above (the grey ring);
        /// the mixed look when the cells of a column or a group differ. No override of its own has a look of its own: Default is not a value.</summary>
        FrameworkElement PkDefault(SoCtx c, out int lv, out string name)
        {
            int l0 = SoNone; bool first = true, mixed = false, anyAbove = false;
            foreach (var r in _pkRows)
                foreach (var cat in _pkCats)
                {
                    if (!r.Cat[cat]) continue;
                    bool has; int l = SoAboveCached(c, r, cat, out has);
                    if (has) anyAbove = true;
                    if (first) { l0 = l; first = false; } else if (l != l0) mixed = true;
                }
            lv = l0; name = first || mixed ? "" : SoNameM(l0);
            if (first) return SoChip(3, SoOff, false, false);
            if (mixed) return SoChip(2, l0, false, anyAbove);
            return SoChip(anyAbove ? 1 : 3, l0, false, false);
        }

        /// <summary>One variant: the cell icon and the level's name; the full text in the tooltip; the current one highlighted; a click applies.
        /// `title` is the tooltip's header when the row's caption alone would not tell the variants apart (the self-defence rows).</summary>
        FrameworkElement PickerRow(FrameworkElement icon, string name, string tip, bool current, Action apply, string title = null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(0f, 0f, 10f, 0f);
            sp.Children.Add(icon);
            var t1 = T(name, current ? WC.Text : WC.Sub, 12f, current ? FontWeights.SemiBold : FontWeights.Normal);
            t1.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(t1);
            var b = new Border { Child = sp, Padding = new Thickness(10f, 7f, 10f, 7f), Margin = new Thickness(0f, 0f, 0f, 6f), Background = WC.B(current ? WC.Sel : WC.BtnBg),   // compact again (the owner: the rows of (7) grew for no reason and the content stopped fitting the height)
                                 BorderBrush = WC.B(WC.BtnLine), BorderThickness = new Thickness(1f), CornerRadius = new CornerRadius(3f) };
            SetTipWrap(b, Mk('w', title ?? name) + "\n" + tip + "\n\n" + Loc.T("so.pk.apply"));
            if (!current) Hover(b, WC.BtnBg, WC.BtnHover);
            Click(b, apply);
            b.Cursor = Cursors.Hand;
            return b;
        }
    }
}
