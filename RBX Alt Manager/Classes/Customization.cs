using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>
    /// Personal fork: look-and-feel options from Settings > Customization.
    /// Stored in RAMSettings.ini -> [Customization]. Theme colors still live in RAMTheme.ini (Edit Theme).
    /// </summary>
    public static class Customization
    {
        public static readonly string[] FitModes = { "Fill", "Stretch", "Fit", "Center", "Tile" };

        private static IniSection Section => AccountManager.IniSettings?.Section("Customization");

        private static string GetRaw(string Key) => Section != null && Section.Exists(Key) ? Section.Get(Key) : null;

        private static int GetInt(string Key, int Default, int Min, int Max) =>
            int.TryParse(GetRaw(Key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? Math.Max(Min, Math.Min(Max, v)) : Default;

        private static bool GetBool(string Key, bool Default) => bool.TryParse(GetRaw(Key), out bool v) ? v : Default;

        private static void SetRaw(string Key, string Value)
        {
            if (Section == null) return;

            if (string.IsNullOrEmpty(Value)) Section.RemoveProperty(Key); else Section.Set(Key, Value);

            AccountManager.IniSettings.Save("RAMSettings.ini");
        }

        public static string BackgroundImagePath { get => GetRaw("BackgroundImage") ?? string.Empty; set => SetRaw("BackgroundImage", value); }
        public static string BackgroundFit { get { string f = GetRaw("BackgroundFit"); return Array.IndexOf(FitModes, f) >= 0 ? f : "Fill"; } set => SetRaw("BackgroundFit", value); }
        public static int BackgroundOpacity { get => GetInt("BackgroundOpacity", 35, 5, 100); set => SetRaw("BackgroundOpacity", value.ToString(CultureInfo.InvariantCulture)); }
        public static bool ImageOverAccountList { get => GetBool("ImageOverAccountList", true); set => SetRaw("ImageOverAccountList", value.ToString().ToLower()); }
        public static int AccountListImageOpacity { get => GetInt("AccountListImageOpacity", 15, 5, 60); set => SetRaw("AccountListImageOpacity", value.ToString(CultureInfo.InvariantCulture)); }
        public static int WindowOpacity { get => GetInt("WindowOpacity", 100, 40, 100); set => SetRaw("WindowOpacity", value.ToString(CultureInfo.InvariantCulture)); }
        public static bool ShowAvatars { get => GetBool("ShowAvatars", false); set => SetRaw("ShowAvatars", value.ToString().ToLower()); }
        public static bool Animations { get => GetBool("Animations", true); set => SetRaw("Animations", value.ToString().ToLower()); }
        public static bool AlwaysOnTop { get => GetBool("AlwaysOnTop", false); set => SetRaw("AlwaysOnTop", value.ToString().ToLower()); }

        public const decimal DefaultAccountFontSize = 8.75m;
        public static decimal AccountFontSize
        {
            get => decimal.TryParse(GetRaw("AccountFontSize"), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal v) ? Math.Max(7m, Math.Min(16m, v)) : DefaultAccountFontSize;
            set => SetRaw("AccountFontSize", value == DefaultAccountFontSize ? null : value.ToString(CultureInfo.InvariantCulture));
        }

        public static void ResetAll()
        {
            if (Section == null) return;

            foreach (string Key in new[] { "BackgroundImage", "BackgroundFit", "BackgroundOpacity", "ImageOverAccountList", "AccountListImageOpacity", "WindowOpacity", "ShowAvatars", "Animations", "AlwaysOnTop", "AccountFontSize" })
                Section.RemoveProperty(Key);

            AccountManager.IniSettings.Save("RAMSettings.ini");
        }

        #region Background image

        private static Bitmap CachedSource;
        private static string CachedSourcePath;

        /// <summary>The chosen background image (downscaled to at most 2560px), or null if none/invalid.</summary>
        public static Bitmap GetSourceImage()
        {
            string Path = BackgroundImagePath;

            if (string.IsNullOrEmpty(Path) || !File.Exists(Path))
            {
                CachedSource?.Dispose();
                CachedSource = null; CachedSourcePath = null;
                return null;
            }

            if (CachedSource != null && CachedSourcePath == Path) return CachedSource;

            CachedSource?.Dispose();
            CachedSource = null; CachedSourcePath = Path;

            try
            {
                using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(Path))) // read into memory so the file isn't locked
                using (Image img = Image.FromStream(ms))
                {
                    const int MaxSide = 2560;
                    float s = Math.Min(1f, (float)MaxSide / Math.Max(img.Width, img.Height));

                    CachedSource = new Bitmap(img, Math.Max(1, (int)(img.Width * s)), Math.Max(1, (int)(img.Height * s)));
                }
            }
            catch (Exception x) { Program.Logger.Error($"Failed to load background image {Path}: {x.Message}"); }

            return CachedSource;
        }

        /// <summary>
        /// Draws the background image over a solid color at the given opacity (0-100), laid out with the chosen fit mode.
        /// Pass Color.Transparent to get an image with an alpha channel.
        /// </summary>
        public static Bitmap Render(Image Source, Size Target, Color Background, int Opacity)
        {
            if (Source == null || Target.Width <= 0 || Target.Height <= 0) return null;

            Bitmap Result = new Bitmap(Target.Width, Target.Height, PixelFormat.Format32bppPArgb);

            using (Graphics g = Graphics.FromImage(Result))
            using (ImageAttributes Attributes = new ImageAttributes())
            {
                g.Clear(Background);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                Attributes.SetColorMatrix(new ColorMatrix { Matrix33 = Opacity / 100f });
                Attributes.SetWrapMode(WrapMode.TileFlipXY); // avoids faint edge lines when scaling

                int sw = Source.Width, sh = Source.Height, tw = Target.Width, th = Target.Height;

                switch (BackgroundFit)
                {
                    case "Tile":
                        for (int y = 0; y < th; y += sh)
                            for (int x = 0; x < tw; x += sw)
                                g.DrawImage(Source, new Rectangle(x, y, sw, sh), 0, 0, sw, sh, GraphicsUnit.Pixel, Attributes);
                        break;
                    case "Center":
                        g.DrawImage(Source, new Rectangle((tw - sw) / 2, (th - sh) / 2, sw, sh), 0, 0, sw, sh, GraphicsUnit.Pixel, Attributes);
                        break;
                    case "Stretch":
                        g.DrawImage(Source, new Rectangle(0, 0, tw, th), 0, 0, sw, sh, GraphicsUnit.Pixel, Attributes);
                        break;
                    case "Fit":
                    {
                        float s = Math.Min((float)tw / sw, (float)th / sh);
                        int w = (int)(sw * s), h = (int)(sh * s);
                        g.DrawImage(Source, new Rectangle((tw - w) / 2, (th - h) / 2, w, h), 0, 0, sw, sh, GraphicsUnit.Pixel, Attributes);
                        break;
                    }
                    default: // Fill: cover the whole area, cropping the overflow
                    {
                        float s = Math.Max((float)tw / sw, (float)th / sh);
                        int w = (int)Math.Ceiling(sw * s), h = (int)Math.Ceiling(sh * s);
                        g.DrawImage(Source, new Rectangle((tw - w) / 2, (th - h) / 2, w, h), 0, 0, sw, sh, GraphicsUnit.Pixel, Attributes);
                        break;
                    }
                }
            }

            return Result;
        }

        #endregion

        #region Button animations

        private class ButtonAnim { public Color From, To; public float T; public bool Hovered; }

        private static readonly Dictionary<Button, ButtonAnim> Animating = new Dictionary<Button, ButtonAnim>();
        private static readonly HashSet<Button> Hooked = new HashSet<Button>();
        private static Timer AnimTimer;
        private const float AnimStep = 1f / 9f; // ~150ms at 16ms per tick

        /// <summary>Adds a smooth hover color fade to every button under Root (safe to call repeatedly).</summary>
        public static void HookButtonAnimations(Control Root)
        {
            foreach (Control c in Root.Controls)
            {
                if (c is Button b && Hooked.Add(b))
                {
                    b.MouseEnter += (s, e) => StartAnim(b, true);
                    b.MouseLeave += (s, e) => StartAnim(b, false);
                    b.Disposed += (s, e) => { Hooked.Remove(b); Animating.Remove(b); };
                }

                if (c.HasChildren) HookButtonAnimations(c);
            }
        }

        private static Color HoverColor => Forms.ThemeEditor.ButtonsBackground.DarkenOrBrighten(0.35f);

        private static void StartAnim(Button b, bool Hover)
        {
            if (!Animations || !b.Enabled) return;

            AnimTimer ??= new Timer { Interval = 16 };
            if (AnimTimer.Tag == null) { AnimTimer.Tick += AnimTimer_Tick; AnimTimer.Tag = true; }

            Animating[b] = new ButtonAnim
            {
                From = b.BackColor,
                To = Hover ? HoverColor : Forms.ThemeEditor.ButtonsBackground,
                Hovered = Hover
            };

            AnimTimer.Start();
        }

        private static void AnimTimer_Tick(object sender, EventArgs e)
        {
            List<Button> Done = new List<Button>();

            foreach (var pair in Animating)
            {
                Button b = pair.Key; ButtonAnim a = pair.Value;

                a.T = Math.Min(1f, a.T + AnimStep);
                float t = 1f - (1f - a.T) * (1f - a.T); // ease out

                Color c = Color.FromArgb(
                    (int)(a.From.R + (a.To.R - a.From.R) * t),
                    (int)(a.From.G + (a.To.G - a.From.G) * t),
                    (int)(a.From.B + (a.To.B - a.From.B) * t));

                if (b.IsDisposed) { Done.Add(b); continue; }

                b.BackColor = c;
                b.FlatAppearance.MouseOverBackColor = c; // flat buttons would otherwise paint their own hover color

                if (a.T >= 1f)
                {
                    if (!a.Hovered) b.FlatAppearance.MouseOverBackColor = Color.Empty;
                    Done.Add(b);
                }
            }

            foreach (Button b in Done) Animating.Remove(b);

            if (Animating.Count == 0) AnimTimer.Stop();
        }

        /// <summary>Fades a form in from transparent to its target opacity.</summary>
        public static void FadeIn(Form form, double TargetOpacity)
        {
            if (!Animations) { form.Opacity = TargetOpacity; return; }

            form.Opacity = 0;

            Timer t = new Timer { Interval = 15 };
            t.Tick += (s, e) =>
            {
                form.Opacity = Math.Min(TargetOpacity, form.Opacity + TargetOpacity / 12);
                if (form.Opacity >= TargetOpacity) { t.Stop(); t.Dispose(); }
            };
            t.Start();
        }

        #endregion
    }
}
