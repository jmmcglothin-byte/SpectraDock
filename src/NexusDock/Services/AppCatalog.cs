using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NexusDock.Interop;

namespace NexusDock.Services
{
    /// <summary>Icons, shortcuts, launching, focusing, running detection, usage seeding and recent files.</summary>
    public static class AppCatalog
    {
        // Keep hot icons resident. Eviction only drops the cache reference, never a displayed icon.
        private const int IconLimit = 256;
        private const long PixelBudget = 256L * 128 * 128;
        private static long _cachedPixels;
        private static long Pixels(ImageSource image) => image is BitmapSource bmp
            ? (long)bmp.PixelWidth * bmp.PixelHeight : 0;
        private static readonly object IconGate = new();
        private static readonly LinkedList<string> Recency = new();
        private static readonly Dictionary<string, (ImageSource Image, LinkedListNode<string> Node)> IconCache = new(StringComparer.OrdinalIgnoreCase);
        public static int CachedIcons { get { lock (IconGate) return IconCache.Count; } }

        private static void Remember(string path, ImageSource image)
        {
            lock (IconGate)
            {
                if (IconCache.Remove(path, out var previous))
                {
                    Recency.Remove(previous.Node);
                    _cachedPixels -= Pixels(previous.Image);
                }
                IconCache[path] = (image, Recency.AddFirst(path));
                _cachedPixels += Pixels(image);
                while (IconCache.Count > IconLimit || _cachedPixels > PixelBudget)
                {
                    IconCache.Remove(Recency.Last.Value, out var old);
                    Recency.RemoveLast();
                    _cachedPixels -= Pixels(old.Image);
                }
            }
        }
        private static readonly ConcurrentDictionary<string, (string Target, bool HasArguments)> LinkCache = new(StringComparer.OrdinalIgnoreCase);

        // ---------- names & shortcuts ----------

        public static string DisplayName(string path)
        {
            if (Targets.IsStore(path)) return Targets.StoreName(path) ?? "App";
            if (Targets.IsWeb(path)) return Targets.WebName(path);
            try
            {
                string target = ResolveTarget(path);
                if (File.Exists(target))
                {
                    var info = FileVersionInfo.GetVersionInfo(target);
                    if (!string.IsNullOrWhiteSpace(info.FileDescription) && info.FileDescription.Length <= 40 &&
                        Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                        return info.FileDescription.Trim();
                }
            }
            catch { }
            return Path.GetFileNameWithoutExtension(path);
        }

        /// <summary>For a .lnk returns the target exe; otherwise the path itself.</summary>
        public static string ResolveTarget(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
            if (LinkCache.TryGetValue(path, out var known)) return known.Target;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                dynamic shell = Activator.CreateInstance(t);
                dynamic link = shell.CreateShortcut(path);
                string target = link.TargetPath as string;
                bool hasArguments = !string.IsNullOrWhiteSpace(link.Arguments as string);
                Marshal.FinalReleaseComObject(link);
                Marshal.FinalReleaseComObject(shell);
                if (string.IsNullOrEmpty(target)) return path;   // not cached: right after boot this can fail, so try again later
                LinkCache[path] = (target, hasArguments);
                return target;
            }
            catch { return path; }
        }

        // ---------- icons ----------

        // Shell icon calls need a single-threaded (STA) COM thread; on thread-pool threads Windows can hand back
        // the blank "paper" document icon. All icon work runs on this dedicated STA thread instead.
        private static readonly System.Collections.Concurrent.BlockingCollection<(string path, bool large, System.Threading.Tasks.TaskCompletionSource<ImageSource> tcs)> IconQueue = new();
        private static int _genericIndex = -2;

