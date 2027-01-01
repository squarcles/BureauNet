using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;

namespace BureauNet
{
    public class Metrics { public double Cw, Ch; public int Icon; }

    public class LayoutResult
    {
        public Dictionary<string, POINT> Pos = new Dictionary<string, POINT>(StringComparer.OrdinalIgnoreCase);
        public List<Zone> Zones = new List<Zone>();
        public string Note = "";
        public int InShape;
    }

    public static class Layout
    {
        static POINT ToPos(double x, double y, Metrics m)
        {
            return new POINT((int)Math.Round(x + (m.Cw - m.Icon) / 2), (int)Math.Round(y + 2));
        }

        public static List<DeskIcon> Sort(IEnumerable<DeskIcon> icons, string by, bool desc, List<string> order)
        {
            Comparison<DeskIcon> name = (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            Comparison<DeskIcon> cmp = name;
            if (by == "type") cmp = (a, b) => order.IndexOf(a.Category).CompareTo(order.IndexOf(b.Category));
            else if (by == "date") cmp = (a, b) => b.Date.CompareTo(a.Date);
            else if (by == "size") cmp = (a, b) => b.Size.CompareTo(a.Size);
            else if (by == "color") cmp = (a, b) =>
            {
                bool ga = a.Sat < 0.18, gb = b.Sat < 0.18;           // les gris passent après l'arc-en-ciel
                if (ga != gb) return ga ? 1 : -1;
                return ga ? b.Lum.CompareTo(a.Lum) : a.Hue.CompareTo(b.Hue);
            };
            var l = icons.ToList();
            l.Sort((a, b) =>
            {
                int c = cmp(a, b);
                if (desc) c = -c;
                if (c == 0) c = name(a, b);
                return c != 0 ? c : string.CompareOrdinal(a.Id, b.Id);
            });
            return l;
        }

        // ================= RANGEMENT =================

        public static LayoutResult Tidy(List<DeskIcon> all, Config c, Rect area, Metrics m0)
        {
            var m = new Metrics { Cw = m0.Cw * c.Spacing, Ch = m0.Ch * c.Spacing, Icon = m0.Icon };
            var icons = all.Where(i => !i.Locked).ToList();
            var locked = all.Where(i => i.Locked).Select(i => new Rect(i.Pos.X - (m0.Cw - m0.Icon) / 2, i.Pos.Y - 2, m0.Cw, m0.Ch)).ToList();
            var res = new LayoutResult();
            if (icons.Count == 0) return res;

            List<List<DeskIcon>> groups;
            if (c.Presentation == "simple") groups = new List<List<DeskIcon>> { Sort(icons, c.SortBy, c.Descending, c.CategoryOrder) };
            else groups = c.CategoryOrder.Select(id => Sort(icons.Where(i => i.Category == id), c.SortBy, c.Descending, c.CategoryOrder)).Where(g => g.Count > 0).ToList();

            if (c.Presentation == "zones")
            {
                if (Zones(groups, c.Side, area, m, locked, res)) return res;
                if (c.Spacing > 1 && Zones(groups, c.Side, area, m0, locked, res)) { res.Note = L.T("Espacement réduit pour que tout tienne à l'écran."); return res; }
                res.Note = L.T("Pas assez de place pour les cadres : les groupes sont affichés sans cadre. Essayez des icônes plus petites.");
            }
            for (int mode = 0; mode < 4; mode++)
                if (Flow(groups, c.Side, area, m, locked, mode, res))
                {
                    if (mode == 2 && groups.Count > 1) res.Note = L.T("Peu de place : les groupes se suivent sans séparation.");
                    if (mode == 3) res.Note = L.T("Le bureau est très rempli : les icônes sont resserrées. Essayez des icônes plus petites.");
                    return res;
                }
            return res;
        }

        // mode 0 : groupes séparés par un espace ; 1 : nouvelle ligne ; 2 : à la suite ; 3 : à la suite et resserré
        static bool Flow(List<List<DeskIcon>> groups, string side, Rect a, Metrics m, List<Rect> locked, int mode, LayoutResult res)
        {
            bool vertical = side == "left" || side == "right";
            int total = groups.Sum(g => g.Count);
            double lineSize = vertical ? m.Cw : m.Ch, slotSize = vertical ? m.Ch : m.Cw;
            double lineExtent = vertical ? a.Width : a.Height, slotExtent = vertical ? a.Height : a.Width;
            int slots = Math.Max(1, (int)(slotExtent / slotSize));
            if (side == "center") slots = Math.Max(1, Math.Min(slots, (int)Math.Ceiling(Math.Sqrt(total * (a.Width / m.Cw) / (a.Height / m.Ch)) * 0.85)));
            double pitch = lineSize;
            if (mode == 3)
            {
                int need = (int)Math.Ceiling((total + locked.Count * 6) / (double)slots);
                if (need > 1) pitch = Math.Min(lineSize, (lineExtent - lineSize) / (need - 1));
            }
            double gap = mode == 0 ? lineSize * 0.45 : 0;
            double off = 0, max = 0; int slot = 0;
            var placed = new List<KeyValuePair<string, Point>>();
            for (int g = 0; g < groups.Count; g++)
            {
                if (g > 0 && mode < 2)
                {
                    if (slot > 0) { off += pitch; slot = 0; }
                    off += gap;
                }
                foreach (var ic in groups[g])
                {
                    while (true)
                    {
                        if (slot >= slots) { slot = 0; off += pitch; }
                        if (off + lineSize > lineExtent + 1) return false;
                        double x = vertical ? off : slot * slotSize, y = vertical ? slot * slotSize : off;
                        if (side == "right") x = a.Width - m.Cw - x;
                        if (side == "bottom") y = a.Height - m.Ch - y;
                        var cell = new Rect(a.X + x + 4, a.Y + y + 4, m.Cw - 8, m.Ch - 8);
                        slot++;
                        if (side != "center" && locked.Any(r => r.IntersectsWith(cell))) continue;
                        placed.Add(new KeyValuePair<string, Point>(ic.Id, new Point(x, y)));
                        max = Math.Max(max, off + lineSize);
                        break;
                    }
                }
            }
            double dx = 0, dy = 0;
            if (side == "center") { dx = (a.Width - slots * m.Cw) / 2; dy = (a.Height - max) / 2; }
            foreach (var p in placed) res.Pos[p.Key] = ToPos(a.X + p.Value.X + dx, a.Y + p.Value.Y + dy, m);
            return true;
        }

        const double Pad = 10, Title = 32, ZGap = 14;

        static bool Zones(List<List<DeskIcon>> groups, string side, Rect a, Metrics m, List<Rect> locked, LayoutResult res)
        {
            // On essaie plusieurs largeurs de cadre et on garde celle qui remplit le plus régulièrement
            List<Rect> best = null; double bestScore = double.MaxValue; int bestW = 0;
            for (int w = 2; w <= 8; w++)
            {
                double zw = w * m.Cw + 2 * Pad, x = 0, y = 0, tall = 0;
                var rects = new List<Rect>(); bool ok = true;
                foreach (var g in groups)
                {
                    double h = Math.Ceiling(g.Count / (double)w) * m.Ch + Title + Pad;
                    if (h > a.Height - 2 * ZGap) { ok = false; break; }
                    if (y > 0 && y + h > a.Height - 2 * ZGap) { x += zw + ZGap; y = 0; }
                    rects.Add(new Rect(x, y, zw, h));
                    y += h + ZGap; tall = Math.Max(tall, y - ZGap);
                }
                double width = x + zw;
                if (!ok || width > a.Width - 2 * ZGap) continue;
                double empty = 0; for (int i = 0; i < groups.Count; i++) empty += (w - 1 - (groups[i].Count - 1) % w);
                double score = empty + (width / a.Width) * 12;
                if (score < bestScore) { bestScore = score; best = rects; bestW = w; }
            }
            if (best == null) return false;
            double totalW = best.Max(r => r.Right);
            double maxH = best.Max(r => r.Bottom);
            for (int i = 0; i < best.Count; i++)
            {
                var r = best[i];
                double colH = best.Where(q => q.X == r.X).Max(q => q.Bottom);
                double x = r.X, y = r.Y;
                if (side == "right") x = a.Width - 2 * ZGap - r.Right;
                if (side == "top" || side == "bottom" || side == "center") x += (a.Width - 2 * ZGap - totalW) / 2;
                if (side == "bottom") y += a.Height - 2 * ZGap - colH;
                if (side == "center") y += (a.Height - 2 * ZGap - maxH) / 2;
                x += a.X + ZGap; y += a.Y + ZGap;
                var cat = Categories.Get(groups[i][0].Category);
                res.Zones.Add(new Zone { Title = cat.Key, Color = cat.Color, X = (int)x, Y = (int)y, W = (int)r.Width, H = (int)r.Height });
                for (int k = 0; k < groups[i].Count; k++)
                    res.Pos[groups[i][k].Id] = ToPos(x + Pad + (k % bestW) * m.Cw, y + Title + (k / bestW) * m.Ch, m);
            }
            if (locked.Any(l => res.Zones.Any(z => l.IntersectsWith(new Rect(z.X, z.Y, z.W, z.H)))))
                res.Note = L.T("Une icône verrouillée se trouve sous un cadre.");
            return true;
        }

        // ================= MOTIFS =================

        public static LayoutResult Shape(List<DeskIcon> all, Config c, Rect area, Metrics m) { return Shape(all, c, area, m, area); }

        public static LayoutResult Shape(List<DeskIcon> all, Config c, Rect area, Metrics m, Rect screen)
        {
            var res = new LayoutResult();
            var icons = Sort(all.Where(i => !i.Locked), c.ShapeSort, false, c.CategoryOrder);
            if (icons.Count == 0) return res;
            int want = c.ShapeMax > 0 ? Math.Min(c.ShapeMax, icons.Count) : icons.Count;
            var shape = Shapes.Get(c.Shape);
            int rows = Math.Max(1, (int)(area.Height / m.Ch));
            if (shape.Aspect > 0) { Custom(shape, icons, want, c, area, screen, m, res); return res; }
            List<Point> pts = null; int extra = icons.Count - want; Rect zone = area;
            for (int pass = 0; pass < 6; pass++)
            {
                // Les icônes en trop sont alignées proprement à gauche, hors du motif
                double strip = extra > 0 ? Math.Ceiling(extra / (double)rows) * m.Cw + m.Cw * 0.5 : 0;
                strip = Math.Min(strip, area.Width * 0.5);
                zone = new Rect(area.X + strip, area.Y, area.Width - strip, area.Height);
                double w = zone.Width * c.ShapeSize - m.Cw, h = zone.Height * c.ShapeSize - m.Ch;
                pts = Shapes.Place(shape, c, Math.Min(want, icons.Count - extra), Math.Max(w, m.Cw), Math.Max(h, m.Ch), m);
                int left = icons.Count - pts.Count;
                if (left <= extra) break;
                extra = left;
            }
            double cx = screen.X + screen.Width * (0.5 + c.ShapeX), cy = screen.Y + screen.Height * (0.5 + c.ShapeY);
            if (pts.Count > 0)
            {
                // Le motif entier reste à l'écran, sans recouvrir les icônes rangées à gauche
                double l = pts.Min(p => p.X) - m.Cw / 2, r = pts.Max(p => p.X) + m.Cw / 2, t = pts.Min(p => p.Y) - m.Ch / 2, b = pts.Max(p => p.Y) + m.Ch / 2;
                cx = Math.Max(zone.X - l, Math.Min(zone.Right - r, cx)); cy = Math.Max(zone.Y - t, Math.Min(zone.Bottom - b, cy));
            }
            int inShape = Math.Min(pts.Count, icons.Count);
            // En mode « certaines icônes », on choisit celles du motif régulièrement dans la liste triée
            for (int i = 0; i < inShape; i++)
                res.Pos[icons[i].Id] = ToPos(cx + pts[i].X - m.Cw / 2, cy + pts[i].Y - m.Ch / 2, m);
            var rest = Sort(icons.Skip(inShape), "type", false, c.CategoryOrder);
            double stripCols = Math.Max(1, Math.Ceiling(rest.Count / (double)rows)), pitch = m.Cw;
            if (stripCols * m.Cw > area.Width * 0.5) pitch = area.Width * 0.5 / stripCols;
            for (int i = 0; i < rest.Count; i++)
                res.Pos[rest[i].Id] = ToPos(area.X + (i / rows) * pitch, area.Y + (i % rows) * m.Ch, m);
            res.InShape = inShape;
            if (inShape == 0) res.Note = L.T("Écrivez un mot pour créer le motif.");
            else if (pitch < m.Cw) res.Note = L.T("Trop d'icônes pour cet écran : celles du côté sont resserrées. Essayez des icônes plus petites ou sans nom.");
            else if (rest.Count > 0) res.Note = inShape + L.T(" icônes dans le motif, ") + rest.Count + L.T(" rangées sur le côté.");
            else res.Note = L.T("Toutes les icônes sont dans le motif.");
            return res;
        }

        // Un dessin est placé exactement là où il a été tracé, pour pouvoir suivre le fond d'écran
        static void Custom(ShapeDef shape, List<DeskIcon> icons, int want, Config c, Rect area, Rect screen, Metrics m, LayoutResult res)
        {
            double cx = screen.X + screen.Width * (0.5 + c.ShapeX), cy = screen.Y + screen.Height * (0.5 + c.ShapeY);
            var cells = new List<Rect>();
            foreach (var p in Shapes.Place(shape, c, want, screen.Width * c.ShapeSize, screen.Height * c.ShapeSize, m))
            {
                double x = Math.Max(area.X, Math.Min(area.Right - m.Cw, cx + p.X - m.Cw / 2)), y = Math.Max(area.Y, Math.Min(area.Bottom - m.Ch, cy + p.Y - m.Ch / 2));
                if (cells.Any(r => Math.Abs(r.X - x) < m.Cw * 0.86 && Math.Abs(r.Y - y) < m.Ch * 0.86)) continue;
                res.Pos[icons[cells.Count].Id] = ToPos(x, y, m); cells.Add(new Rect(x + 3, y + 3, m.Cw - 6, m.Ch - 6));
            }
            res.InShape = cells.Count;
            var rest = Sort(icons.Skip(cells.Count), "type", false, c.CategoryOrder); int k = 0;
            for (double x = area.X; x + m.Cw <= area.Right + 1 && k < rest.Count; x += m.Cw)
                for (double y = area.Y; y + m.Ch <= area.Bottom + 1 && k < rest.Count; y += m.Ch)
                    if (!cells.Any(r => r.IntersectsWith(new Rect(x, y, m.Cw, m.Ch)))) res.Pos[rest[k++].Id] = ToPos(x, y, m);
            for (int n = 0; k < rest.Count; k++, n++) res.Pos[rest[k].Id] = ToPos(area.X + n * 9 % (area.Width - m.Cw), area.Bottom - m.Ch, m); // écran saturé
            if (cells.Count == 0) res.Note = L.T("Dessinez votre motif à la souris.");
            else if (rest.Count > 0) res.Note = cells.Count + L.T(" icônes dans le motif, ") + rest.Count + L.T(" rangées sur le côté.");
            else res.Note = L.T("Toutes les icônes sont dans le motif.");
        }
    }

