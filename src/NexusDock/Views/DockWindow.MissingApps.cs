using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexusDock.Models;
using NexusDock.Services;

namespace NexusDock.Views
{
    // A dock icon whose file or shortcut is gone (deleted, renamed, moved by OneDrive...).
    // Instead of a raw Windows error: find it again if we can, otherwise ask what to do.
    public partial class DockWindow
    {
        /// <summary>True when the entry points at a local file or folder that no longer exists.</summary>
        private static bool IsMissing(AppEntry entry)
        {
            string p = entry?.Path;
            if (string.IsNullOrWhiteSpace(p) || Targets.IsSpecial(p) || Targets.IsWeb(p) || Targets.IsStore(p)) return false;
            try
            {
                if (!Path.IsPathRooted(p) || p.StartsWith(@"\\")) return false; // network paths can be slow or offline; let Windows answer
                return !File.Exists(p) && !Directory.Exists(p);
            }
            catch { return false; }
        }

        /// <summary>Handles a missing entry. Returns true if something was launched.</summary>
        private bool LaunchMissing(AppEntry entry)
        {
            string old = entry.Path;
            string name = !string.IsNullOrWhiteSpace(entry.Name) ? entry.Name : Path.GetFileNameWithoutExtension(old);

            // 1. A shortcut with the same name somewhere else (Desktop, Start menu): repoint the icon to it.
            string found = FindSameName(old);
            if (found != null)
            {
                Log.Info($"Missing shortcut {old} found again at {found}; icon updated");
                Repoint(old, found);
                Notify($"{name} moved. The dock now opens it from its new place.");
                return AppCatalog.TryLaunch(found, entry.Args);
            }

            // 2. The shortcut is gone but the program it pointed to is still installed: open the program.
            string target = AppCatalog.KnownTarget(old);
            if (target != null && File.Exists(target))
            {
                Log.Info($"Missing shortcut {old}; opening its program {target}");
                Repoint(old, target);
                Notify($"The {name} shortcut is gone, so the dock now opens the program directly.");
                return AppCatalog.TryLaunch(target, entry.Args);
            }

            // 3. Ask.
            Log.Info("Missing dock item: " + old);
            var choice = new MissingItemDialog(name, old).Ask();
            if (choice == MissingChoice.Remove)
            {
                RemoveEverywhere(old);
                Notify(name + " was removed from the dock.");
            }
            else if (choice == MissingChoice.Find)
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Find " + name,
                    Filter = "Apps and shortcuts|*.exe;*.lnk;*.url;*.bat;*.cmd|All files|*.*",
                    InitialDirectory = ExistingParent(old) ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    DereferenceLinks = false
                };
                if (dlg.ShowDialog(this) == true)
                {
                    Repoint(old, dlg.FileName);
                    return AppCatalog.TryLaunch(dlg.FileName, entry.Args);
                }
            }
            return false;
        }

        private static string ExistingParent(string path)
        {
            try
            {
                var d = Path.GetDirectoryName(path);
                while (!string.IsNullOrEmpty(d) && !Directory.Exists(d)) d = Path.GetDirectoryName(d);
                return d;
            }
            catch { return null; }
        }

        /// <summary>Looks for a file with the same name in the usual shortcut places (shallow, quick).</summary>
        private static string FindSameName(string path)
        {
            string file;
            try { file = Path.GetFileName(path); } catch { return null; }
            if (string.IsNullOrEmpty(file)) return null;
            var roots = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop"),
                Path.Combine(Environment.GetEnvironmentVariable("OneDrive") ?? "", "Desktop"),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            };
            foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (!Directory.Exists(root)) continue;
                    var direct = Path.Combine(root, file);
                    if (File.Exists(direct) && !direct.Equals(path, StringComparison.OrdinalIgnoreCase)) return direct;
                    // Start menu folders nest one or two levels deep.
                    foreach (var sub in Directory.EnumerateDirectories(root))
                    {
                        var p = Path.Combine(sub, file);
                        if (File.Exists(p)) return p;
                        foreach (var sub2 in Directory.EnumerateDirectories(sub))
                        {
                            var q = Path.Combine(sub2, file);
                            if (File.Exists(q)) return q;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        private IEnumerable<AppEntry> EntriesWithPath(string path) =>
            S.AllGroups().Where(g => g?.Apps != null).SelectMany(g => g.Apps)
                .Where(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase)).ToList();

        private void Repoint(string oldPath, string newPath)
        {
            foreach (var a in EntriesWithPath(oldPath)) a.Path = newPath;
            int i = S.HiddenFromTop.FindIndex(p => string.Equals(p, oldPath, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) S.HiddenFromTop[i] = newPath;
            SaveSettings();
            RebuildTabs();
            RebuildApps();
        }

        private void RemoveEverywhere(string path)
        {
            foreach (var g in S.AllGroups().Where(g => g?.Apps != null).ToList())
                g.Apps.RemoveAll(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase) && a.MiniDock == null);
            if (!S.HiddenFromTop.Contains(path, StringComparer.OrdinalIgnoreCase)) S.HiddenFromTop.Add(path);
            SyncEffects();
            SaveSettings();
            RebuildTabs();
            RebuildApps();
        }
    }

    internal enum MissingChoice { Cancel, Remove, Find }

    /// <summary>"X isn't there anymore" with Remove from dock / Find it… / Cancel, in the dock's theme.</summary>
    internal class MissingItemDialog : Window
    {
        private MissingChoice _choice = MissingChoice.Cancel;

        public MissingItemDialog(string name, string path)
        {
            Title = "SpectraDock";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Panel;
            Foreground = Ui.Text;
            FontFamily = Ui.Font;
            ShowInTaskbar = false;
            Topmost = true;
            SourceInitialized += (s, e) => Ui.Glass(this, false);

            var root = new StackPanel { Margin = new Thickness(20) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            head.Children.Add(new TextBlock { Text = "\uE7BA", FontFamily = Ui.Glyphs, FontSize = 22, Foreground = Ui.Coffee,
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = name + " isn't there anymore", FontSize = 16, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap, MaxWidth = 330, VerticalAlignment = VerticalAlignment.Center });
            root.Children.Add(head);
            root.Children.Add(new TextBlock { Text = "This dock icon points to a file that was deleted, renamed or moved:",
                Foreground = Ui.Dim, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            root.Children.Add(new TextBlock { Text = path, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 16) });

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = Ui.Button("Cancel");
            cancel.IsCancel = true;
            cancel.Click += (s, e) => Close();
            var find = Ui.Button("Find it…");
            find.Click += (s, e) => { _choice = MissingChoice.Find; Close(); };
            var remove = Ui.Button("Remove from dock", Ui.Accent, Ui.AccentText);
            remove.IsDefault = true;
            remove.Click += (s, e) => { _choice = MissingChoice.Remove; Close(); };
            foreach (var b in new[] { cancel, find, remove }) { b.Margin = new Thickness(8, 0, 0, 0); b.Padding = new Thickness(12, 6, 12, 6); buttons.Children.Add(b); }
            root.Children.Add(buttons);
            Content = root;
        }

        public MissingChoice Ask() { ShowDialog(); return _choice; }
    }
}
