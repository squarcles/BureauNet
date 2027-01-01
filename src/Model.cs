using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;

namespace BureauNet
{
    public class Category
    {
        public string Id, Key, Glyph, Color;
        public string Name { get { return L.T(Key); } }
        public Category(string id, string name, string glyph, string color) { Id = id; Key = name; Glyph = glyph; Color = color; }
        public override string ToString() { return Name; }
    }

    public class DeskIcon
    {
        public string Id, Name, RealFile = "", Ext = "", Target = "", Args = "", Category, AutoCategory;
        public bool IsSystem, IsFolder, IsLink, IsUrl, Locked, IsPublic;
        public DateTime Date; public long Size;
        public ImageSource Image; public bool Colored; public double Hue, Sat, Lum;
        public POINT Pos;
        public bool IsLooseFile { get { return !IsSystem && !IsFolder && !IsLink && !IsUrl; } }
    }

    public class Zone
    {
        public string Title { get; set; } public string Color { get; set; }
        public int X { get; set; } public int Y { get; set; } public int W { get; set; } public int H { get; set; }
    }

    public class Snapshot
    {
        public string Name { get; set; }
        public DateTime Date { get; set; }
        public Dictionary<string, int[]> Icons { get; set; }
        public List<Zone> Zones { get; set; }
        public int IconSize { get; set; }
        public uint Flags { get; set; }
        public int[] Screen { get; set; }
        public Snapshot() { Icons = new Dictionary<string, int[]>(); Zones = new List<Zone>(); Screen = new int[4]; }
    }

    /// <summary>Motif dessiné par l'utilisateur. Points centrés sur l'écran, l'unité est la hauteur de l'écran.</summary>
    public class CustomShape
    {
        public string Id { get; set; } public string Name { get; set; } public double Aspect { get; set; }
        public List<List<double[]>> Strokes { get; set; }
        public CustomShape() { Strokes = new List<List<double[]>>(); Aspect = 16 / 9.0; }
    }

    public class MoveRecord { public string From { get; set; } public string To { get; set; } }

    public class Config
    {
        // Ranger
        public string Presentation { get; set; }   // simple, groups, zones
        public string Side { get; set; }           // left, right, top, bottom, center
        public string SortBy { get; set; }         // name, type, date, size, color
        public bool Descending { get; set; }
        public double Spacing { get; set; }
        public int TidyIconSize { get; set; }      // 0 = ne pas changer
        public List<string> CategoryOrder { get; set; }
        // Motifs
        public string Shape { get; set; }
        public string ShapeText { get; set; }
        public double ShapeSize { get; set; }
        public double ShapeRotation { get; set; }
        public double ShapeX { get; set; }         // décalage, en fraction de la largeur et de la hauteur de l'écran
        public double ShapeY { get; set; }
        public int ShapeMax { get; set; }          // 0 = toutes
        public string ShapeSort { get; set; }
        public int ShapeIconSize { get; set; }
        public bool ShapeHideNames { get; set; }
        public bool HideNames { get; set; }        // choix durable de l'utilisateur
        public bool BlankNames { get; set; }       // raccourcis renommés avec des caractères invisibles
        public bool BlankAll { get; set; }         // … ainsi que les dossiers et fichiers
        public List<MoveRecord> BlankFiles { get; set; } // archive : From = vrai nom, To = nom invisible
        public Dictionary<string, string> SystemNames { get; set; } // vrais noms de la Corbeille, de Ce PC…
        public bool? NamesHiddenNow { get; set; }  // ce que le bureau doit afficher en ce moment (un motif peut masquer les noms)
        public List<List<double[]>> Drawing { get; set; } // dessin unique des versions 1.0 et 1.1
        public List<CustomShape> Customs { get; set; }
        // Commun
        public string Screen { get; set; }
        public string LastMode { get; set; }       // tidy, shape
        public bool Animate { get; set; }
        public Dictionary<string, string> Overrides { get; set; }
        public List<string> Locked { get; set; }
        // Automatisation
        public bool AutoNew { get; set; }
        public bool AutoStart { get; set; }
        public bool AutoScreen { get; set; }
        public int AutoMinutes { get; set; }
        public DateTime LastAuto { get; set; }
        public bool Hotkeys { get; set; }
        public bool TrayOnClose { get; set; }
        public bool AutoUpdate { get; set; }
        public bool TrayHintShown { get; set; }
        public string Language { get; set; }       // system, fr, en
        public string Theme { get; set; }          // system, light, dark
        public string FileTarget { get; set; }     // folders, libraries
        // Données
        public List<Snapshot> Saved { get; set; }
        public List<Snapshot> History { get; set; }
        public List<Zone> Zones { get; set; }
        public List<MoveRecord> LastMoves { get; set; }

