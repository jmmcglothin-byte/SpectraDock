using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;
using NexusDock.Models;

namespace NexusDock.Services
{
    public static partial class AppCatalog
    {
        private sealed class Profile
        {
            internal bool Enabled, Trace;
            internal int Strength;
            internal Dictionary<string,string> Global;
            internal readonly ConcurrentDictionary<string,string> Keys = new();
            internal readonly Dictionary<string,string> Choices = new(StringComparer.OrdinalIgnoreCase);
            internal readonly ConcurrentDictionary<string,Lazy<ImageSource>> Pending = new(StringComparer.OrdinalIgnoreCase);
        }
        private static volatile Profile current = new();
        internal static void ConfigureIcons(Settings s)
        {
            var next = new Profile { Enabled=s.EnhanceIcons, Trace=s.TraceIcons, Strength=Math.Clamp(s.IconStrength,0,100) };
            s.GlobalIcons ??= new();
            next.Global = new(s.GlobalIcons);
            s.IconChoices ??= new();
            foreach (var pair in s.IconChoices) next.Choices[pair.Key]=pair.Value ?? "";
            s.IconChoices=new Dictionary<string,string>(next.Choices,StringComparer.OrdinalIgnoreCase);
            current=next;
            lock (IconGate)
            {
                foreach (string key in IconCache.Keys.Where(k=>k.StartsWith("\0dock:",StringComparison.Ordinal)).ToArray())
                {
                    var item=IconCache[key];
                    _cachedPixels-=Pixels(item.Image);
                    Recency.Remove(item.Node);
                    IconCache.Remove(key);
                }
            }
        }

        // Called only from background dock loaders. Shell calls stay on the STA;
        // tracing and image processing cannot delay the small-icon shell queue.
        internal static ImageSource DockIcon(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var profile=current;
            string key="\0dock:"+path;
            lock (IconGate)
            {
                if (IconCache.TryGetValue(key,out var hit))
                {
                    Recency.Remove(hit.Node);
                    Recency.AddFirst(hit.Node);
                    return hit.Image;
                }
            }
            var job=profile.Pending.GetOrAdd(path,p=>new Lazy<ImageSource>(()=>
            {
                var image=MakeDockIcon(p,profile);
                lock (IconGate)
                    if (image!=null && profile==current) Remember(key,image);
                return image;
            }));
            try { return job.Value; }
            catch (Exception ex) { Log.Error("Dock artwork",ex); return GetIcon(path); }
            finally { profile.Pending.TryRemove(new KeyValuePair<string,Lazy<ImageSource>>(path,job)); }
        }

        internal static string IconTarget(string path)
        {
            ResolveTarget(path);
            return LinkCache.TryGetValue(path, out var link) ? link.IconIdentity : path;
        }

        internal static string GlobalKey(string path) => AppIconRules.Key(path, IconTarget);

        private static string Choice(string path, Profile profile)
        {
            if (profile.Choices.TryGetValue(path, out var file)) return file;
            if (profile.Global == null || profile.Global.Count == 0) return null;
            string key = profile.Keys.GetOrAdd(path, GlobalKey);
            return profile.Global.TryGetValue(key, out var global) ? global : null;
        }

        internal static string Choice(string path) => string.IsNullOrEmpty(path) ? null : Choice(path, current);

        internal static ImageSource EntryIcon(AppEntry entry)
        {
            if (entry.LocalIcon == null) return DockIcon(entry.Path);
            if (entry.LocalIcon.Length > 0)
            {
                try { return ReadArtwork(entry.LocalIcon); }
                catch (Exception ex) { Log.Error("Local icon unavailable", ex); }
            }
            return GetIcon(entry.Path, true);
        }

        private static ImageSource MakeDockIcon(string path,Profile profile)
        {
            if (Choice(path,profile) is string file)
            {
                if (file.Length==0) return GetIcon(path,true);
                try { return ReadArtwork(file); }
                catch (Exception ex) { Log.Error("Replacement icon unavailable",ex); }
            }
            // Same native source as Restore original, independent of the global
            // tracing toggle. Bypass both Steam cache substitution and filters.
            if (!profile.Enabled || (!Targets.IsSpecial(path) &&
                PredecessorIcon.PreserveOriginal(path, ResolveTarget)))
                return GetIcon(path,true);
            var raw=GetIcon(path,true);
            var bmp=raw as BitmapSource;
            if ((bmp?.PixelWidth ?? 0)<160 && path.EndsWith(".url",StringComparison.OrdinalIgnoreCase))
                bmp=SteamArtwork(path,bmp);
            if (bmp==null) return raw;
            try { return Enhance(bmp,profile); }
            catch (Exception ex) { Log.Error("Icon enhancement",ex); return bmp; }
        }