    public class ShapeDef
    {
        public string Id, Key;
        public string Name { get { return L.T(Key); } }
        public bool Nested, Stretch;                 // Nested : plusieurs contours emboîtés possibles
        public Func<Config, List<List<Point>>> Make; // tracé libre, l'échelle est calculée ensuite
        public bool Closed;
        public double Aspect;                        // > 0 : dessin de l'utilisateur, placé là où il a été tracé
    }

    public static class Shapes
    {
        public static readonly List<ShapeDef> All = new List<ShapeDef>();
        public static ShapeDef Get(string id) { return All.FirstOrDefault(s => s.Id == id) ?? All[0]; }

        /// <summary>Ajoute les motifs de l'utilisateur à la suite des motifs fournis.</summary>
        public static void Load(IEnumerable<CustomShape> customs)
        {
            All.RemoveAll(s => s.Id.StartsWith("custom:"));
            foreach (var c in customs)
            {
                var strokes = c.Strokes.Select(s => s.Select(p => new Point(p[0], p[1])).ToList()).Where(s => s.Count > 0).ToList();
                bool closed = strokes.Count == 1 && strokes[0].Count > 2 && (strokes[0][0] - strokes[0][strokes[0].Count - 1]).Length < 0.002;
                All.Add(new ShapeDef { Id = c.Id, Key = c.Name, Aspect = c.Aspect, Nested = closed, Closed = closed, Make = x => strokes });
            }
        }

