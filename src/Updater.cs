using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace BureauNet
{
    public class UpdateInfo { public Version Version; public string ExeUrl, Sha256; }

    /// <summary>
    /// Mises à jour depuis les releases GitHub. Un fichier n'est installé que si son empreinte SHA-256 correspond
    /// à SHA256SUMS.txt, et à celle calculée par GitHub quand elle est fournie.
    /// </summary>
    public static class Updater
    {
        public const string Repo = "squarcles/BureauNet";
        public static string Api = "https://api.github.com/repos/" + Repo + "/releases/latest";
        public static string Downloads = "https://github.com/" + Repo + "/releases/download/";
        const int MaxSize = 50 << 20;

        public static Version Current { get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, v.Build); } }

        static byte[] Get(string url, int max)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = "BureauNet"; q.Timeout = 20000; q.ReadWriteTimeout = 20000;
            using (var r = q.GetResponse()) using (var s = r.GetResponseStream())
            {
                var m = new MemoryStream(); var buf = new byte[81920]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > max) throw new InvalidDataException(L.T("Fichier de mise à jour trop gros.")); }
                return m.ToArray();
            }
        }

        public static string Hash(byte[] data) { using (var h = SHA256.Create()) return string.Concat(h.ComputeHash(data).Select(b => b.ToString("x2"))); }

        /// <summary>La version plus récente disponible, ou null.</summary>
        public static Task<UpdateInfo> Check()
        {
            return Task.Run(() =>
            {
                string json;
                try { json = Encoding.UTF8.GetString(Get(Api, 4 << 20)); }
                catch (WebException e)
                {
                    var r = e.Response as HttpWebResponse; if (r != null && r.StatusCode == HttpStatusCode.NotFound) return null; // aucune version publiée
                    throw new InvalidOperationException(L.T("Impossible de joindre GitHub. Vérifiez votre connexion."));
                }
                var d = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 4 << 20 }.DeserializeObject(json);
                var tag = Regex.Match(d["tag_name"] as string ?? "", @"^v(\d+\.\d+\.\d+)$");
                if (!tag.Success) return null;
                var version = new Version(tag.Groups[1].Value);
                if (version <= Current) return null; // jamais de retour à une ancienne version

                var assets = ((object[])d["assets"]).Cast<Dictionary<string, object>>().ToList();
                var exe = assets.FirstOrDefault(a => (string)a["name"] == "BureauNet.exe"); var sums = assets.FirstOrDefault(a => (string)a["name"] == "SHA256SUMS.txt");
                if (exe == null || sums == null) throw new InvalidDataException(L.T("Mise à jour refusée : la version publiée est incomplète."));
                string url = (string)exe["browser_download_url"], sumUrl = (string)sums["browser_download_url"];
                if (!url.StartsWith(Downloads, StringComparison.Ordinal) || !sumUrl.StartsWith(Downloads, StringComparison.Ordinal)) throw new InvalidDataException(L.T("Mise à jour refusée : adresse inattendue."));

                var line = Regex.Match(Encoding.UTF8.GetString(Get(sumUrl, 1 << 16)), @"^([0-9a-fA-F]{64}) [ *]BureauNet\.exe\r?$", RegexOptions.Multiline);
                if (!line.Success) throw new InvalidDataException(L.T("Mise à jour refusée : empreinte SHA-256 absente."));
                string sha = line.Groups[1].Value.ToLowerInvariant();
                object digest; if (exe.TryGetValue("digest", out digest) && digest is string && !string.Equals((string)digest, "sha256:" + sha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(L.T("Mise à jour refusée : les empreintes SHA-256 ne concordent pas."));
                return new UpdateInfo { Version = version, ExeUrl = url, Sha256 = sha };
            });
        }

        /// <summary>Télécharge, vérifie, puis remplace le fichier de l'application.</summary>
        public static Task Install(UpdateInfo u, string target)
        {
            return Task.Run(() =>
            {
                var data = Get(u.ExeUrl, MaxSize);
                if (Hash(data) != u.Sha256) throw new InvalidDataException(L.T("Mise à jour refusée : l'empreinte SHA-256 du fichier téléchargé est incorrecte."));
                string fresh = target + ".nouveau", old = target + ".ancien";
                try
                {
                    File.WriteAllBytes(fresh, data);
                    var n = AssemblyName.GetAssemblyName(fresh);
                    if (n.Name != "BureauNet" || new Version(n.Version.Major, n.Version.Minor, n.Version.Build) != u.Version) throw new InvalidDataException(L.T("Mise à jour refusée : ce fichier n'est pas la version annoncée."));
                    if (Hash(File.ReadAllBytes(fresh)) != u.Sha256) throw new InvalidDataException(L.T("Mise à jour refusée : le fichier a été modifié pendant l'installation."));
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(target, old); // Windows permet de renommer un programme ouvert, pas de l'écraser
                    try { File.Move(fresh, target); } catch (Exception) { File.Move(old, target); throw; }
                }
                catch (UnauthorizedAccessException) { throw new InvalidOperationException(L.T("Mise à jour impossible : Windows interdit d'écrire dans le dossier de l'application.")); }
                finally { if (File.Exists(fresh)) File.Delete(fresh); }
            });
        }

        public static void CleanOld(string target) { try { if (File.Exists(target + ".ancien")) File.Delete(target + ".ancien"); } catch (Exception) { } }

        public static void Relaunch(string target, bool tray)
        {
            Process.Start(new ProcessStartInfo(target, "--after " + Process.GetCurrentProcess().Id + (tray ? " --tray" : "")) { UseShellExecute = false });
        }
    }
}
