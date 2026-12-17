// MESHDOS shared contract. Owned by the orchestrator: module agents must NOT edit this file.
// Language level is C# 5 (csc 4.0.30319): no $"" strings, no ?. , no expression bodies, no nameof,
// no auto-property initialisers, no "out var", no tuples, no local functions, no pattern matching.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

[assembly: System.Reflection.AssemblyTitle("MESHDOS")]
[assembly: System.Reflection.AssemblyProduct("MESHDOS")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace MeshDos
{
    public static class AppInfo
    {
        public const string Name = "MESHDOS";
        public const string Version = "1.0";
    }

    // ------------------------------------------------------------------ text screen

    /// <summary>16-colour attribute: low nibble foreground, high nibble background (all 16 backgrounds allowed, no blink bit).</summary>
    public static class Attr
    {
        public static byte Make(int fg, int bg) { return (byte)((fg & 15) | ((bg & 15) << 4)); }
        public static int Fg(byte a) { return a & 15; }
        public static int Bg(byte a) { return a >> 4; }
    }

    public struct Cell { public byte Ch; public byte Attr; }

    /// <summary>The 80x25 character screen. Characters are CP437 bytes. Every method clips silently.</summary>
    public sealed class TextBuffer
    {
        public const int Cols = 80;
        public const int Rows = 25;
        public readonly Cell[] Cells = new Cell[Cols * Rows];
        public bool CursorVisible;
        public int CursorX, CursorY;

        public void SetCursor(int x, int y) { CursorX = x; CursorY = y; CursorVisible = x >= 0 && y >= 0 && x < Cols && y < Rows; }

        public void Put(int x, int y, byte ch, byte attr)
        {
            if (x < 0 || y < 0 || x >= Cols || y >= Rows) return;
            if (HasPix) CellPixels(x, y, 0);
            int i = y * Cols + x;
            Cells[i].Ch = ch; Cells[i].Attr = attr;
        }

        // ---- optional picture layer behind the characters (the map). Put covers it, PutOver draws on top of it.

        public const int PixW = Cols * 8;
        public const int MaxPixH = Rows * 16;
        /// <summary>640 wide, one byte per pixel: 0 = nothing, else palette colour + 1. Rows are PixCellH pixels high.</summary>
        public readonly byte[] Pix = new byte[PixW * MaxPixH];
        public bool HasPix;
        public int PixCellH = 16;
        int clipX0, clipY0, clipX1, clipY1;     // pixel rectangle that drawing may touch, right and bottom excluded

        public void ClearPixels() { if (HasPix) Array.Clear(Pix, 0, Pix.Length); HasPix = false; }

        /// <summary>Starts a picture in the given cell rectangle.</summary>
        public void BeginPixels(int cellH, int x, int y, int w, int h)
        {
            ClearPixels();
            HasPix = true; PixCellH = cellH == 12 ? 12 : 16;
            clipX0 = Math.Max(0, x) * 8; clipY0 = Math.Max(0, y) * PixCellH;
            clipX1 = Math.Min(Cols, x + w) * 8; clipY1 = Math.Min(Rows, y + h) * PixCellH;
        }

        public void Dot(int x, int y, int colour)
        {
            if (!HasPix || x < clipX0 || y < clipY0 || x >= clipX1 || y >= clipY1) return;
            Pix[y * PixW + x] = (byte)((colour & 15) + 1);
        }

        // v = 0 wipes the cell; else recolours what is drawn there, for dialog shadows (black stays black)
        void CellPixels(int x, int y, byte v)
        {
            for (int r = y * PixCellH, e = r + PixCellH; r < e; r++)
                for (int c = x * 8; c < x * 8 + 8; c++) if (v == 0 || Pix[r * PixW + c] > 1) Pix[r * PixW + c] = v;
        }

        /// <summary>A character whose background lets the picture show through.</summary>
        public void PutOver(int x, int y, byte ch, byte attr)
        {
            if (x < 0 || y < 0 || x >= Cols || y >= Rows) return;
            int i = y * Cols + x;
            Cells[i].Ch = ch; Cells[i].Attr = attr;
        }

        public Cell Get(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Cols || y >= Rows) return new Cell();
            return Cells[y * Cols + x];
        }

        public void SetAttr(int x, int y, byte attr)
        {
            if (x < 0 || y < 0 || x >= Cols || y >= Rows) return;
            if (HasPix) CellPixels(x, y, (byte)(Attr.Fg(attr) + 1));
            Cells[y * Cols + x].Attr = attr;
        }

        public void Fill(int x, int y, int w, int h, byte ch, byte attr)
        {
            for (int r = y; r < y + h; r++) for (int c = x; c < x + w; c++) Put(c, r, ch, attr);
        }

        public void Clear(byte attr) { ClearPixels(); Fill(0, 0, Cols, Rows, 32, attr); CursorVisible = false; }

        /// <summary>Writes Unicode text converted to CP437. Returns the x after the last character.</summary>
        public int Text(int x, int y, string s, byte attr) { return Text(x, y, s, attr, Cols); }

        /// <summary>Writes at most maxWidth characters (no ellipsis, no padding).</summary>
        public int Text(int x, int y, string s, byte attr, int maxWidth)
        {
            if (s == null || maxWidth <= 0) return x;
            byte[] b = Cp437.Encode(s);
            int n = Math.Min(b.Length, maxWidth);
            for (int i = 0; i < n; i++) Put(x + i, y, b[i], attr);
            return x + n;
        }

        /// <summary>Writes text padded with spaces (or cut, ending in 0xAF) to exactly width characters.</summary>
        public void Field(int x, int y, int width, string s, byte attr)
        {
            byte[] b = Cp437.Encode(s == null ? "" : s);
            for (int i = 0; i < width; i++)
            {
                byte ch = i < b.Length ? b[i] : (byte)32;
                if (i == width - 1 && b.Length > width) ch = 0xAF;
                Put(x + i, y, ch, attr);
            }
        }

        public void TextRight(int xEnd, int y, string s, byte attr) { Text(xEnd - Cp437.Encode(s).Length, y, s, attr); }
        public void TextCenter(int x, int y, int width, string s, byte attr) { Text(x + Math.Max(0, (width - Cp437.Encode(s).Length) / 2), y, s, attr, width); }

        /// <summary>Filled box. kind 1 = single line, 2 = double line. Title is centred in the top border when given.</summary>
        public void Box(int x, int y, int w, int h, int kind, string title, byte attr, byte titleAttr)
        {
            if (w < 2 || h < 2) return;
            byte hz = (byte)(kind == 2 ? 0xCD : 0xC4), vt = (byte)(kind == 2 ? 0xBA : 0xB3);
            Fill(x, y, w, h, 32, attr);
            for (int i = 1; i < w - 1; i++) { Put(x + i, y, hz, attr); Put(x + i, y + h - 1, hz, attr); }
            for (int i = 1; i < h - 1; i++) { Put(x, y + i, vt, attr); Put(x + w - 1, y + i, vt, attr); }
            Put(x, y, (byte)(kind == 2 ? 0xC9 : 0xDA), attr); Put(x + w - 1, y, (byte)(kind == 2 ? 0xBB : 0xBF), attr);
            Put(x, y + h - 1, (byte)(kind == 2 ? 0xC8 : 0xC0), attr); Put(x + w - 1, y + h - 1, (byte)(kind == 2 ? 0xBC : 0xD9), attr);
            if (!string.IsNullOrEmpty(title) && w > 6) TextCenter(x + 2, y, w - 4, " " + title + " ", titleAttr);
        }

        /// <summary>Darkens the DOS drop shadow: 2 columns right, 1 row below the given box.</summary>
        public void Shadow(int x, int y, int w, int h)
        {
            byte a = Attr.Make(8, 0);
            for (int r = y + 1; r <= y + h; r++) { SetAttr(x + w, r, a); SetAttr(x + w + 1, r, a); }
            for (int c = x + 2; c < x + w; c++) SetAttr(c, y + h, a);
        }

        /// <summary>Bar of width cells filled to fraction 0..1 with 0xDB, rest 0xB0.</summary>
        public void Gauge(int x, int y, int width, double fraction, byte attr)
        {
            if (double.IsNaN(fraction)) fraction = 0;
            int n = (int)Math.Round(Math.Max(0, Math.Min(1, fraction)) * width);
            for (int i = 0; i < width; i++) Put(x + i, y, (byte)(i < n ? 0xDB : 0xB0), attr);
        }

        /// <summary>Vertical scroll bar. Draws nothing when everything fits.</summary>
        public void ScrollBar(int x, int y, int h, int top, int visible, int total, byte attr)
        {
            if (total <= visible || h < 3) return;
            Put(x, y, 0x1E, attr); Put(x, y + h - 1, 0x1F, attr);
            for (int i = 1; i < h - 1; i++) Put(x, y + i, 0xB0, attr);
            int track = h - 2, range = total - visible;
            int p = range <= 0 ? 0 : (int)((long)Math.Max(0, Math.Min(range, top)) * (track - 1) / range);
            Put(x, y + 1 + p, 0xDB, attr);
        }

        public void CopyFrom(TextBuffer o)
        {
            Array.Copy(o.Cells, Cells, Cells.Length);
            ClearPixels();
            if (o.HasPix) { Array.Copy(o.Pix, Pix, Pix.Length); HasPix = true; PixCellH = o.PixCellH; }
            CursorVisible = o.CursorVisible; CursorX = o.CursorX; CursorY = o.CursorY;
        }
    }

    /// <summary>Unicode to CP437 with friendly substitutes. One output byte per displayed character.</summary>
    public static class Cp437
    {
        static readonly Dictionary<char, byte> map = Build();
        const string High =
            "ÇüéâäàåçêëèïîìÄÅ" +
            "ÉæÆôöòûùÿÖÜ¢£¥₧ƒ" +
            "áíóúñÑªº¿⌐¬½¼¡«»" +
            "░▒▓│┤╡╢╖╕╣║╗╝╜╛┐" +
            "└┴┬├─┼╞╟╚╔╩╦╠═╬╧" +
            "╨╤╥╙╘╒╓╫╪┘┌█▄▌▐▀" +
            "αßΓπΣσµτΦΘΩδ∞φε∩" +
            "≡±≥≤⌠⌡÷≈°∙·√ⁿ²■ ";
        const string Low =
            "\u0000☺☻♥♦♣♠•◘○◙♂♀♪♫☼" +
            "►◄↕‼¶§▬↨↑↓→←∟↔▲▼";

        static Dictionary<char, byte> Build()
        {
            var d = new Dictionary<char, byte>();
            for (int i = 32; i < 127; i++) d[(char)i] = (byte)i;
            for (int i = 0; i < 128; i++) d[High[i]] = (byte)(128 + i);
            for (int i = 1; i < 32; i++) d[Low[i]] = (byte)i;
            d['⌂'] = 127;
            d['‘'] = 39; d['’'] = 39; d['“'] = 34; d['”'] = 34;
            d['–'] = 45; d['—'] = 45; d['❤'] = 3; d['✓'] = 251; d['✔'] = 251;
            d[' '] = 32; d['\t'] = 32; d['μ'] = 230; d['€'] = 238;
            return d;
        }

        public static byte[] Encode(string s)
        {
            var o = new List<byte>(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                byte b;
                if (map.TryGetValue(c, out b)) { o.Add(b); continue; }
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    int cp = char.ConvertToUtf32(c, s[i + 1]); i++;
                    if (cp >= 0x1F3FB && cp <= 0x1F3FF) continue;            // skin tone modifier
                    if (cp >= 0x1F600 && cp <= 0x1F64F) o.Add(1);            // faces
                    else if (cp >= 0x1F493 && cp <= 0x1F49F) o.Add(3);       // hearts
                    else o.Add(254);
                    continue;
                }
                if (c == '‍' || c == '️' || c == '​') continue; // joiners and variation selectors
                if (c == '…') { o.Add(46); o.Add(46); o.Add(46); continue; }
                if (c < 32) { o.Add(32); continue; }
                if (char.IsSurrogate(c)) { o.Add(63); continue; }            // lone half of a pair
                string n = c.ToString().Normalize(NormalizationForm.FormD);  // strip accents we have no glyph for
                if (n.Length > 1 && map.TryGetValue(n[0], out b)) o.Add(b); else o.Add(63);
            }
            return o.ToArray();
        }

        public static char Decode(byte b)
        {
            if (b < 32) return b == 0 ? ' ' : Low[b];
            if (b < 127) return (char)b;
            if (b == 127) return '⌂';
            return b == 255 ? ' ' : High[b - 128];
        }

        /// <summary>Displayed width in cells.</summary>
        public static int Width(string s) { return s == null ? 0 : Encode(s).Length; }

        /// <summary>Word-wraps to width cells. Always returns at least one line. Newlines break lines.</summary>
        public static List<string> Wrap(string s, int width)
        {
            var r = new List<string>();
            if (width < 1) width = 1;
            foreach (string para in (s == null ? "" : s).Replace("\r", "").Split('\n'))
            {
                string line = "";
                foreach (string w0 in para.Split(' '))
                {
                    string w = w0;
                    if (line.Length > 0 && Width(line) + 1 + Width(w) <= width) { line += " " + w; continue; }
                    if (line.Length > 0) { r.Add(line); line = ""; }
                    while (Width(w) > width)
                    {
                        int n = Math.Min(width, w.Length);
                        if (n < w.Length && n > 1 && char.IsHighSurrogate(w[n - 1])) n--;
                        r.Add(w.Substring(0, n)); w = w.Substring(n);
                    }
                    line = w;
                }
                r.Add(line);
            }
            return r;
        }
    }

    // ------------------------------------------------------------------ themes

    /// <summary>Role attributes plus the 16 real colours. Views use roles, never hard-coded attributes
    /// (exceptions: boot, savers, game and gauges may combine colours with Attr.Make).</summary>
    public sealed class Theme
    {
        public string Id, Title;
        public Color[] Palette;
        public byte Desktop;        // area behind windows
        public byte Window;         // window text + border
        public byte WindowTitle;
        public byte Dim;            // secondary text on window background
        public byte Bright;         // emphasised text on window background
        public byte Accent;         // labels, names, column heads on window background
        public byte Good, Warn, Bad;// on window background
        public byte Select;         // selected row in the focused list
        public byte SelectDim;      // selected row in an unfocused list
        public byte Input;          // text entry field
        public byte Menu, MenuHot, MenuSel, MenuSelHot, MenuOff;   // menu bar and drop-downs; Hot = accelerator letter; Off = disabled
        public byte Status, StatusHot;       // status line
        public byte KeyNum, KeyText;         // F-key bar number / label
        public byte Dialog, DialogTitle, DialogInput, Button, ButtonSel;
        public byte MineText, TheirsText;    // chat text on window background

        static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        static readonly int[] Vga = { 0x000000, 0x0000AA, 0x00AA00, 0x00AAAA, 0xAA0000, 0xAA00AA, 0xAA5500, 0xAAAAAA,
                                      0x555555, 0x5555FF, 0x55FF55, 0x55FFFF, 0xFF5555, 0xFF55FF, 0xFFFF55, 0xFFFFFF };

        public static readonly string[] Ids = { "blue", "green", "amber", "mono" };

        public static Theme Get(string id)
        {
            switch ((id == null ? "" : id).ToLowerInvariant())
            {
                case "green": return Phosphor("green", "Green phosphor", 0x33, 0xFF, 0x66);
                case "amber": return Phosphor("amber", "Amber phosphor", 0xFF, 0xB0, 0x00);
                case "mono": return Phosphor("mono", "Paper white", 0xF0, 0xF0, 0xE8);
                default: return Blue();
            }
        }

        static Theme Blue()
        {
            var t = new Theme();
            t.Id = "blue"; t.Title = "Classic blue";
            t.Palette = new Color[16];
            for (int i = 0; i < 16; i++) t.Palette[i] = C(Vga[i]);
            t.Desktop = Attr.Make(9, 1);
            t.Window = Attr.Make(7, 1); t.WindowTitle = Attr.Make(15, 1); t.Dim = Attr.Make(3, 1); t.Bright = Attr.Make(15, 1);
            t.Accent = Attr.Make(14, 1); t.Good = Attr.Make(10, 1); t.Warn = Attr.Make(14, 1); t.Bad = Attr.Make(12, 1);
            t.Select = Attr.Make(0, 3); t.SelectDim = Attr.Make(15, 8); t.Input = Attr.Make(15, 0);
            t.Menu = Attr.Make(0, 7); t.MenuHot = Attr.Make(4, 7); t.MenuSel = Attr.Make(15, 0); t.MenuSelHot = Attr.Make(14, 0); t.MenuOff = Attr.Make(8, 7);
            t.Status = Attr.Make(0, 3); t.StatusHot = Attr.Make(15, 1);
            t.KeyNum = Attr.Make(7, 0); t.KeyText = Attr.Make(0, 3);
            t.Dialog = Attr.Make(0, 7); t.DialogTitle = Attr.Make(1, 7); t.DialogInput = Attr.Make(15, 1);
            t.Button = Attr.Make(15, 8); t.ButtonSel = Attr.Make(15, 2);
            t.MineText = Attr.Make(11, 1); t.TheirsText = Attr.Make(15, 1);
            return t;
        }

        // Single-hue CRT: the 16 colours become 16 brightness steps of one hue, ordered by VGA luminance.
        static Theme Phosphor(string id, string title, int r, int g, int b)
        {
            var t = new Theme();
            t.Id = id; t.Title = title;
            t.Palette = new Color[16];
            double[] lum = { 0.02, 0.10, 0.50, 0.55, 0.35, 0.40, 0.48, 0.66, 0.30, 0.52, 0.82, 0.86, 0.62, 0.68, 0.94, 1.00 };
            for (int i = 0; i < 16; i++) t.Palette[i] = Color.FromArgb(255, (int)(r * lum[i]), (int)(g * lum[i]), (int)(b * lum[i]));
            t.Desktop = Attr.Make(8, 0);
            t.Window = Attr.Make(7, 0); t.WindowTitle = Attr.Make(15, 0); t.Dim = Attr.Make(9, 0); t.Bright = Attr.Make(15, 0);
            t.Accent = Attr.Make(11, 0); t.Good = Attr.Make(14, 0); t.Warn = Attr.Make(15, 0); t.Bad = Attr.Make(0, 15);
            t.Select = Attr.Make(0, 7); t.SelectDim = Attr.Make(15, 8); t.Input = Attr.Make(15, 1);
            t.Menu = Attr.Make(0, 7); t.MenuHot = Attr.Make(0, 15); t.MenuSel = Attr.Make(15, 0); t.MenuSelHot = Attr.Make(15, 8); t.MenuOff = Attr.Make(8, 7);
            t.Status = Attr.Make(0, 7); t.StatusHot = Attr.Make(0, 15);
            t.KeyNum = Attr.Make(7, 0); t.KeyText = Attr.Make(0, 7);
            t.Dialog = Attr.Make(0, 7); t.DialogTitle = Attr.Make(0, 15); t.DialogInput = Attr.Make(15, 0);
            t.Button = Attr.Make(15, 8); t.ButtonSel = Attr.Make(15, 0);
            t.MineText = Attr.Make(7, 0); t.TheirsText = Attr.Make(15, 0);
            return t;
        }
    }

    // ------------------------------------------------------------------ input

    public enum Key
    {
        None, Char, Enter, Escape, Backspace, Tab, Up, Down, Left, Right, PageUp, PageDown, Home, End, Insert, Delete,
        F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12
    }

    /// <summary>One key press. For Key.Char, Ch is the typed character. With Alt or Ctrl held,
    /// letters arrive as Key.Char with Ch in lower case and the flag set.</summary>
    public struct KeyPress
    {
        public Key Key; public char Ch; public bool Shift, Ctrl, Alt;
        public static KeyPress Of(Key k) { var r = new KeyPress(); r.Key = k; return r; }
        public static KeyPress OfChar(char c) { var r = new KeyPress(); r.Key = Key.Char; r.Ch = c; return r; }
        /// <summary>True for a plain letter command such as 'r' (case-insensitive, no Ctrl/Alt).</summary>
        public bool Is(char c) { return Key == Key.Char && !Ctrl && !Alt && char.ToLowerInvariant(Ch) == char.ToLowerInvariant(c); }
        public bool IsCtrl(char c) { return Key == Key.Char && Ctrl && !Alt && char.ToLowerInvariant(Ch) == char.ToLowerInvariant(c); }
        public bool IsText { get { return Key == Key.Char && !Ctrl && !Alt && Ch >= 32; } }
    }

    public enum MouseKind { Down, Up, Move, DoubleClick, WheelUp, WheelDown }

    /// <summary>Mouse event in character cells.</summary>
    public struct MouseInput { public MouseKind Kind; public int X, Y; public bool Right; }

    public struct Area
    {
        public int X, Y, W, H;
        public Area(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
        public bool Contains(int x, int y) { return x >= X && y >= Y && x < X + W && y < Y + H; }
    }

    /// <summary>Selection + scrolling for a list. Set Count and Visible every frame before drawing.</summary>
    public sealed class ListState
    {
        public int Index, Top, Count, Visible;
        public void Clamp()
        {
            if (Index >= Count) Index = Count - 1;
            if (Index < 0) Index = 0;
            if (Index < Top) Top = Index;
            if (Visible > 0 && Index >= Top + Visible) Top = Index - Visible + 1;
            if (Top > Math.Max(0, Count - Visible)) Top = Math.Max(0, Count - Visible);
            if (Top < 0) Top = 0;
        }
        public bool OnKey(KeyPress k)
        {
            switch (k.Key)
            {
                case Key.Up: Index--; break;
                case Key.Down: Index++; break;
                case Key.PageUp: Index -= Math.Max(1, Visible - 1); break;
                case Key.PageDown: Index += Math.Max(1, Visible - 1); break;
                case Key.Home: Index = 0; break;
                case Key.End: Index = Count - 1; break;
                default: return false;
            }
            Clamp(); return true;
        }
        public void Wheel(bool up) { Index += up ? -3 : 3; Clamp(); }
    }

    /// <summary>Single-line editor with a byte limit (UTF-8) and horizontal scrolling. Handles typing, editing keys,
    /// Ctrl+V paste (via Shell clipboard passed by caller) is the caller's job: call Insert(text).</summary>
    public sealed class LineEdit
    {
        public string Text = "";
        public int Pos;
        public int MaxBytes = 160;
        int scroll;

        public void Set(string s) { Text = s == null ? "" : s; Pos = Text.Length; }

        char pendingHigh;                       // emoji typed as key events arrive one surrogate at a time

        public void Insert(string s)
        {
            if (s == null) return;
            foreach (char c0 in s.Replace("\r", "").Replace('\n', ' '))
            {
                if (c0 < 32) continue;
                if (char.IsHighSurrogate(c0)) { pendingHigh = c0; continue; }
                string unit = c0.ToString();
                if (char.IsLowSurrogate(c0))
                {
                    if (pendingHigh == 0) continue;
                    unit = pendingHigh + unit;
                }
                pendingHigh = (char)0;
                string t = Text.Insert(Pos, unit);
                if (Encoding.UTF8.GetByteCount(t) > MaxBytes) break;
                Text = t; Pos += unit.Length;
            }
        }

        int Back() { return Pos >= 2 && char.IsLowSurrogate(Text[Pos - 1]) && char.IsHighSurrogate(Text[Pos - 2]) ? 2 : 1; }
        int Fwd() { return Pos + 1 < Text.Length && char.IsHighSurrogate(Text[Pos]) && char.IsLowSurrogate(Text[Pos + 1]) ? 2 : 1; }

        /// <summary>Returns true when the key was used. Enter, Escape, Tab, Up and Down are never used here.</summary>
        public bool OnKey(KeyPress k)
        {
            if (k.IsText) { Insert(k.Ch.ToString()); return true; }
            switch (k.Key)
            {
                case Key.Backspace: if (Pos > 0) { int n = Back(); Text = Text.Remove(Pos - n, n); Pos -= n; } return true;
                case Key.Delete: if (Pos < Text.Length) Text = Text.Remove(Pos, Fwd()); return true;
                case Key.Left: if (Pos > 0) Pos -= Back(); return true;
                case Key.Right: if (Pos < Text.Length) Pos += Fwd(); return true;
                case Key.Home: Pos = 0; return true;
                case Key.End: Pos = Text.Length; return true;
            }
            return false;
        }

        public void Draw(TextBuffer b, int x, int y, int width, byte attr, bool focused)
        {
            int cur = Cp437.Width(Text.Substring(0, Pos));
            if (cur < scroll) scroll = cur;
            if (cur >= scroll + width) scroll = cur - width + 1;
            if (scroll < 0) scroll = 0;
            byte[] all = Cp437.Encode(Text);
            for (int i = 0; i < width; i++) b.Put(x + i, y, scroll + i < all.Length ? all[scroll + i] : (byte)32, attr);
            if (focused) b.SetCursor(x + cur - scroll, y);
        }
    }

    // ------------------------------------------------------------------ views and shell

    public enum ViewId { Boot, Chat, Contacts, Map, Radio, Device, Monitor, Prompt, Settings, Help, Game, Saver }

    /// <summary>A screen. All calls happen on the UI thread.</summary>
    public interface IView
    {
        string Title { get; }
        /// <summary>True: gets all 80x25 cells (boot, saver, game). False: gets rows 1..22 (Area 0,1,80,22).</summary>
        bool FullFrame { get; }
        /// <summary>One-line hint for the status line, for example "Enter Send  Tab Switch pane".</summary>
        string Hint { get; }
        void OnShow();
        void OnHide();
        /// <summary>Draws the whole area every frame. Must not change state except list clamping.</summary>
        void Draw(TextBuffer b, Area a);
        /// <summary>Returns true when the key was used. F1..F10 and Alt keys never reach a normal view.</summary>
        bool OnKey(KeyPress k);
        void OnMouse(MouseInput m, Area a);
        /// <summary>Called about 30 times a second while visible. Return true when a redraw is needed.</summary>
        bool Tick();
    }

    public enum Sfx { Key, Open, Close, Error, Message, Sent, Delivered, Connect, Disconnect, Boot, GameEat, GameOver }

    public interface ISound
    {
        bool Muted { get; set; }
        /// <summary>Never blocks and never throws, even without an audio device.</summary>
        void Play(Sfx s);
    }

    /// <summary>What views may use. Implemented by Shell.</summary>
    public interface IShell
    {
        Theme Theme { get; }
        Settings Settings { get; }
        ISession Session { get; }
        ISound Sound { get; }
        void Invalidate();
        void Navigate(ViewId v);
        ViewId Current { get; }
        /// <summary>Switches to the chat screen with this conversation selected.</summary>
        void OpenChat(string conversationId);
        /// <summary>Set by OpenChat; ChatView reads it in OnShow and sets it back to null.</summary>
        string PendingConversation { get; set; }
        /// <summary>Opens the map centred on this contact (6-byte key hex, as Contact.KeyHex).</summary>
        void ShowOnMap(string keyHex);
        /// <summary>Set by ShowOnMap; MapView reads it in OnShow and sets it back to null.</summary>
        string PendingMapKey { get; set; }
        void BootDone();
        void SettingsChanged();                 // apply + save after a view edited Settings
        void Toast(string text);                // short notice on the status line
        // Dialogs are modal inside the text screen and return immediately; the callback runs when closed.
        void Message(string title, string text);
        void Confirm(string title, string text, Action onYes);                      // default button is No
        void Ask(string title, string label, string initial, int maxBytes, Action<string> onOk);
        void Choose(string title, IList<string> items, int selected, Action<int> onPick);
        void ConnectDialog();                   // pick Demo or a Bluetooth device
        void StartDemo();
        void Disconnect();
        void SetFullScreen(bool on);
        string GetClipboard();
        void SetClipboard(string s);
        void Quit();                            // asks first when connected
    }

    /// <summary>What the window needs from the shell.</summary>
    public interface IScreenApp
    {
        Theme Theme { get; }
        Settings Settings { get; }
        bool Tick();                            // true when a repaint is needed
        void Paint(TextBuffer b);
        void Key(KeyPress k);
        void Mouse(MouseInput m);
        bool CanClose();                        // false keeps the window open (shell shows its own question)
        void Closed();                          // flush history, close the link
    }

    /// <summary>What the shell needs from the window.</summary>
    public interface IHost
    {
        void SetFullScreen(bool on);
        void ApplySettings();                   // font, scale, scanlines, glow
        void RequestRepaint();
        void CloseWindow();
        void SetTitle(string s);
        void Flash();                           // taskbar flash for a new message when not focused
        bool Focused { get; }
        string GetClipboard();
        void SetClipboard(string s);
    }

    // ------------------------------------------------------------------ settings

    public sealed class Settings
    {
        public string Theme = "blue";
        public string Font = "8x16";            // 8x16 or 8x12
        public int Scale = 0;                   // 0 = largest whole number that fits
        public bool FullScreen = false;
        public bool Scanlines = false;
        public bool Glow = false;
        public bool Sound = true;
        public bool MessageBeep = true;
        public bool Notify = true;              // flash the taskbar button for a new message while the window is not in front
        public bool BootSequence = true;
        public string Saver = "stars";          // none, stars, rain, pipes, mesh
        public int SaverMinutes = 5;
        public bool AutoClock = true;           // set device clock on connect when it is behind
        public bool SaveHistory = true;
        public bool Clock24 = false;
        public string LastDeviceId = "";        // Bluetooth address, hex
        public string LastDeviceName = "";
        public int HighScore = 0;
    }

    // ------------------------------------------------------------------ link

    public enum LinkState { Closed, Opening, Open, Failed }

    /// <summary>Carries whole companion-protocol frames. Events may come from any thread.</summary>
    public interface ILink : IDisposable
    {
        string Name { get; }
        bool IsDemo { get; }
        event Action<byte[]> FrameReceived;
        event Action<LinkState, string> StateChanged;   // text is a plain-language reason
        void Open();
        void Send(byte[] frame);
        void Close();
    }

    public sealed class DeviceHit
    {
        public ulong Address; public string Name; public int Rssi; public bool Paired; public bool IsMeshCore;
    }

    public interface IScanner : IDisposable
    {
        event Action<DeviceHit> Found;          // any thread; repeated with a fresh RSSI
        event Action<string> Error;             // any thread; plain language
        void Start();
        void Stop();
    }

    public interface ILinkFactory
    {
        ILink CreateDemo();
        bool BleAvailable { get; }
        ILink CreateBle(ulong address, string name);
        IScanner CreateScanner();
    }

    // ------------------------------------------------------------------ data model

    public enum ContactType { None = 0, Chat = 1, Repeater = 2, Room = 3, Sensor = 4 }

    public sealed class Contact
    {
        public byte[] PublicKey;                // 32 bytes
        public ContactType Type;
        public byte Flags;                      // bit 0 = favourite
        public byte PathLen;                    // 0xFF = unknown (flood). Else low 6 bits = hops, top 2 bits = hash size - 1
        public byte[] Path;                     // only the used bytes
        public string Name;
        public uint LastAdvert;                 // unix seconds by the sender's clock
        public int LatE6, LonE6;                // 0,0 = not given
        public uint LastMod;
        public bool OnDevice = true;            // false: heard (push 0x8A) but not stored on the device
        public bool Favourite { get { return (Flags & 1) != 0; } }
        public int Hops { get { return PathLen == 0xFF ? -1 : PathLen & 63; } }
        public string KeyHex { get { return Util.Hex(PublicKey, 0, 6); } }
        public string ConversationId { get { return "c:" + KeyHex; } }
    }

    public sealed class Channel
    {
        public int Index; public string Name;   // the secret is dropped by the parser and is never stored
        public string ConversationId { get { return "g:" + Index + ":" + Name; } }
    }

    public sealed class SelfInfo
    {
        public byte AdvType; public int TxPower, MaxTxPower; public byte[] PublicKey;
        public int LatE6, LonE6; public byte MultiAcks, AdvertLocPolicy, TelemetryModes, ManualAdd;
        public uint FreqKHz, BwHz; public int Sf, Cr; public string Name;
    }

    public sealed class DeviceInfo
    {
        public int FirmwareCode, MaxContacts, MaxChannels; public string BuildDate, Model, Version;
        public bool RepeatKnown, Repeat; public int PathHashMode;
        // the BLE PIN in the frame is never read
    }

    public sealed class BatteryInfo { public int MilliVolts; public uint UsedKb, TotalKb; }

    /// <summary>Filled from STATS replies. HasX tells which parts arrived.</summary>
    public sealed class StatsInfo
    {
        public bool HasCore, HasRadio, HasPackets;
        public int BatteryMv; public uint UptimeSecs; public int ErrFlags, QueueLen;
        public int NoiseFloor, LastRssi; public double LastSnr; public uint TxAirSecs, RxAirSecs;
        public uint Recv, Sent, SentFlood, SentDirect, RecvFlood, RecvDirect, RecvErrors;
        public DateTime Updated;
    }

    public enum MsgState { Received, Queued, Sending, Sent, Delivered, NoAck, Failed }

    public sealed class ChatMessage
    {
        public long Id;                         // unique in this run
        public bool Outgoing;
        public string Sender = "";
        public string Text = "";
        public uint Timestamp;                  // unix seconds from the sender
        public DateTime Local;                  // when this PC sent or received it
        public MsgState State;
        public double Snr = double.NaN;
        public int Hops = -1;                   // -1 = direct route or unknown
        public int TripMs;                      // round trip when Delivered
        public int Attempt;                     // 0-based
        public string Error = "";
        public string Scope;                    // received channel texts: region of the packet, "*" = none, "?" = not in the list, null = not proven
    }

    public sealed class Conversation
    {
        public string Id; public bool IsChannel; public int ChannelIndex = -1; public string Title = "";
        public byte[] KeyPrefix;                // 6 bytes, contacts only
        public int Unread;
        public bool Available = true;           // false: history exists but the contact/channel is not on the device now
        public DateTime LastActivity;
        public readonly List<ChatMessage> Messages = new List<ChatMessage>();
    }

    public sealed class PacketEntry
    {
        public long Seq; public DateTime Time; public bool Tx;
        public byte Code; public string Name; public string Summary;
        public byte[] Data;                     // ALREADY REDACTED copy
        public bool Redacted;
    }

    // ------------------------------------------------------------------ radio map

    /// <summary>One flood packet the radio overheard, with the repeaters it came through. Nothing here is decrypted or saved.</summary>
    public sealed class HeardPath
    {
        public DateTime Utc;
        public int PayloadType;                 // 0..15, 4 = advert
        public int HashSize;                    // bytes per hop: 1, 2 or 3
        public byte[][] Hops;                   // FIRST = first repeater after the sender, LAST = the one this radio heard. Empty = heard directly
        public byte[] OriginKey;                // 32-byte key of the sender for adverts, else null (the sender of other packets is unknown)
        public double Snr; public int Rssi;     // measured by this radio, so it belongs to the last link only
        public string Fingerprint;              // hash of the payload without the path: the same for every repeat of one packet
    }

    public enum TraceState { Sending, Waiting, Done, NoAnswer, Failed }

    /// <summary>A trace out along a route and back. Node i of Hops received the packet from node i-1 (this radio for i = 0).</summary>
    public sealed class TraceRun
    {
        public Contact Target;
        public TraceState State;
        public string Text;                     // plain language status
        public DateTime StartedUtc;
        public int TripMs;                      // valid when Done
        public int TimeoutMs;                   // valid from Waiting on
        public byte[][] Hops;                   // the whole round trip: r1 r2 .. farthest .. r2 r1
        public int Turn;                        // index in Hops of the farthest node
        public bool ReachesTarget;              // false for all but repeaters: the trace turns at the last repeater before the target
        public double[] Snr;                    // Done only. Length Hops.Length + 1: Snr[i] = how well Hops[i] heard the node before it, last = how well this radio heard Hops[last]
    }

    /// <summary>A node on a route after matching its short id to the contact list.</summary>
    public sealed class RouteNode
    {
        public byte[] Hash;                     // null for this radio and for the target itself
        public bool IsSelf;
        public Contact Contact;                 // null = nobody in the list has this id
        public int Matches;                     // how many listed contacts fit. More than 1: Contact is a best guess (also 2 when a 1-byte id fits only a person)
        public bool HasPos; public double Lat, Lon;
    }

    public enum SessionState { Offline, Connecting, Syncing, Ready }

    /// <summary>The connected device. Every member and every callback/event runs on the UI thread.
    /// "done" callbacks get (ok, plain-language text) and may be null.</summary>
    public interface ISession
    {
        SessionState State { get; }
        string StatusText { get; }
        string HistoryProblem { get; }          // null, or why chats are not being saved
        string LinkName { get; }
        bool IsDemo { get; }
        SelfInfo Self { get; }                  // null until known
        DeviceInfo Device { get; }              // null until known
        BatteryInfo Battery { get; }            // null until known
        StatsInfo Stats { get; }                // never null
        string Buzzer { get; }                  // "on", "off" or "" when unknown/unsupported
        DateTime? DeviceClockUtc { get; }       // last reading advanced by elapsed time
        IList<Contact> Contacts { get; }        // sorted by name
        IList<Channel> Channels { get; }        // only channels with a name
        IList<Conversation> Conversations { get; }   // channels first, then contacts by last activity
        IList<PacketEntry> Packets { get; }     // oldest first, at most 500
        int TotalUnread { get; }

        event Action Changed;                                   // anything visible changed
        event Action<Conversation, ChatMessage> MessageReceived;
        event Action<Conversation, ChatMessage> MessageUpdated; // delivery state
        event Action<SessionState> StateChanged;

        void Connect(ILink link);
        void Disconnect();
        void Tick();                                            // timeouts; called about 30 times a second

        Conversation Find(string id);
        Conversation ForContact(Contact c);                     // creates when missing
        int MaxTextBytes(Conversation c);
        void SendText(Conversation c, string text);
        void Retry(Conversation c, ChatMessage m);              // own messages in state Failed or NoAck; own channel messages also in state Sent ("Send again", new timestamp = new packet)
        void MarkRead(Conversation c);
        bool ClearHistory(Conversation c);                      // this PC only; false when a file could not be deleted

        void RefreshStats(Action<bool, string> done);
        void RefreshContacts(Action<bool, string> done);
        // Device writes: the calling view must have asked the user first.
        void SendAdvert(bool flood, Action<bool, string> done);
        void SetRadio(uint freqKHz, uint bwHz, int sf, int cr, Action<bool, string> done);   // keeps the repeat flag
        void SetTxPower(int dbm, Action<bool, string> done);
        void SetName(string name, Action<bool, string> done);
        void SyncClock(Action<bool, string> done);
        void SetBuzzer(bool on, Action<bool, string> done);
        void ResetPath(Contact c, Action<bool, string> done);
        void RemoveContact(Contact c, Action<bool, string> done);
        void Reboot(Action<bool, string> done);

        // Rooms and contacts. The password is only passed along: never stored, logged or shown.
        void RoomLogin(Contact c, string password, Action<bool, string> done);   // one login at a time; done(false, ...) when nothing came back
        void RoomLogout(Contact c, Action<bool, string> done);
        bool RoomOpen(Contact c);                               // logged in during this connection
        void AddContact(byte[] key32, string name, ContactType type, Action<bool, string> done);   // refuses the own key and contacts already on the radio

        // Regions (scopes), channels and the place of this radio: see SessionRegions.cs. All but ReadExtras change something on the radio.
        Func<Conversation, string> ScopeOf { get; set; }
        Func<IEnumerable<string>> KnownRegions { get; set; }    // names to look for in overheard packets; null = the published ones
        bool RegionsSupported { get; }          // the firmware can limit a message to a region
        bool RegionKnown { get; }               // the default region was read
        bool RegionDefaultSupported { get; }
        string RegionDefault { get; }           // null = none, everywhere
        bool? GpsOn { get; }                    // null = not known
        void ReadExtras();
        void SetDefaultRegion(string region, Action<bool, string> done);
        void JoinChannel(string name, byte[] secret, Action<bool, string> done);     // done(true, conversation id)
        void LeaveChannel(Conversation c, Action<bool, string> done);
        void SetLocation(int latE6, int lonE6, Action<bool, string> done);           // 0,0 clears it
        void ShareLocation(bool on, Action<bool, string> done);

        // Radio map. TraceRoute transmits one small packet, so it runs only when the user asks for it.
        IList<HeardPath> Heard { get; }         // flood packets overheard since connecting, oldest first, at most 400
        long HeardTotal { get; }                // grows by one for each heard path; lets a view spot new ones
        TraceRun Trace { get; }                 // the newest trace of this connection, or null
        /// <summary>"" when a trace to this contact can start now, else the plain-language reason why not.</summary>
        string WhyNoTrace(Contact c);
        /// <summary>done(true, ..) when the result arrived; done(false, reason) otherwise. Changed fires on every step.</summary>
        void TraceRoute(Contact c, Action<bool, string> done);

        void ClearPackets();
        void Closing();                                         // flush and close
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Collects self-test results.</summary>
    public sealed class TestLog
    {
        public int Passed, Failed;
        public readonly List<string> Lines = new List<string>();
        public void Check(string name, bool ok) { if (ok) Passed++; else Failed++; Lines.Add((ok ? "ok    " : "FAIL  ") + name); }
        public void Equal(string name, object expected, object actual)
        {
            bool ok = Equals(expected, actual);
            Check(ok ? name : name + ": expected <" + expected + "> got <" + actual + ">", ok);
        }
    }

    public static class Util
    {
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static uint UnixNow() { return ToUnix(DateTime.UtcNow); }
        public static uint ToUnix(DateTime utc) { return (uint)Math.Max(0, (utc - Epoch).TotalSeconds); }
        public static DateTime FromUnix(uint t) { return Epoch.AddSeconds(t); }

        public static string Hex(byte[] b, int off, int n)
        {
            var s = new StringBuilder(n * 2);
            for (int i = off; i < off + n && b != null && i < b.Length; i++) s.Append(b[i].ToString("X2"));
            return s.ToString();
        }

        public static string Time(DateTime local, Settings s) { return local.ToString(s.Clock24 ? "HH:mm" : "h:mmtt", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant(); }

        /// <summary>"12s", "5m", "3h", "2d", or "never" for 0 and "?" for a time in the future by more than 5 minutes.</summary>
        public static string Ago(uint unix)
        {
            if (unix == 0) return "never";
            long d = (long)UnixNow() - unix;
            if (d < -300) return "?";
            if (d < 0) d = 0;
            if (d < 60) return d + "s";
            if (d < 3600) return d / 60 + "m";
            if (d < 86400) return d / 3600 + "h";
            return d / 86400 + "d";
        }

        public static string MHz(uint khz) { return (khz / 1000.0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture); }
        public static string KHz(uint hz) { return (hz / 1000.0).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }
        /// <summary>Rough single-cell Li-ion percentage.</summary>
        public static int BatteryPercent(int mv)
        {
            int[] v = { 3300, 3500, 3600, 3700, 3750, 3800, 3900, 4000, 4100, 4180 };
            int[] p = { 0, 8, 18, 38, 50, 60, 73, 85, 95, 100 };
            if (mv <= v[0]) return 0;
            for (int i = 1; i < v.Length; i++) if (mv <= v[i]) return p[i - 1] + (p[i] - p[i - 1]) * (mv - v[i - 1]) / (v[i] - v[i - 1]);
            return 100;
        }
        public static string Plural(int n, string one, string many) { return n + " " + (n == 1 ? one : many); }
    }
}
