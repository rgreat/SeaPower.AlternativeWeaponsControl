// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using Noesis;
using Rgreat.Kit;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// Shift + click on the title of the Standing Orders section opens the same table in a window of its own (more room, stays open beside the game's screen).
    /// The window has its own context over the same rule set, so both views show the same rules (each refreshes when the rule list changes).
    /// </summary>
    public partial class AwcPlugin
    {
        static readonly WinFrame SoWin = MakeSoFrame();
        static SoCtx _soWinCtx;

        static WinFrame MakeSoFrame()
        {
            var f = new WinFrame(1100f, 760f);
            f.Id = "alternative-weapons-control-so";
            f.Trace = s => Trace(s);
            f.ResizeTip = () => Loc.T("set.resizeTip");
            return f;
        }

        static PropertyChangedEventHandler _soWinOnSet; static object _soWinSet;
        static void CloseSoWindow()
        {
            try { SoWin.Unmount(); } catch { }
            try { if (_soWinSet != null && _soWinOnSet != null) ((INotifyPropertyChanged)_soWinSet).PropertyChanged -= _soWinOnSet; } catch { }
            _soWinSet = null; _soWinOnSet = null; _soWinCtx = null;
        }

        void OpenSoWindow(SoCtx src, UIElement anchor)
        {
            if (SoWin.Attached) { CloseSoWindow(); return; }
            CloseSoWindow();   // a window closed some other way leaves its subscription: it goes before the new one
            try
            {
                var panel = SoWin.Locate(anchor, null);
                var ctx = new SoCtx { Set = src.Set, Shared = src.Shared, Units = src.Units, Scope = src.Scope, Born = UnityEngine.Time.unscaledTime };
                var slot = new ContentControl { Margin = new Thickness(10f, 6f, 10f, 10f) };
                ctx.Slot = slot;
                SoWin.NewRoot();
                var win = SoWin.Window();
                var parts = new List<UIElement>();
                parts.Add(SoWin.TitleBar(Loc.T("so.title") + " - " + Loc.T("so.scope." + src.Scope), CloseSoWindow));
                var scroll = new ScrollViewer { Content = slot, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
                var area = SoWin.Card(scroll);
                parts.Add(area);
                SoWin.Assemble(win, parts, area);
                SoWin.Mount(panel);
                _soWinCtx = ctx;
                var np = src.Set as INotifyPropertyChanged;
                if (np != null) { _soWinSet = src.Set; _soWinOnSet = (s, e) => { if (e.PropertyName == "ResolvedRules" || e.PropertyName == "IsSet") _soWinDirty = true; }; np.PropertyChanged += _soWinOnSet; }
                SoRefill(ctx);
            }
            catch (Exception e) { Trace("standing orders window: " + e); CloseSoWindow(); }
        }

        /// <summary>The window follows the rules the game's own editor (or the section) changed.</summary>
        void SoWindowStep()
        {
            var c = _soWinCtx;
            if (c == null) return;
            if (!SoWin.Attached) { CloseSoWindow(); return; }   // closed some other way: its subscription goes too
            if (SoSig(c.Set) != c.Sig) SoRefill(c);
        }

        /// <summary>Shift + click on the title of the section (the header of its expander, not the table) opens the window.</summary>
        void SoHookHeader(Expander ex, SoCtx ctx)
        {
            if (ReferenceEquals(ctx.Hooked, ex)) return;
            ctx.Hooked = ex;
            ex.PreviewMouseLeftButtonDown += (s, e) =>
            {
                try
                {
                    if (!PfShift() || e.GetPosition(ex).Y > 60f) return;
                    e.Handled = true;
                    OpenSoWindow(ctx, ex);
                }
                catch (Exception x) { Trace("standing orders window click: " + x.Message); }
            };
        }
    }
}
