using Box = System.Drawing.Rectangle;
using NexusDock.Models;
using NexusDock.Services;

var source = Settings.CreateDefault();
source.PrimaryColor = "#DA8234";
source.DockStyle = "Frosted";
source.ZoneRings = true;
source.Vertical = true;
source.LiveDockIconSize = 96;
source.MainGaugeSize = 54;
source.PopoutIconScale = 125;
source.MatchPinnedIconSize = true;
source.DockScale = 1.3;
source.DockMonitor = "private-monitor";
source.LaunchCounts["private-path"] = 2;
source.Lists[0].Apps.Add(new AppEntry { Args = "private-argument" });
source.HiddenModules.Add("tools");
source.Panels.Add(new PanelLayout { IsMain = true, Modules = ModuleIds.All.Except(new[] {"media","tools"}).Reverse().ToList() });
source.Panels.Add(new PanelLayout { Modules = new() { "media" }, X = -100, Scale = 1.7, Vertical = true });
void Check(bool ok) { if (!ok) throw new Exception("Preset assertion failed"); }
{
    var deskArea = new Box(0,0,1920,1080);
    var leftDock = new Box(0,100,96,800);
    var bottomPanel = new Box(0,980,1200,100);
    var appBox = new Box(24,200,800,820);
    Check(NudgePlan.Place(appBox,deskArea,new[] {leftDock}) == new Box(96,200,800,820));
    Check(NudgePlan.Place(appBox,deskArea,new[] {bottomPanel}) == new Box(24,160,800,820));
    Check(NudgePlan.Place(appBox,deskArea,new[] {bottomPanel,leftDock}) == new Box(96,160,800,820));
    Check(NudgePlan.Place(deskArea,deskArea,new[] {leftDock}) == deskArea);
    Check(NudgePlan.Place(appBox,deskArea,Array.Empty<Box>()) == appBox);
    var secondary = new Box(-1920,0,1920,1080);
    var otherApp = new Box(-820,100,800,500);
    Check(NudgePlan.Place(otherApp,secondary,new[] {new Box(-100,0,100,1080)}) == new Box(-900,100,800,500));
    Check(NudgePlan.Place(otherApp,secondary,new[] {leftDock}) == otherApp);
    Check(NudgePlan.Excluded("Code.exe, opera; Game","code") && !NudgePlan.Excluded("Code.exe","cod"));
    // A small overlap with the dock: the window slides just clear.
    Check(NudgePlan.Resolve(appBox,deskArea,new[] {leftDock}) == new Box(96,200,800,820));
    // A tall window just touching a bottom panel is trimmed a few pixels, not thrown across the screen.
    Check(NudgePlan.Resolve(new Box(300,0,1100,1400),new Box(0,0,1800,1440),new[] {new Box(224,1384,366,56)}) == new Box(300,0,1100,1384));
    // A window snapped beside a left dock is trimmed to the dock's edge.
    var snapped = new Box(0,0,960,1040);
    Check(NudgePlan.Resolve(snapped,new Box(0,0,1920,1040),new[] {new Box(0,0,104,1040)}) == new Box(104,0,856,1040));
    // Nothing fits: leave it alone.
    Check(NudgePlan.Resolve(new Box(0,0,300,1040),new Box(0,0,300,1040),new[] {new Box(0,0,200,1040)}) == new Box(0,0,300,1040));
    // Snap zones: the free area starts just past a left dock, and neighbouring zones meet exactly.
    var free = SnapLayouts.FreeArea(new Box(0,0,1920,1040), new Box(8,100,88,800), 0, 4);
    Check(free == new Box(100,0,1820,1040));
    Check(SnapLayouts.Zone(free,0,0) == new Box(100,0,910,1040) && SnapLayouts.Zone(free,0,1) == new Box(1010,0,910,1040));
    for (int l = 0; l < SnapLayouts.All.Length; l++)
        for (int z = 0; z < SnapLayouts.All[l].Length; z++) Check(free.Contains(SnapLayouts.Zone(free,l,z)));
    // Reserved Space (no dock to cut) uses the work area as is; a portrait screen turns columns into rows.
    Check(SnapLayouts.FreeArea(new Box(0,0,1920,1040), Box.Empty, 0, 4) == new Box(0,0,1920,1040));
    Check(SnapLayouts.Zone(new Box(0,0,1080,1920),0,1) == new Box(0,960,1080,960));
    // Gaps between neighbouring zones only, none at the outer edges; bottom panels are cut off the area.
    Check(SnapLayouts.Zone(free,0,0,4) == Box.FromLTRB(100,0,1008,1040) && SnapLayouts.Zone(free,0,1,4) == Box.FromLTRB(1012,0,1920,1040));
    Check(SnapLayouts.AvoidPanels(new Box(0,0,3440,1440), new[] { new Box(230,1391,353,49) }, 4) == Box.FromLTRB(0,0,3440,1387));
    Check(SnapLayouts.FitOversize(new Box(1720,0,1720,720), new Box(0,0,3440,1440), new System.Drawing.Size(1800,720)) == new Box(1640,0,1800,720));
    // Split left: two stacked zones on the left, one tall zone on the right (the mirror of split right).
    int splitLeft = 5;
    Check(SnapLayouts.Zone(free,splitLeft,0) == new Box(100,0,910,520) && SnapLayouts.Zone(free,splitLeft,1) == new Box(100,520,910,520)
        && SnapLayouts.Zone(free,splitLeft,2) == new Box(1010,0,910,1040));
    Check(Settings.CreateDefault().SwitchMode == "Smart Nudge");
}
Check(Settings.CreateDefault().DockStyle == "Spatial Dark");
foreach (string surface in DockSurfaces.Modern.Concat(new[] { "Glass", "Frosted", "Flat" }))
{
    var themed = Settings.CreateDefault();
    themed.DockStyle = surface;
    var restoredTheme = Settings.CreateDefault();
    DockPreset.Parse(DockPreset.Capture(themed, true, false).Encode()).Apply(restoredTheme);
    Check(restoredTheme.DockStyle == surface);
    Check(DockSurfaces.Effective(surface, false) == surface);
    Check(DockSurfaces.Effective(surface, true) == (surface is "Glass" or "Flat" ? "Frosted" : surface));
}
// Upgrading legacy groups should preserve their launch behavior and give each independent display settings.
var groups = System.Text.Json.JsonSerializer.Deserialize<List<AppList>>("""[{"Name":"Dev","LaunchAll":true},{"Name":"Gaming"}]""")!;
Check(groups[0].ShowTileNames && !groups[0].ShowLiveGauges && groups[0].LaunchAll);
groups[0].Name = "AI";
groups[0].ShowTileNames = false;
groups[0].ShowLiveGauges = true;
var restored = System.Text.Json.JsonSerializer.Deserialize<List<AppList>>(System.Text.Json.JsonSerializer.Serialize(groups))!;
Check(restored[0].Name == "AI" && !restored[0].ShowTileNames && restored[0].ShowLiveGauges);
Check(restored[1].Name == "Gaming" && restored[1].ShowTileNames && !restored[1].ShowLiveGauges);