        static void Open(string id, string name, Func<List<List<Point>>> f) { All.Add(new ShapeDef { Id = id, Key = name, Make = c => f() }); }
        static List<Point> Arc(double x, double y, double rx, double ry, double from, double to) { return Param(40, from * Math.PI / 180, to * Math.PI / 180, t => new Point(x + rx * Math.Cos(t), y + ry * Math.Sin(t))); }
        static List<Point> Join(params List<Point>[] parts) { var l = parts.SelectMany(p => p).ToList(); l.Add(l[0]); return l; }

        static void Closed(string id, string name, Func<List<Point>> f)
        {
            All.Add(new ShapeDef { Id = id, Key = name, Nested = true, Closed = true, Make = c => new List<List<Point>> { f() } });
        }
        static List<Point> Param(int n, double from, double to, Func<double, Point> f)
        {
            var l = new List<Point>(); for (int i = 0; i <= n; i++) l.Add(f(from + (to - from) * i / n)); return l;
        }
        static List<Point> Poly(string s)
        {
            return s.Split(' ').Select(p => { var q = p.Split(','); return new Point(double.Parse(q[0], CultureInfo.InvariantCulture), double.Parse(q[1], CultureInfo.InvariantCulture)); }).ToList();
        }
        static List<Point> Regular(int n, double inner)
        {
            var l = new List<Point>(); int k = inner > 0 ? 2 * n : n;
            for (int i = 0; i <= k; i++)
            {
                double r = inner > 0 && i % 2 == 1 ? inner : 1, t = -Math.PI / 2 + 2 * Math.PI * i / k;
                l.Add(new Point(r * Math.Cos(t), r * Math.Sin(t)));
            }
            return l;
        }
        const double Tau = 2 * Math.PI;

