// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The presets of the Standing Orders table: a drop-down with any number of presets. The default preset (name null) is always there: built-in values
    /// (SoDefaultPreset), or the player's save of it in AlternativeWeaponsControl.preset-default.txt; it cannot be renamed or deleted. The player's own presets are the files
    /// AlternativeWeaponsControl.preset.&lt;Name&gt;.txt next to the mod's settings (UserDir): added ("Save as a new preset"), saved over, renamed and deleted from the menu.
    /// File: a section [Domain] per shooter domain, a line per rule key: "class:Name" (the rule of a weapon class) or "ammo:id" (an exception of one ammunition) = ten levels, one per target
    /// category (-1 nothing set, 0 Never, 1 Weapons Free, 2 Weapons Tight, 3 Always; since version 2: 5/6/7 = Free/Tight/Always in self-defence - the rule with the game's own condition
    /// OnlyIfTargetingUs, the shield of the table; 4 is not written, a Never keeps no modifier). A domain without a section: the default preset generates one rule per group, a player's preset leaves it as it is.
    /// </summary>
    public partial class AwcPlugin
    {
        /// <summary>The version of the file format: written as "Version = N"; a file with no such line is version 1 (the first format). A newer version than this one is not read (the built-in preset is used) instead of being misread.
        /// Version 2 (2.4.x): the self-defence modifier of a level as +4 (5 Free+SD, 6 Tight+SD, 7 Always+SD); a version-1 mod refuses the whole file (a level would read wrong, never a half-read one).</summary>
        const int SoPresetVersion = 2;
        const string SoPresetPrefix = "AlternativeWeaponsControl.preset.", SoPresetDefaultFile = "AlternativeWeaponsControl.preset-default.txt";

        /// <summary>The built-in values of the default preset (his Defensive of 2026-12-08); the domains it has no section for get one rule per group (SoPreset).</summary>
        const string SoDefaultPreset = @"Version = 1
Uncovered = 1
TightAir = 1
FreeAir = 0
FreeAirKnots = 500
FreeAirNm = 20

[Aircraft]
class:Guns = -1,-1,-1,-1,2,2,-1,-1,-1,-1
class:DepthWeapons = 1,1,1,1,0,1,-1,-1,-1,-1
class:ARM = 1,1,1,1,0,1,-1,-1,-1,-1
class:SAM = 1,1,1,1,0,1,-1,-1,-1,-1
class:CIWS = -1,-1,-1,-1,2,2,-1,-1,-1,-1
class:ASWMissiles = 1,1,1,1,0,1,-1,-1,-1,-1
class:LightTorpedoes = 1,1,1,1,0,1,0,0,-1,-1
class:AAM = -1,-1,-1,-1,0,0,-1,-1,-1,-1
class:Rockets = 1,1,1,1,0,1,-1,-1,-1,-1
class:HeavyTorpedoes = 1,1,1,1,0,1,-1,-1,-1,-1
class:ASM = 1,1,1,1,0,1,-1,-1,-1,-1
class:Bombs = 1,1,1,1,0,1,-1,-1,-1,-1
";

        /// <summary>The file of a preset; null = the default one.</summary>
        public static string SoPresetPath(string name)
        {
            return Path.Combine(UserDir ?? "", name == null ? SoPresetDefaultFile : SoPresetPrefix + name + ".txt");
        }

        /// <summary>The player's saved version of the preset exists (for the default: it is not the built-in values).</summary>
        public static bool SoPresetExists(string name)
        {
            try { return File.Exists(SoPresetPath(name)); } catch { return false; }
        }

        /// <summary>The names of the player's presets (the files), sorted; the default one is not in the list.</summary>
        internal static List<string> SoPresetNames()
        {
            var res = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(UserDir) || !Directory.Exists(UserDir)) return res;
                foreach (var f in Directory.GetFiles(UserDir, SoPresetPrefix + "*.txt"))
                {
                    string n = Path.GetFileName(f);
                    if (!n.StartsWith(SoPresetPrefix, StringComparison.OrdinalIgnoreCase) || !n.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) continue;
                    n = n.Substring(SoPresetPrefix.Length, n.Length - SoPresetPrefix.Length - 4);
                    if (n.Length > 0) res.Add(n);
                }
            }
            catch (Exception e) { Trace("so presets list: " + e.Message); }
            res.Sort(StringComparer.CurrentCultureIgnoreCase);
            return res;
        }

        /// <summary>A name the player typed for a preset: trimmed; null when it is empty, has characters a file name cannot have, or is taken (except by 'self').</summary>
        internal static string SoPresetNameOk(string name, string self)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name.Length > 60 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return null;
            if (name.EndsWith(".")) return null;
            if (string.Equals(name, Loc.T("so.presetDefault"), StringComparison.CurrentCultureIgnoreCase)) return null;
            foreach (var n in SoPresetNames()) if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase) && !string.Equals(n, self, StringComparison.OrdinalIgnoreCase)) return null;
            return name;
        }

        internal static bool SoPresetRename(string from, string to)
        {
            try
            {
                string a = SoPresetPath(from), b = SoPresetPath(to);
                if (string.Equals(a, b, StringComparison.Ordinal)) return true;
                if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) { string tmp = a + ".tmp"; File.Move(a, tmp); File.Move(tmp, b); }   // only the letter case changes
                else File.Move(a, b);
                Trace("so preset renamed: " + from + " -> " + to);
                return true;
            }
            catch (Exception e) { Trace("so preset rename: " + e.Message); return false; }
        }

        /// <summary>Deletes the player's preset; for the default one: its saved version (back to the built-in values).</summary>
        internal static bool SoPresetDelete(string name)
        {
            try { File.Delete(SoPresetPath(name)); Trace("so preset deleted: " + (name ?? "(default: back to the built-in values)")); return true; }
            catch (Exception e) { Trace("so preset delete: " + e.Message); return false; }
        }

        /// <summary>The lines of a preset: its file, or for the default one without a file the built-in values; null when there is none.</summary>
        static string[] SoPresetLines(string name)
        {
            string path = SoPresetPath(name);
            if (File.Exists(path)) return File.ReadAllLines(path, Encoding.UTF8);
            return name == null ? SoDefaultPreset.Replace("\r", "").Split('\n') : null;
        }

        /// <summary>domain index -> (rule key -> levels per category); null when there is no such preset.</summary>
        static Dictionary<int, Dictionary<string, int[]>> SoPresetLoad(string name) { int u; return SoPresetLoad(name, out u); }

        /// <summary>uncovered: the option "weapons that no rule covers" saved in the preset (0..3), -1 when it has none.</summary>
        static Dictionary<int, Dictionary<string, int[]>> SoPresetLoad(string name, out int uncovered)
        {
            uncovered = -1;
            try
            {
                var lines = SoPresetLines(name);
                if (lines == null) return null;
                var res = new Dictionary<int, Dictionary<string, int[]>>();
                Dictionary<string, int[]> cur = null; int version = 1;
                foreach (var raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                    if (cur == null && line.StartsWith("Version", StringComparison.OrdinalIgnoreCase) && line.IndexOf('=') > 0)
                    {
                        int v; if (int.TryParse(line.Substring(line.IndexOf('=') + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) version = v;
                        continue;
                    }
                    if (cur == null && line.StartsWith("Uncovered", StringComparison.OrdinalIgnoreCase) && line.IndexOf('=') > 0)
                    {
                        int u; if (int.TryParse(line.Substring(line.IndexOf('=') + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out u) && u >= 0 && u <= 3) uncovered = u;
                        continue;
                    }
                    if (line[0] == '[' && line[line.Length - 1] == ']')
                    {
                        cur = null;
                        try { int d = Convert.ToInt32(Enum.Parse(_tAeDomain, line.Substring(1, line.Length - 2).Trim(), true)); cur = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase); res[d] = cur; } catch { }
                        continue;
                    }
                    int eq = line.LastIndexOf('=');
                    if (cur == null || eq < 1) continue;
                    string key = line.Substring(0, eq).Trim(), val = line.Substring(eq + 1);
                    var parts = val.Split(',');
                    if (parts.Length != 10) continue;
                    var lv = new int[10]; bool ok = true;
                    for (int i = 0; i < 10; i++) { int v; if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < -1 || v > 7) { ok = false; break; } if (v == 4) v = 0; lv[i] = v; }   // 4 would be Never+self-defence: never written, read as plain Never
                    if (!ok) continue;
                    if (key.StartsWith("class:", StringComparison.OrdinalIgnoreCase))
                    {
                        try { cur[SoClsKey(1 << Convert.ToInt32(Enum.Parse(_tAeClass, key.Substring(6).Trim(), true)))] = lv; } catch { }
                    }
                    else if (key.StartsWith("ammo:", StringComparison.OrdinalIgnoreCase)) cur[key.Substring(5).Trim()] = lv;
                }
                if (version > SoPresetVersion) { Trace("so preset: " + SoPresetPath(name) + " is format version " + version + ", this mod reads up to " + SoPresetVersion + ": not used"); uncovered = -1; return null; }
                return res;
            }
            catch (Exception e) { Trace("so preset load: " + e.Message); return null; }
        }

        /// <summary>Writes the set's own rule settings for the domains in dm as the preset (null = the default one); the domains of an older version that are not in dm are kept.</summary>
        internal static bool SoPresetSave(object set, int dm, string name, SoModSet mod = null)
        {
            try
            {
                var all = SoPresetLoad(name) ?? new Dictionary<int, Dictionary<string, int[]>>();
                int nd = Enum.GetValues(_tAeDomain).Length;
                for (int d = 0; d < nd; d++) if ((dm & (1 << d)) != 0) all[d] = SoReadOwn(set, 1 << d);
                var sb = new StringBuilder();
                sb.AppendLine("; Alternative Weapons Control (a mod of the video game Sea Power): the preset \"" + (name ?? "Default") + "\" of the Engagement Rules table (saved with the preset menu).");
                sb.AppendLine("; [Domain] = the shooter domain; class:Name = the rule of a weapon class, ammo:id = an exception of one ammunition.");
                var cats = new List<string>(); foreach (var n in Enum.GetNames(_tAeCat)) cats.Add(n);
                sb.AppendLine("; Version = the version of this file format. Uncovered = the option for the weapons that no rule covers: 0 Hold Fire, 1 Auto-fire on Free, 2 Auto-fire on Tight, 3 Auto-fire on Hold.");
                sb.AppendLine("; The mod's own fire rules (0 off, 1 on): TightAir = On Tight: engage hostile aircraft; FreeAir = On Free: engage unidentified aircraft;");
                sb.AppendLine(";   FreeAirKnots / FreeAirNm = it engages unidentified aircraft faster than (kn) / closer than (nm).");
                sb.AppendLine("; Ten levels per line, one per target category (" + string.Join(", ", cats.ToArray()) + "): -1 nothing set, 0 Never, 1 Weapons Free, 2 Weapons Tight, 3 Always,");
                sb.AppendLine(";   5/6/7 = Free/Tight/Always in self-defence (the shield of the table: the rule answers the unit's threats only; version 2 of the format). 4 is never written.");
                sb.AppendLine().AppendLine("Version = " + SoPresetVersion.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Uncovered = " + SoUncovered(set, AllDomains()).ToString(CultureInfo.InvariantCulture));
                if (mod != null)
                {
                    if (mod.Tight >= 0) sb.AppendLine("TightAir = " + mod.Tight.ToString(CultureInfo.InvariantCulture));
                    if (mod.Free >= 0) sb.AppendLine("FreeAir = " + mod.Free.ToString(CultureInfo.InvariantCulture));
                    if (!float.IsNaN(mod.Knots)) sb.AppendLine("FreeAirKnots = " + mod.Knots.ToString("0.##", CultureInfo.InvariantCulture));
                    if (!float.IsNaN(mod.Nm)) sb.AppendLine("FreeAirNm = " + mod.Nm.ToString("0.##", CultureInfo.InvariantCulture));
                }
                var ds = new List<int>(all.Keys); ds.Sort();
                foreach (var d in ds)
                {
                    sb.AppendLine().AppendLine("[" + Enum.GetName(_tAeDomain, d) + "]");
                    var keys = new List<string>(all[d].Keys); keys.Sort(StringComparer.OrdinalIgnoreCase);
                    foreach (var k in keys)
                    {
                        var lv = all[d][k]; bool any = false; foreach (var v in lv) if (v != SoNone) any = true;
                        if (!any) continue;
                        string key = k;
                        if (k.StartsWith("@")) { int bit = int.Parse(k.Substring(1)), idx = 0; while ((1 << idx) < bit) idx++; key = "class:" + Enum.GetName(_tAeClass, idx); }
                        else key = "ammo:" + k;
                        var vs = new string[10]; for (int i = 0; i < 10; i++) vs[i] = lv[i].ToString(CultureInfo.InvariantCulture);
                        sb.AppendLine(key + " = " + string.Join(",", vs));
                    }
                }
                Directory.CreateDirectory(UserDir);
                File.WriteAllText(SoPresetPath(name), sb.ToString(), new UTF8Encoding(false));
                Trace("so preset saved: " + SoPresetPath(name));
                return true;
            }
            catch (Exception e) { Trace("so preset save: " + e.Message); return false; }
        }
        /// <summary>The mod's own fire rules of a preset: On Tight: engage hostile aircraft and On Free: engage unidentified aircraft (0 / 1, -1 = not set), and the speed / distance
        /// of the unidentified aircraft it engages (NaN = not set).</summary>
        internal sealed class SoModSet { public int Tight = -1, Free = -1; public float Knots = float.NaN, Nm = float.NaN; }

        /// <summary>The mod's own fire rules of a preset ("TightAir", "FreeAir", "FreeAirKnots", "FreeAirNm"); not set (-1 / NaN) = left as they are.</summary>
        static SoModSet SoPresetModRules(string name)
        {
            var m = new SoModSet();
            try
            {
                var lines = SoPresetLines(name);
                if (lines == null) return m;
                foreach (var raw in lines)
                {
                    string line = raw.Trim(); int eq = line.IndexOf('=');
                    if (line.Length > 0 && line[0] == '[') break;
                    if (line.Length == 0 || line[0] == ';' || eq < 1) continue;
                    string k = line.Substring(0, eq).Trim(), sv = line.Substring(eq + 1).Trim(); float v;
                    if (!float.TryParse(sv, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                    if (k.Equals("TightAir", StringComparison.OrdinalIgnoreCase)) { if (v == 0f || v == 1f) m.Tight = (int)v; }
                    else if (k.Equals("FreeAir", StringComparison.OrdinalIgnoreCase)) { if (v == 0f || v == 1f) m.Free = (int)v; }
                    else if (k.Equals("FreeAirKnots", StringComparison.OrdinalIgnoreCase)) { if (v >= 100f && v <= 2000f) m.Knots = v; }
                    else if (k.Equals("FreeAirNm", StringComparison.OrdinalIgnoreCase)) { if (v >= 5f && v <= 200f) m.Nm = v; }
                }
            }
            catch { }
            return m;
        }
    }
}
