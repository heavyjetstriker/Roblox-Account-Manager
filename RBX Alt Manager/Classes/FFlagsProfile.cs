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
        // ---- Reset the Base Profile to driver defaults via NvAPI (used when no "FFlags off" .nip is set) ----
        [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Ansi)] private static extern IntPtr LoadLibrary(string name);
        [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr lib, string name);

        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)] private delegate IntPtr QueryInterfaceD(uint id);
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)] private delegate int NoArgD();
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)] private delegate int SessionD(ref IntPtr session);
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)] private delegate int HandleD(IntPtr session);
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)] private delegate int GetBaseD(IntPtr session, ref IntPtr profile);
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)] private delegate int RestoreD(IntPtr session, IntPtr profile);

        private static T Fn<T>(QueryInterfaceD Query, uint Id) where T : class
        {
            IntPtr Ptr = Query(Id);
            if (Ptr == IntPtr.Zero) throw new Exception("NvAPI function 0x" + Id.ToString("X") + " not found.");
            return System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer(Ptr, typeof(T)) as T;
        }

        private static void Check(int Status, string What) { if (Status != 0) throw new Exception(What + " failed (NvAPI status " + Status + ")."); }

        // Needs admin. Returns 0 on success, 1 on failure. Function ids are the same ones Profile Inspector uses.
        public static int ResetBaseProfile()
        {
            try
            {
                IntPtr Lib = LoadLibrary(IntPtr.Size == 4 ? "nvapi.dll" : "nvapi64.dll");
                if (Lib == IntPtr.Zero) throw new Exception("Could not load the NVIDIA driver library (is an Nvidia GPU/driver installed?).");

                IntPtr QueryPtr = GetProcAddress(Lib, "nvapi_QueryInterface");
                if (QueryPtr == IntPtr.Zero) throw new Exception("nvapi_QueryInterface not found.");
                var Query = (QueryInterfaceD)System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer(QueryPtr, typeof(QueryInterfaceD));

                Check(Fn<NoArgD>(Query, 0x0150E828)(), "NvAPI_Initialize");

                var Create = Fn<SessionD>(Query, 0x0694D52E);
                var Destroy = Fn<HandleD>(Query, 0xDAD9CFF8);
                var Load = Fn<HandleD>(Query, 0x375DBD6B);
                var Save = Fn<HandleD>(Query, 0xFCBC7E14);
                var GetBase = Fn<GetBaseD>(Query, 0xDA8466A0);
                var Restore = Fn<RestoreD>(Query, 0xFA5F6134);

                IntPtr Session = IntPtr.Zero;
                Check(Create(ref Session), "Create session");

                try
                {
                    Check(Load(Session), "Load settings");

                    IntPtr Profile = IntPtr.Zero;
                    Check(GetBase(Session, ref Profile), "Get base profile");
                    Check(Restore(Session, Profile), "Restore base profile defaults");
                    Check(Save(Session), "Save settings (run as administrator)");
                }
                finally { Destroy(Session); }

                return 0;
            }
            catch (Exception x)
            {
                try { Program.Logger.Error($"Base profile reset failed: {x}"); } catch { }
                try { MessageBox.Show("Resetting the Nvidia base profile failed: " + x.Message, "FFlags", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch { }
                return 1;
            }
        }

        // Runs the reset in this process if elevated, otherwise relaunches this exe elevated (UAC prompt) just for the reset.
        private static void ResetBaseElevated(bool Elevated)
        {
            if (Elevated) { if (ResetBaseProfile() != 0) throw new Exception("Base profile reset failed."); return; }

            ProcessStartInfo Info = new ProcessStartInfo(Application.ExecutablePath, "-resetNvidiaBase") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };

            using (Process Proc = Process.Start(Info))
            {
                if (!Proc.WaitForExit(30000)) { try { Proc.Kill(); } catch { } throw new Exception("Base profile reset timed out."); }
                if (Proc.ExitCode != 0) throw new Exception("Base profile reset failed (see message above).");
            }
        }

        private static readonly object Lock = new object();
        private static string LastApplied; // in memory only, so every app start re-imports once (the driver profile may have been changed outside the manager)

        public static bool Enabled => AccountManager.General.Get<bool>("FFlagsEnabled");

        // Prompts for the three files. Returns false if the user cancelled any of them.
        public static bool PickPaths()
        {
            return Pick("FFlagsInspectorPath", "Select nvidiaProfileInspector.exe", "Executable|*.exe")
                && Pick("FFlagsOnProfile", "Select the \"FFlags on\" .nip profile", "Nvidia profile|*.nip")
                && PickOff();
        }

        // The OFF file is optional: Cancel (or choosing nothing) means "reset Base Profile to driver defaults".
        private static bool PickOff()
        {
            if (MessageBox.Show("Pick an \"FFlags off\" .nip file?\n\nYes: choose a .nip to import when FFlags is off.\nNo: reset the Nvidia Base Profile to driver defaults when FFlags is off.", "FFlags", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.No)
            {
                AccountManager.General.Set("FFlagsOffProfile", "");
                AccountManager.IniSettings.Save("RAMSettings.ini");
                return true;
            }

            return Pick("FFlagsOffProfile", "Select the \"FFlags off\" .nip profile", "Nvidia profile|*.nip");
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

                    bool ResetMode = !On && string.IsNullOrEmpty(Nip); // no OFF file set: reset the Base Profile to driver defaults instead

                    if (!ResetMode && (string.IsNullOrEmpty(Exe) || !File.Exists(Exe) || string.IsNullOrEmpty(Nip) || !File.Exists(Nip)))
                    {
                        MessageBox.Show("FFlags profile was not applied: the Profile Inspector exe or the " + (On ? "\"FFlags on\"" : "\"FFlags off\"") + " .nip file is missing.\n\nRight-click the FFlags checkbox and choose \"Set FFlags paths...\".\n\nRoblox will still launch.", "FFlags", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    string Key = ResetMode ? "reset" : On + "|" + Nip + "|" + File.GetLastWriteTimeUtc(Nip).Ticks;

                    if (LastApplied == Key) return; // nothing changed since the last import

                    // Profile Inspector needs admin to write driver profiles. If we aren't elevated, ask for it (UAC prompt, only when the profile actually changes).
                    bool Elevated;
                    using (var Identity = System.Security.Principal.WindowsIdentity.GetCurrent())
                        Elevated = new System.Security.Principal.WindowsPrincipal(Identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);

                    if (ResetMode)
                    {
                        ResetBaseElevated(Elevated);
                        LastApplied = Key;
                        return;
                    }

                    ProcessStartInfo Info = new ProcessStartInfo(Exe, $"-silentImport \"{Nip}\"")
                    {
                        UseShellExecute = !Elevated,
                        Verb = Elevated ? "" : "runas",
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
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

                    LastApplied = Key;
                }
                catch (Exception x)
                {
                    string Extra = x is Win32Exception ? "\n\nProfile Inspector needs admin rights: accept the UAC prompt, or run this manager as administrator." : "";
                    try { Program.Logger.Error($"FFlags profile import failed: {x}"); } catch { }
                    MessageBox.Show("FFlags profile import failed: " + x.Message + Extra + "\n\nRoblox will still launch.", "FFlags", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }
    }
}