        static Shapes()
        {
            Closed("heart", "Cœur", () => Param(200, 0, Tau, t => new Point(16 * Math.Pow(Math.Sin(t), 3), -(13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t)))));
            Closed("circle", "Cercle", () => Param(120, -Math.PI / 2, 1.5 * Math.PI, t => new Point(Math.Cos(t), Math.Sin(t))));
            Closed("star", "Étoile", () => Regular(5, 0.45));
            All.Add(new ShapeDef { Id = "spiral", Key = "Spirale" });
            All.Add(new ShapeDef { Id = "wave", Key = "Vagues", Stretch = true });
            All.Add(new ShapeDef { Id = "frame", Key = "Cadre", Stretch = true, Closed = true });
            Closed("diamond", "Losange", () => Poly("0,-1 1,0 0,1 -1,0 0,-1"));
            Closed("triangle", "Triangle", () => Regular(3, 0));
            Closed("hexagon", "Hexagone", () => Regular(6, 0));
            Closed("flower", "Fleur", () => Param(300, 0, Tau, t => { double r = 1 + 0.32 * Math.Cos(6 * t); return new Point(r * Math.Cos(t), r * Math.Sin(t)); }));
            Closed("infinity", "Infini", () => Param(200, 0, Tau, t => { double d = 1 + Math.Sin(t) * Math.Sin(t); return new Point(1.6 * Math.Cos(t) / d, 2 * Math.Sin(t) * Math.Cos(t) / d); }));
            Closed("moon", "Lune", () =>
            {
                var l = Param(80, 0.9, Tau - 0.9, t => new Point(Math.Cos(t), Math.Sin(t)));
                var a = l[l.Count - 1]; double d = 0.95, r = Math.Sqrt((a.X - d) * (a.X - d) + a.Y * a.Y), s = Math.Atan2(-a.Y, d - a.X);
                l.AddRange(Param(60, Math.PI + s, Math.PI - s, t => new Point(d + r * Math.Cos(t), r * Math.Sin(t))));
                return l;
            });
            Closed("bolt", "Éclair", () => Poly("0.2,-1 -0.6,0.15 -0.05,0.15 -0.25,1 0.6,-0.25 0.05,-0.25 0.2,-1"));
            Closed("tree", "Sapin", () => Poly("0,-1 0.42,-0.45 0.22,-0.45 0.65,0.1 0.36,0.1 0.85,0.7 0.15,0.7 0.15,1 -0.15,1 -0.15,0.7 -0.85,0.7 -0.36,0.1 -0.65,0.1 -0.22,-0.45 -0.42,-0.45 0,-1"));
            Closed("house", "Maison", () => Poly("0,-1 1,-0.1 0.75,-0.1 0.75,0.9 -0.75,0.9 -0.75,-0.1 -1,-0.1 0,-1"));
            Closed("arrow", "Flèche", () => Poly("1,0 0.2,-0.75 0.2,-0.3 -1,-0.3 -1,0.3 0.2,0.3 0.2,0.75 1,0"));
            All.Add(new ShapeDef { Id = "smile", Key = "Sourire", Make = c => new List<List<Point>> {
                Param(120, -Math.PI / 2, 1.5 * Math.PI, t => new Point(Math.Cos(t), Math.Sin(t))),
                Param(40, Math.PI * 0.85, Math.PI * 0.15, t => new Point(0.58 * Math.Cos(t), 0.05 + 0.55 * Math.Sin(t))),
                Poly("-0.35,-0.42 -0.35,-0.15"), Poly("0.35,-0.42 0.35,-0.15") } });
            All.Add(new ShapeDef { Id = "text", Key = "Mot", Make = c => StrokeFont.Text(c.ShapeText) });
            Closed("square", "Carré", () => Poly("-1,-1 1,-1 1,1 -1,1 -1,-1"));
            Closed("pentagon", "Pentagone", () => Regular(5, 0));
            Closed("octagon", "Octogone", () => Param(8, Math.PI / 8, Tau + Math.PI / 8, t => new Point(Math.Cos(t), Math.Sin(t))));
            Closed("plus", "Croix", () => Poly("-0.35,-1 0.35,-1 0.35,-0.35 1,-0.35 1,0.35 0.35,0.35 0.35,1 -0.35,1 -0.35,0.35 -1,0.35 -1,-0.35 -0.35,-0.35 -0.35,-1"));
            Closed("gear", "Engrenage", () => Enumerable.Range(0, 33).Select(i => { double r = i % 4 < 2 ? 1 : 0.74, t = (i - 0.5) * Tau / 32; return new Point(r * Math.Cos(t), r * Math.Sin(t)); }).ToList());
            Closed("cloud", "Nuage", () => Join(Arc(-0.95, 0.25, 0.45, 0.45, 90, 255), Arc(-0.35, -0.2, 0.55, 0.55, 190, 320), Arc(0.45, -0.05, 0.45, 0.45, 235, 350), Arc(1, 0.3, 0.4, 0.4, 275, 450)));
            Closed("drop", "Goutte", () => Join(Poly("0,-1.3"), Arc(0, 0.3, 0.7, 0.7, -25, 205)));
            Closed("crown", "Couronne", () => Poly("-1,0.7 -1,-0.55 -0.5,0.05 0,-0.8 0.5,0.05 1,-0.55 1,0.7 -1,0.7"));
            Closed("butterfly", "Papillon", () => Param(300, 0, Tau, t => { double r = 1.15 + Math.Sin(t) * 0.25 - Math.Cos(4 * t) * 0.75; return new Point(1.15 * r * Math.Cos(t), -r * Math.Sin(t)); }));
            Closed("cat", "Chat", () => Join(Poly("-0.85,-1.05 -0.35,-0.68"), Poly("0.35,-0.68 0.85,-1.05"), Arc(0, 0.1, 0.95, 0.85, -35, 215)));
            Closed("fish", "Poisson", () => Join(Arc(-0.2, 0, 0.9, 0.55, 25, 335), Poly("1.15,-0.6 0.95,0 1.15,0.6")));
            Closed("ghost", "Fantôme", () => Join(Arc(0, -0.25, 0.75, 0.75, 180, 360), Poly("0.75,0.95 0.5,0.65 0.25,0.95 0,0.65 -0.25,0.95 -0.5,0.65 -0.75,0.95")));
            Closed("pacman", "Pac-Man", () => Join(Arc(0, 0, 1, 1, 35, 325), Poly("0,0")));
            Closed("rocket", "Fusée", () => Poly("0,-1.3 0.25,-1 0.38,-0.6 0.38,0.35 0.8,0.8 0.8,1.15 0.3,0.85 -0.3,0.85 -0.8,1.15 -0.8,0.8 -0.38,0.35 -0.38,-0.6 -0.25,-1 0,-1.3"));
            All.Add(new ShapeDef { Id = "rainbow", Key = "Arc-en-ciel" });
            All.Add(new ShapeDef { Id = "zigzag", Key = "Zigzag", Stretch = true });
            Open("sun", "Soleil", () => new[] { Arc(0, 0, 0.5, 0.5, 0, 360) }.Concat(Enumerable.Range(0, 8).Select(i => { double t = i * Tau / 8; return new List<Point> { new Point(0.74 * Math.Cos(t), 0.74 * Math.Sin(t)), new Point(1.1 * Math.Cos(t), 1.1 * Math.Sin(t)) }; })).ToList());
            Open("snow", "Flocon", () => Enumerable.Range(0, 6).SelectMany(i =>
            {
                double a = i * Tau / 6 - Math.PI / 2; Func<double, double, Point> q = (r, o) => new Point(r * Math.Cos(a) - o * Math.Sin(a), r * Math.Sin(a) + o * Math.Cos(a));
                return new[] { new List<Point> { q(0, 0), q(1, 0) }, new List<Point> { q(0.85, -0.25), q(0.6, 0), q(0.85, 0.25) } };
            }).ToList());
            Open("note", "Note de musique", () => new List<List<Point>> { Arc(-0.55, 0.75, 0.3, 0.22, 0, 360), Arc(0.55, 0.55, 0.3, 0.22, 0, 360), Poly("-0.25,0.75 -0.25,-0.8 0.85,-1 0.85,0.55") });
            Open("planet", "Planète", () => new List<List<Point>> { Arc(0, 0, 0.62, 0.62, 0, 360), Param(80, -2.55, 2.55 + 0.6, t => { double x = 1.25 * Math.Cos(t + Math.PI / 2), y = 0.3 * Math.Sin(t + Math.PI / 2); return new Point(x * 0.94 + y * 0.34, y * 0.94 - x * 0.34); }) });
            Open("helix", "Hélice", () => new List<List<Point>> { Param(120, -1, 1, t => new Point(1.7 * t, 0.5 * Math.Sin(t * Tau))), Param(120, -1, 1, t => new Point(1.7 * t, -0.5 * Math.Sin(t * Tau))) });
            Open("check", "Coche", () => new List<List<Point>> { Poly("-1,0.1 -0.35,0.75 1,-0.7") });
            Open("cross", "Diagonales", () => new List<List<Point>> { Poly("-1,-1 1,1"), Poly("1,-1 -1,1") });
        }