        private static ImageSource Enhance(BitmapSource source,Profile profile)
        {
            int n=source.PixelWidth;
            if (n!=source.PixelHeight || n<8 || n>=160) return source;
            var bytes=new byte[n*n*4];
            new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0).CopyPixels(bytes,n*4,0);
            if (profile.Trace && IconQuality.Ink(bytes,out var ink) && IconQuality.Trace(bytes,n) is { } loops)
            {
                var shape=new StreamGeometry { FillRule=FillRule.EvenOdd };
                using (var ctx=shape.Open())
                foreach (var loop in loops)
                {
                    Point At(int i) => new Point(loop[i].X,loop[i].Y);
                    Point Mid(int i) => Point.Add(At(i),(At((i+1)%loop.Count)-At(i))*.5);
                    ctx.BeginFigure(Mid(loop.Count-1),true,true);
                    for (int i=0;i<loop.Count;i++) ctx.QuadraticBezierTo(At(i),Mid(i),true,true);
                }
                return VectorImage(shape,new SolidColorBrush(Color.FromRgb(ink.R,ink.G,ink.B)),new Rect(0,0,n,n));
            }
            int side=Math.Min(256,n*4);
            string key=Convert.ToHexString(SHA256.HashData(bytes))+"-"+profile.Strength+".bgra";
            var pixels=ReadPixels(key,side);
            if (pixels==null)
            {
                var scaled=IconPixels.Enlarge(bytes,n,side);
                pixels=IconQuality.Sharpen(scaled,side,profile.Strength);
                if (current==profile) SavePixels(key,pixels);
            }
            var result=BitmapSource.Create(side,side,96,96,PixelFormats.Pbgra32,null,pixels,4*side);
            result.Freeze();
            return result;
        }

        private static DrawingImage VectorImage(Geometry shape,Brush ink,Rect bounds)
        {
            var drawing=new DrawingGroup();
            using (var dc=drawing.Open())
            {
                dc.DrawRectangle(Brushes.Transparent,null,bounds);
                dc.DrawGeometry(ink,null,shape);
            }
            var icon=new DrawingImage(drawing);
            icon.Freeze();
            return icon;
        }

        private static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SpectraDock","Enhanced-v1");
        private static readonly object DiskGate=new();
        private static byte[] ReadPixels(string key,int side)
        {
            try
            {
                var file=new FileInfo(Path.Combine(CacheDir,key));
                if (file.Exists && file.Length==side*side*4) return File.ReadAllBytes(file.FullName);
            }
            catch (Exception) { }
            return null;
        }
        private static void SavePixels(string key,byte[] data)
        {
            try
            {
                lock (DiskGate)
                {
                    var dir=Directory.CreateDirectory(CacheDir);
                    File.WriteAllBytes(Path.Combine(dir.FullName,key),data);
                    // At most 128 x 256 KiB. Keep original sources separate.
                    foreach (var old in dir.GetFiles("*.bgra").OrderByDescending(f=>f.LastWriteTimeUtc).Skip(128))
                        old.Delete();
                }
            }
            catch (Exception ex) { Log.Error("Icon cache write",ex); }
        }
        internal static void ClearEnhanced()
        {
            lock (DiskGate)
                if (Directory.Exists(CacheDir))
                    foreach (var file in Directory.EnumerateFiles(CacheDir,"*.bgra")) File.Delete(file);
        }