foreach (var (theme, layout) in new[] { (true,false), (false,true), (true,true) })
{
    var preset = DockPreset.Capture(source,theme,layout);
    string data = preset.Encode();
    Check(!data.Contains("private-") && !data.Contains("Lists"));
    var local = new Settings { SignalRgbEnabled = true, DockMonitor = "local" };
    local.Panels.Add(new PanelLayout { IsMain = true, Modules = ModuleIds.All.ToList() });
    var before = DockPreset.Capture(local);
    DockPreset.Parse(data).Apply(local);
    Check(local.SignalRgbEnabled && local.DockMonitor == "local");
    Check(local.Vertical == layout && local.ZoneRings == theme);
    Check(local.MainGaugeSize == (layout ? 54 : 36));
    Check(local.PopoutIconScale == (layout ? 125 : 100));
    Check(local.LiveDockIconSize == (layout ? 96 : 24) && local.MatchPinnedIconSize == layout);
    Check(DockPreset.Capture(local,theme,layout).Encode() == data);
    local.Panels.Clear();
    Check(preset.Encode() == data);
    before.Apply(local);
    Check(DockPreset.Capture(local).Encode() == before.Encode());
}
var valid = DockPreset.Capture(source).Encode();
var legacy = System.Text.Json.Nodes.JsonNode.Parse(valid)!;
var oldLayout = legacy["Layout"]!.AsObject();
oldLayout.Remove("MainGaugeSize");
oldLayout.Remove("PopoutIconScale");
oldLayout.Remove("LiveDockIconSize");
oldLayout.Remove("MatchPinnedIconSize");
var previous = DockPreset.Parse(legacy.ToJsonString()).Layout;
Check(previous.MainGaugeSize == 36 && previous.PopoutIconScale == 100);
var gaugeSettings = new Settings { MainGaugeSize = 54 };
var gaugePanel = new PanelLayout { IsMain = true, Modules = new() { ModuleIds.Gauges } };
gaugeSettings.Panels.Add(gaugePanel);
Check(gaugeSettings.GaugeDiameter() == 54);
gaugePanel.IsMain = false;
Check(gaugeSettings.GaugeDiameter() == 36 && gaugeSettings.MainGaugeSize == 54);
gaugePanel.IsMain = true;
Check(gaugeSettings.GaugeDiameter() == 54);
gaugeSettings.MainGaugeSize = 90;
Check(gaugeSettings.GaugeDiameter() == 72);
gaugeSettings.MainGaugeSize = 0;
Check(gaugeSettings.GaugeDiameter() == 32);
Check(previous.LiveDockIconSize == 24 && !previous.MatchPinnedIconSize);
foreach (var bad in new[] { "{}", "null", "[]", valid.Replace("/1","/2"), valid.Replace("1.7","9.9"),
    valid.Replace("54,", "31,"), valid.Replace("54,", "73,"),
    valid.Replace("125,", "151,"), valid.Replace("125,", "49,"),
    valid.Replace("96,", "97,"), valid.Replace("96,", "23,"),
    valid.Replace("#DA8234","black"), valid.Replace("media","tools"), valid.Replace("media","unknown"),
    valid.Replace("Frosted","Invalid"), valid.Replace("1.3","0.1"), valid.Insert(1,"\"Lists\":[],") })
{
    try { DockPreset.Parse(bad); throw new Exception("Accepted invalid input"); }
    catch (InvalidDataException) {}
    catch (System.Text.Json.JsonException) {}
}
Console.WriteLine("Preset round trips, privacy, undo and invalid input checks passed.");

