// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using BepInEx.Configuration;
using HarmonyLib;
using Noesis;
using Rgreat.Kit;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// Debug option "Standing Orders in the main menu": a main menu button after the Alternative Mods one that opens the game's own Standing Orders screen
    /// (TacticalDoctrineContentView) for the player's global Standing Orders as the game keeps them between missions (options file, section [Tactics], with the rule list).
    /// There is no mission: a bare player taskforce (not created in the world: no entity, no units) gets a TacticalDoctrine of its own, which the game builds from the options file
    /// exactly as for the player's taskforce of a new mission; the game's Save button of the Global tab writes it back (TacticalDoctrine.SaveGlobalDoctrineToOptions).
    /// The mod's Engagement Rules section comes in by itself (SoScreen: the view's constructor is patched); with no units it offers Changes only / Everything and every shooter domain.
    /// </summary>
    public partial class AwcPlugin
    {
        internal static ConfigEntry<bool> _soMenu;
        const string SoMenuButtonName = "awcStandingOrders", HubButtonName = "rgreatSettings";
        static readonly WinFrame SoMenuWin = MakeSoMenuFrame();
        static WeakReference _soMenuBtn;
        static object _soMenuVm;

        static WinFrame MakeSoMenuFrame()
        {
            var f = new WinFrame(1200f, 820f);
            f.Id = "alternative-weapons-control-so-menu";
            f.Trace = s => Trace(s);
            f.ResizeTip = () => Loc.T("set.resizeTip");
            return f;
        }

        static void PatchMainMenu(Harmony harmony, Assembly asm)
        {
            try
            {
                var t = asm.GetType("SeapowerUI.MainMenuView");
                var ctor = t == null ? null : t.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                if (ctor == null) { Trace("main menu: MainMenuView constructor not found: no Standing Orders entry"); return; }
                harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(AwcPlugin).GetMethod("MainMenuSoPostfix", BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Low });
                _soMenu.SettingChanged += (s, e) => SoMenuChanged();
                var view = SoMainMenuView();
                Trace("main menu: patched; menu built already: " + (view != null) + ", option " + (_soMenu.Value ? "on" : "off"));
                if (view != null) MainMenuSoPostfix(view);   // the menu was built already (the mod started with the menu on the screen)
            }
            catch (Exception e) { Trace("main menu patch: " + e.Message); }
        }

        static FrameworkElement SoMainMenuView()
        {
            try
            {
                var t = GameAssemblyStatic().GetType("SeapowerUI.MainMenuView");
                var f = t == null ? null : t.GetField("Instance", BindingFlags.Static | BindingFlags.Public);
                return f == null ? null : f.GetValue(null) as FrameworkElement;
            }
            catch { return null; }
        }

        /// <summary>The option was changed: the button is put in (if the menu has none: a menu built before the patch) and shown / hidden.</summary>
        static void SoMenuChanged()
        {
            var b = _soMenuBtn == null ? null : _soMenuBtn.Target as Button;
            bool inTree = b != null && VisualTreeHelper.GetParent(b) != null;
            Trace("main menu: option Standing Orders in the main menu " + (_soMenu.Value ? "on" : "off") + " (button " + (b == null ? "none" : inTree ? "in the menu" : "not in the menu") + ")");
            if (!inTree) { var v = SoMainMenuView(); if (v != null) SoMenuPlace(v); }
            SoMenuVisibility();
        }

        static void MainMenuSoPostfix(object __instance)
        {
            var view = __instance as FrameworkElement;
            if (view == null) return;
            SoMenuPlace(view);
            view.Loaded += (s, e) => SoMenuPlace(view);   // every mod's constructor postfix has run then: our button goes right after the Alternative Mods one
        }

        /// <summary>Our button in the main menu's list: after the Alternative Mods button (else where that one would be: under Mod Manager).</summary>
        static void SoMenuPlace(FrameworkElement view)
        {
            try
            {
                var scroll = view.FindName("scrollViewer") as ScrollViewer;
                var list = scroll == null ? null : scroll.Content as StackPanel;
                if (list == null) { TraceLimited("so-menu", 30f, "main menu: the button list was not found"); return; }
                var kids = list.Children;
                Button b = null; int hub = -1;
                for (int i = 0; i < kids.Count; i++)
                {
                    var bi = kids[i] as Button;
                    if (bi == null) continue;
                    if (bi.Name == SoMenuButtonName) b = bi;
                    else if (bi.Name == HubButtonName) hub = i;
                }
                if (b == null)
                {
                    b = new Button { Name = SoMenuButtonName };
                    var style = view.TryFindResource("MenuButton") as Style;
                    if (style != null) b.Style = style;
                    b.FontSize = 25f;
                    b.Click += (s, e) => OpenSoMenu(view);
                }
                b.Content = SoMenuLabel().ToUpperInvariant();
                int at;
                if (hub >= 0) at = hub + 1;
                else
                {
                    int n = kids.Count - (kids.Contains(b) ? 1 : 0);   // ... Options, Mod Manager, (spacer), Credits, (spacer), Exit: under Mod Manager
                    if (n < 5) { TraceLimited("so-menu", 30f, "main menu: unexpected button list (" + n + ")"); return; }
                    at = n - 4;
                }
                int now = kids.IndexOf(b);
                if (now != at)
                {
                    if (now >= 0) { kids.RemoveAt(now); if (now < at) at--; }
                    kids.Insert(Math.Min(at, kids.Count), b);
                }
                _soMenuBtn = new WeakReference(b);
                SoMenuVisibility();
                TraceLimited("so-menu-place", 2f, "main menu: Standing Orders button at " + kids.IndexOf(b) + " of " + kids.Count + " (Alternative Mods at " + hub + "), " + (b.Visibility == Visibility.Visible ? "shown" : "hidden"));
            }
            catch (Exception e) { Trace("main menu: " + e); }
        }

        static void SoMenuVisibility()
        {
            var b = _soMenuBtn == null ? null : _soMenuBtn.Target as Button;
            if (b != null) b.Visibility = _inst != null && _soMenu != null && _soMenu.Value ? Visibility.Visible : Visibility.Collapsed;
            if (_soMenu != null && !_soMenu.Value && SoMenuWin.Attached) CloseSoMenu();
        }

        /// <summary>The game's own name of the screen (Standing Orders in every game language).</summary>
        static string SoMenuLabel()
        {
            var s = GameText("Windows", "TacticalDoctrine");
            return string.IsNullOrEmpty(s) || s == "TacticalDoctrine" ? "Standing Orders" : s;
        }

        static void OpenSoMenu(FrameworkElement view)
        {
            if (SoMenuWin.Attached) { CloseSoMenu(); return; }
            try
            {
                var asm = GameAssemblyStatic();
                var tTf = asm.GetType("SeaPower.Taskforce"); var tDoc = asm.GetType("SeaPower.TacticalDoctrine");
                var tVm = asm.GetType("SeapowerUI.ViewModels.TacticalDoctrineViewModel"); var tView = asm.GetType("SeapowerUI.TacticalDoctrineContentView");
                if (tTf == null || tDoc == null || tVm == null || tView == null) { Trace("standing orders menu: game types not found"); return; }
                // a bare player taskforce: no constructor (that one creates its entity in the world and starts its sensor links)
                var tf = FormatterServices.GetUninitializedObject(tTf);
                var side = tTf.GetProperty("Side", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                side.GetSetMethod(true).Invoke(tf, new[] { Enum.Parse(side.PropertyType, "Player") });
                var doctrine = Activator.CreateInstance(tDoc, new[] { tf });   // root doctrine of the player: read from the options file as in a new mission
                var bf = tTf.GetField("<TacticalDoctrine>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
                if (bf == null) { Trace("standing orders menu: Taskforce.TacticalDoctrine field not found"); return; }
                bf.SetValue(tf, doctrine);
                var vm = Activator.CreateInstance(tVm, new[] { tf });
                // the game shows its tabs after SetSelectedObject (MainGameViewModel calls it on every selection): it refreshes them (IsVisible is false until then)
                var sel = tVm.GetMethod("SetSelectedObject", BindingFlags.Instance | BindingFlags.Public);
                if (sel != null) sel.Invoke(vm, new object[] { null });
                else { var rf = tVm.GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null); if (rf != null) rf.Invoke(vm, null); else Trace("standing orders menu: no refresh of the tabs found"); }
                if (!SoMenuXamlReady()) return;
                var content = Activator.CreateInstance(tView) as FrameworkElement;
                if (content == null) return;
                if (VisualTreeHelper.GetChildrenCount(content) == 0 && (content as UserControl) != null && ((UserControl)content).Content == null)
                { Trace("standing orders menu: the game's Standing Orders screen did not load its XAML"); return; }
                content.DataContext = vm;
                _soMenuVm = vm;

                var panel = SoMenuWin.Locate(view, null);
                SoMenuWin.NewRoot();
                var win = SoMenuWin.Window();
                var parts = new List<UIElement>();
                parts.Add(SoMenuWin.TitleBar(SoMenuLabel(), CloseSoMenu));
                var area = new Border { Child = content, Margin = new Thickness(10f, 4f, 10f, 10f) };
                parts.Add(area);
                SoMenuWin.Assemble(win, parts, area);
                SoMenuWin.Mount(panel);
                Trace("standing orders menu: opened (global Standing Orders of the options file)");
            }
            catch (Exception e) { Trace("standing orders menu: " + e); CloseSoMenu(); }
        }

        const string SoViewXaml = "Assets/Scripts/UI/Game/Views/TacticalDoctrineContentView.xaml";

        /// <summary>The screen's XAML is a dependency of the game view (MainGameView.xaml, a scene of a mission): Noesis knows it only once that view was loaded,
        /// so in the main menu before any mission the screen would come up empty. (1) The game's own asset, when it is loaded (found among the NoesisXaml assets, itself or as a
        /// dependency of one): registered with its dependencies as the game view's loading does. (2) Else the copy of the game's file in the mod folder (xaml/, one per supported build:
        /// release = doctrine switches, beta = rules), registered under the same uri. The screen's XAML needs nothing else (its resources are the game's global ones).</summary>
        static bool SoMenuXamlReady()
        {
            try
            {
                NoesisXaml found = null;
                foreach (var o in UnityEngine.Resources.FindObjectsOfTypeAll(typeof(NoesisXaml)))
                {
                    var x = o as NoesisXaml;
                    if (x == null) continue;
                    if (x.uri == SoViewXaml) { found = x; break; }
                    if (x.xamls != null) foreach (var d in x.xamls) if (d.uri == SoViewXaml && d.xaml != null) { found = d.xaml; break; }
                    if (found != null) break;
                }
                if (found != null)
                {
                    NoesisXamlProvider.instance.Register(SoViewXaml, found);
                    found.RegisterDependencies();
                    TraceLimited("so-menu-xaml", 5f, "standing orders menu: the game's XAML of the Standing Orders screen registered");
                    return true;
                }
                var file = System.IO.Path.Combine(System.IO.Path.Combine(ModFolder(), "xaml"), "TacticalDoctrineContentView." + (_legacy ? "release" : "beta") + ".xaml");
                if (!System.IO.File.Exists(file)) { Trace("standing orders menu: the screen's XAML is not loaded and " + file + " is missing"); return false; }
                NoesisXamlProvider.instance.Register(SoViewXaml, System.IO.File.ReadAllBytes(file));
                TraceLimited("so-menu-xaml", 5f, "standing orders menu: the screen's XAML is not loaded yet (no mission so far): the copy " + System.IO.Path.GetFileName(file) + " registered");
                return true;
            }
            catch (Exception e) { Trace("standing orders menu: XAML " + e.Message); return false; }
        }

        static void CloseSoMenu()
        {
            try { SoMenuWin.Unmount(); } catch { }
            var vm = _soMenuVm; _soMenuVm = null;
            if (vm == null) return;
            SoAll.RemoveAll(c =>   // the sections of this screen go with it
            {
                if (!ReferenceEquals(c.Vm, vm)) return false;
                if (c.OnSet != null) { try { ((System.ComponentModel.INotifyPropertyChanged)c.Set).PropertyChanged -= c.OnSet; } catch { } }
                return true;
            });
            try { var d = vm as IDisposable; if (d != null) d.Dispose(); } catch { }
        }
    }
}
