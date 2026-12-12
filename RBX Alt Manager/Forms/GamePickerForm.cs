using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RBX_Alt_Manager.Classes;
using RestSharp;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Forms
{
    /// <summary>
    /// Big game picker: Recents, Favorites and Browse/Search tabs with thumbnails.
    /// Clicking a game puts its Place ID into the main window and closes the picker.
    /// </summary>
    public class GamePickerForm : Form
    {
        private static readonly RestClient SearchClient = new RestClient("https://apis.roblox.com/");
        private static readonly RestClient GamesClient = new RestClient("https://games.roblox.com/");
        private static readonly string FavoritesPath = Path.Combine(Environment.CurrentDirectory, "FavoriteGames.json");

        private readonly TextBox SearchBox = new TextBox();
        private readonly Button SearchButton = new Button();
        private readonly Label StatusLabel = new Label();
        private readonly TabControl Tabs = new TabControl();
        private readonly FlowLayoutPanel RecentsPanel = NewPanel();
        private readonly FlowLayoutPanel FavoritesPanel = NewPanel();
        private readonly FlowLayoutPanel BrowsePanel = NewPanel();
        private bool Busy;

        public GamePickerForm()
        {
            Text = "Choose a game";
            Size = new Size(760, 620);
            StartPosition = FormStartPosition.CenterParent;
            ShowIcon = false;
            MinimizeBox = false;

            Panel top = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(6) };
            SearchBox.SetBounds(6, 6, 520, 22);
            SearchBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            SearchButton.SetBounds(532, 5, 90, 24);
            SearchButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            SearchButton.Text = "Search";
            StatusLabel.SetBounds(630, 9, 110, 16);
            StatusLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            top.Controls.AddRange(new Control[] { SearchBox, SearchButton, StatusLabel });

            Tabs.Dock = DockStyle.Fill;
            AddTab("Recents", RecentsPanel);
            AddTab("Favorites", FavoritesPanel);
            AddTab("Browse / Search", BrowsePanel);

            Controls.Add(Tabs);
            Controls.Add(top);

            SearchButton.Click += (s, e) => DoSearch();
            SearchBox.KeyPress += (s, e) => { if (e.KeyChar == (char)Keys.Return) { e.Handled = true; DoSearch(); } };
            SearchBox.TextChanged += (s, e) => { if (Tabs.SelectedIndex != 2) FillLocal(); };
            Tabs.SelectedIndexChanged += (s, e) => { SearchButton.Enabled = true; FillLocal(); };
            Shown += (s, e) => { FillLocal(); if (BrowsePanel.Controls.Count == 0) { /* lazy */ } };
            Tabs.Selected += (s, e) => { if (e.TabPageIndex == 2 && BrowsePanel.Controls.Count == 0 && !Busy) DoSearch(); };

            ApplyColors();
        }

        private static FlowLayoutPanel NewPanel() => new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true };

        private void AddTab(string title, Control content)
        {
            TabPage page = new TabPage(title);
            page.Controls.Add(content);
            Tabs.TabPages.Add(page);
        }

        private void ApplyColors()
        {
            try
            {
                BackColor = ThemeEditor.FormsBackground;
                ForeColor = ThemeEditor.FormsForeground;
                foreach (FlowLayoutPanel p in new[] { RecentsPanel, FavoritesPanel, BrowsePanel }) { p.BackColor = ThemeEditor.ButtonsBackground; p.ForeColor = ThemeEditor.ButtonsForeground; }
                SearchBox.BackColor = ThemeEditor.TextBoxesBackground;
                SearchBox.ForeColor = ThemeEditor.TextBoxesForeground;
                SearchButton.FlatStyle = ThemeEditor.ButtonStyle;
                SearchButton.BackColor = ThemeEditor.ButtonsBackground;
                SearchButton.ForeColor = ThemeEditor.ButtonsForeground;
                StatusLabel.ForeColor = ThemeEditor.FormsForeground;
            }
            catch { }
        }

        public void ShowPicker()
        {
            if (!Visible) Show(AccountManager.Instance); else Activate();
            FillLocal();
        }

        private void Pick(object sender, GameArgs e)
        {
            long id = e.Game.Details?.placeId ?? 0;
            if (id == 0) return;

            AccountManager.Instance.PlaceID.Text = id.ToString();
            Hide();
        }

        private void AddTo(FlowLayoutPanel panel, Game game)
        {
            GameControl gc = new GameControl(game);
            gc.Selected += Pick;
            panel.Controls.Add(gc);
        }

        private bool Matches(Game g)
        {
            string term = SearchBox.Text.Trim();
            if (term.Length == 0) return true;
            string name = g.Details?.name ?? (g as FavoriteGame)?.Name ?? "";
            return name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 || (g.Details?.placeId.ToString() ?? "") == term;
        }

        // Recents and Favorites are local, so they're filtered live while typing
        private void FillLocal()
        {
            if (Tabs.SelectedIndex == 0)
            {
                RecentsPanel.SuspendLayout();
                RecentsPanel.Controls.Clear();
                List<Game> recents = AccountManager.RecentGames ?? new List<Game>();
                for (int i = recents.Count - 1; i >= 0; i--)
                    if (recents[i] != null && Matches(recents[i])) AddTo(RecentsPanel, recents[i]);
                RecentsPanel.ResumeLayout();
                StatusLabel.Text = $"{RecentsPanel.Controls.Count} recent";
            }
            else if (Tabs.SelectedIndex == 1)
            {
                FavoritesPanel.SuspendLayout();
                FavoritesPanel.Controls.Clear();
                try
                {
                    if (File.Exists(FavoritesPath))
                        foreach (FavoriteGame fav in JsonConvert.DeserializeObject<List<FavoriteGame>>(File.ReadAllText(FavoritesPath)) ?? new List<FavoriteGame>())
                            if (Matches(fav)) AddTo(FavoritesPanel, fav);
                }
                catch { }
                FavoritesPanel.ResumeLayout();
                StatusLabel.Text = $"{FavoritesPanel.Controls.Count} favorites";
            }
        }

        // Empty search = Roblox's popular games list, otherwise Roblox's search
        private async void DoSearch()
        {
            if (Busy) return;
            Busy = true;

            Tabs.SelectedIndex = 2;
            SearchButton.Enabled = false;
            StatusLabel.Text = "Loading...";
            BrowsePanel.Controls.Clear();

            try
            {
                string term = SearchBox.Text.Trim();
                List<KeyValuePair<long, string>> found = new List<KeyValuePair<long, string>>();

                if (term.Length == 0)
                {
                    RestResponse res = await GamesClient.ExecuteAsync(new RestRequest("v1/games/list?model.startRows=0&model.maxRows=60", Method.Get));
                    if (res.StatusCode != HttpStatusCode.OK) throw new Exception($"Roblox returned {(int)res.StatusCode}");

                    foreach (JToken g in JObject.Parse(res.Content)["games"] ?? new JArray())
                        found.Add(new KeyValuePair<long, string>((long)g["placeId"], (string)g["name"]));
                }
                else
                {
                    RestRequest req = new RestRequest("search-api/omni-search", Method.Get);
                    req.AddQueryParameter("searchQuery", term);
                    req.AddQueryParameter("sessionId", Guid.NewGuid().ToString());
                    req.AddQueryParameter("pageType", "all");

                    RestResponse res = await SearchClient.ExecuteAsync(req);
                    if (res.StatusCode != HttpStatusCode.OK) throw new Exception($"Roblox returned {(int)res.StatusCode}");

                    foreach (JToken group in JObject.Parse(res.Content)["searchResults"] ?? new JArray())
                        foreach (JToken g in group["contents"] ?? new JArray())
                            if (g["rootPlaceId"] != null && g["name"] != null)
                                found.Add(new KeyValuePair<long, string>((long)g["rootPlaceId"], (string)g["name"]));
                }

                BrowsePanel.SuspendLayout();
                foreach (var g in found.GroupBy(f => f.Key).Select(x => x.First()))
                    AddTo(BrowsePanel, new Game(g.Key, g.Value));
                BrowsePanel.ResumeLayout();

                StatusLabel.Text = $"{BrowsePanel.Controls.Count} games";
            }
            catch (Exception ex)
            {
                StatusLabel.Text = "Search failed";
                MessageBox.Show("Couldn't load games: " + ex.Message, "Game picker", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Busy = false;
                SearchButton.Enabled = true;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }
    }
}