var global = new Settings();
var dev = groups[0];
Check(dev.HighlightPrimary && dev.UseGlobalIconScale && dev.EffectiveIconScale(global) == 100);
global.PopoutIconScale = 125;
dev.SetGlobalScaling(false, global);
Check(dev.ManualIconScale == 125);
dev.ManualIconScale = 75;
global.PopoutIconScale = 150;
Check(dev.EffectiveIconScale(global) == 75 && groups[1].EffectiveIconScale(global) == 150);
dev.SetGlobalScaling(true, global);
Check(dev.EffectiveIconScale(global) == 150);
var copy = System.Text.Json.JsonSerializer.Deserialize<AppList>(System.Text.Json.JsonSerializer.Serialize(dev))!;
copy.SetGlobalScaling(false, global);
Check(copy.EffectiveIconScale(global) == 75);
Check(PopoutLayout.BaseSize(0) == 24 && PopoutLayout.BaseSize(999) == 72);
for (int count = 0; count <= 50; count++)
{
    var group = new AppList();
    for (int i = 0; i < count; i++) group.Apps.Add(new AppEntry { Path = i.ToString() });
    group.PrimaryAppPath = (count - 1).ToString();
    var original = group.Apps.ToArray();
    foreach (bool highlight in new[] { true, false })
    {
        group.HighlightPrimary = highlight;
        for (int percent = 50; percent <= 150; percent++)
        {
            global.PopoutIconScale = percent;
            var plan = new PopoutLayout(group, global);
            var order = plan.DisplayOrder(group).ToArray();
            Check(order.Length == count && group.Apps.SequenceEqual(original));
            if (count > 0) Check(order[0] == (highlight ? original[^1] : original[0]));
            var occupied = new HashSet<(int,int)>();
            for (int i = 0; i < count; i++)
            {
                var c = plan.Cell(i);
                Check(c.Pixels == plan.Size * (highlight && i == 0 && count > 1 ? 2 : 1));
                for (int y = c.Row; y < c.Row + c.RowSpan; y++)
                    for (int x = c.Column; x < c.Column + c.ColumnSpan; x++)
                        Check(y < plan.Rows && x < plan.Columns && occupied.Add((y,x)));
            }
            if (highlight && count == 3)
            {
                Check(plan.Cell(0) == (0,0,2,2,2 * plan.Size));
                Check(plan.Cell(1) == (0,2,1,1,plan.Size));
                Check(plan.Cell(2) == (1,2,1,1,plan.Size));
            }
        }
    }
}
Console.WriteLine("Popout layout, scaling, ordering and inheritance checks passed.");