        public Config()
        {
            Presentation = "groups"; Side = "left"; SortBy = "name"; Spacing = 1; CategoryOrder = new List<string>();
            Shape = "heart"; ShapeText = "SALUT"; ShapeSize = 0.9; ShapeSort = "color"; ShapeHideNames = true; Drawing = new List<List<double[]>>(); Customs = new List<CustomShape>();
            Screen = ""; LastMode = "tidy"; Animate = true; AutoUpdate = true;
            Overrides = new Dictionary<string, string>(); Locked = new List<string>(); SystemNames = new Dictionary<string, string>(); BlankFiles = new List<MoveRecord>();
            Hotkeys = true; TrayOnClose = true; Theme = "system"; Language = "system"; FileTarget = "folders";
            Saved = new List<Snapshot>(); History = new List<Snapshot>(); Zones = new List<Zone>(); LastMoves = new List<MoveRecord>();
        }

        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BureauNet");
        static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        public static Config Load()
        {
            Config c = null;
            foreach (var f in new[] { FilePath, FilePath + ".bak" })
            {
                try
                {
                    if (File.Exists(f)) c = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Config>(File.ReadAllText(f));
                }
                catch (Exception) { }
                if (c != null) break;
            }
            if (c == null) c = new Config();
            // Un fichier modifié à la main peut contenir des valeurs nulles
            var def = new Config();
            foreach (var p in typeof(Config).GetProperties())
                if (p.CanWrite && p.GetValue(c, null) == null) p.SetValue(c, p.GetValue(def, null), null);
            foreach (var cat in Categories.All) if (!c.CategoryOrder.Contains(cat.Id)) c.CategoryOrder.Add(cat.Id);
            if (c.Drawing.Any(s => s.Count > 0))
            {
                var all = c.Drawing.SelectMany(s => s).ToList(); double x = (all.Min(p => p[0]) + all.Max(p => p[0])) / 2, y = (all.Min(p => p[1]) + all.Max(p => p[1])) / 2;
                var old = new CustomShape { Id = "custom:" + Guid.NewGuid().ToString("N"), Name = L.T("Mon dessin"), Strokes = c.Drawing.Where(s => s.Count > 0).Select(s => s.Select(p => new[] { p[0] - x, p[1] - y }).ToList()).ToList() };
                c.Customs.Add(old); if (c.Shape == "draw") c.Shape = old.Id; c.Drawing.Clear();
            }
            if (c.Shape == "draw") c.Shape = "heart";
            c.CategoryOrder.RemoveAll(id => Categories.All.All(x => x.Id != id));
            return c;
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(this), tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak"); else File.Move(tmp, FilePath);
        }
    }

    public static class Categories
    {
        public static readonly Category[] All =
        {
            new Category("system", "Windows", "\uE770", "#0078D4"),
            new Category("folders", "Dossiers", "\uE8B7", "#E3A21A"),
            new Category("internet", "Internet", "\uE774", "#1E9BD7"),
            new Category("social", "Discussion", "\uE8BD", "#6264A7"),
            new Category("games", "Jeux", "\uE7FC", "#C239B3"),
            new Category("office", "Bureautique", "\uE8A5", "#D83B01"),
            new Category("creative", "Création", "\uE790", "#E3008C"),
            new Category("media", "Musique et vidéo (applis)", "\uE8D6", "#E81123"),
            new Category("dev", "Développement", "\uE943", "#038387"),
            new Category("tools", "Outils", "\uE90F", "#567C73"),
            new Category("apps", "Autres applications", "\uE71D", "#4F6BED"),
            new Category("documents", "Documents", "\uE8A5", "#2B88D8"),
            new Category("images", "Images", "\uE8B9", "#8764B8"),
            new Category("videos", "Vidéos", "\uE714", "#B146C2"),
            new Category("music", "Musique", "\uE8D6", "#CA5010"),
            new Category("archives", "Archives", "\uE7B8", "#8E562E"),
            new Category("other", "Divers", "\uE7C3", "#7A7574")
        };

