using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The presets of the Standing Orders table kept in files next to the mod's settings (UserDir): AlternativeWeaponsControl.preset.Passive.txt / .Defensive.txt / .Aggressive.txt.
    /// "Save preset" (right click on a preset button) writes the current rule settings of the shown scope; a click on the button then puts them back. A preset with no file is the built-in one.
    /// File: a section [Domain] per shooter domain, a line per rule key: "class:Name" (the rule of a weapon class) or "ammo:id" (an exception of one ammunition) = ten levels, one per target
    /// category (-1 nothing set, 0 Never, 1 Weapons Free, 2 Weapons Tight, 3 Always). A domain that has no section uses the built-in preset.
    /// </summary>
    public partial class AwcPlugin
    {
        /// <summary>The version of the file format: written as "Version = N"; a file with no such line is version 1 (the first format). A newer version than this one is not read (the built-in preset is used) instead of being misread.</summary>
        const int SoPresetVersion = 1;

        static readonly string[] SoPresetNames = { "Passive", "Defensive", "Aggressive" };

        public static string SoPresetPath(int preset)
        {
            return Path.Combine(UserDir ?? "", "AlternativeWeaponsControl.preset." + SoPresetNames[preset] + ".txt");
        }

        public static bool SoPresetExists(int preset)
        {
            try { return File.Exists(SoPresetPath(preset)); } catch { return false; }
        }

        /// <summary>domain index -> (rule key -> levels per category); null when there is no file.</summary>
        static Dictionary<int, Dictionary<string, int[]>> SoPresetLoad(int preset) { int u; return SoPresetLoad(preset, out u); }

        /// <summary>uncovered: the option "weapons that no rule covers" saved in the file (0..3), -1 when the file has none.</summary>
        static Dictionary<int, Dictionary<string, int[]>> SoPresetLoad(int preset, out int uncovered)
        {
            uncovered = -1;
            try
            {
                string path = SoPresetPath(preset);
                if (!File.Exists(path)) return null;
                var res = new Dictionary<int, Dictionary<string, int[]>>();
                Dictionary<string, int[]> cur = null; int version = 1;
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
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
                    for (int i = 0; i < 10; i++) { int v; if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v < -1 || v > 3) { ok = false; break; } lv[i] = v; }
                    if (!ok) continue;
                    if (key.StartsWith("class:", StringComparison.OrdinalIgnoreCase))
                    {
                        try { cur[SoClsKey(1 << Convert.ToInt32(Enum.Parse(_tAeClass, key.Substring(6).Trim(), true)))] = lv; } catch { }
                    }
                    else if (key.StartsWith("ammo:", StringComparison.OrdinalIgnoreCase)) cur[key.Substring(5).Trim()] = lv;
                }
                if (version > SoPresetVersion) { Trace("so preset: " + path + " is format version " + version + ", this mod reads up to " + SoPresetVersion + ": not used"); uncovered = -1; return null; }
                return res;
            }
            catch (Exception e) { Trace("so preset load: " + e.Message); return null; }
        }

        /// <summary>Writes the set's own rule settings for the domains in dm as the preset; the domains of an older file that are not in dm are kept.</summary>
        internal static bool SoPresetSave(object set, int dm, int preset, SoModSet mod = null)
        {
            try
            {
                var all = SoPresetLoad(preset) ?? new Dictionary<int, Dictionary<string, int[]>>();
                int nd = Enum.GetValues(_tAeDomain).Length;
                for (int d = 0; d < nd; d++) if ((dm & (1 << d)) != 0) all[d] = SoReadOwn(set, 1 << d);
                var sb = new StringBuilder();
                sb.AppendLine("; Alternative Weapons Control: the \"" + SoPresetNames[preset] + "\" preset of the Standing Orders table (saved with the right click menu of the preset button).");
                sb.AppendLine("; [Domain] = the shooter domain; class:Name = the rule of a weapon class, ammo:id = an exception of one ammunition.");
                var cats = new List<string>(); foreach (var n in Enum.GetNames(_tAeCat)) cats.Add(n);
                sb.AppendLine("; Version = the version of this file format. Uncovered = the option for the weapons that no rule covers: 0 Hold Fire, 1 Auto-fire on Free, 2 Auto-fire on Tight, 3 Auto-fire on Hold.");
                sb.AppendLine("; The mod's own fire rules (0 off, 1 on): TightAir = On Tight: engage hostile aircraft; FreeAir = On Free: engage unidentified aircraft;");
                sb.AppendLine(";   FreeAirKnots / FreeAirNm = it engages unidentified aircraft faster than (kn) / closer than (nm).");
                sb.AppendLine("; Ten levels per line, one per target category (" + string.Join(", ", cats.ToArray()) + "): -1 nothing set, 0 Never, 1 Weapons Free, 2 Weapons Tight, 3 Always.");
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
                        string name = k;
                        if (k.StartsWith("@")) { int bit = int.Parse(k.Substring(1)), idx = 0; while ((1 << idx) < bit) idx++; name = "class:" + Enum.GetName(_tAeClass, idx); }
                        else name = "ammo:" + k;
                        var vs = new string[10]; for (int i = 0; i < 10; i++) vs[i] = lv[i].ToString(CultureInfo.InvariantCulture);
                        sb.AppendLine(name + " = " + string.Join(",", vs));
                    }
                }
                Directory.CreateDirectory(UserDir);
                File.WriteAllText(SoPresetPath(preset), sb.ToString(), new UTF8Encoding(false));
                Trace("so preset saved: " + SoPresetPath(preset));
                return true;
            }
            catch (Exception e) { Trace("so preset save: " + e.Message); return false; }
        }
        /// <summary>The mod's own fire rules of a preset: On Tight: engage hostile aircraft and On Free: engage unidentified aircraft (0 / 1, -1 = not set), and the speed / distance
        /// of the unidentified aircraft it engages (NaN = not set).</summary>
        internal sealed class SoModSet { public int Tight = -1, Free = -1; public float Knots = float.NaN, Nm = float.NaN; }

        /// <summary>The mod's own fire rules of a preset file ("TightAir", "FreeAir", "FreeAirKnots", "FreeAirNm"). Without a file the built-in preset: Passive off / off,
        /// Defensive on / off, Aggressive on / on; the speed and distance are left as they are.</summary>
        static SoModSet SoPresetModRules(int preset)
        {
            var m = new SoModSet { Tight = preset == 0 ? 0 : 1, Free = preset == 2 ? 1 : 0 };
            try
            {
                string path = SoPresetPath(preset);
                if (!File.Exists(path)) return m;
                m = new SoModSet();
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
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