new NexusDock.Views.DockWindow().CheckScenes();
Console.WriteLine("LiveDock scene checks passed.");

const string site = "https://example.org/Dev/?q=a&b=c#docs";
Check(Bookmarks.FromText(site + "\r\nPage title") == site);
Check(Bookmarks.FromText("# note\n" + site + "\0") == site);
Check(Bookmarks.Address("example.org/path/", true) == "https://example.org/path/");
foreach (var invalid in new[] { "file:///C:/demo", "javascript:alert(1)", "http://user:pass@example.com", "not a URL", "https://example.org/\n--extra" })
    Check(Bookmarks.Address(invalid) == null);
string shortcut = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".url");
try
{
    File.WriteAllText(shortcut, "[InternetShortcut]\r\nURL=" + site);
    Check(Bookmarks.Shortcut(shortcut) == site);
    File.WriteAllText(shortcut, "[InternetShortcut]\nURL=steam://rungameid/123");
    Check(Bookmarks.IsGameShortcut(shortcut) && Bookmarks.Shortcut(shortcut) == null);
    Check(!PredecessorIcon.Matches(shortcut));
    File.WriteAllText(shortcut, "[InternetShortcut]\r\nURL=steam://rungameid/961200");
    Check(PredecessorIcon.Matches(shortcut));
    Check(PredecessorIcon.PreserveOriginal(shortcut, _ => throw new Exception("Unexpected shortcut lookup")));
    Check(PredecessorIcon.PreserveOriginal("Play.lnk", _ => "PredecessorClient-Win64-Shipping.exe"));
    Check(!PredecessorIcon.PreserveOriginal("Predecessor.url", _ => null));
    Check(!PredecessorIcon.PreserveOriginal("Another.lnk", _ => "Other.exe"));
    Check(!PredecessorIcon.PreserveOriginal("Missing.lnk", _ => null));
    Check(PredecessorIcon.Matches("steam://run/961200/"));
    Check(!PredecessorIcon.Matches("steam://rungameid/9612000"));
    Check(PredecessorIcon.Matches("PredecessorClient-Win64-Shipping.exe"));
    Check(!PredecessorIcon.Matches("PREDECESSOR.lnk"));
    Check(!PredecessorIcon.Matches("PredecessorTools.exe"));
}
finally { File.Delete(shortcut); }
var available = new Dictionary<string,string> { ["Edge"] = "msedge.exe", ["Chrome"] = "chrome.exe", ["Firefox"] = "firefox.exe" };
var appRequest = Bookmarks.Request(site, Bookmarks.Primary, "Chrome", true, available);
Check(appRequest.FileName == "chrome.exe" && appRequest.ArgumentList.Single() == "--app=" + site && !appRequest.UseShellExecute);
Bookmarks.Isolate(appRequest, "dev", site);
Check(appRequest.ArgumentList.Count(x => x.StartsWith("--user-data-dir=")) == 1);
Check(Bookmarks.Request(site, "Firefox", "Chrome", false, available).FileName == "firefox.exe");
Check(Bookmarks.Request(site, Bookmarks.Default, "Chrome", false, available).UseShellExecute);
Check(Bookmarks.Request(site, Bookmarks.Default, "Chrome", true, available).FileName == "chrome.exe");
try { Bookmarks.Request(site, "unknown.exe", "Chrome", false, available); throw new Exception("Unexpected browser executable"); }
catch (InvalidOperationException) {}
var web = new AppEntry { Path = site, OpenAsApp = true, Browser = Bookmarks.Primary, CloseWithPrimary = true };
var savedWeb = System.Text.Json.JsonSerializer.Deserialize<AppEntry>(System.Text.Json.JsonSerializer.Serialize(web));
Check(savedWeb.OpenAsApp && savedWeb.CloseWithPrimary && savedWeb.Browser == Bookmarks.Primary);
var legacyWeb = System.Text.Json.JsonSerializer.Deserialize<AppEntry>("{}");
Check(!legacyWeb.OpenAsApp && !legacyWeb.CloseWithPrimary && legacyWeb.Browser == Bookmarks.Default);
var watch = new Bookmarks.ExitWatch();
Check(!watch.ShouldClose(false, 0) && !watch.ShouldClose(false, 60000));
Check(!watch.ShouldClose(true, 62000) && !watch.ShouldClose(false, 64000));
Check(!watch.ShouldClose(true, 65000) && !watch.ShouldClose(false, 67000));
Check(!watch.ShouldClose(false, 69999) && watch.ShouldClose(false, 70000));
Console.WriteLine("Bookmark drop formats, browser routing, isolation, settings and primary exit checks passed.");