        public static Category Get(string id) { return All.FirstOrDefault(c => c.Id == id) ?? All[All.Length - 1]; }

        static readonly Dictionary<string, string> ByExt = new Dictionary<string, string>();
        static readonly List<KeyValuePair<string, Regex>> ByName = new List<KeyValuePair<string, Regex>>();
        static readonly string[] GamePaths = { @"\steamapps\", @"\epic games\", @"\riot games\", @"\gog galaxy\games", @"\gog games\", @"\ubisoft game launcher\games", @"\ea games\", @"\xboxgames\", @"\rockstar games\", @"\battle.net\", @"\games\", @"\jeux\" };

        static void Ext(string cat, string list) { foreach (var e in list.Split(' ')) ByExt["." + e] = cat; }
        static void Names(string cat, string list)
        {
            ByName.Add(new KeyValuePair<string, Regex>(cat, new Regex(@"(?<![a-z0-9])(" + list + @")(?![a-z])", RegexOptions.Compiled)));
        }

        static Categories()
        {
            Ext("documents", "pdf doc docx odt rtf txt md xls xlsx xlsm ods csv ppt pptx odp epub one xps pages numbers key");
            Ext("images", "jpg jpeg png gif bmp webp svg ico tif tiff heic avif psd ai raw cr2 nef xcf");
            Ext("videos", "mp4 mkv avi mov wmv webm flv m4v mpg mpeg ts");
            Ext("music", "mp3 wav flac ogg m4a aac wma opus mid midi flp");
            Ext("archives", "zip rar 7z tar gz bz2 xz iso cab img");
            Ext("dev", "py js html css cs cpp c h java json xml sql php rs go ps1 sh yml yaml ipynb sln");
            Ext("tools", "bat cmd reg msi");
            // L'ordre compte : la première règle qui correspond l'emporte.
            Names("social", @"discord( ptb| canary)?|whatsapp|telegram|signal|messenger|skype|zoom( workplace)?|(microsoft )?teams|slack|teamspeak|mumble|viber|guilded|element|thunderbird|mailbird");
            Names("dev", @"visual studio|vs ?code|code|cursor|windsurf|git|github( desktop)?|gitkraken|docker( desktop)?|python|pycharm|intellij|webstorm|phpstorm|rider|clion|android studio|eclipse|netbeans|sublime text|notepad\+\+|postman|insomnia|node\.?js|arduino|putty|winscp|filezilla|wamp|xampp|laragon|mysql|dbeaver|heidisql|terminal|powershell|unity( hub)?|unreal engine|godot|roblox studio|jupyter|anaconda|lm studio|ollama|claude|codex");
            Names("games", @"steam|epic games( launcher)?|gog galaxy|battle\.net|ubisoft connect|uplay|ea( app)?|origin|riot client|xbox|rockstar games launcher|minecraft|curseforge|modrinth( app)?|prism launcher|lunar client|badlion|roblox( player)?|fortnite|valorant|league of legends|counter-?strike|cs2|csgo|gta( v)?|grand theft auto|genshin impact|honkai|overwatch|hearthstone|world of warcraft|rocket league|apex legends|call of duty|warzone|elden ring|cyberpunk|the witcher|terraria|stardew valley|among us|fall guys|les sims|sims|euro truck|beamng|assetto corsa|forza|fivem|osu!?|geometry dash|faceit|retroarch|dolphin|pcsx2|rpcs3|yuzu|ryujinx|cemu|ppsspp|itch|playnite|heroic|jeux?|games?");
            Names("creative", @"photoshop|illustrator|indesign|lightroom|premiere( pro)?|after effects|adobe|gimp|krita|inkscape|blender|figma|canva|affinity|davinci resolve|capcut|filmora|shotcut|kdenlive|openshot|audacity|fl studio|ableton|reaper|cubase|obs( studio)?|streamlabs|paint( 3d)?|paint\.net|clip studio( paint)?|sketchup|autocad|fusion( 360)?|freecad|cura|bambu studio|orcaslicer|prusaslicer|aseprite|3ds max|maya|zbrush|cinema 4d|vegas( pro)?|touchdesigner");
            Names("office", @"word|excel|powerpoint|outlook|onenote|access|publisher|libreoffice|openoffice|writer|calc|impress|acrobat( reader)?|adobe reader|foxit|sumatra ?pdf|notion|obsidian|evernote|todoist|trello|wps office|onlyoffice|bloc-notes|notepad|calculatrice|calibre");
            Names("media", @"vlc|spotify|deezer|itunes|apple music|tidal|netflix|prime video|disney\+?|plex|kodi|jellyfin|mpc-hc|mpc-be|potplayer|foobar2000|aimp|winamp|youtube( music)?|twitch|crunchyroll|stremio|molotov|handbrake|voicemeeter|soundpad|voicemod");
            Names("internet", @"chrome|firefox|edge|opera( gx)?|brave|vivaldi|tor browser|chromium|safari|arc|zen browser|librewolf|duckduckgo|google drive|onedrive|dropbox|mega(sync)?|qbittorrent|utorrent|bittorrent|transmission|deluge|jdownloader|nordvpn|protonvpn|proton vpn|expressvpn|cyberghost|surfshark|mullvad|wireguard|openvpn");
            Names("tools", @"7-?zip|winrar|ccleaner|malwarebytes|avast|avg|bitdefender|kaspersky|norton|teamviewer|anydesk|parsec|rustdesk|rufus|etcher|balenaetcher|ventoy|cpu-?z|gpu-?z|hwmonitor|hwinfo(32|64)?|msi afterburner|afterburner|rivatuner|speccy|crystaldiskinfo|crystaldiskmark|geforce experience|nvidia|amd|intel|logitech|g hub|lghub|razer|synapse|corsair|icue|steelseries|armoury crate|nzxt|signalrgb|openrgb|powertoys|everything|sharex|lightshot|greenshot|autohotkey|virtualbox|vmware|revo uninstaller|bulk crap uninstaller|driver booster|wallpaper engine|rainmeter|treesize|windirstat|wiztree|process explorer|autoruns|imprimante|printer|epson|canon|hp smart|winaero|furmark|cinebench|3dmark|occt|memtest");
        }

        public static string Classify(DeskIcon i)
        {
            if (i.IsSystem) return "system";
            if (i.IsFolder) return "folders";
            string s;
            if (i.IsLooseFile && i.Ext != ".exe") return ByExt.TryGetValue(i.Ext, out s) ? s : "other";
            string t = i.Target.ToLowerInvariant();
            if (i.IsUrl)
            {
                if (Regex.IsMatch(t, @"^(steam|com\.epicgames|uplay|origin2?|battlenet|goggalaxy|riotclient|roblox|minecraft|link2ea|heroic|playnite)[^:]*:")) return "games";
                string n = MatchName(i.Name.ToLowerInvariant());
                return n ?? "internet";
            }
            string name = MatchName(i.Name.ToLowerInvariant());
            // Un jeu installé dans un dossier de jeux reste un jeu, même si son nom évoque autre chose
            if (GamePaths.Any(p => t.Contains(p)) && (name == null || name == "tools" || name == "office")) return "games";
            if (name != null) return name;
            if (t.Length > 0)
            {
                name = MatchName(Path.GetFileNameWithoutExtension(SafeName(t)));
                if (name != null) return name;
                if (Directory.Exists(t)) return "folders";
                if (i.IsLink && ByExt.TryGetValue(SafeExt(t), out s) && s != "tools") return s;
                if (t.Contains(@"\windows\system32")) return "tools";
            }
            return "apps";
        }
        static string MatchName(string n) { foreach (var r in ByName) if (r.Value.IsMatch(n)) return r.Key; return null; }
        static string SafeName(string p) { try { return Path.GetFileName(p) ?? ""; } catch (ArgumentException) { return ""; } }
        static string SafeExt(string p) { try { return Path.GetExtension(p) ?? ""; } catch (ArgumentException) { return ""; } }
    }
}
