using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    /// <summary>
    /// Applies an Nvidia Profile Inspector .nip profile before Roblox launches.
    /// Settings (RAMSettings.ini [General]): FFlagsEnabled, FFlagsInspectorPath, FFlagsOnProfile, FFlagsOffProfile, FFlagsLastApplied.
    /// </summary>
    public static class FFlagsProfile
    {
        private static readonly object Lock = new object();

        public static bool Enabled => AccountManager.General.Get<bool>("FFlagsEnabled");

        // Prompts for the three files. Returns false if the user cancelled any of them.
        public static bool PickPaths()
        {
            return Pick("FFlagsInspectorPath", "Select nvidiaProfileInspector.exe", "Executable|*.exe")
                && Pick("FFlagsOnProfile", "Select the \"FFlags on\" .nip profile", "Nvidia profile|*.nip")
                && Pick("FFlagsOffProfile", "Select the \"FFlags off\" .nip profile", "Nvidia profile|*.nip");
        }

        private static bool Pick(string Key, string Title, string Filter)
        {
            using (OpenFileDialog Dialog = new OpenFileDialog { Title = Title, Filter = Filter, CheckFileExists = true })
            {
                string Current = AccountManager.General.Get<string>(Key);
                if (!string.IsNullOrEmpty(Current) && File.Exists(Current)) Dialog.FileName = Current;

                if (Dialog.ShowDialog() != DialogResult.OK) return false;

                AccountManager.General.Set(Key, Dialog.FileName);
                AccountManager.IniSettings.Save("RAMSettings.ini");
                return true;
            }
        }

        // Swaps in the on/off profile for the current checkbox state. Never throws; a failure shows a message box and the launch continues.
        public static void Apply()
        {
            lock (Lock)
            {
                try
                {
                    bool On = Enabled;
                    string Exe = AccountManager.General.Get<string>("FFlagsInspectorPath");
                    string Nip = AccountManager.General.Get<string>(On ? "FFlagsOnProfile" : "FFlagsOffProfile");

                    if (string.IsNullOrEmpty(Exe) || !File.Exists(Exe) || string.IsNullOrEmpty(Nip) || !File.Exists(Nip))
                    {
                        MessageBox.Show("FFlags profile was not applied: the Profile Inspector exe or the " + (On ? "\"FFlags on\"" : "\"FFlags off\"") + " .nip file is missing.\n\nRight-click the FFlags checkbox and choose \"Set FFlags paths...\".\n\nRoblox will still launch.", "FFlags", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    string Key = On + "|" + Nip + "|" + File.GetLastWriteTimeUtc(Nip).Ticks;

                    if (AccountManager.General.Get<string>("FFlagsLastApplied") == Key) return; // nothing changed since the last import

                    ProcessStartInfo Info = new ProcessStartInfo(Exe, $"-silentImport \"{Nip}\"")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = Path.GetDirectoryName(Exe)
                    };

                    using (Process Proc = Process.Start(Info))
                    {
                        if (!Proc.WaitForExit(30000))
                        {
                            try { Proc.Kill(); } catch { }
                            throw new Exception("Profile Inspector timed out.");
                        }

                        if (Proc.ExitCode != 0) throw new Exception("Profile Inspector exited with code " + Proc.ExitCode + ".");
                    }

                    AccountManager.General.Set("FFlagsLastApplied", Key);
                    AccountManager.IniSettings.Save("RAMSettings.ini");
                }
                catch (Exception x)
                {
                    string Extra = x is Win32Exception ? "\n\nProfile Inspector may need admin rights: try running this manager as administrator." : "";
                    try { Program.Logger.Error($"FFlags profile import failed: {x}"); } catch { }
                    MessageBox.Show("FFlags profile import failed: " + x.Message + Extra + "\n\nRoblox will still launch.", "FFlags", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
    }
}