// High-resolution shell images may contain a much smaller image in one corner.
var canvas = new byte[256 * 256 * 4];
Check(IconPixels.Artwork(canvas, 256).Size == 0);
for (int y = 0; y < 48; y++)
    for (int x = 0; x < 48; x++) canvas[(y*256+x)*4+3] = 255;
Check(IconPixels.Artwork(canvas, 256) == (0,0,54));
canvas[^1] = 255;
Check(IconPixels.Artwork(canvas, 256) == (0,0,256));
var flatImage = Enumerable.Repeat(new byte[] { 8, 65, 90, 128 }, 16).SelectMany(x => x).ToArray();
var enlarged = IconPixels.Enlarge(flatImage, 4, 16);
Check(enlarged.Length == 16*16*4 && enlarged.Select((v,i) => v == flatImage[i%4]).All(x => x));
var edge = IconPixels.Enlarge(new byte[] { 0,0,0,0, 255,255,255,255, 0,0,0,0, 255,255,255,255 }, 2, 8);
Check(edge[3] == 0 && edge[^1] == 255 && edge.Any(x => x > 0 && x < 255));
Check(edge.Select((v,i) => v == edge[(i/4)*4+3]).All(x => x));
Console.WriteLine("Icon transparency, sizing, padding and resampling checks passed.");

// A light emblem with an already blurred edge, including a faux high-res shell image.
foreach (int side in new[] { 32, 48, 256 })
{
    byte[] mark = new byte[side * side * 4];
    for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            int alpha = Math.Clamp((x - side/2) * 40 + 128, 0, 255);
            Array.Fill(mark, (byte)alpha, (x + y*side)*4, 4);
        }
    Check(IconPixels.IsLightStencil(mark));
    var crisp = IconPixels.RenderStencil(mark, side, 320);
    var soft = IconPixels.Enlarge(mark, side, 320);
    int Fringe(byte[] img) => img.Count(v => v > 35 && v < 220);
    Check(Fringe(crisp) < Fringe(soft));
    Check(crisp[0] == 0 && crisp[^1] == 255);
    Check(crisp.Select((v,i) => v <= crisp[(i/4)*4+3]).All(v => v));
    for (int i = 0; i < mark.Length; i += 4) mark[i] = 0;
    Check(!IconPixels.IsLightStencil(mark));
}
Check(!IconPixels.IsLightStencil(Enumerable.Repeat((byte)255, 32*32*4).ToArray()));
Console.WriteLine("Icon edge and full-color exclusion checks passed.");

