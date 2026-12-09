// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Noesis;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The beta game's Standing Orders screen (TacticalDoctrineContentView: tabs Global / Formation / Unit, a list of expanders "Fixed Wing Aircrafts", "Helicopters", "Surface Vessels",
    /// "Automatic Engagement", "Global Rules"). A section of the mod is put in front of "Automatic Engagement" in every tab: a category of the game's own list (so it looks like the others and
    /// the screen lays it out), whose body the mod fills with the matrix (SoPanel.cs). The tab decides the scope: the rule set of its doctrine (Taskforce / Formation / Unit).
    /// Everything runs on events, nothing polls: the view's DataContextChanged / Loaded give the view model; CollectionChanged of Tabs and of every tab's Items say that the game made its list again
    /// (the category is put back at the next frame, not inside the event: the list is being changed); the expander is caught by a class handler of Expander.Loaded (SoExpanderLoaded: its DataContext is the mod's category); the view's LayoutUpdated titles it and builds its body before it is drawn;
    /// Expanded / Unloaded of the expander and PropertyChanged of the rule set (ResolvedRules, IsSet) say when the body must be built again.
    /// </summary>
    public partial class AwcPlugin
    {
        static readonly List<WeakReference> SoVms = new List<WeakReference>();   // TacticalDoctrineViewModel seen by a view
        static readonly ConditionalWeakTable<object, object> SoSeen = new ConditionalWeakTable<object, object>();   // view models / item lists that are already listened to
        static readonly ConditionalWeakTable<object, SoCtx> SoMine = new ConditionalWeakTable<object, SoCtx>();   // the mod's category view model -> its context
        static readonly List<SoCtx> SoAll = new List<SoCtx>();
        static bool _soInject, _soWinDirty, _soReset;

        static void DoctrineViewCreated(object __instance)
        {
            var view = __instance as FrameworkElement;
            if (view == null) return;
            SoHookExpanders();
            try
            {
                view.DataContextChanged += (s, e) => { var a = Instance; if (a != null) a.SoViewModel(view); };
                view.Loaded += (s, e) => { var a = Instance; if (a != null) a.SoViewModel(view); };
                view.LayoutUpdated += (s, e) => { var a = Instance; if (a != null) a.SoLayout(view); };
            }
            catch (Exception e) { Trace("standing orders screen: hooking the view " + e.Message); }
        }

        /// <summary>The view got its view model: listen to its tabs.</summary>
        void SoViewModel(FrameworkElement view)
        {
            try
            {
                if (!SoReady()) return;
                var dc = view.DataContext;
                if (dc == null || R.P(dc, "Tabs") == null) return;
                object seen;
                if (!SoSeen.TryGetValue(dc, out seen))
                {
                    SoSeen.Add(dc, dc);
                    lock (SoVms) { SoVms.RemoveAll(w => !w.IsAlive); SoVms.Add(new WeakReference(dc)); }
                    var tabs = R.P(dc, "Tabs") as INotifyCollectionChanged;
                    if (tabs != null) tabs.CollectionChanged += (s, e) => _soInject = true;
                    var np = dc as INotifyPropertyChanged;
                    if (np != null) np.PropertyChanged += (s, e) =>
                    {
                        if (e.PropertyName != "SelectedTab") return;
                        foreach (var c in SoAll) if (ReferenceEquals(c.Vm, dc)) c.Tries = 0;
                    };
                    Trace("standing orders screen: view model " + dc.GetType().Name + " listened to");
                }
                _soInject = true;
            }
            catch (Exception e) { TraceLimited("so-vm", 30f, "standing orders screen: " + e); }
        }

        bool SoReady()
        {
            if (_tObjectBase == null) { try { InitWeaponTypes(GameAssembly()); } catch (Exception e) { TraceLimited("so-init", 30f, "standing orders: init " + e.Message); } }
            if (!SoAvailable) { TraceLimited("so-na", 30f, "standing orders screen: not available (legacy " + _legacy + ", rules " + RulesAvailable + ")"); return false; }
            return true;
        }

        /// <summary>Called every frame, but does something only after an event asked for it (the lists are not changed inside their own events).</summary>
        void SoPump()
        {
            if (_soReset) { _soReset = false; SoDropAll(); _soInject = true; }   // a mission / a save is loading: nothing of the old one is kept
            if (_soWinDirty) { _soWinDirty = false; SoWindowStep(); }
            if (!_soInject) return;
            _soInject = false;
            if (!SoReady()) return;
            SoAll.RemoveAll(c =>
            {
                bool gone = c.Items != null && !c.Items.Contains(c.Cvm);
                if (!gone && c.Vm != null && c.Tab != null) { var vt = R.P(c.Vm, "Tabs") as IList; if (vt != null && !vt.Contains(c.Tab)) gone = true; }   // the game rebuilt the tab (Unit / Formation on a new selection): the old one is gone with its section
                if (gone && c.OnSet != null) { try { ((INotifyPropertyChanged)c.Set).PropertyChanged -= c.OnSet; } catch { } }
                return gone;
            });
            var vms = new List<object>();
            lock (SoVms) { SoVms.RemoveAll(w => !w.IsAlive); foreach (var w in SoVms) { var v = w.Target; if (v != null) vms.Add(v); } }
            foreach (var vm in vms)
            {
                try
                {
                    var tabs = R.P(vm, "Tabs") as IList;
                    if (tabs == null) continue;
                    foreach (var tab in tabs)
                    {
                        var items = R.P(tab, "Items");
                        object seen;
                        if (items != null && !SoSeen.TryGetValue(items, out seen))
                        {
                            SoSeen.Add(items, items);
                            var nc = items as INotifyCollectionChanged;
                            if (nc != null) nc.CollectionChanged += (s, e) => _soInject = true;
                        }
                    }
                    SoInjectData(vm);
                }
                catch (Exception e) { TraceLimited("so-screen", 30f, "standing orders screen: " + e); }
            }
        }

        /// <summary>A load screen starts (event: LoadScreenPrefix): the sections of the old mission go (their rule sets and units are gone); the screen gets new ones when it is built / shown again.</summary>
        void SoDropAll()
        {
            try { CloseSoWindow(); } catch { }
            try { CloseSoMenu(); } catch { }
            foreach (var c in SoAll)
            {
                if (c.OnSet != null) { try { ((INotifyPropertyChanged)c.Set).PropertyChanged -= c.OnSet; } catch { } }
                try { if (c.Items != null && c.Cvm != null) c.Items.Remove(c.Cvm); } catch { }
            }
            SoAll.Clear();
            Trace("standing orders: sections dropped (a mission is loading)");
        }

        /// <summary>The mod's category goes in front of the rule editor's one in every tab (once).</summary>
        void SoInjectData(object dc)
        {
            var tabs = R.P(dc, "Tabs") as IList;
            if (tabs == null) return;
            foreach (var tab in tabs)
            {
                var items = R.P(tab, "Items") as IList;
                if (items == null) continue;
                int ae = -1;
                for (int i = 0; i < items.Count; i++) if (R.P(items[i], "RulePanel") != null) { ae = i; break; }
                if (ae < 0) { TraceLimited("so-ae", 20f, "standing orders: a tab without the rule editor category (" + items.Count + " items)"); continue; }
                SoCtx have;
                var doctrine = R.F(R.P(items[ae], "RulePanel"), "_doctrine");
                var set = doctrine == null ? null : R.P(doctrine, "AutoEngageRuleSet");
                if (ae > 0 && SoMine.TryGetValue(items[ae - 1], out have))
                {
                    SoRevalidate(have, doctrine, set);
                    continue;
                }
                if (set == null) { TraceLimited("so-set", 20f, "standing orders: no rule set (doctrine " + (doctrine != null) + ")"); continue; }
                object shared = null;   // an item of the tab that is shown: the category needs one visible item to be visible; the mod replaces what it shows
                foreach (var cat in items)
                {
                    var its = R.P(cat, "Items") as IList;
                    if (its != null) foreach (var it in its) if (shared == null && R.B(R.P(it, "IsVisible"))) shared = it;
                }
                if (shared == null) { TraceLimited("so-shared", 20f, "standing orders: no visible item in the tab"); continue; }
                System.Reflection.ConstructorInfo ctor = null;
                foreach (var ci in items[ae].GetType().GetConstructors()) { var ps = ci.GetParameters(); if (ps.Length >= 2 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(string)) { ctor = ci; break; } }
                if (ctor == null) { TraceLimited("so-ctor", 20f, "standing orders: category constructor not found"); continue; }
                var cargs = new object[ctor.GetParameters().Length];   // (headerKey, iconKey, isExpanded = false, getIsVisible = null)
                for (int i = 0; i < cargs.Length; i++) { var pt = ctor.GetParameters()[i]; cargs[i] = i == 0 ? "AutoEngage" : i == 1 ? (R.S(R.P(items[ae], "IconKey")) ?? "AutoEngage") : pt.ParameterType.IsValueType ? Activator.CreateInstance(pt.ParameterType) : null; }
                var cvm = ctor.Invoke(cargs);
                (R.P(cvm, "Items") as IList).Add(shared);
                var ctx = new SoCtx { Set = set, Shared = shared, Born = UnityEngine.Time.unscaledTime }; SoAll.Add(ctx);
                SoUnits(R.F(doctrine, "_ownerObject"), ctx);
                ctx.Embedded = true; ctx.Cvm = cvm; ctx.Items = items; ctx.Vm = dc; ctx.Tab = tab; ctx.Fill = true;
                var setNp = set as INotifyPropertyChanged;
                if (setNp != null) { ctx.OnSet = (s, e) => { if (e.PropertyName == "ResolvedRules" || e.PropertyName == "IsSet") ctx.Fill = true; }; setNp.PropertyChanged += ctx.OnSet; }
                SoMine.Add(cvm, ctx);
                items.Insert(ae, cvm);
                Trace("standing orders: section added to a tab (" + ctx.Units.Count + " unit(s))");
            }
        }

        /// <summary>The section is already there: does it still describe the doctrine's rule set and the units of its owner (another mission, units added / lost)? If not, it is brought up to date.</summary>
        void SoRevalidate(SoCtx have, object doctrine, object set)
        {
            if (set != null && !ReferenceEquals(have.Set, set))
            {
                if (have.OnSet != null) { try { ((INotifyPropertyChanged)have.Set).PropertyChanged -= have.OnSet; } catch { } }
                have.Set = set;
                var np = set as INotifyPropertyChanged;
                if (np != null && have.OnSet != null) np.PropertyChanged += have.OnSet;
                have.Own = null; have.Above.Clear(); have.Rule.Clear(); have.Sig = null; have.AboveSig = null; have.BuildSig = null;
                have.Rows = null; have.Fill = true;
            }
            if (doctrine == null) return;
            var fresh = new SoCtx();
            SoUnits(doctrine == null ? null : R.F(doctrine, "_ownerObject"), fresh);
            bool same = fresh.Units.Count == have.Units.Count;
            for (int i = 0; same && i < fresh.Units.Count; i++) if (!ReferenceEquals(fresh.Units[i], have.Units[i])) same = false;
            if (!same)
            {
                have.Units.Clear(); have.Units.AddRange(fresh.Units);
                have.Rows = null; have.Fill = true;
                Trace("standing orders: units of the section changed (" + have.Units.Count + " unit(s))");
            }
        }

        static void SoUnits(object owner, SoCtx ctx)
        {
            if (owner == null) return;
            string tn = owner.GetType().Name;
            if (tn == "Taskforce")
            {
                var all = R.P(owner, "_taskforceUnits") as IEnumerable ?? R.F(owner, "_taskforceUnits") as IEnumerable;
                if (all != null) foreach (var u in all) if (u != null) ctx.Units.Add(u);
            }
            else if (tn == "UnitFormation")
            {
                var st = R.P(owner, "Stations") as IEnumerable;
                if (st != null) foreach (var s in st) { var u = R.P(s, "UnitObject"); if (u != null) ctx.Units.Add(u); }
            }
            else ctx.Units.Add(owner);
            ctx.Scope = tn == "Taskforce" ? ScopeTaskforce : tn == "UnitFormation" ? ScopeFormation : ScopeUnit;
        }

        /// <summary>The layout of the view is done (the expander of a new category exists now): find it, title it, hook it, build its body when asked.</summary>
        void SoLayout(FrameworkElement view)
        {
            if (SoAll.Count == 0) return;
            try
            {
                foreach (var c in SoAll) if (c.Exp != null && c.Fill) SoFill(c.Exp, c);
                foreach (var c in SoAll) SoFit(c);
            }
            catch (Exception e) { TraceLimited("so-layout", 30f, "standing orders screen: " + e); }
        }

        /// <summary>
        /// The rows scroll by themselves under the fixed header. The whole section (its expander: title + presets + header row + rows + foot) takes the whole height of the left pane it sits in (no second scroll bar; the window height is only traced, and used when the pane is not found).
        /// </summary>
        static void SoFit(SoCtx c)
        {
            var sc = c.Scroll; var ex = c.Exp; var view = c.View;
            if (sc == null || ex == null || view == null || !ex.IsExpanded) return;
            if (c.FitWait > 0) { c.FitWait--; return; }   // the layout that followed our own change still shows old sizes
            float vh = view.ActualHeight, eh = ex.ActualHeight;
            if (vh <= 0f || eh <= 0f) return;
            float win = vh, pane = 0f; ScrollViewer pv = null;
            bool gotWin = false;
            for (DependencyObject up = view; up != null; up = VisualTreeHelper.GetParent(up))
            {
                var fe = up as FrameworkElement;
                if (fe != null && !gotWin && fe.ActualHeight > vh + 8f) { win = fe.ActualHeight; gotWin = true; }
            }
            for (DependencyObject up = ex; up != null; up = VisualTreeHelper.GetParent(up))
            {
                var sv = up as ScrollViewer;
                if (sv != null && sv.ActualHeight > 0f) { pane = sv.ActualHeight; pv = sv; break; }
            }
            float mh;
            if (pv != null && pv.ViewportHeight > 0f && pv.ExtentHeight > 0f)
                mh = pv.ViewportHeight - (pv.ExtentHeight - sc.ActualHeight) - 1f;   // everything in the left pane except the rows (margins included) is what the pane's own extent says; the rows take the rest
            else
                mh = (pane > 0f ? pane : 0.8f * win) - (eh - sc.ActualHeight) - 4f;
            mh = Math.Max(100f, mh);
            if (Math.Abs(sc.MaxHeight - mh) > 2f)
            {
                sc.MaxHeight = mh; c.FitWait = 1;
                TraceLimited("so-fit", 2f, "standing orders: height window " + (int)win + " pane " + (int)pane + " (extent " + (pv == null ? 0 : (int)pv.ExtentHeight) + ") section " + (int)eh + " rows now " + (int)sc.ActualHeight + " -> " + (int)mh);
            }
        }

        static bool _soExpHooked;

        /// <summary>The expander of the mod's category is caught when it is loaded (a class handler of Loaded for every Expander, registered once): its DataContext is the
        /// category's view model, which says whose it is. No search of the visual tree; a tab shown again loads its expander again.</summary>
        static void SoHookExpanders()
        {
            if (_soExpHooked) return;
            _soExpHooked = true;
            try
            {
                EventManager.RegisterClassHandler(typeof(Expander), FrameworkElement.LoadedEvent, new RoutedEventHandler(SoExpanderLoaded));
                Trace("standing orders screen: expanders listened to (Loaded)");
            }
            catch (Exception e) { Trace("standing orders screen: the expanders cannot be listened to: " + e.Message); }
        }

        static void SoExpanderLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var ex = sender as Expander;
                if (ex == null || SoAll.Count == 0) return;
                object dc = ex.DataContext; SoCtx ctx;
                if (dc == null || !SoMine.TryGetValue(dc, out ctx) || ReferenceEquals(ctx.Exp, ex) || !SoAll.Contains(ctx)) return;   // (a section already dropped is not taken up again)
                FrameworkElement view = null;   // the Standing Orders view above it (its size is what the section fits into)
                for (DependencyObject up = VisualTreeHelper.GetParent(ex); up != null; up = VisualTreeHelper.GetParent(up))
                {
                    var fe = up as FrameworkElement;
                    if (fe != null && fe.GetType().Name == "TacticalDoctrineContentView") { view = fe; break; }
                }
                ctx.View = view;
                var a = Instance; if (a != null) a.SoAttachExpander(ctx, ex);
            }
            catch (Exception x) { TraceLimited("so-exp", 30f, "standing orders screen: expander " + x.Message); }
        }

        void SoAttachExpander(SoCtx ctx, Expander ex)
        {
            ctx.Exp = ex; ctx.Fill = true; ctx.Tries = 0;
            if (ReferenceEquals(ctx.ExHooked, ex)) return;
            ctx.ExHooked = ex;
            ex.Expanded += (s, e) => { ctx.Fill = true; ctx.Tries = 0; _soInject = true; };   // opening: the units / rule set are checked again
            ex.Collapsed += (s, e) => { ctx.Rows = null; ctx.Fill = true; };
            ex.Unloaded += (s, e) => { if (ReferenceEquals(ctx.Exp, ex)) { ctx.Exp = null; ctx.Slot = null; ctx.Cur = null; ctx.Tries = 0; } };
        }

        void SoFill(Expander ex, SoCtx ctx)
        {
            SoHookHeader(ex, ctx);
            var title = Loc.T("so.title");
            var hdr = FirstText(ex.Header as DependencyObject);
            SoDecorateHeader(hdr, title);
            SoSide(ctx, ex, ex.IsExpanded);
            SoOthers(ctx, ex, ex.IsExpanded);
            if (!ex.IsExpanded) { ctx.Rows = null; ctx.Fill = false; return; }
            if (ctx.Slot != null && ReferenceEquals(ctx.Slot.Content, ctx.Cur) && ctx.Cur != null && VisualTreeHelper.GetParent(ctx.Slot) != null && SoSig(ctx.Set) == ctx.Sig) { ctx.Fill = false; return; }   // nothing changed
            ContentControl slot = null;
            var stack = new Stack<DependencyObject>();
            var body = ex.Content as DependencyObject;
            if (body != null) stack.Push(body);
            int budget = 400;
            while (stack.Count > 0 && --budget > 0 && slot == null)
            {
                var e = stack.Pop();
                var cc = e as ContentControl;
                if (cc != null && !(cc is Expander) && ReferenceEquals(cc.DataContext, ctx.Shared) && (cc.Content == null || ReferenceEquals(cc.Content, ctx.Shared) || ReferenceEquals(cc.Content, ctx.Cur))) { slot = cc; break; }
                int n = VisualTreeHelper.GetChildrenCount(e);
                for (int k = n - 1; k >= 0; k--) { var c = VisualTreeHelper.GetChild(e, k); if (c != null) stack.Push(c); }
            }
            if (slot == null) { if (++ctx.Tries > 60) { ctx.Fill = false; TraceLimited("so-slot", 20f, "standing orders: expanded, but the item's ContentControl was not found"); } return; }   // the body is not made yet: the next layout
            bool same = ReferenceEquals(ctx.Slot, slot) && ReferenceEquals(slot.Content, ctx.Cur);
            string sig = SoSig(ctx.Set);
            ctx.Fill = false;
            if (same && sig == ctx.Sig) return;
            ctx.Slot = slot;
            SoRefill(ctx);
        }

        /// <summary>A cheap signature of the rule list: it changes when the player edits the rules in the game's own editor.</summary>
        static string SoSig(object set)
        {
            var rules = set == null ? null : R.P(set, "ResolvedRules") as IList;
            if (rules == null) return "";
            int h = rules.Count;
            unchecked
            {
                foreach (var r in rules)
                {
                    if (r == null) continue;
                    h = h * 31 + Convert.ToInt32(R.F(r, "Policy"));
                    h = h * 31 + Convert.ToInt32(R.F(r, "TargetMask"));
                    h = h * 31 + Convert.ToInt32(R.F(r, "WeaponMask"));
                    h = h * 31 + Convert.ToInt32(R.F(r, "DomainMask"));
                    h = h * 31 + CountOf(R.F(r, "IncludeAmmo"));
                }
            }
            return h.ToString() + ":" + (R.B(R.P(set, "IsSet")) ? "1" : "0");
        }
    }
}
