// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The settings file keeps only the settings the player has changed away from the defaults: a save skips every
    /// entry that still holds its default value, and with it every section that becomes empty. A change of the mod's
    /// defaults in a new build therefore reaches every player who has not edited the setting themselves - the file has
    /// no line to answer with, so the entry falls back to the current default when the file is loaded.
    /// The file format stays the game's own (BepInEx 5.4 ConfigFile.Save): the sections in the same order, the same
    /// description comments, the orphaned lines of unknown or retired keys carried over as they are. Two differences:
    /// a setting at its default value is not written, and the file carries a short comment naming this rule.
    /// The save of other files (BepInEx core, other mods) is not touched: the patch answers only for the mod's file.
    /// One reconcile for the files of older builds: 1.5.0 - 2.1.1 shipped the WW2 preset values as the defaults of the
    /// three fire-control keys ("Weak directors boost", "Solution quality without a director", "Firing solution build
    /// speed"), and their files hold those values for players who never touched the settings; the first run of this
    /// build drops them once, and the Directors panel of the settings shows Advanced again. A file cannot tell such a
    /// value from the same value chosen by hand, so a player who had picked the WW2 Mod preset himself is moved to the
    /// new defaults once too - one click of the preset brings the choice back, and the marker in the file keeps every
    /// later run away from the reconcile.
    /// </summary>
    internal static class CleanConfig
    {
        const string HarmonyId = "com.rgreat.seapower.alternativeweaponscontrol.clean-config";

        /// <summary>The first header line of every file this writes; a file without it is a file of an older build.</summary>
        public const string FileMarker = "## Only the settings changed from the mod's defaults are stored in this file.";

        /// <summary>The clean save is patched and answers for the mod's file.</summary>
        internal static bool Ready;
        /// <summary>The file on disk is a file of an older build (no marker): the reconcile of the old defaults is due.</summary>
        internal static bool Legacy;

        static ConfigFile _watched;      // the mod's settings file; every other ConfigFile keeps the game's own save
        static bool _failed;             // the clean save failed once: the game's own save answers from now on
        static Action<string> _say = _ => { }, _warn = _ => { };
        static FieldInfo _orphans, _ownerMeta;

        /// <summary>Patches ConfigFile.Save for the mod's file. Called when the file is opened, before the settings are bound.
        /// Called again for a re-opened file: the patch is made once, the watched instance is re-pointed.</summary>
        internal static void Install(ConfigFile watched, Action<string> say, Action<string> warn)
        {
            _watched = watched;
            if (say != null) _say = say;
            if (warn != null) _warn = warn;
            if (Ready) return;
            try
            {
                _orphans = AccessTools.Field(typeof(ConfigFile), "<OrphanedEntries>k__BackingField");
                _ownerMeta = AccessTools.Field(typeof(ConfigFile), "_ownerMetadata");
                if (_orphans == null) throw new MissingFieldException("ConfigFile.OrphanedEntries (its backing field)");
                new Harmony(HarmonyId).Patch(AccessTools.Method(typeof(ConfigFile), "Save"),
                    prefix: new HarmonyMethod(typeof(CleanConfig), nameof(SavePrefix)));
                Ready = true;
                _say("the settings file keeps only the values changed from the defaults; other files are not touched");
            }
            catch (Exception e) { _warn("keeping the whole settings file as before: " + e.Message); }
            try
            {
                // A file of an older build holds no marker: the reconcile of the old defaults is due at the end of the
                // start-up (PurgeLegacyDefaults). A fresh install has no file yet - nothing to reconcile there.
                Legacy = File.Exists(_watched.ConfigFilePath) && !File.ReadAllText(_watched.ConfigFilePath).Contains(FileMarker);
            }
            catch (Exception) { Legacy = false; }
        }

        /// <summary>The one-time reconcile of the defaults of the older builds; called at the end of the start-up, after the settings are bound.</summary>
        internal static void PurgeLegacyDefaults()
        {
            if (!Ready || !Legacy) return;
            Legacy = false;   // this run answers; the marker the reconcile's own save writes keeps the next runs away
            _say("the settings file is from an older build: the old defaults of the fire-control keys are dropped once");
            Reconcile("Guns", "WeakDirectorsLift", 10f);    // 1.5.0 - 2.1.1 shipped the WW2 preset values; 2.1.2 ships the Advanced ones
            Reconcile("Guns", "LocalControlGain", 0.5f);
            Reconcile("Guns", "SolutionBuildSpeed", 0.5f);
        }

        /// <summary>A stored value that equals the default of the older builds is set back to the current default; the save that the set triggers drops the line.</summary>
        static void Reconcile(string section, string key, float oldDefault)
        {
            try
            {
                if (!_watched.TryGetEntry<float>(section, key, out var entry)) return;
                if (!(entry.BoxedValue is float v) || Math.Abs(v - oldDefault) > 1e-6f) return;   // not the old default: the player's own value, kept
                entry.BoxedValue = entry.DefaultValue;
                _say(section + "/" + key + " held the default of the older builds - the current default answers now");
            }
            catch (Exception e) { _warn("reconciling " + section + "/" + key + " failed: " + e.Message); }
        }

        // ------------------------------------------------------------ the patched save

        static bool SavePrefix(ConfigFile __instance)
        {
            if (_failed || !ReferenceEquals(__instance, _watched)) return true;   // BepInEx core, other mods: the game's own save
            try { SaveClean(__instance); return false; }
            catch (Exception e)
            {
                _failed = true;
                var why = e.InnerException == null ? e.Message : e.InnerException.Message;
                _warn("clean settings save failed (" + why + "); the game's own save answers from now on");
                return true;
            }
        }

        /// <summary>The game's own save, without the entries that still hold their default value and without the sections that become
        /// empty. The whole text is built first, so a failure cannot leave a truncated file behind.</summary>
        static void SaveClean(ConfigFile cfg)
        {
            var buf = new MemoryStream();
            using (var w = new StreamWriter(buf, new UTF8Encoding(false), 4096, leaveOpen: true))
            {
                var meta = (BepInEx.BepInPlugin)(_ownerMeta == null ? null : _ownerMeta.GetValue(cfg));
                if (meta != null)
                {
                    w.WriteLine("## Settings file was created by plugin " + meta.Name + " v" + meta.Version);
                    w.WriteLine("## Plugin GUID: " + meta.GUID);
                }
                w.WriteLine(FileMarker);
                w.WriteLine("## A line removed here falls back to the current default of the mod: an update of the defaults");
                w.WriteLine("## reaches every player who has not changed the setting themselves.");

                var items = new List<Item>();
                foreach (var kv in cfg)     // the bound entries, in bind order - the game's own save walks them the same way
                {
                    var entry = kv.Value;
                    string value;
                    try { value = entry.GetSerializedValue(); } catch (Exception) { continue; }
                    if (IsDefault(entry, value)) continue;   // still at its default: nothing is stored, the current default answers
                    items.Add(new Item(kv.Key, entry, value));
                }
                foreach (var kv in (Dictionary<ConfigDefinition, string>)_orphans.GetValue(cfg))   // the lines of unknown or retired keys, kept as they are
                    items.Add(new Item(kv.Key, null, kv.Value));

                foreach (var g in items.GroupBy(i => i.Key.Section).OrderBy(g => g.Key))   // the sections in the game's own order
                {
                    w.WriteLine("[" + g.Key + "]");
                    foreach (var i in g)
                    {
                        w.WriteLine();
                        if (i.Entry != null) i.Entry.WriteDescription(w);   // the game's own description block
                        w.WriteLine(i.Key.Key + " = " + i.Value);
                    }
                    w.WriteLine();
                }
            }
            string dir = Path.GetDirectoryName(cfg.ConfigFilePath);
            if (dir != null) Directory.CreateDirectory(dir);
            File.WriteAllBytes(cfg.ConfigFilePath, buf.ToArray());   // one write of the finished text
        }

        /// <summary>A value counts as the default when it serializes to the same text as the default (the game's own converter answers for both sides).</summary>
        static bool IsDefault(ConfigEntryBase entry, string value)
        {
            try { return string.Equals(value, TomlTypeConverter.ConvertToString(entry.DefaultValue, entry.SettingType), StringComparison.Ordinal); }
            catch (Exception) { return false; }
        }

        sealed class Item
        {
            public readonly ConfigDefinition Key;
            public readonly ConfigEntryBase Entry;   // null for an orphaned line
            public readonly string Value;
            public Item(ConfigDefinition key, ConfigEntryBase entry, string value) { Key = key; Entry = entry; Value = value; }
        }
    }
}