{
    var defaults = new Settings();
    Check(defaults.EnhanceIcons && defaults.TraceIcons && defaults.IconChoices.Count==0);
    const int side=24;
    var ring=new byte[side*side*4];
    for (int y=2;y<22;y++)
    for (int x=2;x<22;x++)
    {
        if (x>=8 && x<16 && y>=8 && y<16) continue;
        int i=(y*side+x)*4;
        ring[i]=200; ring[i+1]=120; ring[i+2]=30; ring[i+3]=255;
    }
    Check(IconQuality.Ink(ring,out var rgb) && rgb.R==30 && rgb.G==120 && rgb.B==200);
    var outlines=IconQuality.Trace(ring,side);
    Check(outlines.Count==2 && outlines.Sum(loop=>loop.Count)==112);
    Check(outlines.SelectMany(loop=>loop).All(pt=>pt.X>=2 && pt.Y>=2 && pt.X<=22 && pt.Y<=22));
    ring[(side*3+4)*4]=0;
    Check(!IconQuality.Ink(ring,out _));
    Check(!IconQuality.Ink(new byte[side*side*4],out _));
    var up=IconPixels.Enlarge(ring,side,96);
    Check(IconQuality.Sharpen(up,96,0).SequenceEqual(up));
    var enhanced=IconQuality.Sharpen(up,96,100);
    Check(!enhanced.SequenceEqual(up));
    Check(enhanced.Select((v,i)=>v<=enhanced[i/4*4+3]).All(value=>value));
    var solid=Enumerable.Repeat((byte)255,side*side*4).ToArray();
    Check(!IconQuality.Ink(solid,out _));
    Check(IconQuality.Sharpen(solid,side,100).SequenceEqual(solid));
    defaults.IconChoices["game.exe"]="";
    var roundTripIcons=System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(defaults));
    Check(roundTripIcons.IconChoices["game.exe"]=="");
}
Console.WriteLine("Automatic tracing, holes, color, strength, transparency and icon preference checks passed.");

{
    var dock = Settings.CreateDefault();
    var gaming = dock.Lists[0];
    var icon = new AppEntry { Name="Game", Path="game.exe", Args="--start" };
    var bookmark = new AppEntry { Name="Chat", Path=site, Browser=Bookmarks.Primary, OpenAsApp=true };
    gaming.Apps.Add(icon);
    gaming.Apps.Add(bookmark);
    dock.ActiveList = gaming.Id;
    var mini = dock.CreateMiniDock(icon);
    Check(dock.Lists.Count == 3 && gaming.Apps.Count == 2 && dock.ActiveList == gaming.Id);
    Check(gaming.AutoContext && !mini.AutoContext && !dock.Lists.Contains(mini));
    Check(mini.Primary() != icon && mini.Primary().Args=="--start" && mini.Primary().MiniDock == null);
    Check(dock.CreateMiniDock(icon) == mini && dock.CreateMiniDock(mini.Primary()) == null);
    var webMini = dock.CreateMiniDock(bookmark);
    Check(webMini.Primary().OpenAsApp && webMini.Primary().Browser == Bookmarks.Primary);
    Check(dock.AllGroups().Count()==5);
    var savedDock=System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(dock));
    Check(savedDock.Lists.Count==3 && savedDock.Lists[0].Apps[1].MiniDock.Id==webMini.Id);
    icon.MiniDock=null;
    gaming.LaunchAll=true;
    var migrated=dock.CreateMiniDock(icon,gaming);
    Check(migrated.Id!=gaming.Id && migrated.LaunchAll && migrated.Apps.Count==2);
    Check(migrated.Apps.All(a=>a.MiniDock==null));
    migrated.Apps.Clear();
    Check(gaming.Apps.Count==2 && bookmark.MiniDock==webMini);
    Check(dock.CreateMiniDock(new AppEntry { Path=icon.Path })==null);
}
Console.WriteLine("Independent app and bookmark mini docks, list copying and persistence passed.");

{
    var prefs = Settings.CreateDefault();
    Check(prefs.AnimateMiniDockGifs);
    var firstLauncher = new AppEntry { Path = "shared.exe", Name = "Shared" };
    var secondLauncher = new AppEntry { Path = firstLauncher.Path, Name = "Shared" };
    prefs.Lists[0].Apps.Add(firstLauncher);
    prefs.Lists[1].Apps.Add(secondLauncher);
    var firstPanel = prefs.CreateMiniDock(firstLauncher);
    var secondPanel = prefs.CreateMiniDock(secondLauncher);
    firstPanel.LauncherIconPath = "gaming.gif";
    secondPanel.LauncherIconPath = "work.png";
    prefs.AnimateMiniDockGifs = false;
    var loadedPrefs = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(prefs));
    var loadedFirst = loadedPrefs.Lists[0].Apps[0].MiniDock;
    var loadedSecond = loadedPrefs.Lists[1].Apps[0].MiniDock;
    Check(!loadedPrefs.AnimateMiniDockGifs && loadedFirst.LauncherIconPath=="gaming.gif");
    Check(loadedSecond.LauncherIconPath=="work.png" && loadedPrefs.IconChoices.Count==0);
    loadedFirst.LauncherIconPath = "";
    Check(loadedSecond.LauncherIconPath=="work.png" && loadedFirst.Primary().Path=="shared.exe");
    Check(System.Text.Json.JsonSerializer.Deserialize<AppList>("{}").LauncherIconPath=="");
}
Console.WriteLine("Independent mini dock icon settings and backward-compatible defaults passed.");

