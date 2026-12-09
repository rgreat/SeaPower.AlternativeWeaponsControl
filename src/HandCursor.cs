// Source of a mod for the VIDEO GAME Sea Power. All ships, weapons, targets and events in this code and its comments are simulated game objects (inaccurate game models), not real ones.
using System;
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;

namespace AlternativeWeaponsControl
{
    /// <summary>
    /// The hand cursor over the mod's buttons, chips and boxes. The game does not use Noesis's own cursors: it takes the Noesis cursor's name (Cursors.Hand = "hand") and looks it up in its own table
    /// ([Cursors] of TacticalUI.ini, UI_Parameters.Cursors); a name that is not there gives the default arrow (MouseOverManager.CursorCallback). The game's own windows never ask for a hand, so the
    /// table has no such entry and the mod's Cursor = Hand did nothing. Here the callback is patched: for the hand and only when the game's table has no "hand" of its own, the mod puts a small hand
    /// cursor of its own (drawn in code, like the point-fire reticle); a "hand" in the table (a skin, a later game version) is used as it is.
    /// </summary>
    public partial class AwcPlugin
    {
        static Texture2D _handTex; static Vector2 _handHot; static int _handScale;
        static bool _handChecked, _handOwn;   // the game's table has no "hand": the mod's own
        static PropertyInfo _piCursors;

        void HookHandCursor(Harmony harmony, Assembly asm)
        {
            try
            {
                var t = asm.GetType("SeapowerUI.SceneEdit.Behaviours.MouseOverManager");
                var m = t == null ? null : t.GetMethod("CursorCallback", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (m == null) { Trace("hand cursor: MouseOverManager.CursorCallback not found"); return; }
                harmony.Patch(m, prefix: Hm("HandCursorPrefix"));
                var up = asm.GetType("SeaPower.UI_Parameters");
                _piCursors = up == null ? null : up.GetProperty("Cursors", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch (Exception e) { Trace("hand cursor: patch failed: " + e.GetType().Name + " " + e.Message); }
        }

        static bool HandCursorPrefix(Noesis.Cursor cursor)
        {
            try
            {
                if (!Enabled || cursor == null || cursor.Type != Noesis.CursorType.Hand) return true;
                if (!_handChecked)
                {
                    _handChecked = true;
                    var table = _piCursors == null ? null : _piCursors.GetValue(null, null) as IDictionary;
                    _handOwn = table != null && !table.Contains("hand");
                    Trace("hand cursor: the game's cursor table " + (table == null ? "not read" : table.Contains("hand") ? "has its own hand" : "has no hand (" + table.Count + " entries): the mod's own is used"));
                }
                if (!_handOwn) return true;
                var tex = HandTexture();
                Cursor.SetCursor(tex, _handHot, CursorMode.Auto);
                return false;
            }
            catch (Exception e) { TraceLimited("handcur", 60f, "hand cursor: " + e.Message); return true; }
        }

        // the hand as a mask of rectangles (x0, y0, x1, y1; y from the top), its edge drawn dark, the inside light
        static readonly int[][] HandRects =
        {
            new[] { 4, 0, 7, 11 },    // index finger (the tip is the hot spot)
            new[] { 8, 4, 11, 11 },   // middle
            new[] { 12, 6, 15, 11 },  // ring
            new[] { 16, 8, 19, 11 },  // little
            new[] { 4, 10, 19, 18 },  // palm
            new[] { 1, 9, 5, 14 },    // thumb
            new[] { 5, 18, 18, 21 },  // wrist
        };

        // ---- the system's own hand (Windows: IDC_HAND, the cursor of the user's theme), drawn into a texture
        [StructLayout(LayoutKind.Sequential)] struct IconInfo { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
        [StructLayout(LayoutKind.Sequential)] struct BmpInfo { public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant, color0; }
        [DllImport("user32.dll")] static extern IntPtr LoadImage(IntPtr hinst, IntPtr name, uint type, int cx, int cy, uint load);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr wnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr wnd, IntPtr dc);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int cx, int cy, uint step, IntPtr brush, uint flags);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, uint rop);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BmpInfo info, uint usage);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

        static bool _osHandFailed;

