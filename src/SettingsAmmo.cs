// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections.Generic;
using System.Globalization;
using Noesis;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The Ammunition tab of the settings window: the gun ammunition of the author's pack (ammunition_fix.txt) in a table - the name from
    /// the game, accuracy (circular error probable, m) and warhead power with the game's own values beside them, editable; the arrow resets
    /// a row to the game's values. Edits go through the same work copy as the other settings (Apply / OK / Cancel, the yellow dot).
    /// Keys of the work copy: "Ammo/&lt;ammunition&gt;/0" (accuracy) and "Ammo/&lt;ammunition&gt;/1" (power).
    /// The two switches above the table show and hide their side partly: Custom accuracy hides the Accuracy columns only, Custom power
    /// the Power columns; the table itself is on while at least one of them is on, and the hidden side keeps its saved values.
    /// The toolbar sorts the rows: Sort: name (the game's ammunition name) and Sort: power (the applied value, the strongest first);
    /// a repeated click reverses the order. The rows come sorted by power, the strongest first, until another order is chosen, and both
    /// sort buttons are shown whenever the table is. The sort is a view state of the window, not a saved setting.
    /// </summary>
    static partial class SettingsWindow
    {
        static bool _ammoFields;
        static string _ammoSort = "pow";       // the chosen order of the rows: "", "name" or "pow" (a view state, not saved); power by default
        static bool _ammoSortDesc = true;      // the direction of that order: power, the strongest first

        static bool IsAmmo(string key) { return key != null && key.StartsWith("Ammo/", StringComparison.Ordinal); }

        /// <summary>Custom accuracy is on: the Accuracy columns are shown and its values are applied.</summary>
        static bool AmmoAccOn() { return Flag("Guns/AmmunitionFixAccuracy"); }

        /// <summary>Custom power is on: the Power columns are shown and its values are applied.</summary>
        static bool AmmoPowOn() { return Flag("Guns/AmmunitionFixPower"); }

        static void AmmoKey(string key, out string name, out int which)
        {
            int i = key.LastIndexOf('/');
            name = key.Substring(5, i - 5); which = key[i + 1] == '1' ? 1 : 0;
        }

        static string Fmt(float v) { return float.IsNaN(v) ? "" : v.ToString("0.###", CultureInfo.InvariantCulture); }

        /// <summary>What is applied now: the player's value, else the pack's, else the game's.</summary>
        static string AmmoSavedText(string key)
        {
            string n; int w; AmmoKey(key, out n, out w);
            float v = AwcPlugin.AmmoEffective(n, w);
            if (float.IsNaN(v)) { var g = AwcPlugin.AmmoGameValues(n); v = w == 0 ? g.Cep : g.Power; }
            return float.IsNaN(v) ? "0" : Fmt(v);
        }

        static string AmmoDefaultText(string key)
        {
            string n; int w; AmmoKey(key, out n, out w);
            float v = AwcPlugin.AmmoPack(n, w);
            if (float.IsNaN(v)) { var g = AwcPlugin.AmmoGameValues(n); v = w == 0 ? g.Cep : g.Power; }
            return float.IsNaN(v) ? "0" : Fmt(v);
        }

        /// <summary>"default: pack value" and "game: the game's own value".</summary>
        static string AmmoHint(string name, int w, float game)
        {
            float p = AwcPlugin.AmmoPack(name, w); if (float.IsNaN(p)) p = game;
            string ps = Fmt(p), gs = Fmt(game);
            return Loc.F("set.default", ps.Length == 0 ? "?" : ps) + "\n" + Loc.F("set.gameVal", gs.Length == 0 ? "?" : gs);
        }

        static List<string> _ammoRows;          // the table of the work copy: names in the order shown

        static void AmmoEnsureField(string n)
        {
            if (AmmoField(n, 0) != null) return;
            Fields.Add(new Field { Tab = "tabs.guns", Group = "grp.ammoList", Key = "Ammo/" + n + "/0", Label = n, Unit = "", Kind = Kind.Number, Step = 1f, Min = 0f, Max = 100000f });
            Fields.Add(new Field { Tab = "tabs.guns", Group = "grp.ammoList", Key = "Ammo/" + n + "/1", Label = n, Unit = "", Kind = Kind.Number, Step = 0.1f, Min = 0f, Max = 100000f });
        }

        static void EnsureAmmoFields()
        {
            _ammoFields = true;
            _ammoRows = AwcPlugin.AmmoListNames();
            foreach (var n in AwcPlugin.AmmoNames()) AmmoEnsureField(n);
            foreach (var n in _ammoRows) AmmoEnsureField(n);
            AmmoSortRows();
        }

        /// <summary>The window is (re)loaded from the saved settings: the table is the saved list again.</summary>
        static void AmmoReload()
        {
            if (!_ammoFields) return;
            _ammoRows = AwcPlugin.AmmoListNames();
            foreach (var n in _ammoRows) AmmoEnsureField(n);
            AmmoSortRows();
        }

        /// <summary>The table differs from the saved list (a row added or taken off). The comparison ignores the ORDER: the rows
        /// are sorted for the view (Sort: name / Sort: power) and the sort is a view state, not a saved setting - an order-sensitive
        /// check kept the yellow dot of the Ammunition tab lit forever, even right after Apply.</summary>
        static bool AmmoListDirty()
        {
            if (!_ammoFields || _ammoRows == null) return false;
            var s = AwcPlugin.AmmoListNames();
            if (s.Count != _ammoRows.Count) return true;
            var view = new HashSet<string>(_ammoRows, StringComparer.OrdinalIgnoreCase);
            foreach (var n in s) if (!view.Contains(n)) return true;
            return false;
        }

        /// <summary>The name a row is shown under: the game's name of the ammunition, else its id.</summary>
        static string AmmoRowTitle(string n)
        {
            var g = AwcPlugin.AmmoGameValues(n);
            return g.Title == "?" || string.IsNullOrEmpty(g.Title) ? n : g.Title + " (" + n + ")";
        }

        static int AmmoCmpTitle(string a, string b) { return string.Compare(AmmoRowTitle(a), AmmoRowTitle(b), StringComparison.CurrentCultureIgnoreCase); }

        /// <summary>The shown power of a row: the value that applies (the player's, else the pack's, else the game's).</summary>
        static float AmmoRowPower(string n)
        {
            float v = AwcPlugin.AmmoEffective(n, 1);
            if (float.IsNaN(v)) { var g = AwcPlugin.AmmoGameValues(n); v = g.Power; }
            return float.IsNaN(v) ? 0f : v;
        }

        /// <summary>Puts the rows into the chosen order ("", "name" or "pow").</summary>
        static void AmmoSortRows()
        {
            if (_ammoRows == null) return;
            if (_ammoSort == "name") _ammoRows.Sort((a, b) => _ammoSortDesc ? -AmmoCmpTitle(a, b) : AmmoCmpTitle(a, b));
            else if (_ammoSort == "pow")
                _ammoRows.Sort((a, b) =>
                {
                    float ka = AmmoRowPower(a), kb = AmmoRowPower(b);
                    if (Math.Abs(ka - kb) < 1e-4f) return AmmoCmpTitle(a, b);   // ties stay by name
                    int r = ka < kb ? -1 : 1;
                    return _ammoSortDesc ? -r : r;
                });
        }

        /// <summary>A sort button: choose the key, or reverse it when it is chosen already.</summary>
        static void AmmoSortClick(string what)
        {
            if (_ammoSort == what) _ammoSortDesc = !_ammoSortDesc;
            else { _ammoSort = what; _ammoSortDesc = what == "pow"; }   // name: A..z first; power: the strongest first
            AmmoSortRows();
            Show();
        }

        static string AmmoSortMark(string what) { return _ammoSort != what ? "" : _ammoSortDesc ? " ▼" : " ▲"; }

        static Field AmmoField(string name, int which)
        {
            string k = "Ammo/" + name + "/" + which;
            foreach (var f in Fields) if (f.Key == k) return f;
            return null;
        }

        /// <summary>Apply: the values that differ from the pack / the game become the player's values; the side whose switch is off keeps its saved values. Every Apply ends with the version bump and the immediate rebuild of the open tabs' ammunition hints (AmmoSpecsApplied) - also when nothing in the table changed: the switches and the multipliers go through the config entries and can change the hints alone.</summary>
        static void AmmoCommit()
        {
            try { AmmoCommitValues(); }
            finally
            {
                // every Apply: the weapons tabs rebuild their ammunition hints at once, in the click itself (the accuracy / power can
                // have changed, also the multiplier). AFTER the save above: the hints read the saved values (AmmoEffective), a rebuild
                // before it would put the old ones back. The tab's own rebuild waits for its 0.3 s tick, which can sit idle while the
                // settings window is over the game - the open tab kept the old hint until the active unit changed.
                AwcPlugin.AmmoDataVer++;
                AwcPlugin.AmmoSpecsApplied();
            }
        }

        static void AmmoCommitValues()
        {
            if (!_ammoFields) return;
            bool acc = AmmoAccOn(), pow = AmmoPowOn();
            bool any = AmmoListDirty();
            foreach (var f in Fields) if (IsAmmo(f.Key) && !Same(Get(f), Saved(f))) { any = true; break; }
            if (!any) return;
            var user = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            var inRows = new HashSet<string>(_ammoRows, StringComparer.OrdinalIgnoreCase);
            foreach (var n in AwcPlugin.AmmoNames())
                if (!inRows.Contains(n)) user[n] = new[] { float.NaN, float.NaN, float.NaN, 1f };   // pack ammunition taken off the table
            foreach (var n in _ammoRows)
            {
                var v = new[] { float.NaN, float.NaN, float.NaN, float.NaN };
                for (int i = 0; i < 2; i++)
                {
                    if (i == 0 && !acc || i == 1 && !pow)
                    {
                        float u = AwcPlugin.AmmoUser(n, i);   // the hidden side: what was saved stays saved, the editors are not shown
                        if (!float.IsNaN(u)) v[i] = u;
                        continue;
                    }
                    var f = AmmoField(n, i); if (f == null) continue;
                    float w; if (!TryNum(Get(f), out w)) continue;
                    float b = AwcPlugin.AmmoPack(n, i);
                    if (float.IsNaN(b)) { var g = AwcPlugin.AmmoGameValues(n); b = i == 0 ? g.Cep : g.Power; }
                    if (float.IsNaN(b) || Math.Abs(w - b) > 1e-5f) v[i] = w;
                }
                if (!AwcPlugin.AmmoIsPack(n)) { v[2] = 1f; order.Add(n); }
                if (!float.IsNaN(v[0]) || !float.IsNaN(v[1]) || !float.IsNaN(v[2])) user[n] = v;
            }
            AwcPlugin.AmmoSaveUser(user, order);
        }

        static void AmmoSetAll(Func<string, int, float> value)
        {
            bool acc = AmmoAccOn(), pow = AmmoPowOn();
            foreach (var n in _ammoRows)
                for (int i = 0; i < 2; i++)
                {
                    if (i == 0 && !acc || i == 1 && !pow) continue;   // the hidden side is left as it is
                    float v = value(n, i); var f = AmmoField(n, i);
                    if (f != null && !float.IsNaN(v)) _work[f.Key] = Fmt(v);
                }
            Show();
        }

        static float GameValue(string n, int i) { var g = AwcPlugin.AmmoGameValues(n); return i == 0 ? g.Cep : g.Power; }

        static void AmmoTable()
        {
            _body.Children.Add(GroupTitle(Loc.T("grp.ammoList")));
            var note = new TextBlock { Text = Loc.T("ammo.note"), Foreground = B(CDim), FontSize = 11f, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12f, 0f, 12f, 6f) };
            _body.Children.Add(note);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12f, 0f, 12f, 6f) };
            bar.Children.Add(Btn(Loc.T("ammo.resetAll"), () => AmmoSetAll((n, i) => GameValue(n, i))));
            bar.Children.Add(Btn(Loc.T("ammo.restorePack"), () => AmmoSetAll((n, i) => { float p = AwcPlugin.AmmoPack(n, i); return float.IsNaN(p) ? GameValue(n, i) : p; })));
            bar.Children.Add(Btn(Loc.T("ammo.sortName") + AmmoSortMark("name"), () => AmmoSortClick("name")));
            bar.Children.Add(Btn(Loc.T("ammo.sortPower") + AmmoSortMark("pow"), () => AmmoSortClick("pow")));
            _body.Children.Add(bar);
            _body.Children.Add(AmmoHeader());
            foreach (var n in _ammoRows.ToArray()) _body.Children.Add(AmmoRow(n));
            AmmoAdder();
        }

        /// <summary>"Add ammunition": an edit box with a drop-down list under it. The list holds every projectile ammunition of the game that is not in the table
        /// ("translated name (id)"); typing filters it; choosing an item adds a row.</summary>
        static void AmmoAdder()
        {
            var pan = new StackPanel { Margin = new Thickness(12f, 8f, 12f, 8f) };
            _body.Children.Add(pan);
            var have = new HashSet<string>(_ammoRows, StringComparer.OrdinalIgnoreCase);
            var items = new List<KeyValuePair<string, string>>();   // text, id
            foreach (var n in AwcPlugin.AllGunAmmo())
            {
                if (have.Contains(n)) continue;
                var t = AwcPlugin.AmmoGameValues(n).Title;
                items.Add(new KeyValuePair<string, string>(t == "?" || string.IsNullOrEmpty(t) ? n : t + " (" + n + ")", n));
            }
            items.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.CurrentCultureIgnoreCase));

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var lab = Text(Loc.T("ammo.add"), CDim, 12f); lab.Margin = new Thickness(0f, 0f, 8f, 0f); row.Children.Add(lab);
            var box = Edit("", 380f); box.TextAlignment = TextAlignment.Left; row.Children.Add(box);
            var arrow = new Button { Content = "▼", Width = 26f, Height = 24f, Padding = new Thickness(0f), Margin = new Thickness(2f, 0f, 0f, 0f) };
            row.Children.Add(arrow);
            pan.Children.Add(row);

            var list = new StackPanel();
            var scroll = new ScrollViewer { MaxHeight = 220f, Width = 480f, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed,
                                            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Background = B(CField), Margin = new Thickness(0f, 2f, 0f, 0f) };
            pan.Children.Add(scroll);

            Action fill = () =>
            {
                list.Children.Clear();
                string q = (box.Text ?? "").Trim(); int shown = 0, total = 0;
                foreach (var it in items)
                {
                    if (q.Length > 0 && it.Key.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                    total++;
                    if (shown >= 80) continue;
                    shown++;
                    string nm = it.Value;
                    var b = new Button { Content = it.Key, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8f, 2f, 8f, 2f), MinHeight = 22f };
                    b.Click += (o, e) =>
                    {
                        _ammoRows.Add(nm); AmmoEnsureField(nm);
                        var g = AwcPlugin.AmmoGameValues(nm);
                        _work["Ammo/" + nm + "/0"] = Fmt(g.Cep); _work["Ammo/" + nm + "/1"] = Fmt(g.Power);
                        AmmoSortRows();
                        _reshow = 1;
                    };
                    list.Children.Add(b);
                }
                if (total > shown) list.Children.Add(Text(Loc.F("ammo.more", (total - shown).ToString()), CDim, 11f));
                if (total == 0) list.Children.Add(Text(Loc.T("ammo.none"), CDim, 11f));
            };
            Action open = () => { fill(); scroll.Visibility = Visibility.Visible; };
            arrow.Click += (o, e) => { if (scroll.Visibility == Visibility.Visible) scroll.Visibility = Visibility.Collapsed; else open(); };
            box.GotFocus += (o, e) => open();
            box.TextChanged += (o, e) => open();
        }

        /// <summary>The columns of a row: the name always, then the Accuracy and the Power pairs only while their switches are on, then the tools.</summary>
        static Grid AmmoColumns()
        {
            var g = new Grid { Background = B(Color.FromArgb(0, 0, 0, 0)) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star), MinWidth = 200f });
            if (AmmoAccOn())
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(124f) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78f) });
            }
            if (AmmoPowOn())
            {
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(124f) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78f) });
            }
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30f) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30f) });
            return g;
        }

        static FrameworkElement AmmoHeader()
        {
            var g = AmmoColumns();
            int c = 0;
            var tn = Text(Loc.T("ammo.colName"), CDim, 11f); Grid.SetColumn(tn, c++); g.Children.Add(tn);
            if (AmmoAccOn()) { var t = Text(Loc.T("ammo.colCep"), CDim, 11f); Grid.SetColumn(t, c); Grid.SetColumnSpan(t, 2); c += 2; g.Children.Add(t); }
            if (AmmoPowOn()) { var t = Text(Loc.T("ammo.colPower"), CDim, 11f); Grid.SetColumn(t, c); Grid.SetColumnSpan(t, 2); c += 2; g.Children.Add(t); }
            return new Border { Child = g, Padding = new Thickness(12f, 4f, 6f, 2f) };
        }

        static FrameworkElement AmmoRow(string name)
        {
            var fc = AmmoField(name, 0); var fp = AmmoField(name, 1);
            bool acc = AmmoAccOn(), pow = AmmoPowOn();   // the switch off: the side has no editor, its saved values stay
            var g = AmmoColumns();
            var outer = new Border { Child = g, Padding = new Thickness(12f, 3f, 6f, 3f), Background = B(Color.FromArgb(0, 0, 0, 0)) };
            var game = AwcPlugin.AmmoGameValues(name);

            var lab = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var dot = new Ellipse { Width = 6f, Height = 6f, Fill = B(CWarn), Margin = new Thickness(0f, 0f, 6f, 0f), VerticalAlignment = VerticalAlignment.Center };
            lab.Children.Add(dot);
            lab.Children.Add(Text(game.Title == "?" ? name : game.Title, CText));
            if (game.Title != "?") { var id = Text(name, CDim, 10.5f); id.Margin = new Thickness(8f, 0f, 0f, 0f); lab.Children.Add(id); }
            g.Children.Add(lab);

            Action mark = () =>
            {
                dot.Visibility = Same(Get(fc), Saved(fc)) && Same(Get(fp), Saved(fp)) ? Visibility.Hidden : Visibility.Visible;
                UpdateStatus(); UpdateTabDots();
            };
            _marks.Add(mark);
            int c = 1;
            Action rc = null, rp = null;
            if (acc)
            {
                var ec = NumberEditor(fc, mark, out rc); Grid.SetColumn(ec, c++); g.Children.Add(ec);
                var gc = Text(AmmoHint(name, 0, game.Cep), CDim, 11f); gc.Margin = new Thickness(8f, 0f, 0f, 0f); Grid.SetColumn(gc, c++); g.Children.Add(gc);
            }
            if (pow)
            {
                var ep = NumberEditor(fp, mark, out rp); Grid.SetColumn(ep, c++); g.Children.Add(ep);
                var gp = Text(AmmoHint(name, 1, game.Power), CDim, 11f); gp.Margin = new Thickness(8f, 0f, 0f, 0f); Grid.SetColumn(gp, c++); g.Children.Add(gp);
            }

            var rst = new Button { Content = "↺", Width = 24f, Height = 22f, Padding = new Thickness(0f), HorizontalAlignment = HorizontalAlignment.Right };
            try { ToolTipService.SetToolTip(rst, Loc.T("set.resetTip")); } catch { }
            rst.Click += (o, e) =>
            {
                if (acc) _work[fc.Key] = AmmoDefaultText(fc.Key);
                if (pow) _work[fp.Key] = AmmoDefaultText(fp.Key);
                if (rc != null) rc(); if (rp != null) rp();
                mark();
            };
            Grid.SetColumn(rst, c++); g.Children.Add(rst);

            var del = new Button { Content = "✕", Width = 24f, Height = 22f, Padding = new Thickness(0f), HorizontalAlignment = HorizontalAlignment.Right };
            try { ToolTipService.SetToolTip(del, Loc.T("ammo.removeTip")); } catch { }
            del.Click += (o, e) =>
            {
                _ammoRows.RemoveAll(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
                _work[fc.Key] = Fmt(GameValue(name, 0)); _work[fp.Key] = Fmt(GameValue(name, 1));   // a removed row is the game's own again
                _reshow = 1;
            };
            Grid.SetColumn(del, c); g.Children.Add(del);

            mark();
            outer.MouseEnter += (o, e) =>
            {
                outer.Background = B(CHl);
                _help.Inlines.Clear();
                var r = new Run(game.Title == "?" ? name : game.Title + " (" + name + ")"); r.FontWeight = FontWeight.Bold; r.Foreground = B(CText);
                _help.Inlines.Add(r);
                _help.Inlines.Add(new Run(" - " + Loc.T("ammo.note")));
            };
            outer.MouseLeave += (o, e) => outer.Background = B(Color.FromArgb(0, 0, 0, 0));
            return outer;
        }
    }
}
