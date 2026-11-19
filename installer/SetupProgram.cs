using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Capsaicin Setup")]
[assembly: AssemblyProduct("Capsaicin")]
[assembly: AssemblyCompany("Capsaicin")]
[assembly: AssemblyVersion("0.3.0.0")]
[assembly: AssemblyFileVersion("0.3.0.0")]

namespace CapsaicinSetup
{
    internal static class Program
    {
        public const string AppName = "Capsaicin";
        public const string ExeName = "Capsaicin.exe";
        public const string Version = "0.3.0";

        // Files left behind by builds released under the old "Strugglz Media" name.
        private static readonly string[] LegacyAppFiles =
        {
            "StrugglzMedia.exe", "StrugglzMedia.dll", "StrugglzMedia.pdb",
            "StrugglzMedia.deps.json", "StrugglzMedia.runtimeconfig.json",
            "Uninstall-StrugglzMedia.exe"
        };

        /// <summary>
        /// After installing the renamed Capsaicin.exe: removes the old StrugglzMedia.* program files and
        /// re-points any existing Desktop / Start Menu shortcuts (and the Installed Apps icon) at Capsaicin.exe.
        /// </summary>
        public static void MigrateFromLegacyName(string targetDir)
        {
            foreach (string name in LegacyAppFiles)
            {
                try
                {
                    string legacyPath = Path.Combine(targetDir, name);
                    if (File.Exists(legacyPath)) File.Delete(legacyPath);
                }
                catch { }
            }

            string exePath = Path.Combine(targetDir, ExeName);
            if (!File.Exists(exePath)) return;

            try
            {
                string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Capsaicin.lnk");
                if (File.Exists(desktopLnk)) CreateShortcut(desktopLnk, exePath, targetDir, "Launch Capsaicin");

                string startLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "Capsaicin", "Capsaicin.lnk");
                if (File.Exists(startLnk)) CreateShortcut(startLnk, exePath, targetDir, "Launch Capsaicin");
            }
            catch { }

            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistrySubKey, writable: true))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayIcon", exePath);
                        key.SetValue("DisplayVersion", Version);
                        key.SetValue("Publisher", AppName);
                    }
                }
            }
            catch { }
        }
        public const string UninstallExeName = "Uninstall-Capsaicin.exe";
        public const string RegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Capsaicin";

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool isUninstall = false;
            bool isSilentUpdate = false;
            string customTargetDir = null;

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.Equals("/uninstall", StringComparison.OrdinalIgnoreCase) ||
                    arg.Equals("--uninstall", StringComparison.OrdinalIgnoreCase) ||
                    arg.Equals("-u", StringComparison.OrdinalIgnoreCase))
                {
                    isUninstall = true;
                }
                else if (arg.Equals("--silent-update", StringComparison.OrdinalIgnoreCase) ||
                         arg.Equals("/silent-update", StringComparison.OrdinalIgnoreCase))
                {
                    isSilentUpdate = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                    {
                        customTargetDir = args[i + 1];
                    }
                }
            }

            if (isSilentUpdate)
            {
                RunSilentUpdate(customTargetDir);
                return;
            }

            string currentExe = Path.GetFileName(Application.ExecutablePath);
            if (currentExe.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase))
            {
                isUninstall = true;
            }

            if (isUninstall)
            {
                Application.Run(new UninstallForm());
            }
            else
            {
                Application.Run(new SetupForm());
            }
        }

        private static void RunSilentUpdate(string customDir)
        {
            try
            {
                StopRunningInstances();
                System.Threading.Thread.Sleep(400);

                string targetDir = customDir;
                if (string.IsNullOrEmpty(targetDir))
                {
                    string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    targetDir = Path.Combine(localAppData, "Programs", "Capsaicin");
                }

                Directory.CreateDirectory(targetDir);
                using (Stream payloadStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                {
                    if (payloadStream != null)
                    {
                        using (var archive = new ZipArchive(payloadStream, ZipArchiveMode.Read))
                        {
                            foreach (var entry in archive.Entries)
                            {
                                string fullPath = Path.Combine(targetDir, entry.FullName);
                                string directory = Path.GetDirectoryName(fullPath);
                                if (!string.IsNullOrEmpty(directory))
                                    Directory.CreateDirectory(directory);
                                if (!string.IsNullOrEmpty(entry.Name))
                                    entry.ExtractToFile(fullPath, overwrite: true);
                            }
                        }
                    }
                }

                MigrateFromLegacyName(targetDir);

                string exePath = Path.Combine(targetDir, ExeName);
                if (File.Exists(exePath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = exePath,
                        WorkingDirectory = targetDir,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Silent update failed: " + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public static void StopRunningInstances()
        {
            try
            {
                foreach (string processName in new[] { "Capsaicin", "StrugglzMedia" })
                {
                    foreach (var proc in Process.GetProcessesByName(processName))
                    {
                        try
                        {
                            proc.Kill();
                            proc.WaitForExit(3000);
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        public static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string description, string arguments = "")
        {
            try
            {
                string dir = Path.GetDirectoryName(shortcutPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
                if (!string.IsNullOrEmpty(arguments))
                {
                    shortcutType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments });
                }
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            catch { }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly TextBox pathBox;
        private readonly CheckBox desktopShortcutCheck;
        private readonly CheckBox startMenuShortcutCheck;
        private readonly CheckBox launchAfterCheck;
        private readonly Button browseButton;
        private readonly Button installButton;
        private readonly Label statusLabel;
        private readonly ProgressBar progressBar;
        private bool installCompleted;
        private string installedExePath = "";

        public SetupForm()
        {
            Text = "Capsaicin - Setup Wizard";
            ClientSize = new Size(560, 410);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(11, 16, 21);
            ForeColor = Color.FromArgb(234, 241, 246);
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 84,
                BackColor = Color.FromArgb(18, 26, 34)
            };
            headerPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(90, 255, 107, 53), 1))
                {
                    e.Graphics.DrawLine(pen, 0, headerPanel.Height - 1, headerPanel.Width, headerPanel.Height - 1);
                }
            };

            var titleLabel = new Label
            {
                Text = "Capsaicin",
                Font = new Font("Segoe UI", 19f, FontStyle.Bold),
                ForeColor = Color.FromArgb(255, 107, 53),
                AutoSize = true,
                Location = new Point(24, 15)
            };

            var subtitleLabel = new Label
            {
                Text = "Cyber-Spice Audiophile Media Center, WiiM Cast & Bit-for-Bit CD Ripper",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(150, 172, 190),
                AutoSize = true,
                Location = new Point(26, 50)
            };

            headerPanel.Controls.Add(titleLabel);
            headerPanel.Controls.Add(subtitleLabel);
            Controls.Add(headerPanel);

            var folderLabel = new Label
            {
                Text = "Installation Folder:",
                ForeColor = Color.FromArgb(210, 224, 235),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(26, 104)
            };
            Controls.Add(folderLabel);

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (localAppData.IndexOf("Packages\\sandbox.", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
            }
            string defaultDir = Path.Combine(
                localAppData,
                "Programs",
                "Capsaicin");

            pathBox = new TextBox
            {
                Text = defaultDir,
                Location = new Point(26, 130),
                Size = new Size(410, 28),
                BackColor = Color.FromArgb(20, 30, 39),
                ForeColor = Color.FromArgb(234, 241, 246),
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(pathBox);

            browseButton = new Button
            {
                Text = "Browse...",
                Location = new Point(446, 128),
                Size = new Size(88, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(24, 36, 46),
                ForeColor = Color.FromArgb(234, 241, 246),
                Cursor = Cursors.Hand
            };
            browseButton.FlatAppearance.BorderColor = Color.FromArgb(65, 92, 225, 198);
            browseButton.Click += BrowseButton_Click;
            Controls.Add(browseButton);

            desktopShortcutCheck = new CheckBox
            {
                Text = "Create a Desktop shortcut",
                Checked = true,
                AutoSize = true,
                Location = new Point(28, 176),
                ForeColor = Color.FromArgb(220, 232, 242)
            };
            Controls.Add(desktopShortcutCheck);

            startMenuShortcutCheck = new CheckBox
            {
                Text = "Create Start Menu shortcuts (includes Uninstaller)",
                Checked = true,
                AutoSize = true,
                Location = new Point(28, 206),
                ForeColor = Color.FromArgb(220, 232, 242)
            };
            Controls.Add(startMenuShortcutCheck);

            launchAfterCheck = new CheckBox
            {
                Text = "Launch Capsaicin when installation completes",
                Checked = true,
                AutoSize = true,
                Location = new Point(28, 236),
                ForeColor = Color.FromArgb(220, 232, 242)
            };
            Controls.Add(launchAfterCheck);

            statusLabel = new Label
            {
                Text = "Ready to install Capsaicin and register Windows uninstaller.",
                Location = new Point(26, 278),
                Size = new Size(508, 22),
                ForeColor = Color.FromArgb(142, 162, 178)
            };
            Controls.Add(statusLabel);

            progressBar = new ProgressBar
            {
                Location = new Point(26, 304),
                Size = new Size(508, 18),
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };
            Controls.Add(progressBar);

            installButton = new Button
            {
                Text = "Install Capsaicin",
                Location = new Point(354, 344),
                Size = new Size(180, 40),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                BackColor = Color.FromArgb(215, 68, 42),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            installButton.FlatAppearance.BorderColor = Color.FromArgb(255, 140, 82);
            installButton.Click += InstallButton_Click;
            Controls.Add(installButton);

            var cancelButton = new Button
            {
                Text = "Cancel",
                Location = new Point(250, 344),
                Size = new Size(92, 40),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(22, 32, 42),
                ForeColor = Color.FromArgb(200, 215, 228),
                Cursor = Cursors.Hand
            };
            cancelButton.FlatAppearance.BorderColor = Color.FromArgb(50, 120, 150, 170);
            cancelButton.Click += (s, e) => Close();
            Controls.Add(cancelButton);
        }

        private void BrowseButton_Click(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Choose where to install Capsaicin";
                dialog.SelectedPath = pathBox.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    pathBox.Text = dialog.SelectedPath;
                }
            }
        }

        private async void InstallButton_Click(object sender, EventArgs e)
        {
            if (installCompleted)
            {
                if (launchAfterCheck.Checked && File.Exists(installedExePath))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = installedExePath,
                            WorkingDirectory = Path.GetDirectoryName(installedExePath),
                            UseShellExecute = true
                        });
                    }
                    catch { }
                }
                Close();
                return;
            }

            string targetDir = pathBox.Text.Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show(this, "Please select a valid installation directory.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            installButton.Enabled = false;
            browseButton.Enabled = false;
            pathBox.ReadOnly = true;
            desktopShortcutCheck.Enabled = false;
            startMenuShortcutCheck.Enabled = false;

            try
            {
                statusLabel.Text = "Closing any running instances of Capsaicin...";
                await Task.Run(() => Program.StopRunningInstances());

                long totalBytesExtracted = 0;

                await Task.Run(() =>
                {
                    Directory.CreateDirectory(targetDir);

                    using (Stream payloadStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                    {
                        if (payloadStream == null)
                            throw new InvalidOperationException("Installer payload resource was not found.");

                        using (var archive = new ZipArchive(payloadStream, ZipArchiveMode.Read))
                        {
                            int totalEntries = Math.Max(1, archive.Entries.Count);
                            int processed = 0;

                            foreach (var entry in archive.Entries)
                            {
                                processed++;
                                string fullPath = Path.Combine(targetDir, entry.FullName);
                                string directory = Path.GetDirectoryName(fullPath);
                                if (!string.IsNullOrEmpty(directory))
                                    Directory.CreateDirectory(directory);

                                if (!string.IsNullOrEmpty(entry.Name))
                                {
                                    entry.ExtractToFile(fullPath, overwrite: true);
                                    totalBytesExtracted += entry.Length;
                                }

                                int pct = Math.Min(92, (int)(processed * 92.0 / totalEntries));
                                Invoke(new Action(() =>
                                {
                                    progressBar.Value = pct;
                                    statusLabel.Text = "Installing: " + entry.Name;
                                }));
                            }
                        }
                    }

                    // Copy this setup executable as the standalone Uninstaller inside the install directory
                    string uninstallerPath = Path.Combine(targetDir, Program.UninstallExeName);
                    File.Copy(Application.ExecutablePath, uninstallerPath, overwrite: true);

                    // Register in Windows "Installed Apps" / "Add or Remove Programs"
                    using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Program.RegistrySubKey))
                    {
                        if (key != null)
                        {
                            string mainExe = Path.Combine(targetDir, Program.ExeName);
                            key.SetValue("DisplayName", Program.AppName);
                            key.SetValue("DisplayVersion", Program.Version);
                            key.SetValue("Publisher", Program.AppName);
                            key.SetValue("DisplayIcon", mainExe);
                            key.SetValue("InstallLocation", targetDir);
                            key.SetValue("UninstallString", "\"" + uninstallerPath + "\" --uninstall");
                            key.SetValue("QuietUninstallString", "\"" + uninstallerPath + "\" --uninstall");
                            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                            key.SetValue("EstimatedSize", (int)(totalBytesExtracted / 1024), RegistryValueKind.DWord);
                        }
                    }
                });

                await Task.Run(() => Program.MigrateFromLegacyName(targetDir));

                installedExePath = Path.Combine(targetDir, Program.ExeName);
                string installedUninstaller = Path.Combine(targetDir, Program.UninstallExeName);

                if (desktopShortcutCheck.Checked)
                {
                    string desktopLnk = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                        "Capsaicin.lnk");
                    Program.CreateShortcut(desktopLnk, installedExePath, targetDir, "Launch Capsaicin");
                }

                if (startMenuShortcutCheck.Checked)
                {
                    string startMenuFolder = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                        "Programs",
                        "Capsaicin");
                    Program.CreateShortcut(
                        Path.Combine(startMenuFolder, "Capsaicin.lnk"),
                        installedExePath,
                        targetDir,
                        "Launch Capsaicin");
                    Program.CreateShortcut(
                        Path.Combine(startMenuFolder, "Uninstall Capsaicin.lnk"),
                        installedUninstaller,
                        targetDir,
                        "Uninstall Capsaicin",
                        "--uninstall");
                }

                progressBar.Value = 100;
                statusLabel.ForeColor = Color.FromArgb(92, 225, 198);
                statusLabel.Text = "Installation complete! Click Finish to exit setup.";
                installCompleted = true;
                installButton.Text = "Finish";
                installButton.Enabled = true;
            }
            catch (Exception ex)
            {
                statusLabel.ForeColor = Color.FromArgb(240, 120, 110);
                statusLabel.Text = "Installation failed: " + ex.Message;
                MessageBox.Show(this, "Installation failed:\n\n" + ex.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                installButton.Enabled = true;
                browseButton.Enabled = true;
                pathBox.ReadOnly = false;
            }
        }
    }

    internal sealed class UninstallForm : Form
    {
        private readonly CheckBox removeCacheCheck;
        private readonly Button uninstallButton;
        private readonly Label statusLabel;
        private readonly ProgressBar progressBar;
        private readonly string installDir;

        public UninstallForm()
        {
            Text = "Uninstall Capsaicin";
            ClientSize = new Size(500, 270);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(11, 16, 21);
            ForeColor = Color.FromArgb(234, 241, 246);
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            installDir = ResolveInstallDirectory();

            var titleLabel = new Label
            {
                Text = "Uninstall Capsaicin",
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                ForeColor = Color.FromArgb(255, 107, 53),
                AutoSize = true,
                Location = new Point(24, 20)
            };
            Controls.Add(titleLabel);

            var descLabel = new Label
            {
                Text = "This will remove Capsaicin, its shortcuts, and its program files from your computer.",
                Location = new Point(26, 58),
                Size = new Size(448, 40),
                ForeColor = Color.FromArgb(180, 198, 212)
            };
            Controls.Add(descLabel);

            removeCacheCheck = new CheckBox
            {
                Text = "Also delete saved music library cache and Equalizer settings",
                Checked = false,
                AutoSize = true,
                Location = new Point(28, 108),
                ForeColor = Color.FromArgb(220, 232, 242)
            };
            Controls.Add(removeCacheCheck);

            statusLabel = new Label
            {
                Text = "Install location: " + installDir,
                Location = new Point(26, 148),
                Size = new Size(448, 22),
                ForeColor = Color.FromArgb(142, 162, 178)
            };
            Controls.Add(statusLabel);

            progressBar = new ProgressBar
            {
                Location = new Point(26, 174),
                Size = new Size(448, 16),
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };
            Controls.Add(progressBar);

            uninstallButton = new Button
            {
                Text = "Uninstall Now",
                Location = new Point(324, 210),
                Size = new Size(150, 38),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                BackColor = Color.FromArgb(175, 62, 62),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            uninstallButton.FlatAppearance.BorderColor = Color.FromArgb(235, 110, 110);
            uninstallButton.Click += UninstallButton_Click;
            Controls.Add(uninstallButton);

            var cancelButton = new Button
            {
                Text = "Cancel",
                Location = new Point(220, 210),
                Size = new Size(92, 38),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(22, 32, 42),
                ForeColor = Color.FromArgb(200, 215, 228),
                Cursor = Cursors.Hand
            };
            cancelButton.FlatAppearance.BorderColor = Color.FromArgb(50, 120, 150, 170);
            cancelButton.Click += (s, e) => Close();
            Controls.Add(cancelButton);
        }

        private static string ResolveInstallDirectory()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Program.RegistrySubKey))
                {
                    if (key != null)
                    {
                        string regDir = key.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrEmpty(regDir) && Directory.Exists(regDir))
                            return regDir;
                    }
                }
            }
            catch { }

            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            if (!string.IsNullOrEmpty(exeDir) && File.Exists(Path.Combine(exeDir, Program.ExeName)))
                return exeDir;

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (localAppData.IndexOf("Packages\\sandbox.", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                localAppData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local");
            }
            return Path.Combine(
                localAppData,
                "Programs",
                "Capsaicin");
        }

        private async void UninstallButton_Click(object sender, EventArgs e)
        {
            uninstallButton.Enabled = false;
            removeCacheCheck.Enabled = false;
            bool deleteCache = removeCacheCheck.Checked;

            await Task.Run(() =>
            {
                Program.StopRunningInstances();

                // Remove Desktop shortcut
                try
                {
                    foreach (string name in new[] { "Capsaicin.lnk", "Strugglz Media.lnk" })
                    {
                        string desktopLnk = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                            name);
                        if (File.Exists(desktopLnk)) File.Delete(desktopLnk);
                    }
                }
                catch { }

                // Remove Start Menu folder
                try
                {
                    foreach (string folderName in new[] { "Capsaicin", "Strugglz Media" })
                    {
                        string startMenuFolder = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                            "Programs",
                            folderName);
                        if (Directory.Exists(startMenuFolder)) Directory.Delete(startMenuFolder, true);
                    }
                }
                catch { }

                // Remove Registry entry
                try
                {
                    Registry.CurrentUser.DeleteSubKeyTree(Program.RegistrySubKey, throwOnMissingSubKey: false);
                }
                catch { }

                // Optionally remove saved library cache
                if (deleteCache)
                {
                    try
                    {
                        foreach (string dataFolder in new[] { "Capsaicin", "StrugglzMedia" })
                        {
                            string cacheDir = Path.Combine(
                                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                dataFolder);
                            if (Directory.Exists(cacheDir)) Directory.Delete(cacheDir, true);
                        }
                    }
                    catch { }
                }

                // Delete all files in install directory except the running uninstaller
                if (Directory.Exists(installDir))
                {
                    string currentExe = Application.ExecutablePath;
                    foreach (string file in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
                    {
                        if (string.Equals(file, currentExe, StringComparison.OrdinalIgnoreCase)) continue;
                        try { File.Delete(file); } catch { }
                    }
                }
            });

            progressBar.Value = 100;
            statusLabel.ForeColor = Color.FromArgb(92, 225, 198);
            statusLabel.Text = "Capsaicin has been uninstalled.";
            MessageBox.Show(this, "Capsaicin has been completely uninstalled from your computer.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);

            // Schedule removal of the install directory & self after process exit
            if (Directory.Exists(installDir))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = "/C timeout /t 1 /nobreak > NUL & rmdir /s /q \"" + installDir + "\"",
                        WindowStyle = ProcessWindowStyle.Hidden,
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                }
                catch { }
            }

            Close();
        }
    }
}