        /// <summary>Tracé mis à l'échelle (centré en 0,0) pour k contours emboîtés.</summary>
        public static List<List<Point>> Strokes(ShapeDef d, Config c, int k, double delta, double w, double h, double cw, double ch)
        {
            var res = new List<List<Point>>();
            if (d.Id == "spiral")
            {
                double turns = 1 + k * 0.5, rot = c.ShapeRotation * Math.PI / 180, r0 = 0.12;
                res.Add(Param(400, 0, 1, t => { double r = (r0 + (1 - r0) * t) * Math.Min(w, h) / 2, a = rot + t * turns * Tau; return new Point(r * Math.Cos(a), r * Math.Sin(a)); }));
                return res;
            }
            if (d.Id == "rainbow")
            {
                double r0 = Math.Min(w / 2, h);
                for (int i = 0; i < k; i++)
                {
                    double r = r0 - i * Math.Max(cw, ch) * 1.08 * delta; if (r < cw) break;
                    res.Add(Param(120, Math.PI, 2 * Math.PI, t => new Point(r * Math.Cos(t), r0 / 2 + r * Math.Sin(t))));
                }
                return res;
            }
            if (d.Id == "wave" || d.Id == "zigzag")
            {
                double step = ch * 1.1 * delta, amp = Math.Min(h * 0.3, Math.Max(0, (h - (k - 1) * step) / 2));
                if (k > 1 && (k - 1) * step > h) return res;
                for (int i = 0; i < k; i++)
                {
                    double oy = (i - (k - 1) / 2.0) * step;
                    res.Add(Param(200, 0, 1, t => new Point((t - 0.5) * w, oy + amp * (d.Id == "wave" ? Math.Sin(t * 2 * Tau) : Math.Asin(Math.Cos(t * 3 * Tau)) * 2 / Math.PI))));
                }
                return res;
            }
            if (d.Id == "frame")
            {
                for (int i = 0; i < k; i++)
                {
                    double x = w / 2 - i * cw * delta, y = h / 2 - i * ch * delta;
                    if (x < cw / 2 || y < ch / 2) break;
                    res.Add(new List<Point> { new Point(-x, -y), new Point(x, -y), new Point(x, y), new Point(-x, y), new Point(-x, -y) });
                }
                return res;
            }
            var src = d.Make(c);
            if (src.Count == 0) return res;
            double ang = c.ShapeRotation * Math.PI / 180, cos = Math.Cos(ang), sin = Math.Sin(ang);
            src = src.Select(s => s.Select(p => new Point(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos)).ToList()).ToList();
            double x0 = src.Min(s => s.Min(p => p.X)), x1 = src.Max(s => s.Max(p => p.X)), y0 = src.Min(s => s.Min(p => p.Y)), y1 = src.Max(s => s.Max(p => p.Y));
            double sc = Math.Min(x1 - x0 < 1e-6 ? double.MaxValue : w / (x1 - x0), y1 - y0 < 1e-6 ? double.MaxValue : h / (y1 - y0));
            if (sc == double.MaxValue) sc = 1;
            double mx = (x0 + x1) / 2, my = (y0 + y1) / 2;
            if (d.Aspect > 0) { sc = Math.Min(h, w / d.Aspect); mx = my = 0; }
            src = src.Select(s => s.Select(p => new Point((p.X - mx) * sc, (p.Y - my) * sc)).ToList()).ToList();
            res.AddRange(src);
            if (d.Nested && k > 1)
            {
                var o = src[0]; double gx = 0, gy = 0, len = 0;
                for (int i = 1; i < o.Count; i++) { double l = (o[i] - o[i - 1]).Length; len += l; gx += l * (o[i].X + o[i - 1].X) / 2; gy += l * (o[i].Y + o[i - 1].Y) / 2; }
                gx /= len; gy /= len;
                double r = Math.Min((x1 - x0) * sc, (y1 - y0) * sc) / 2;
                for (int i = 1; i < k; i++)
                {
                    double f = 1 - i * delta * Math.Max(cw, ch) / r;
                    if (f < 0.08) break;
                    res.Add(o.Select(p => new Point(gx + (p.X - gx) * f, gy + (p.Y - gy) * f)).ToList());
                }
            }
            return res;
        }

