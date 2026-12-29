using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using NexusDock.Models;

namespace NexusDock.Services
{
    public static class SettingsStore
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { WriteIndented = true };

        public static string FilePath => Path.Combine(Log.Folder, "settings.json");

        // An unreadable profile may still be intact (locked, offline, etc.).
        // Never overwrite it with temporary defaults in that session.
        private static bool _readBlocked;

        public static Settings Load(out bool firstUse, out string notice)
        {
            _readBlocked = false;
            firstUse = false;
            notice = null;
            try
            {
                string path = FilePath;
                var primary = ReadProfile(path, out bool present);
                if (primary != null) return primary;
                var restored = ReadProfile(path + ".bak", out bool backupPresent);
                bool staged = false;
                if (restored == null)
                {
                    if (backupPresent) Archive(path + ".bak");
                    restored = ReadProfile(path + ".tmp", out staged);
                }
                if (restored != null)
                {
                    notice = "Recovered your dock settings from the last valid copy.";
                    if (!Save(restored)) notice = "Recovered settings in memory. Check folder access and save a backup.";
                    Log.Info(notice);
                    return restored;
                }
                firstUse = !present && !backupPresent && !staged;
                if (!firstUse)
                {
                    if (present) Archive(path);
                    if (staged) Archive(path + ".tmp");
                    notice = "No valid settings copy was found. Damaged files were kept in the log folder. Restore a backup in General.";
                }
            }
            catch (Exception ex)
            {
                _readBlocked = true;
                Log.Error("Settings unavailable", ex);
                notice = "Settings unavailable. Saving is paused to protect your profile. Check folder access and restart SpectraDock.";
            }
            return Normalize(Settings.CreateDefault());
        }

        private static string BrokenName(string path) => path + ".broken-" + Guid.NewGuid().ToString("N");
        private static void Archive(string path) => File.Move(path, BrokenName(path));