// Lossless 2x2 WebP fixtures, a half-transparent red square and a red/blue loop.
{
    const string transparentWebp = "UklGRhwAAABXRUJQVlA4TA8AAAAvAUAAEAcQ/Y8CBiKi/wEA";
    const string animatedWebp = "UklGRoQAAABXRUJQVlA4WAoAAAACAAAAAQAAAQAAQU5JTQYAAAD/////AABBTk1GKAAAAAAAAAAAAAEAAAEAACgAAAJWUDhMDwAAAC8BQAAABxD9j/4HIqL/AQBBTk1GKAAAAAAAAAAAAAEAAAEAAHgAAABWUDhMDwAAAC8BQAAABxDR//4HIqL/AQA=";
    WebpIcon.Artwork DecodeWebp(string payload, bool play)
    {
        using var stream = new MemoryStream(Convert.FromBase64String(payload));
        return WebpIcon.Decode(stream, play);
    }
    var alphaWebp = DecodeWebp(transparentWebp, true);
    Check(alphaWebp.Width == 2 && alphaWebp.Height == 2 && alphaWebp.Pixels.Length == 1);
    Check(alphaWebp.Pixels[0].Take(4).SequenceEqual(new byte[] { 0, 0, 128, 128 }));
    var loopWebp = DecodeWebp(animatedWebp, true);
    Check(loopWebp.Pixels.Length == 2 && loopWebp.Delays.SequenceEqual(new[] { 67, 120 }));
    Check(loopWebp.Pixels[0][2] == 255 && loopWebp.Pixels[1][0] == 255 && loopWebp.Pixels[1][2] == 0);
    var stillWebp = DecodeWebp(animatedWebp, false);
    Check(stillWebp.Pixels.Length == 1 && stillWebp.Pixels[0].SequenceEqual(loopWebp.Pixels[0]));
    Check(IconCrop.Fit.Placement(400, 200) == (0d, .25d, 1d, .5d));
    Check(IconCrop.Fill(200, 400).Placement(200, 400) == (0d, -.5d, 1d, 2d));
    Check(new IconCrop(2, -2, 3).Placement(400, 200) == (-1d, 0d, 2d, 1d));
    string cropDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    try
    {
        Directory.CreateDirectory(cropDir);
        string inputPath = Path.Combine(cropDir, "input.webp");
        File.WriteAllBytes(inputPath, Convert.FromBase64String(animatedWebp));
        var savedAnimation = IconCrop.Fit.Save(File.ReadAllBytes(inputPath), cropDir, true);
        Check(File.ReadAllBytes(inputPath).SequenceEqual(Convert.FromBase64String(animatedWebp)));
        File.Delete(inputPath);
        using var animatedInput = File.OpenRead(savedAnimation);
        var cropped = WebpIcon.Decode(animatedInput, true);
        Check(cropped.Pixels.Length == 2 && cropped.Delays.SequenceEqual(loopWebp.Delays));
        Check(cropped.Pixels[0][2]==255 && cropped.Pixels[1][0]==255 && cropped.Pixels[1][2]==0);
        var pngFile = IconCrop.Fit.Save(Convert.FromBase64String(transparentWebp), cropDir, true);
        Check(pngFile.EndsWith(".png") && pngFile != savedAnimation);
        using var pngInput = File.OpenRead(pngFile);
        Check(WebpIcon.Import(pngInput, false, null).Pixels[0][3] == 128);
        var staticCrop = IconCrop.Fit.Save(Convert.FromBase64String(animatedWebp), cropDir, false);
        Check(staticCrop.EndsWith(".png"));
        string themes = IconCrop.ThemeFolder(cropDir);
        Check(Directory.Exists(themes) && themes == Path.Combine(cropDir, "Themes", "Icons"));
        string fakeIcon = Path.Combine(themes, "fake.ico");
        File.Copy(pngFile, fakeIcon);
        Check(!IconCrop.IsIconFile(fakeIcon) && !IconCrop.IsIconFile(pngFile));
        File.WriteAllText(Path.Combine(cropDir, "ignore.tmp"), "partial");
        File.Copy(pngFile, Path.Combine(themes, "not-in-gallery.png"));
        var gallery = IconCrop.SavedFiles(cropDir);
        Check(gallery.Length == 3 && gallery.Contains(savedAnimation) && gallery.Contains(pngFile) && gallery.Contains(staticCrop));
    }
    finally { if (Directory.Exists(cropDir)) Directory.Delete(cropDir, true); }
    try { DecodeWebp("AAAA", true); Check(false); } catch (InvalidDataException) { }
}
Console.WriteLine("WebP transparency, animation, timing, static mode and invalid input passed.");

