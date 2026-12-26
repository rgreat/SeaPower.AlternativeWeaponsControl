// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Text;
using Noesis;

namespace AlternativeWeaponsControl
{
    public partial class AwcPlugin
    {
        // FLIGHT DECK HINTS: THE GAME'S OWN XAML IS EDITED (the owner: "все можно убрать, ты просто плохо
        // старался. можно либо отредактировать xaml либо функцию генератор"). The loadout hints of the Flight
        // Deck window are the game's own tooltips: the loadout ComboBox's ItemContainerStyle in BOTH of the
        // game's files (FlightDeckView.xaml - the stand-alone window, FlightDeckContentView.xaml - the body
        // shared with the Unit Status tab) builds every weapon line of the hint as
        //     <Run Text="{Binding Item1, Converter={StaticResource AmmunitionNameConverter}}"/> x <Run Text="{Binding Item2}"/>
        // off the loadout's DisplayAmounts - so the game paints "<line> x <count>" and no data can take the
        // trailing count away (the literal " x " and the count run are markup, not data). The mod edits the XAML
        // instead: copies of the two files ship with the mod (xaml/, one per supported build: beta/release,
        // exactly like the Standing Orders screen's) with that template reduced to ONE bound run - the storage
        // line then comes as a whole through the game's name converter (it passes an unknown key through:
        // readValue's default IS the key, the line holds no comma, the NATO overlay returns null for it). The
        // game's own NoesisXaml assets are found among the loaded ones (Resources.FindObjectsOfTypeAll, the way
        // SoMenuXamlReady does) and their `content` bytes are replaced with ours - the provider streams that
        // array for every load, so the next build of the window/tab parses OUR markup. Until both files are
        // ours the DisplayAmounts postfix (ShortLaunch) keeps its hands off the list: the vanilla template
        // would render "<our line> x <per>" behind it. While the game's asset is not in memory yet (the window
        // was never opened), the mod's copy is registered raw under the same uri - LoadXaml serves it until the
        // real asset registers and shadows it, and the step keeps running until the real contents are swapped.
        // A missing copy gives the scheme up (the hints stay vanilla and correct - just without the storage
        // numbers; the game parses the file's other markup too, so a copy of a foreign build would only date
        // the window's looks, never crash it).
        const string FdContentViewXamlUri = "Assets/Scripts/UI/Game/Views/FlightDeckContentView.xaml";
        const string FdWindowXamlUri = "Assets/Scripts/UI/Game/Views/FlightDeckView.xaml";
        const string FdXamlMark = "awc: the weapon line is one bound run";
        static bool _fdContentXamlOurs, _fdWindowXamlOurs, _fdXamlDead;
        static readonly System.Collections.Generic.HashSet<string> FdRaw = new System.Collections.Generic.HashSet<string>();   // uris with the raw copy already registered

        /// <summary>True once BOTH of the game's hint files carry the mod's one-run template: only then the
        /// DisplayAmounts postfix may put the whole storage line into Item1 (behind the vanilla template it
        /// would render "&lt;line&gt; x &lt;count&gt;").</summary>
        internal static bool FdXamlOurs { get { return _fdContentXamlOurs && _fdWindowXamlOurs; } }

        /// <summary>Every tick until both files are ours (or the scheme is dead): the NoesisXaml assets
        /// register with the provider when their views first load, so the swap can land long after the mission
        /// started - and the next build of the window (they are rebuilt per open) parses our file.</summary>
        static void FdXamlStep()
        {
            if (_fdXamlDead || FdXamlOurs) return;
            try
            {
                if (!_fdContentXamlOurs) _fdContentXamlOurs = FdXamlOwn(FdContentViewXamlUri, "FlightDeckContentView");
                if (!_fdWindowXamlOurs) _fdWindowXamlOurs = FdXamlOwn(FdWindowXamlUri, "FlightDeckView");
                if (FdXamlOurs) Trace("flight deck: the hints' XAML is ours - the weapon lines are born without the game's counter run");
            }
            catch (Exception e) { TraceLimited("fd-xaml", 30f, "flight deck xaml: " + e.Message); }
        }

        /// <summary>One file: swap the game asset's content for the mod's copy of the same build; while the
        /// game asset is not in memory, register the copy raw under the same uri. False = not ours yet.</summary>
        static bool FdXamlOwn(string uri, string file)
        {
            var bytes = FdXamlFile(file);
            if (bytes == null) { _fdXamlDead = true; Trace("flight deck: the " + file + ".xaml copy is missing - the hints stay vanilla"); return false; }
            foreach (var o in UnityEngine.Resources.FindObjectsOfTypeAll(typeof(NoesisXaml)))
            {
                var x = o as NoesisXaml;
                if (x == null || x.uri != uri) continue;
                var now = x.content;
                if (now != null && Encoding.UTF8.GetString(now).Contains(FdXamlMark)) return true;   // ours already
                x.content = bytes;
                TraceLimited("fd-xaml-" + file, 5f, "flight deck: " + file + ".xaml content is ours now (the window parses it on its next build)");
                return true;
            }
            // the game's asset is not in memory yet: the raw copy serves the uri until the real asset registers
            // (once per uri: Register bumps a refs counter, and it would grow every tick)
            if (FdRaw.Add(uri))
            {
                NoesisXamlProvider.instance.Register(uri, bytes);
                TraceLimited("fd-xaml-raw-" + file, 5f, "flight deck: " + file + ".xaml is not loaded yet - the raw copy is registered");
            }
            return false;
        }

        /// <summary>The mod's copy of the game's file, per build (beta/release - the Standing Orders screen's way).</summary>
        static byte[] FdXamlFile(string file)
        {
            try
            {
                var p = System.IO.Path.Combine(System.IO.Path.Combine(ModFolder(), "xaml"), file + "." + (_legacy ? "release" : "beta") + ".xaml");
                return System.IO.File.Exists(p) ? System.IO.File.ReadAllBytes(p) : null;
            }
            catch { return null; }
        }
    }
}