        public static List<Point> Place(ShapeDef d, Config c, int n, double w, double h, Metrics m)
        {
            var best = new List<Point>();
            if (n <= 0) return best;
            bool multi = d.Nested || d.Id == "wave" || d.Id == "zigzag" || d.Id == "rainbow" || d.Id == "frame" || d.Id == "spiral";
            double[] deltas = d.Nested ? new[] { 1.05, 1.3, 1.6, 2.0 } : new[] { 1.05 };
            for (int k = 1; k <= (multi ? 9 : 1); k++)
                foreach (double delta in deltas)
                {
                    var p = Spread(Strokes(d, c, k, delta, w, h, m.Cw, m.Ch), n, d.Closed, m);
                    if (p.Count > best.Count) best = p;
                    if (best.Count == n) return best;
                    if (k == 1) break;
                }
            return best;
        }

        /// <summary>Répartit n points le long des traits, sans que deux icônes se chevauchent.</summary>
        static List<Point> Spread(List<List<Point>> strokes, int n, bool closed, Metrics m)
        {
            var best = new List<Point>();
            if (strokes.Count == 0) return best;
            // Longueurs mesurées en « cellules » : une icône est plus haute que large
            var cum = strokes.Select(s =>
            {
                var l = new double[s.Count];
                for (int i = 1; i < s.Count; i++) { double dx = (s[i].X - s[i - 1].X) / m.Cw, dy = (s[i].Y - s[i - 1].Y) / m.Ch; l[i] = l[i - 1] + Math.Sqrt(dx * dx + dy * dy); }
                return l;
            }).ToList();
            double total = cum.Sum(l => l[l.Length - 1]);
            int cap = (int)(total * 1.45) + strokes.Count * 2;
            int from = Math.Max(1, Math.Min(n, (int)(total * 0.5)));
            for (int q = from; q <= Math.Min(n + 25, Math.Max(cap, from)); q++)
            {
                var pts = new List<Point>();
                double acc = 0; int given = 0;
                for (int si = 0; si < strokes.Count; si++)
                {
                    double len = cum[si][cum[si].Length - 1];
                    acc += total > 0 ? len / total * q : 1;
                    int cnt = Math.Max(1, (int)Math.Round(acc) - given); given += cnt;
                    for (int i = 0; i < cnt; i++)
                    {
                        double t = closed ? len * i / cnt : (cnt == 1 ? len / 2 : len * i / (cnt - 1));
                        var p = At(strokes[si], cum[si], t);
                        bool hit = false;
                        foreach (var o in pts) if (Math.Abs(o.X - p.X) < m.Cw * 0.86 && Math.Abs(o.Y - p.Y) < m.Ch * 0.86) { hit = true; break; }
                        if (!hit) pts.Add(p);
                    }
                }
                if (pts.Count > n) pts.RemoveRange(n, pts.Count - n);
                if (pts.Count > best.Count) best = pts;
                if (best.Count == n) break;
            }
            return best;
        }

