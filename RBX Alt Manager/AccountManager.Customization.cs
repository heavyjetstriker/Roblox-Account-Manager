using BrightIdeasSoftware;
using RBX_Alt_Manager.Classes;
using RBX_Alt_Manager.Forms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager
{
    // Personal fork: applies the options from Settings > Customization to the main window.
    public partial class AccountManager
    {
        private Bitmap FormBackgroundBitmap;
        private Bitmap ListOverlayBitmap;
        private Timer BackgroundResizeTimer;
        private readonly Dictionary<Control, Color> OriginalBackColors = new Dictionary<Control, Color>();

        private ImageList AvatarImages;
        private readonly HashSet<long> AvatarsRequested = new HashSet<long>();
        private static readonly HttpClient AvatarHttp = new HttpClient();

        public void ShowThemeEditor() => EditTheme_Click(this, EventArgs.Empty);

        /// <summary>Called once from Load, after the first ApplyTheme.</summary>
        private void SetupCustomization()
        {
            DoubleBuffered = true; // less flicker with a background image

            BackgroundResizeTimer = new Timer { Interval = 120 };
            BackgroundResizeTimer.Tick += (s, e) => { BackgroundResizeTimer.Stop(); RenderBackground(); };

            SizeChanged += (s, e) => { if (Customization.GetSourceImage() != null) { BackgroundResizeTimer.Stop(); BackgroundResizeTimer.Start(); } };

            if (Customization.Animations) Opacity = 0;

            ApplyCustomization();

            // Timer based, so it runs as soon as the window appears (and keeps going behind any startup message boxes)
            Customization.FadeIn(this, Customization.WindowOpacity / 100d);
        }

        /// <summary>Re-applies every customization option. Safe to call any time.</summary>
        public void ApplyCustomization()
        {
            if (AccountsView == null) return;

            if (!Customization.Animations || Opacity > 0) Opacity = Customization.WindowOpacity / 100d;
            TopMost = Customization.AlwaysOnTop;

            float FontSize = (float)Customization.AccountFontSize * (Program.ScaleFonts ? Program.Scale : 1f);
            if (Math.Abs(AccountsView.Font.Size - FontSize) > 0.01f)
                AccountsView.Font = new Font(AccountsView.Font.FontFamily, FontSize);

            Customization.HookButtonAnimations(this);

            ApplyAvatars();
            RenderBackground();
        }

        #region Background

        private void RenderBackground()
        {
            Bitmap Source = Customization.GetSourceImage();

            SetTransparentBackgrounds(this, Source != null);

            Bitmap OldForm = FormBackgroundBitmap, OldList = ListOverlayBitmap;
            FormBackgroundBitmap = null; ListOverlayBitmap = null;

            if (Source != null && ClientSize.Width > 0 && ClientSize.Height > 0)
            {
                FormBackgroundBitmap = Customization.Render(Source, ClientSize, ThemeEditor.FormsBackground, Customization.BackgroundOpacity);

                if (Customization.ImageOverAccountList && AccountsView.Width > 0 && AccountsView.Height > 0)
                {
                    // Same picture as the window, cropped to where the list sits, so it lines up seamlessly
                    using (Bitmap Full = Customization.Render(Source, ClientSize, Color.Transparent, 100))
                        ListOverlayBitmap = Full.Clone(Rectangle.Intersect(new Rectangle(Point.Empty, ClientSize), AccountsView.Bounds), Full.PixelFormat);
                }
            }

            BackgroundImageLayout = ImageLayout.None;
            BackgroundImage = FormBackgroundBitmap;

            if (ListOverlayBitmap != null)
            {
                AccountsView.UseOverlays = true;
                AccountsView.OverlayImage = new ImageOverlay
                {
                    Image = ListOverlayBitmap,
                    Alignment = ContentAlignment.TopLeft,
                    InsetX = 0,
                    InsetY = 0,
                    Transparency = (int)(255 * Customization.AccountListImageOpacity / 100f)
                };
            }
            else
                AccountsView.OverlayImage = new ImageOverlay(); // empty overlay draws nothing

            AccountsView.Invalidate();
            Invalidate(true);

            OldForm?.Dispose();
            OldList?.Dispose();
        }

        /// <summary>Lets the background image show through labels, checkboxes and panels (restores their colors when turned off).</summary>
        private void SetTransparentBackgrounds(Control Parent, bool Transparent)
        {
            foreach (Control c in Parent.Controls)
            {
                if (c == PasswordPanel || c is ObjectListView) continue;

                if (c is CheckBox || c is Panel || c is RadioButton || (c is Label && !ThemeEditor.LabelTransparent))
                {
                    if (Transparent)
                    {
                        if (!OriginalBackColors.ContainsKey(c)) OriginalBackColors[c] = c.BackColor;
                        c.BackColor = Color.Transparent;
                    }
                    else if (OriginalBackColors.TryGetValue(c, out Color Original))
                    {
                        c.BackColor = c is Label ? ThemeEditor.LabelBackground : Original;
                        OriginalBackColors.Remove(c);
                    }
                }

                if (c.HasChildren) SetTransparentBackgrounds(c, Transparent);
            }
        }

        #endregion

        #region Avatars

        private void ApplyAvatars()
        {
            if (!Customization.ShowAvatars)
            {
                if (AccountsView.SmallImageList == AvatarImages && AvatarImages != null)
                {
                    Username.ImageGetter = null;
                    AccountsView.SmallImageList = null;
                    AccountsView.BuildList(true);
                }
                return;
            }

            if (AvatarImages == null)
            {
                int Size = (int)(20 * Program.Scale);
                AvatarImages = new ImageList { ImageSize = new Size(Size, Size), ColorDepth = ColorDepth.Depth32Bit };
            }

            if (AccountsView.SmallImageList != AvatarImages)
            {
                AccountsView.SmallImageList = AvatarImages;
                Username.ImageGetter = Model => Model is Account acc && AvatarImages.Images.ContainsKey(acc.UserID.ToString()) ? acc.UserID.ToString() : null;
                AccountsView.BuildList(true);
            }

            LoadMissingAvatars();
        }

        /// <summary>Downloads headshots for accounts that don't have one yet. Called on toggle and whenever the list is refreshed.</summary>
        private void LoadMissingAvatars()
        {
            if (!Customization.ShowAvatars || AvatarImages == null || AccountsList == null) return;

            foreach (Account account in AccountsList.ToList())
            {
                long Id = account.UserID;

                if (Id <= 0 || !AvatarsRequested.Add(Id)) continue;

                Task.Run(async () =>
                {
                    try
                    {
                        string Url = await Batch.GetImage(Id, "AvatarHeadShot", "48x48", "png");
                        if (string.IsNullOrEmpty(Url) || !Url.StartsWith("http")) { AvatarsRequested.Remove(Id); return; }

                        byte[] Data = await AvatarHttp.GetByteArrayAsync(Url);

                        Image Headshot;
                        using (MemoryStream ms = new MemoryStream(Data))
                        using (Image img = Image.FromStream(ms))
                            Headshot = new Bitmap(img);

                        AccountsView.InvokeIfRequired(() =>
                        {
                            string Key = Id.ToString();
                            if (!AvatarImages.Images.ContainsKey(Key)) AvatarImages.Images.Add(Key, Headshot);

                            foreach (Account a in AccountsList.Where(a => a.UserID == Id))
                                AccountsView.RefreshObject(a);
                        });
                    }
                    catch (Exception x)
                    {
                        AvatarsRequested.Remove(Id);
                        Program.Logger.Error($"Failed to load avatar for {Id}: {x.Message}");
                    }
                });
            }
        }

        #endregion
    }
}