        private static Settings ReadProfile(string path, out bool present)
        {
            present = true;
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("Format", out _) ||
                    !root.TryGetProperty(nameof(Settings.Lists), out var lists) || lists.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Missing app lists.");
                return Normalize(root.Deserialize<Settings>(Options));
            }
            catch (FileNotFoundException) { present = false; return null; }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
            {
                Log.Error("Invalid settings in " + path, ex);
                return null;
            }
        }

        public static bool Save(Settings s)
        {
            if (_readBlocked) return false;
            try
            {
                string path = FilePath;
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(s, Options);
                // Validate the previous snapshot before letting it replace the backup.
                bool valid = ReadProfile(path, out bool exists) != null;
                string backup = path + ".bak";
                // Keep a recoverable .tmp intact even if recovery itself is interrupted.
                string temp = path + ".tmp";
                string work = path + ".writing";
                try
                {
                    using (var stream = new FileStream(work, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(bytes);
                        stream.Flush(flushToDisk: true);
                    }
                    File.Move(work, temp, true);
                    if (exists)
                        File.Replace(temp, path, valid ? backup : BrokenName(path));
                    else
                        File.Move(temp, path);
                    if (!valid && !File.Exists(backup))
                    {
                        File.Copy(path, work);
                        File.Move(work, backup);
                    }
                }
                finally
                {
                    try { File.Delete(work); } catch (IOException) { }
                }
                return true;
            }
            catch (Exception ex) { Log.Error("Settings could not be saved", ex); return false; }
        }

        public static void Export(Settings s, string path)
        {
            if (new[] { "", ".bak", ".tmp", ".writing" }.Any(ext =>
                string.Equals(Path.GetFullPath(path), FilePath + ext, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Choose a different file from the active settings and recovery files.");
            File.WriteAllText(path, JsonSerializer.Serialize(s, Options));
        }

        public static Settings Import(string path)
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options);
            if (s == null) throw new InvalidDataException("That file isn't a SpectraDock backup.");
            return Normalize(s);
        }

        /// <summary>Makes sure there's one main panel and every module appears exactly once (placed or hidden).</summary>
        public static void NormalizeLayout(Settings s)
        {
            foreach (var p in s.Panels) p.Modules ??= new System.Collections.Generic.List<string>();
            var main = s.Panels.Find(p => p.IsMain);
            if (main == null)
            {
                main = new PanelLayout { IsMain = true };
                s.Panels.Insert(0, main);
            }
            s.Panels.RemoveAll(p => p.IsMain && p != main);
            var seen = new System.Collections.Generic.HashSet<string>();
            foreach (var p in s.Panels)
                p.Modules = p.Modules.Where(m => ModuleIds.All.Contains(m) && seen.Add(m)).ToList();
            s.HiddenModules = s.HiddenModules.Where(m => ModuleIds.All.Contains(m) && seen.Add(m)).ToList();
            foreach (var m in ModuleIds.All)
                if (!seen.Contains(m)) main.Modules.Add(m);
            s.Panels.RemoveAll(p => !p.IsMain && p.Modules.Count == 0);
        }

        /// <summary>Some modules used to have their own on/off switch as well as Show/Hide. There's now one switch per
        /// module (Show/Hide), so a module that was switched off the old way becomes a hidden module.</summary>
        private static void MigrateModuleSwitches(Settings s)
        {
            void Move(bool wasOn, string id)
            {
                if (wasOn) return;
                foreach (var p in s.Panels) p.Modules?.Remove(id);
                if (!s.HiddenModules.Contains(id)) s.HiddenModules.Add(id);
            }
            Move(s.ShowMedia, ModuleIds.Media); s.ShowMedia = true;
            Move(s.ShowRunningApps, ModuleIds.Running); s.ShowRunningApps = true;
            Move(s.ShowConnections, ModuleIds.Connections); s.ShowConnections = true;
            Move(s.ShowDownloads, ModuleIds.Downloads); s.ShowDownloads = true;
            Move(s.ShowStart, ModuleIds.Start); s.ShowStart = true;
        }

        private static Settings Normalize(Settings s)
        {
            s.Lists ??= new System.Collections.Generic.List<AppList>();
            s.LaunchCounts ??= new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            s.LaunchCounts = new System.Collections.Generic.Dictionary<string, int>(s.LaunchCounts, StringComparer.OrdinalIgnoreCase);
            s.HiddenFromTop ??= new System.Collections.Generic.List<string>();
            s.TopOrder ??= new System.Collections.Generic.List<string>();
            s.IconChoices ??= new(StringComparer.OrdinalIgnoreCase);
            s.GlobalIcons ??= new();
            if (s.Lists.Any(l => l == null) || s.Panels?.Any(p => p == null) == true)
                throw new InvalidDataException("Invalid list or panel.");
            foreach (var l in s.AllGroups())
            {
                if (l.ManualIconScale is int scale) l.ManualIconScale = PopoutLayout.ClampScale(scale);
                l.Apps ??= new System.Collections.Generic.List<AppEntry>();
                if (l.Apps.Any(a => a == null || a.Path == null))
                    throw new InvalidDataException("Invalid app entry.");
                l.TriggerApps ??= new System.Collections.Generic.List<string>();
            }
            s.Panels ??= new System.Collections.Generic.List<PanelLayout>();
            s.HiddenModules ??= new System.Collections.Generic.List<string>();
            MigrateModuleSwitches(s);
            if (!s.NudgeGapTightened) { if (s.NudgeGap == 8) s.NudgeGap = 4; s.NudgeGapTightened = true; }
            NormalizeLayout(s);
            s.Tint = Math.Clamp(s.Tint, 0.05, 0.85);
            s.MainGaugeSize = Math.Clamp(s.MainGaugeSize, Settings.MinGaugeSize, Settings.MaxGaugeSize);
            s.PopoutIconScale = PopoutLayout.ClampScale(s.PopoutIconScale);
            s.LiveDockIconSize = Math.Clamp(s.LiveDockIconSize, 24, 96);
            s.IconSize = Math.Clamp(s.IconSize, 32, 64);
            if (s.ActiveList != Settings.TopListId && !s.Lists.Exists(l => l.Id == s.ActiveList))
                s.ActiveList = Settings.TopListId;
            return s;
        }
    }
}