        static Point At(List<Point> s, double[] cum, double t)
        {
            if (s.Count == 1) return s[0];
            int i = 1; while (i < s.Count - 1 && cum[i] < t) i++;
            double seg = cum[i] - cum[i - 1], f = seg < 1e-9 ? 0 : (t - cum[i - 1]) / seg;
            return new Point(s[i - 1].X + (s[i].X - s[i - 1].X) * f, s[i - 1].Y + (s[i].Y - s[i - 1].Y) * f);
        }
    }

    /// <summary>Petite police en traits simples (grille 4 × 6) pour écrire des mots avec des icônes.</summary>
    static class StrokeFont
    {
        static readonly Dictionary<char, string> G = new Dictionary<char, string>
        {
            {'A',"0,6 2,0 4,6|1,3.8 3,3.8"},{'B',"0,6 0,0 2.8,0 3.7,0.8 3.7,2.1 2.8,3 0,3|2.8,3 4,4 4,5.2 3,6 0,6"},{'C',"4,1 3,0 1,0 0,1 0,5 1,6 3,6 4,5"},
            {'D',"0,0 2.6,0 4,1.5 4,4.5 2.6,6 0,6 0,0"},{'E',"4,0 0,0 0,6 4,6|0,3 3,3"},{'F',"4,0 0,0 0,6|0,3 3,3"},{'G',"4,1 3,0 1,0 0,1 0,5 1,6 3,6 4,5 4,3.2 2.4,3.2"},
            {'H',"0,0 0,6|4,0 4,6|0,3 4,3"},{'I',"2,0 2,6"},{'J',"4,0 4,5 3,6 1,6 0,5"},{'K',"0,0 0,6|4,0 0,3.2 4,6"},{'L',"0,0 0,6 4,6"},{'M',"0,6 0,0 2,3.2 4,0 4,6"},
            {'N',"0,6 0,0 4,6 4,0"},{'O',"1,0 3,0 4,1 4,5 3,6 1,6 0,5 0,1 1,0"},{'P',"0,6 0,0 3,0 4,0.9 4,2.3 3,3.2 0,3.2"},{'Q',"1,0 3,0 4,1 4,5 3,6 1,6 0,5 0,1 1,0|2.6,4.4 4.2,6.3"},
            {'R',"0,6 0,0 3,0 4,0.9 4,2.3 3,3.2 0,3.2|2,3.2 4,6"},{'S',"4,0.8 3,0 1,0 0,0.8 0,2.2 1,3 3,3 4,3.8 4,5.2 3,6 1,6 0,5.2"},{'T',"0,0 4,0|2,0 2,6"},{'U',"0,0 0,5 1,6 3,6 4,5 4,0"},
            {'V',"0,0 2,6 4,0"},{'W',"0,0 1,6 2,2.4 3,6 4,0"},{'X',"0,0 4,6|4,0 0,6"},{'Y',"0,0 2,3 4,0|2,3 2,6"},{'Z',"0,0 4,0 0,6 4,6"},
            {'0',"1,0 3,0 4,1 4,5 3,6 1,6 0,5 0,1 1,0"},{'1',"0.8,1.2 2,0 2,6"},{'2',"0,1 1,0 3,0 4,1 4,2.3 0,6 4,6"},{'3',"0,0.7 1,0 3,0 4,1 4,2 3,3 1.6,3|3,3 4,4 4,5 3,6 1,6 0,5.3"},
            {'4',"3,6 3,0 0,4 4,4"},{'5',"4,0 0,0 0,2.6 3,2.6 4,3.5 4,5 3,6 0,6"},{'6',"4,0.6 3,0 1,0 0,1 0,5 1,6 3,6 4,5 4,3.8 3,2.9 0,2.9"},{'7',"0,0 4,0 1.4,6"},
            {'8',"1,3 0,2 0,1 1,0 3,0 4,1 4,2 3,3 1,3 0,4 0,5 1,6 3,6 4,5 4,4 3,3"},{'9',"4,3 1,3 0,2.1 0,1 1,0 3,0 4,1 4,5 3,6 1,6 0,5.4"},
            {'-',"0.8,3 3.2,3"},{'!',"2,0 2,3.8|2,6"},{'?',"0,1 1,0 3,0 4,1 4,2.2 2,3.4 2,4.2|2,6"},{'+',"2,1.4 2,4.6|0.4,3 3.6,3"},{'.',"2,6"},
            {'<',"2,6 0,3 0,1.6 1,0.8 2,1.8 3,0.8 4,1.6 4,3 2,6"}
        };

        public static List<List<Point>> Text(string text)
        {
            var res = new List<List<Point>>(); double x = 0;
            text = (text ?? "").Replace("<3", "<").Replace("❤", "<").Replace("♥", "<").Replace("œ", "oe").Replace("Œ", "OE");
            foreach (char raw in text.Normalize(NormalizationForm.FormD).ToUpperInvariant())
            {
                if (CharUnicodeInfo.GetUnicodeCategory(raw) == UnicodeCategory.NonSpacingMark) continue;
                string g; if (raw == ' ') { x += 3; continue; }
                if (!G.TryGetValue(raw, out g)) continue;
                double shift = raw == 'I' || raw == '!' || raw == '.' ? 1.3 : 0;
                foreach (var s in g.Split('|'))
                    res.Add(s.Split(' ').Select(p => { var q = p.Split(','); return new Point(x - shift + double.Parse(q[0], CultureInfo.InvariantCulture), double.Parse(q[1], CultureInfo.InvariantCulture)); }).ToList());
                x += (shift > 0 ? 1.4 : 4) + 1.7;
            }
            return res;
        }
    }
}