{
    var gamePrefs = System.Text.Json.JsonSerializer.Deserialize<Settings>("{}");
    Check(gamePrefs.GlobalIcons[AppIconRules.Game] == AppIconRules.Mist);
    using var bundled = AppIconRules.OpenMist();
    var mist = WebpIcon.Decode(bundled, true);
    Check(mist.Width==144 && mist.Height==144 && mist.Pixels.Length==48);
    Check(mist.Delays.Sum()==4000 && mist.Pixels.Sum(frame=>frame.Length) <= 4194304);
    Check(!mist.Pixels[0].SequenceEqual(mist.Pixels[15]));
    Check(mist.Pixels[0].Where((_, index) => index%4==3).Any(alpha=>alpha==0));
    var gameList = new AppList();
    var steamEntry = new AppEntry { Path="steam://rungameid/961200", LocalIcon="old.png" };
    var otherEntry = new AppEntry { Path="other.exe", LocalIcon="unrelated.png" };
    gamePrefs.Lists.Add(gameList);
    gameList.Apps.Add(steamEntry);
    gameList.Apps.Add(otherEntry);
    var gamePanel=gamePrefs.CreateMiniDock(steamEntry);
    gamePanel.LauncherIconPath="previous.webp";
    gamePrefs.IconChoices["Predecessor.exe"]="";
    string TargetOf(string path) => path=="game.lnk" ? "PredecessorClient-Win64-Shipping.exe" : path;
    Check(AppIconRules.Key("game.lnk", TargetOf)==AppIconRules.Game);
    Check(AppIconRules.Key("steam://rungameid/961200", TargetOf)==AppIconRules.Game);
    Check(AppIconRules.Key("steam://rungameid/9612000", TargetOf)!=AppIconRules.Game);
    AppIconRules.Apply(gamePrefs,AppIconRules.Game,"override.webp",TargetOf);
    Check(gamePrefs.GlobalIcons[AppIconRules.Game]=="override.webp" && steamEntry.LocalIcon==null);
    Check(gamePanel.Primary().LocalIcon==null && gamePanel.LauncherIconPath=="");
    Check(gamePrefs.IconChoices.Count==0 && otherEntry.LocalIcon=="unrelated.png");
    AppIconRules.Apply(gamePrefs,AppIconRules.Game,"",TargetOf);
    var afterRestart = System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(gamePrefs));
    Check(afterRestart.GlobalIcons[AppIconRules.Game]=="");
}
Console.WriteLine("Bundled Predecessor animation, global app overrides and restore passed.");

ProfileChecks.Run();

UpdateCenterChecks.Run();
DownloadChecks.Run();
if (OperatingSystem.IsWindows()) FullscreenChecks.Run();
Check(!Settings.CreateDefault().DockOnTop);
var oldLayer = System.Text.Json.JsonSerializer.Deserialize<Settings>("{\"DockOnTop\":true}")!;
Check(!oldLayer.DockOnTop);
oldLayer.DockOnTop = true;
Check(System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(oldLayer))!.DockOnTop);
Console.WriteLine("Desktop layer default and explicit pin persistence checks passed.");