        /// <summary>The system hand at the given size as a texture: the cursor is drawn once on white and once on black, and the alpha and the colour come from the difference (it works for cursors with and
        /// without an alpha channel). Null when it is not Windows or a call fails (the drawn hand below is used then).</summary>
        static Texture2D OsHand(int size, out Vector2 hot)
        {
            hot = Vector2.zero;
            if (_osHandFailed || (Application.platform != RuntimePlatform.WindowsPlayer && Application.platform != RuntimePlatform.WindowsEditor)) return null;
            IntPtr screen = IntPtr.Zero, dc = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                var cur = LoadImage(IntPtr.Zero, (IntPtr)32649, 2, size, size, 0x8000);   // IMAGE_CURSOR, LR_SHARED (not to be destroyed); IDC_HAND
                if (cur == IntPtr.Zero) throw new Exception("IDC_HAND not loaded");
                IconInfo ii;
                if (!GetIconInfo(cur, out ii)) throw new Exception("GetIconInfo failed");
                if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
                screen = GetDC(IntPtr.Zero);
                dc = CreateCompatibleDC(screen);
                bmp = CreateCompatibleBitmap(screen, size, size);
                if (dc == IntPtr.Zero || bmp == IntPtr.Zero) throw new Exception("no bitmap");
                var onWhite = new byte[size * size * 4]; var onBlack = new byte[size * size * 4];
                for (int pass = 0; pass < 2; pass++)
                {
                    old = SelectObject(dc, bmp);
                    PatBlt(dc, 0, 0, size, size, pass == 0 ? 0x00FF0062u : 0x00000042u);   // WHITENESS / BLACKNESS
                    DrawIconEx(dc, 0, 0, cur, size, size, 0, IntPtr.Zero, 3);               // DI_NORMAL
                    SelectObject(dc, old); old = IntPtr.Zero;
                    var bi = new BmpInfo { biSize = 40, biWidth = size, biHeight = -size, biPlanes = 1, biBitCount = 32 };   // top-down
                    if (GetDIBits(screen, bmp, 0, (uint)size, pass == 0 ? onWhite : onBlack, ref bi, 0) == 0) throw new Exception("GetDIBits failed");
                }
                var px = new Color32[size * size];
                int solid = 0;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        int i = (y * size + x) * 4;
                        // a channel: 255 - (white - black); the three agree for a plain cursor
                        int a = 255 - Mathf.Min(onWhite[i] - onBlack[i], Mathf.Min(onWhite[i + 1] - onBlack[i + 1], onWhite[i + 2] - onBlack[i + 2]));
                        a = Mathf.Clamp(a, 0, 255);
                        Color32 c = new Color32(0, 0, 0, 0);
                        if (a > 0)
                        {
                            c = new Color32((byte)Mathf.Min(255, onBlack[i + 2] * 255 / a), (byte)Mathf.Min(255, onBlack[i + 1] * 255 / a), (byte)Mathf.Min(255, onBlack[i] * 255 / a), (byte)a);
                            if (a > 128) solid++;
                        }
                        px[(size - 1 - y) * size + x] = c;   // the texture's rows run from the bottom
                    }
                if (solid < size) throw new Exception("the drawn cursor is empty");
                var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                t.SetPixels32(px); t.Apply();
                hot = new Vector2(ii.xHotspot, ii.yHotspot);   // from the top left, as Cursor.SetCursor wants it
                Trace("hand cursor: the system hand " + size + " px, hot spot " + ii.xHotspot + "," + ii.yHotspot);
                return t;
            }
            catch (Exception e) { _osHandFailed = true; Trace("hand cursor: the system hand is not available (" + e.GetType().Name + ": " + e.Message + "): the drawn one is used"); return null; }
            finally
            {
                if (old != IntPtr.Zero && dc != IntPtr.Zero) SelectObject(dc, old);
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                if (dc != IntPtr.Zero) DeleteDC(dc);
                if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
            }
        }

        static Texture2D HandTexture()
        {
            int sc = Mathf.Max(1, Mathf.RoundToInt(2f * Screen.height / 1080f));
            if (_handTex != null && _handScale == sc) return _handTex;
            // the system's hand at the standard cursor size of Windows (SM_CXCURSOR: 32 px by default, larger if the user set so), as the other cursors are
            int osz = 32;
            try { int m = GetSystemMetrics(13); if (m >= 16 && m <= 256) osz = m; } catch { }
            Vector2 oh;
            var os = OsHand(osz, out oh);
            if (os != null) { _handTex = os; _handScale = sc; _handHot = oh; return os; }
            const int W = 22, H = 24;
            var mask = new bool[W, H];
            foreach (var r in HandRects) for (int y = r[1]; y <= r[3]; y++) for (int x = r[0]; x <= r[2]; x++) mask[x, y] = true;
            // round the corners of the finger tips
            foreach (var c in new[] { new[] { 4, 0 }, new[] { 7, 0 }, new[] { 8, 4 }, new[] { 11, 4 }, new[] { 12, 6 }, new[] { 15, 6 }, new[] { 16, 8 }, new[] { 19, 8 }, new[] { 1, 9 }, new[] { 5, 21 }, new[] { 18, 21 }, new[] { 1, 14 } })
                mask[c[0], c[1]] = false;
            var px = new Color32[W * sc * H * sc];
            var clear = new Color32(0, 0, 0, 0); var edge = new Color32(10, 10, 10, 255); var fill = new Color32(245, 245, 245, 255);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    Color32 col = clear;
                    if (mask[x, y])
                    {
                        bool border = x == 0 || y == 0 || x == W - 1 || y == H - 1 || !mask[x - 1, y] || !mask[x + 1, y] || !mask[x, y - 1] || !mask[x, y + 1];
                        // the lines between the fingers
                        bool sep = (x == 8 && y >= 4 && y <= 10) || (x == 12 && y >= 6 && y <= 10) || (x == 16 && y >= 8 && y <= 10);
                        col = border || sep ? edge : fill;
                    }
                    for (int dy = 0; dy < sc; dy++)
                        for (int dx = 0; dx < sc; dx++)
                            px[((H - 1 - y) * sc + dy) * (W * sc) + x * sc + dx] = col;   // texture rows run from the bottom
                }
            var t = new Texture2D(W * sc, H * sc, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            t.SetPixels32(px); t.Apply();
            _handTex = t; _handScale = sc; _handHot = new Vector2(5.5f * sc, 0f);
            return t;
        }
    }
}
