using RBX_Alt_Manager.Classes;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Forms
{
    // Personal fork: Settings > Customization tab. Built in code (not the designer) to keep it self contained.
    public partial class SettingsForm
    {
        private TabPage CustomizationTab;
        private TextBox BackgroundPathTB;
        private ComboBox BackgroundFitCB;
        private TrackBar BackgroundOpacityTrack, ListImageOpacityTrack, WindowOpacityTrack;
        private Label BackgroundOpacityValue, ListImageOpacityValue, WindowOpacityValue;
        private CheckBox ImageOverListCB, ShowAvatarsCB, AnimationsCB, AlwaysOnTopCB;
        private NumericUpDown AccountFontSizeNumber;
        private Timer CustomizationApplyTimer;

        private void BuildCustomizationTab()
        {
            CustomizationTab = new TabPage("Customization") { Name = "CustomizationTab", Padding = new Padding(3) };

            FlowLayoutPanel Panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                AutoScroll = true,
                Name = "CustomizationFlowPanel"
            };

            CustomizationTab.Controls.Add(Panel);
            SettingsTC.Controls.Add(CustomizationTab);

            Label Header(string Text) { var l = new Label { Text = Text, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Tag = "UseControlFont", Margin = new Padding(3, 8, 3, 4) }; Panel.Controls.Add(l); Panel.SetFlowBreak(l, true); return l; }
            Label Text(string Text, bool Break = false) { var l = new Label { Text = Text, AutoSize = true, Margin = new Padding(3, 6, 3, 3) }; Panel.Controls.Add(l); if (Break) Panel.SetFlowBreak(l, true); return l; }
            CheckBox Check(string Text) { var c = new CheckBox { Text = Text, AutoSize = true }; Panel.Controls.Add(c); Panel.SetFlowBreak(c, true); return c; }
            Button Btn(string Text, int Width) { var b = new Button { Text = Text, Width = Width, Height = 23 }; Panel.Controls.Add(b); return b; }

            TrackBar Slider(string Caption, int Min, int Max, out Label ValueLabel)
            {
                Text(Caption);
                var t = new TrackBar { Minimum = Min, Maximum = Max, TickStyle = TickStyle.None, Width = 220, Height = 24, AutoSize = false, SmallChange = 1, LargeChange = 10 };
                Panel.Controls.Add(t);
                ValueLabel = Text("", true);
                Label vl = ValueLabel;
                t.ValueChanged += (s, e) => vl.Text = t.Value + "%";
                return t;
            }

            // Background image
            Header("Background image");

            BackgroundPathTB = new TextBox { ReadOnly = true, Width = 390 };
            Panel.Controls.Add(BackgroundPathTB);
            Panel.SetFlowBreak(BackgroundPathTB, true);

            Button Browse = Btn("Choose Image...", 120);
            Button Remove = Btn("Remove", 80);
            Panel.SetFlowBreak(Remove, true);

            Text("Fit:");
            BackgroundFitCB = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
            BackgroundFitCB.Items.AddRange(Customization.FitModes);
            Panel.Controls.Add(BackgroundFitCB);
            Panel.SetFlowBreak(BackgroundFitCB, true);

            BackgroundOpacityTrack = Slider("Image opacity:", 5, 100, out BackgroundOpacityValue);
            ImageOverListCB = Check("Also show the image over the account list");
            ListImageOpacityTrack = Slider("List image opacity:", 5, 60, out ListImageOpacityValue);

            // Window
            Header("Window");
            WindowOpacityTrack = Slider("Window opacity:", 40, 100, out WindowOpacityValue);
            AlwaysOnTopCB = Check("Keep the account manager on top of other windows");
            AnimationsCB = Check("Animations (button hover fade, window fade-in)");

            // Account list
            Header("Account list");
            ShowAvatarsCB = Check("Show each account's avatar icon next to its name");

            Text("Font size:");
            AccountFontSizeNumber = new NumericUpDown { Minimum = 7, Maximum = 16, DecimalPlaces = 2, Increment = 0.25m, Width = 60 };
            Panel.Controls.Add(AccountFontSizeNumber);
            Panel.SetFlowBreak(AccountFontSizeNumber, true);

            // Colors / reset
            Header("Colors");
            Button EditTheme = Btn("Edit Theme Colors...", 150);
            Button Reset = Btn("Reset Customization", 150);
            Panel.SetFlowBreak(Reset, true);

            // Live preview: apply shortly after the last change (sliders fire a lot while dragging)
            CustomizationApplyTimer = new Timer { Interval = 150 };
            CustomizationApplyTimer.Tick += (s, e) => { CustomizationApplyTimer.Stop(); AccountManager.Instance?.ApplyCustomization(); };

            Browse.Click += (s, e) =>
            {
                using (OpenFileDialog Dialog = new OpenFileDialog { Title = "Choose a background image", Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All Files|*.*" })
                {
                    if (Dialog.ShowDialog() != DialogResult.OK) return;

                    try { using (Image test = Image.FromFile(Dialog.FileName)) { } }
                    catch { MessageBox.Show("That file couldn't be opened as an image.", "Settings", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }

                    Customization.BackgroundImagePath = Dialog.FileName;
                    BackgroundPathTB.Text = Dialog.FileName;
                    QueueCustomizationApply();
                }
            };

            Remove.Click += (s, e) =>
            {
                Customization.BackgroundImagePath = null;
                BackgroundPathTB.Text = string.Empty;
                QueueCustomizationApply();
            };

            BackgroundFitCB.SelectedIndexChanged += (s, e) => { if (SettingsLoaded) { Customization.BackgroundFit = BackgroundFitCB.SelectedItem as string; QueueCustomizationApply(); } };
            BackgroundOpacityTrack.ValueChanged += (s, e) => { if (SettingsLoaded) { Customization.BackgroundOpacity = BackgroundOpacityTrack.Value; QueueCustomizationApply(); } };
            ImageOverListCB.CheckedChanged += (s, e) => { ListImageOpacityTrack.Enabled = ImageOverListCB.Checked; if (SettingsLoaded) { Customization.ImageOverAccountList = ImageOverListCB.Checked; QueueCustomizationApply(); } };
            ListImageOpacityTrack.ValueChanged += (s, e) => { if (SettingsLoaded) { Customization.AccountListImageOpacity = ListImageOpacityTrack.Value; QueueCustomizationApply(); } };
            WindowOpacityTrack.ValueChanged += (s, e) => { if (SettingsLoaded) { Customization.WindowOpacity = WindowOpacityTrack.Value; QueueCustomizationApply(); } };
            AlwaysOnTopCB.CheckedChanged += (s, e) => { if (SettingsLoaded) { Customization.AlwaysOnTop = AlwaysOnTopCB.Checked; QueueCustomizationApply(); } };
            AnimationsCB.CheckedChanged += (s, e) => { if (SettingsLoaded) { Customization.Animations = AnimationsCB.Checked; QueueCustomizationApply(); } };
            ShowAvatarsCB.CheckedChanged += (s, e) => { if (SettingsLoaded) { Customization.ShowAvatars = ShowAvatarsCB.Checked; QueueCustomizationApply(); } };
            AccountFontSizeNumber.ValueChanged += (s, e) => { if (SettingsLoaded) { Customization.AccountFontSize = AccountFontSizeNumber.Value; QueueCustomizationApply(); } };

            EditTheme.Click += (s, e) => AccountManager.Instance?.ShowThemeEditor();

            Reset.Click += (s, e) =>
            {
                if (MessageBox.Show("Reset all customization options (background, opacity, avatars, animations...) to their defaults?\nTheme colors are not changed.", "Settings", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                Customization.ResetAll();
                LoadCustomizationValues();
                QueueCustomizationApply();
            };
        }

        private void QueueCustomizationApply()
        {
            CustomizationApplyTimer.Stop();
            CustomizationApplyTimer.Start();
        }

        private void LoadCustomizationValues()
        {
            bool WasLoaded = SettingsLoaded;
            SettingsLoaded = false; // don't write back while filling in the controls

            string ImagePath = Customization.BackgroundImagePath;
            BackgroundPathTB.Text = File.Exists(ImagePath) ? ImagePath : string.Empty;
            BackgroundFitCB.SelectedItem = Customization.BackgroundFit;
            BackgroundOpacityTrack.Value = Customization.BackgroundOpacity;
            ImageOverListCB.Checked = Customization.ImageOverAccountList;
            ListImageOpacityTrack.Enabled = ImageOverListCB.Checked;
            ListImageOpacityTrack.Value = Customization.AccountListImageOpacity;
            WindowOpacityTrack.Value = Customization.WindowOpacity;
            AlwaysOnTopCB.Checked = Customization.AlwaysOnTop;
            AnimationsCB.Checked = Customization.Animations;
            ShowAvatarsCB.Checked = Customization.ShowAvatars;
            AccountFontSizeNumber.Value = Customization.AccountFontSize;

            // make sure the % labels show even if the value didn't change
            BackgroundOpacityValue.Text = BackgroundOpacityTrack.Value + "%";
            ListImageOpacityValue.Text = ListImageOpacityTrack.Value + "%";
            WindowOpacityValue.Text = WindowOpacityTrack.Value + "%";

            SettingsLoaded = WasLoaded;
        }

        private void ThemeCustomizationControls(Control.ControlCollection Controls)
        {
            foreach (Control c in Controls)
            {
                if (c is ComboBox || c is NumericUpDown)
                {
                    c.BackColor = ThemeEditor.TextBoxesBackground;
                    c.ForeColor = ThemeEditor.TextBoxesForeground;
                }

                if (c.HasChildren) ThemeCustomizationControls(c.Controls);
            }
        }
    }
}