        private static readonly Lazy<ImageSource> PredecessorMark = new(() =>
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                // Keep the same transparent margins at every size and DPI.
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 144, 144));
                dc.DrawGeometry(Brushes.White, null, Geometry.Parse("F0 " + PredecessorIcon.Emblem));
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        });

        private static ImageSource VectorIcon(string path)
        {
            try
            {
                if (PredecessorIcon.Matches(path) ||
                    (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) &&
                     PredecessorIcon.Matches(ResolveTarget(path))))
                    return PredecessorMark.Value;
            }
            catch (Exception ex) { Log.Error("Vector icon", ex); }
            return null;
        }

        static AppCatalog()
        {
            var t = new System.Threading.Thread(() =>
            {
                foreach (var job in IconQueue.GetConsumingEnumerable())
                {
                    ImageSource img = null;
                    try { img = VectorIcon(job.path) ?? (job.large ? LoadLarge(job.path) : LoadIconBest(job.path)); } catch (Exception ex) { Log.Error("Icon worker", ex); }
                    job.tcs.TrySetResult(img);
                }
            }) { IsBackground = true, Name = "IconLoader" };
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.Start();
        }

        public static ImageSource GetIcon(string path) => GetIcon(path, false);

        public static ImageSource GetIcon(string path, bool large)
        {
            string key = large ? "\0large:" + path : path;
            if (string.IsNullOrEmpty(path)) return null;
            lock (IconGate)
            {
                if (IconCache.TryGetValue(key, out var cached))
                {
                    Recency.Remove(cached.Node);
                    Recency.AddFirst(cached.Node);
                    return cached.Image;
                }
            }
            if (Targets.IsSpecial(path))
            {
                // Store apps: the app's own logo. Websites: the site's icon, or your browser's icon until that loads.
                var special = Targets.IsStore(path) ? Targets.StoreIcon(path) : Targets.WebIcon(path);
                if (special != null)
                {
                    if (large && special is BitmapSource bmp) special = Enhance(bmp);
                    Remember(key, special);
                    return special;
                }
                return Targets.IsWeb(path) ? GetIcon(BrowserIconPath(), large) : null;
            }
            var tcs = new System.Threading.Tasks.TaskCompletionSource<ImageSource>();
            // Cache the icon whenever it arrives, even if this caller stopped waiting (the shell is slow right after boot).
            tcs.Task.ContinueWith(t => { if (t.Result != null) Remember(key, t.Result); });
            IconQueue.Add((path, large, tcs));
            return tcs.Task.Wait(8000) ? tcs.Task.Result : null; // failures aren't cached, so they get retried
        }

        /// <summary>A stand-in .html file whose icon is the default browser's.</summary>
        private static string BrowserIconPath()
        {
            string f = Path.Combine(Path.GetTempPath(), "SpectraDock-browser.html");
            try { if (!File.Exists(f)) File.WriteAllText(f, ""); } catch { }
            return f;
        }

        /// <summary>Whether a dock entry still points at something: a file, a folder, a Store app or a website.</summary>
        public static bool Exists(string path) =>
            Targets.IsSpecial(path) || (!string.IsNullOrEmpty(path) && (File.Exists(path) || Directory.Exists(path)));

        /// <summary>Forgets cached icons (used when Explorer restarts and its icon cache is rebuilt).</summary>
        public static void ClearIconCache() { lock (IconGate) { IconCache.Clear(); Recency.Clear(); _cachedPixels = 0; } LinkCache.Clear(); _genericIndex = -2; }

        // Keep the small-icon path inexpensive. Enlarged tiles ask for native artwork
        // on the same STA worker and cache it separately from the small shell image.
        private static BitmapSource ShortcutArtwork(string path)
        {
            // Steam .url shortcuts often point directly to a multi-size ICO.
            // Read only local icon files and never launch the shortcut.
            if (!path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\")) return null;
            try
            {
                if (new FileInfo(path).Length > 65536) return null;
                string icon = File.ReadLines(path).FirstOrDefault(line =>
                    line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))?.Substring(9).Trim().Trim('"');
                if (string.IsNullOrEmpty(icon) || !Path.IsPathFullyQualified(icon) || icon.StartsWith(@"\\") ||
                    !icon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) || new FileInfo(icon).Length > 4194304) return null;
                using var stream = File.OpenRead(icon);
                var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames.Where(x => x.PixelWidth == x.PixelHeight && x.PixelWidth <= 256)
                    .OrderByDescending(x => x.PixelWidth).ThenByDescending(x => x.Format.BitsPerPixel).FirstOrDefault();
                if (frame == null || IsBlank(frame)) return null;
                var copy = new WriteableBitmap(frame);
                copy.Freeze();
                return copy;
            }
            catch (Exception) { return null; } // Fall back to the Windows shell.
        }

        private static ImageSource LoadLarge(string path)
        {
            var ico = ShortcutArtwork(path);
            if (ico != null && ico.PixelWidth >= 192) return Enhance(ico);
            var big = LoadIcon(path, out bool generic, true) as BitmapSource;
            if (ico != null && (generic || big == null || ico.PixelWidth >= big.PixelWidth)) { big = ico; generic = false; }
            if (big != null && !generic && big.PixelWidth >= 96) return Enhance(big);
            var normal = LoadIconBest(path) as BitmapSource;
            var best = !generic && big != null && (normal == null || big.PixelWidth > normal.PixelWidth) ? big : normal;
            return best == null ? null : Enhance(best);
        }

        private static BitmapSource Enhance(BitmapSource source)
        {
            int size = source.PixelWidth;
            if (size > 256 || size != source.PixelHeight || size <= 0) return source;
            try
            {
                var data = new byte[size * size * 4];
                new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0).CopyPixels(data, size * 4, 0);
                // A 256 px shell bitmap can itself contain a blurred, upsampled logo.
                // Reconstruct only stencil-like marks, and leave detailed artwork alone.
                bool stencil = IconPixels.IsLightStencil(data);
                if (!stencil && size >= 160) return source;
                int target = stencil ? 320 : Math.Min(256, size * 4);
                var pixels = stencil ? IconPixels.RenderStencil(data, size, target)
                    : IconPixels.Enlarge(data, size, target);
                var output = BitmapSource.Create(target, target, 96, 96, PixelFormats.Pbgra32, null,
                    pixels, target * 4);
                output.Freeze();
                return output;
            }
            catch (Exception ex) { Log.Error("Icon scaling", ex); return source; }
        }

        private static BitmapSource TrimShellCanvas(BitmapSource src)
        {
            int size = src.PixelWidth;
            if (size != src.PixelHeight || size > 256) return Shrink(src);
            var pixels = new byte[size * size * 4];
            new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0).CopyPixels(pixels, size * 4, 0);
            var box = IconPixels.Artwork(pixels, size);
            if (box.Size == 0) return null;
            if (box.Size < size)
                src = new WriteableBitmap(new CroppedBitmap(src, new Int32Rect(box.X, box.Y, box.Size, box.Size)));
            src.Freeze();
            return src;
        }

        private static BitmapSource Shrink(BitmapSource src)
        {
            const int max = 128;
            BitmapSource result = src;
            if (src.PixelWidth > max)
            {
                double k = (double)max / src.PixelWidth;
                var scaled = new TransformedBitmap(src, new ScaleTransform(k, k));
                result = new WriteableBitmap(scaled); // a standalone copy, so the 256-pixel original can be freed
            }
            result.Freeze();
            return result;
        }

        /// <summary>True when every pixel is transparent: what the shell hands back before it has finished starting.</summary>
        private static bool IsBlank(BitmapSource src)
        {
            try
            {
                var conv = src.Format == PixelFormats.Bgra32 ? src : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight;
                var px = new byte[w * h * 4];
                conv.CopyPixels(px, w * 4, 0);
                for (int i = 3; i < px.Length; i += 4) if (px[i] > 8) return false;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Tries the path, then a shortcut's target, then the exe's embedded icon; skips the blank document icon.</summary>
        private static ImageSource LoadIconBest(string path)
        {
            var img = LoadIcon(path, out bool generic);
            if (img != null && !generic) return img;

            string target = ResolveTarget(path);
            if (!string.IsNullOrEmpty(target) && !target.Equals(path, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            {
                var t = LoadIcon(target, out bool g2);
                if (t != null && !g2) return t;
            }

            string exe = File.Exists(target) ? target : path;
            if (File.Exists(exe))
            {
                try
                {
                    using var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                    if (ico != null)
                    {
                        var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        if (!IsBlank(src)) return Shrink(src);
                    }
                }
                catch { }
            }
            return generic ? null : img;
        }

        /// <summary>Key that identifies the same app reached through different paths (a shortcut and its exe, say).</summary>
        public static string AppKey(string path)
        {
            if (Targets.IsSpecial(path)) return path.ToLowerInvariant();
            string t = ResolveTarget(path);
            if (string.IsNullOrEmpty(t)) t = path;
            try { t = Path.GetFullPath(Environment.ExpandEnvironmentVariables(t)); } catch { }
            return t.ToLowerInvariant();
        }

        /// <summary>Installers, uninstallers and firmware updaters: launched once, not apps you want pinned in Top used.</summary>
        public static bool IsOneOffTool(string path)
        {
            string n = Path.GetFileNameWithoutExtension(ResolveTarget(path) ?? path).ToLowerInvariant();
            return n.Contains("setup") || n.Contains("uninst") || n.Contains("installer") || n.Contains("firmware update");
        }

        private static int GenericIndex()
        {
            if (_genericIndex != -2) return _genericIndex;
            var info = new Native.SHFILEINFO();
            const uint SHGFI_USEFILEATTRIBUTES = 0x10;
            IntPtr r = Native.SHGetFileInfo("x.nexusdock-unknown", 0x80, ref info, (uint)Marshal.SizeOf(info), Native.SHGFI_SYSICONINDEX | SHGFI_USEFILEATTRIBUTES);
            int idx = r == IntPtr.Zero ? -1 : info.iIcon;
            if (idx >= 0) _genericIndex = idx; // only remember a real answer; at boot this can fail
            return idx;
        }

        private static ImageSource LoadIcon(string path, out bool generic, bool large = false)
        {
            generic = false;
            try
            {
                var info = new Native.SHFILEINFO();
                IntPtr r = Native.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), Native.SHGFI_SYSICONINDEX);
                if (r == IntPtr.Zero) return null;
                generic = info.iIcon == GenericIndex();
                Guid iidImageList = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
                int list = large ? Native.SHIL_JUMBO : Native.SHIL_EXTRALARGE;
                if (Native.SHGetImageList(list, ref iidImageList, out IntPtr himl) != 0 || himl == IntPtr.Zero)
                    return null;
                try
                {
                    IntPtr hIcon = Native.ImageList_GetIcon(himl, info.iIcon, 1 /* ILD_TRANSPARENT */);
                    if (hIcon == IntPtr.Zero) return null;
                    try
                    {
                        var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        if (large) return TrimShellCanvas(src);
                        return IsBlank(src) ? null : Shrink(src);
                    }
                    finally { Native.DestroyIcon(hIcon); }
                }
                finally { Marshal.Release(himl); }
            }
            catch (Exception ex)
            {
                Log.Error("Icon load failed for " + path, ex);
                return null;
            }
        }

        // ---------- running apps & windows ----------

        /// <summary>Lower-cased exe paths of every process we can see.</summary>
        public static HashSet<string> RunningExePaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string path = Native.GetProcessPath((uint)p.Id);
                    if (path != null) set.Add(path);
                }
                catch { }
                finally { p.Dispose(); }
            }
            return set;
        }

        /// <summary>Brings an existing top-level window of the exe to the front. Returns false if none.</summary>
        public static bool FocusExisting(string exePath)
        {
            if (Targets.IsSpecial(exePath)) return false;
            IntPtr found = IntPtr.Zero;
            var pathCache = new Dictionary<uint, string>();
            Native.EnumWindows((h, l) =>
            {
                if (!Native.IsWindowVisible(h) || Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return true;
                if (Native.GetWindowTextLength(h) == 0) return true;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
                Native.GetWindowThreadProcessId(h, out uint pid);
                if (!pathCache.TryGetValue(pid, out string path))
                    pathCache[pid] = path = Native.GetProcessPath(pid);
                if (path != null && path.Equals(exePath, StringComparison.OrdinalIgnoreCase))
                {
                    found = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (found == IntPtr.Zero) return false;
            if (Native.IsIconic(found)) Native.ShowWindow(found, Native.SW_RESTORE);
            Native.SetForegroundWindow(found);
            return true;
        }

        // Two installed web apps can share a browser executable. A shortcut with
        // arguments must be activated through its own shell entry.
        public static bool FocusPlainApp(string path, string args)
        {
            if (Targets.IsSpecial(path) || !string.IsNullOrWhiteSpace(args)) return false;
            string target = ResolveTarget(path);
            if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            if (LinkCache.TryGetValue(path, out var link) && link.HasArguments) return false;
            return FocusExisting(target);
        }

        // ---------- launching ----------

        public static void Launch(string path, string args = "", string fileToOpen = null) =>
            TryLaunch(path, args, fileToOpen);

        public static bool TryLaunch(string path, string args = "", string fileToOpen = null, bool openAsApp = false, string browser = Bookmarks.Default, string primaryBrowser = Bookmarks.Auto)
        {
            try
            {
                if (Targets.IsStore(path))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
                    return true;
                }
                if (Targets.IsWeb(path))
                {
                    var browsers = !openAsApp && browser == Bookmarks.Default
                        ? new Dictionary<string,string>() : Bookmarks.Installed();
                    using var process = Process.Start(Bookmarks.Request(path, browser, primaryBrowser, openAsApp, browsers));
                    return true;
                }
                string target = ResolveTarget(path);
                var psi = new ProcessStartInfo(fileToOpen != null ? target : path) { UseShellExecute = true };
                if (fileToOpen != null) psi.Arguments = Quote(fileToOpen);
                else if (!string.IsNullOrWhiteSpace(args)) psi.Arguments = args;
                string dir = SafeDir(target);
                if (dir != null) psi.WorkingDirectory = dir;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                if (Targets.IsWeb(path))
                {
                    MessageBox.Show("Could not open this bookmark. " + ex.Message, "SpectraDock",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
                Log.Error("Launch failed: " + path, ex);
                MessageBox.Show("Couldn't open " + Path.GetFileName(path) + ".\n\n" + ex.Message, "SpectraDock",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        public static void OpenFileLocation(string path)
        {
            if (Targets.IsSpecial(path)) return;
            string target = ResolveTarget(path);
            if (File.Exists(target))
                Process.Start(new ProcessStartInfo("explorer.exe", "/select," + Quote(target)) { UseShellExecute = true });
        }

        public static string Quote(string s) => s.Contains(' ') && !s.StartsWith("\"") ? "\"" + s + "\"" : s;

        private static string SafeDir(string path)
        {
            try { string d = Path.GetDirectoryName(path); return Directory.Exists(d) ? d : null; }
            catch { return null; }
        }

        // ---------- usage seeding (Windows' own launch counts) ----------

        private static readonly HashSet<string> SeedIgnore = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer.exe", "rundll32.exe", "mmc.exe", "cmd.exe", "conhost.exe", "control.exe", "SystemSettings.exe",
            "Taskmgr.exe", "msiexec.exe", "setup.exe", "install.exe", "unins000.exe", "Update.exe", "NexusDock.exe", "SpectraDock.exe",
            "dllhost.exe", "regedit.exe", "notepad.exe", "consent.exe", "ApplicationFrameHost.exe"
        };

        public static Dictionary<string, int> ReadUserAssist()
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count");
                if (key == null) return result;
                foreach (string raw in key.GetValueNames())
                {
                    string name = Rot13(raw);
                    if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    string path = ExpandKnownFolder(name);
                    if (path == null || !File.Exists(path)) continue;
                    if (SeedIgnore.Contains(Path.GetFileName(path))) continue;
                    if (path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) continue;
                    if (key.GetValue(raw) is byte[] data && data.Length >= 8)
                    {
                        int count = BitConverter.ToInt32(data, 4);
                        if (count > 0) result[path] = result.TryGetValue(path, out int c) ? c + count : count;
                    }
                }
            }
            catch (Exception ex) { Log.Error("UserAssist read failed", ex); }
            return result;
        }

        private static string ExpandKnownFolder(string name)
        {
            if (name.StartsWith("{") && name.Length > 38 && name[37] == '}')
            {
                if (Guid.TryParse(name.Substring(0, 38), out Guid g))
                {
                    string root = Native.KnownFolder(g);
                    if (root == null) return null;
                    return Path.Combine(root, name.Substring(39));
                }
                return null;
            }
            return Path.IsPathRooted(name) ? name : null;
        }

        private static string Rot13(string s)
        {
            var c = s.ToCharArray();
            for (int i = 0; i < c.Length; i++)
            {
                char ch = c[i];
                if (ch >= 'a' && ch <= 'z') c[i] = (char)('a' + (ch - 'a' + 13) % 26);
                else if (ch >= 'A' && ch <= 'Z') c[i] = (char)('A' + (ch - 'A' + 13) % 26);
            }
            return new string(c);
        }

        // ---------- recent files per app ----------

        private static readonly ConcurrentDictionary<string, string> AssocCache = new(StringComparer.OrdinalIgnoreCase);

        public static List<string> RecentFilesFor(string appPath, int max = 6)
        {
            var list = new List<string>();
            try
            {
                string exe = ResolveTarget(appPath);
                string recent = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
                var links = new DirectoryInfo(recent).GetFiles("*.lnk")
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(120);
                foreach (var link in links)
                {
                    string target = ResolveTarget(link.FullName);
                    if (target == link.FullName || !File.Exists(target)) continue;
                    string ext = Path.GetExtension(target);
                    if (string.IsNullOrEmpty(ext)) continue;
                    string handler = AssocCache.GetOrAdd(ext, e => Native.AssociatedExe(e) ?? "");
                    if (handler.Equals(exe, StringComparison.OrdinalIgnoreCase) && !list.Contains(target, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(target);
                        if (list.Count >= max) break;
                    }
                }
            }
            catch (Exception ex) { Log.Error("Recent files", ex); }
            return list;
        }
    }
}