        private static BitmapSource SteamArtwork(string path,BitmapSource best)
        {
            try
            {
                if (path.StartsWith(@"\\") || new FileInfo(path).Length>65536) return best;
                string line=File.ReadLines(path).FirstOrDefault(s=>s.StartsWith("URL=",StringComparison.OrdinalIgnoreCase));
                if (line==null || !Uri.TryCreate(line.Substring(4).Trim(),UriKind.Absolute,out var uri) ||
                    uri.Scheme!="steam" || uri.Host is not ("launch" or "run" or "rungameid") ||
                    !uint.TryParse(uri.AbsolutePath.Trim('/'),out uint id)) return best;
                if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) is not string root) return best;
                string dir=Path.Combine(root,"appcache","librarycache"), name=id.ToString(CultureInfo.InvariantCulture);
                foreach (string ext in new[]{".png",".jpg"})
                foreach (string file in new[]{Path.Combine(dir,name+"_icon"+ext),Path.Combine(dir,name,"icon"+ext)})
                {
                    if (File.Exists(file) && ReadArtwork(file) is BitmapSource candidate &&
                        candidate.PixelWidth==candidate.PixelHeight && candidate.PixelWidth>(best?.PixelWidth ?? 0))
                        best=candidate;
                }
            }
            catch (Exception) { }
            return best;
        }

        internal static BitmapSource WebpFrame(WebpIcon.Artwork image, int index)
        {
            var frame = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Pbgra32,
                null, image.Pixels[index], image.Width * 4);
            frame.Freeze();
            return frame;
        }

        internal static ImageSource ReadArtwork(string file)
        {
            if (file == AppIconRules.Mist)
            {
                using var mist = AppIconRules.OpenMist();
                return WebpFrame(WebpIcon.Decode(mist, false), 0);
            }
            if (!Path.IsPathFullyQualified(file) || file.StartsWith(@"\\") || file.StartsWith("//") ||
                new FileInfo(file).Length>8388608) throw new InvalidDataException();
            using var stream=File.OpenRead(file);
            string ext=Path.GetExtension(file).ToLowerInvariant();
            if (ext==".webp") return WebpFrame(WebpIcon.Decode(stream, false), 0);
            if (ext==".svg") return ReadPaths(stream);
            if (ext is not (".ico" or ".png" or ".jpg" or ".jpeg")) throw new InvalidDataException();
            var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand);
            var frame=decoder.Frames.Where(f=>f.PixelWidth<=4096 && f.PixelHeight<=4096)
                .OrderByDescending(f=>f.PixelWidth).ThenByDescending(f=>f.Format.BitsPerPixel).First();
            BitmapSource src=frame;
            double ratio=512.0/Math.Max(frame.PixelHeight,frame.PixelWidth);
            if (ratio<1) src=new TransformedBitmap(frame,new ScaleTransform(ratio,ratio));
            var copy=new WriteableBitmap(src);
            copy.Freeze();
            if (IsBlank(copy)) throw new InvalidDataException();
            return copy;
        }

        // Only plain filled paths. Reject unsupported markup rather than fetching
        // references or silently dropping masks, transforms, gradients or strokes.
        private static ImageSource ReadPaths(Stream stream)
        {
            using var xml=XmlReader.Create(stream,new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,
                XmlResolver=null,MaxCharactersInDocument=131072 });
            var root=XElement.Load(xml);
            if (root.Name.LocalName!="svg" || !root.HasElements ||
                root.Attributes().Any(a=>!a.IsNamespaceDeclaration && a.Name.LocalName is not
                    ("viewBox" or "width" or "height" or "fill" or "fill-rule" or "version"))) throw new InvalidDataException();
            var box=Rect.Parse((string)root.Attribute("viewBox") ?? throw new InvalidDataException());
            if (!(box.Width>0 && box.Height>0 && box.Width<=65536 && box.Height<=65536)) throw new InvalidDataException();
            var group=new DrawingGroup { ClipGeometry=new RectangleGeometry(box) };
            using (var dc=group.Open())
            {
                dc.DrawRectangle(Brushes.Transparent,null,box);
                foreach (var path in root.Elements())
                {
                    if (path.Name.LocalName!="path" || path.HasElements ||
                        path.Attributes().Any(a=>a.Name.LocalName is not ("d" or "fill" or "fill-rule" or "id")))
                        throw new InvalidDataException();
                    string fill=(string)path.Attribute("fill") ?? (string)root.Attribute("fill") ?? "black";
                    if (!System.Text.RegularExpressions.Regex.IsMatch(fill,@"^(#[0-9a-fA-F]{3}|#[0-9a-fA-F]{6}|[a-zA-Z]+)$"))
                        throw new InvalidDataException();
                    var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(fill));
                    string rule=(string)path.Attribute("fill-rule") ?? (string)root.Attribute("fill-rule");
                    var geometry=Geometry.Parse((rule=="evenodd"?"F0 ":"F1 ")+(string)path.Attribute("d"));
                    if (geometry.IsEmpty()) throw new InvalidDataException();
                    dc.DrawGeometry(brush,null,geometry);
                }
            }
            var result=new DrawingImage(group);
            result.Freeze();
            return result;
        }
    }
}
