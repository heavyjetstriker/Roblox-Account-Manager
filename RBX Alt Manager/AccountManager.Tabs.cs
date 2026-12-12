using BrightIdeasSoftware;
using RBX_Alt_Manager.Forms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RBX_Alt_Manager
{
    // Personal fork: account tabs.
    // A tab is just an account Group, so AccountData.json does not change.
    // The tab list (and its order) is kept in RAMSettings.ini -> [General] AccountTabs, so empty tabs survive restarts.
    public partial class AccountManager
    {
        private const string AllTabName = "All";
        private const string DefaultTabName = "Default";

        private FlowLayoutPanel TabsPanel;
        private ContextMenuStrip TabMenu;
        private ToolStripMenuItem MoveToTabMenuItem;
        private readonly List<string> AccountTabs = new List<string>();

        private string CurrentTab = AllTabName; // AllTabName means no filter

        /// <summary>Group that new accounts should land in, based on the selected tab.</summary>
        public static string CurrentTabGroup => Instance == null || Instance.CurrentTab == AllTabName ? null : Instance.CurrentTab;

        // Called right after InitializeComponent, before Rescale, so the strip gets scaled like everything else
        private void SetupAccountTabs()
        {
            const int StripHeight = 26;

            TabsPanel = new FlowLayoutPanel
            {
                Location = AccountsView.Location,
                Size = new Size(AccountsView.Width, StripHeight),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                WrapContents = false,
                AutoScroll = true, // only matters if there are more tabs than fit
                Padding = Padding.Empty,
                Margin = Padding.Empty,
                Name = "TabsPanel"
            };

            AccountsView.Location = new Point(AccountsView.Left, AccountsView.Top + StripHeight + 2);
            AccountsView.Height -= StripHeight + 2;

            Controls.Add(TabsPanel);

            TabMenu = new ContextMenuStrip();
            TabMenu.Items.Add("Rename Tab", null, (s, e) => RenameTab(TabMenu.Tag as string));
            TabMenu.Items.Add("Delete Tab", null, (s, e) => DeleteTab(TabMenu.Tag as string));
            TabMenu.Items.Add(new ToolStripSeparator());
            TabMenu.Items.Add("Move Tab Left", null, (s, e) => MoveTab(TabMenu.Tag as string, -1));
            TabMenu.Items.Add("Move Tab Right", null, (s, e) => MoveTab(TabMenu.Tag as string, 1));

            MoveToTabMenuItem = new ToolStripMenuItem("Move to Tab");
            MoveToTabMenuItem.DropDownItems.Add("(loading)"); // needs at least one item to show the arrow
            MoveToTabMenuItem.DropDownOpening += MoveToTabMenuItem_DropDownOpening;

            int GroupsIndex = AccountsStrip.Items.IndexOf(moveGroupUpToolStripMenuItem);
            AccountsStrip.Items.Insert(GroupsIndex >= 0 ? GroupsIndex : AccountsStrip.Items.Count, MoveToTabMenuItem);

            AccountsView.UseFiltering = true;

            string Saved = General.Exists("AccountTabs") ? General.Get("AccountTabs") : string.Empty;

            foreach (string SavedTab in (Saved ?? string.Empty).Split('|'))
                if (!string.IsNullOrWhiteSpace(SavedTab) && !AccountTabs.Contains(SavedTab.Trim()))
                    AccountTabs.Add(SavedTab.Trim());

            if (General.Exists("SelectedAccountTab") && !string.IsNullOrEmpty(General.Get("SelectedAccountTab")))
                CurrentTab = General.Get("SelectedAccountTab");
        }

        /// <summary>Makes sure every account group has a tab, then redraws the strip and reapplies the filter.</summary>
        private void RebuildTabs()
        {
            if (TabsPanel == null) return;

            if (!AccountTabs.Contains(DefaultTabName)) AccountTabs.Insert(0, DefaultTabName);

            foreach (Account acc in AccountsList.Where(a => string.IsNullOrEmpty(a.Group)))
                acc.Group = DefaultTabName;

            foreach (string Group in AccountsList.Select(a => a.Group).Distinct())
                if (!AccountTabs.Contains(Group))
                    AccountTabs.Add(Group);

            if (CurrentTab != AllTabName && !AccountTabs.Contains(CurrentTab)) CurrentTab = AllTabName;

            TabsPanel.SuspendLayout();

            foreach (Control Old in TabsPanel.Controls.Cast<Control>().ToArray())
                Old.Dispose();

            TabsPanel.Controls.Clear();

            TabsPanel.Controls.Add(MakeTabButton(AllTabName, AllTabName, false));

            foreach (string Tab in AccountTabs)
                TabsPanel.Controls.Add(MakeTabButton(Tab, TabTitle(Tab), true));

            Button AddButton = MakeTabButton(null, "+", false);
            AddButton.Click -= TabButton_Click;
            AddButton.Click += (s, e) => BeginInvoke((Action)(() => CreateTab())); // deferred: CreateTab rebuilds (and disposes) this button
            SaveTooltip.SetToolTip(AddButton, "Create a new tab");
            TabsPanel.Controls.Add(AddButton);

            TabsPanel.ResumeLayout();

            StyleTabButtons();
            ApplyTabFilter();
            SaveTabs();
        }

        private static string TabTitle(string Tab) => $"{Tab} ({AccountsList.Count(a => a.Group == Tab)})";

        /// <summary>Called from RefreshView: adds tabs for any new groups, otherwise just updates the account counts.</summary>
        private void SyncTabs()
        {
            if (TabsPanel == null) return;

            if (AccountsList.Any(a => string.IsNullOrEmpty(a.Group) || !AccountTabs.Contains(a.Group)) || TabsPanel.Controls.Count != AccountTabs.Count + 2)
            {
                RebuildTabs();
                return;
            }

            foreach (Button b in TabsPanel.Controls.OfType<Button>())
                if (b.Tag is string Tab && Tab != AllTabName)
                {
                    string Title = TabTitle(Tab);
                    if (b.Text != Title) b.Text = Title;
                }
        }

        private Button MakeTabButton(string Tab, string Title, bool IsGroupTab)
        {
            Button b = new Button
            {
                Text = Title,
                Tag = Tab,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Height = TabsPanel.Height - 2,
                MinimumSize = new Size(30, TabsPanel.Height - 2),
                Margin = new Padding(0, 0, 3, 0),
                Padding = new Padding(4, 0, 4, 0),
                Font = TabsPanel.Font,
                UseVisualStyleBackColor = false
            };

            b.Click += TabButton_Click;

            if (IsGroupTab || Tab == AllTabName)
            {
                b.AllowDrop = true;
                b.DragEnter += TabButton_DragOver;
                b.DragOver += TabButton_DragOver;
                b.DragDrop += TabButton_DragDrop;
            }

            if (IsGroupTab)
                b.MouseUp += (s, e) =>
                {
                    if (e.Button != MouseButtons.Right) return;

                    TabMenu.Tag = Tab;
                    TabMenu.Items[1].Enabled = !(Tab == DefaultTabName && AccountsList.Any(a => a.Group == DefaultTabName));
                    TabMenu.Show(b, e.Location);
                };

            return b;
        }

        private void StyleTabButtons()
        {
            if (TabsPanel == null) return;

            Color Selected = Color.FromArgb(0, 150, 215);

            foreach (Button b in TabsPanel.Controls.OfType<Button>())
            {
                bool IsSelected = b.Tag is string Tab && Tab == CurrentTab;

                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = IsSelected ? Selected : ThemeEditor.ButtonsBorder;
                b.FlatAppearance.BorderSize = 1;
                b.BackColor = IsSelected ? Selected : ThemeEditor.ButtonsBackground;
                b.ForeColor = IsSelected ? Color.White : ThemeEditor.ButtonsForeground;
            }
        }

        private void ApplyTabFilter()
        {
            if (CurrentTab == AllTabName)
                AccountsView.ModelFilter = null;
            else
            {
                string Tab = CurrentTab;
                AccountsView.ModelFilter = new ModelFilter(o => o is Account acc && acc.Group == Tab);
            }

            if (AccountsView.ShowGroups) AccountsView.BuildGroups();
        }

        private void SelectTab(string Tab)
        {
            CurrentTab = Tab ?? AllTabName;

            StyleTabButtons();
            ApplyTabFilter();
            SaveTabs();
        }

        private void SaveTabs()
        {
            General.Set("AccountTabs", string.Join("|", AccountTabs));
            General.Set("SelectedAccountTab", CurrentTab);
            IniSettings.Save("RAMSettings.ini");
        }

        private void TabButton_Click(object sender, EventArgs e)
        {
            if (sender is Button b && b.Tag is string Tab) SelectTab(Tab);
        }

        private static List<Account> GetDraggedAccounts(DragEventArgs e)
        {
            if (e.Data is OLVDataObject Data && Data.ModelObjects != null)
                return Data.ModelObjects.OfType<Account>().ToList();

            return new List<Account>();
        }

        private void TabButton_DragOver(object sender, DragEventArgs e)
        {
            bool Valid = sender is Button b && b.Tag is string Tab && Tab != AllTabName && GetDraggedAccounts(e).Count > 0;

            e.Effect = Valid ? DragDropEffects.Move : DragDropEffects.None;
        }

        private void TabButton_DragDrop(object sender, DragEventArgs e)
        {
            if (!(sender is Button b) || !(b.Tag is string Tab) || Tab == AllTabName) return;

            MoveAccountsToTab(GetDraggedAccounts(e), Tab);
        }

        private void MoveAccountsToTab(IEnumerable<Account> Accounts, string Tab)
        {
            List<Account> ToMove = Accounts?.ToList() ?? new List<Account>();

            if (ToMove.Count == 0 || string.IsNullOrEmpty(Tab) || Tab == AllTabName) return;

            foreach (Account acc in ToMove)
                acc.Group = Tab;

            RefreshView(); // also rebuilds the tabs
            SaveAccounts();
        }

        private void MoveToTabMenuItem_DropDownOpening(object sender, EventArgs e)
        {
            MoveToTabMenuItem.DropDownItems.Clear();

            List<Account> Selected = AccountsView.SelectedObjects.OfType<Account>().ToList();

            foreach (string Tab in AccountTabs)
            {
                string Target = Tab;
                ToolStripMenuItem Item = new ToolStripMenuItem(Tab, null, (s, a) => MoveAccountsToTab(Selected, Target))
                {
                    Checked = Selected.Count > 0 && Selected.All(acc => acc.Group == Tab)
                };

                MoveToTabMenuItem.DropDownItems.Add(Item);
            }

            MoveToTabMenuItem.DropDownItems.Add(new ToolStripSeparator());
            MoveToTabMenuItem.DropDownItems.Add("New Tab...", null, (s, a) =>
            {
                string Created = CreateTab(false);

                if (Created != null) MoveAccountsToTab(Selected, Created);
            });

            foreach (ToolStripItem Item in MoveToTabMenuItem.DropDownItems)
                Item.Enabled = Selected.Count > 0 || (Item is ToolStripMenuItem mi && mi.Text == "New Tab...");
        }

        private static string CleanTabName(string TabName) => (TabName ?? string.Empty).Replace("|", string.Empty).Trim();

        /// <summary>Asks for a name and adds a tab. Returns the new tab's name, or null if cancelled.</summary>
        private string CreateTab(bool SelectIt = true)
        {
            string NewName = ShowDialog("Tab NewName", "New Tab");

            if (NewName == "/UC") return null; // User Cancelled

            NewName = CleanTabName(NewName);

            if (string.IsNullOrEmpty(NewName) || NewName == AllTabName) return null;

            if (!AccountTabs.Contains(NewName)) AccountTabs.Add(NewName);

            if (SelectIt) CurrentTab = NewName;

            RebuildTabs();

            return NewName;
        }

        private void RenameTab(string Tab)
        {
            if (string.IsNullOrEmpty(Tab) || !AccountTabs.Contains(Tab)) return;

            string NewName = ShowDialog("Tab NewName", "Rename Tab", Tab);

            if (NewName == "/UC") return;

            NewName = CleanTabName(NewName);

            if (string.IsNullOrEmpty(NewName) || NewName == AllTabName || NewName == Tab) return;

            if (AccountTabs.Contains(NewName))
            {
                if (MessageBox.Show($"A tab called \"{NewName}\" already exists. Merge \"{Tab}\" into it?", "Rename Tab", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                AccountTabs.Remove(Tab);
            }
            else
                AccountTabs[AccountTabs.IndexOf(Tab)] = NewName;

            foreach (Account acc in AccountsList.Where(a => a.Group == Tab))
                acc.Group = NewName;

            if (CurrentTab == Tab) CurrentTab = NewName;

            RefreshView(); // also rebuilds the tabs
            SaveAccounts();
        }

        private void DeleteTab(string Tab)
        {
            if (string.IsNullOrEmpty(Tab) || !AccountTabs.Contains(Tab)) return;

            int Count = AccountsList.Count(a => a.Group == Tab);

            if (Tab == DefaultTabName && Count > 0)
            {
                MessageBox.Show("The Default tab still has accounts in it, move them to another tab first.", "Delete Tab", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (Count > 0 && MessageBox.Show($"Delete the \"{Tab}\" tab?\n\nIts {Count} account(s) will be moved to the Default tab, they will NOT be removed.", "Delete Tab", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            foreach (Account acc in AccountsList.Where(a => a.Group == Tab))
                acc.Group = DefaultTabName;

            AccountTabs.Remove(Tab);

            if (CurrentTab == Tab) CurrentTab = AllTabName;

            RebuildTabs();
            RefreshView();
            if (Count > 0) SaveAccounts();
        }

        private void MoveTab(string Tab, int Direction)
        {
            int Index = AccountTabs.IndexOf(Tab);
            int NewIndex = Index + Direction;

            if (Index < 0 || NewIndex < 0 || NewIndex >= AccountTabs.Count) return;

            AccountTabs.RemoveAt(Index);
            AccountTabs.Insert(NewIndex, Tab);

            RebuildTabs();
        }
    }
}
