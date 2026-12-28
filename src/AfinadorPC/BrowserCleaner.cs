using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace AfinadorPC
{
    class BrowserDef
    {
        public string Key, Name, Proc, DataPath;
        public bool Firefox, SingleProfile;
        public string[] Exes;
    }

    /// <summary>
    /// Limpieza de navegadores Chromium (Chrome, Edge, Brave, Vivaldi, Opera) y Firefox.
    /// Caché: se borran archivos. Historial, descargas y cookies: se borran filas con SQLite,
    /// respetando la lista de cookies permitidas. Nunca se tocan contraseñas, marcadores ni extensiones.
    /// </summary>
    static class BrowserCleaner
    {
        public const string WhitelistKey = "cookies.permitidas";

        static List<BrowserDef> Defs()
        {
            string pf = AppPaths.ProgramFiles, pf86 = AppPaths.ProgramFilesX86, l = AppPaths.Local, r = AppPaths.Roaming;
            return new List<BrowserDef>
            {
                D("brave", "Brave", "brave", Path.Combine(l, @"BraveSoftware\Brave-Browser\User Data"), false, false,
                    pf + @"\BraveSoftware\Brave-Browser\Application\brave.exe", pf86 + @"\BraveSoftware\Brave-Browser\Application\brave.exe", l + @"\BraveSoftware\Brave-Browser\Application\brave.exe"),
                D("chrome", "Google Chrome", "chrome", Path.Combine(l, @"Google\Chrome\User Data"), false, false,
                    pf + @"\Google\Chrome\Application\chrome.exe", pf86 + @"\Google\Chrome\Application\chrome.exe", l + @"\Google\Chrome\Application\chrome.exe"),
                D("edge", "Microsoft Edge", "msedge", Path.Combine(l, @"Microsoft\Edge\User Data"), false, false,
                    pf86 + @"\Microsoft\Edge\Application\msedge.exe", pf + @"\Microsoft\Edge\Application\msedge.exe"),
                D("vivaldi", "Vivaldi", "vivaldi", Path.Combine(l, @"Vivaldi\User Data"), false, false,
                    l + @"\Vivaldi\Application\vivaldi.exe", pf + @"\Vivaldi\Application\vivaldi.exe"),
                D("opera", "Opera", "opera", Path.Combine(r, @"Opera Software\Opera Stable"), false, true,
                    l + @"\Programs\Opera\opera.exe", pf + @"\Opera\opera.exe"),
                D("operagx", "Opera GX", "opera", Path.Combine(r, @"Opera Software\Opera GX Stable"), false, true,
                    l + @"\Programs\Opera GX\opera.exe"),
                D("firefox", "Mozilla Firefox", "firefox", Path.Combine(r, @"Mozilla\Firefox\Profiles"), true, false,
                    pf + @"\Mozilla Firefox\firefox.exe", pf86 + @"\Mozilla Firefox\firefox.exe")
            };
        }

        static BrowserDef D(string key, string name, string proc, string data, bool ff, bool single, params string[] exes)
        {
            return new BrowserDef { Key = key, Name = name, Proc = proc, DataPath = data, Firefox = ff, SingleProfile = single, Exes = exes };
        }

        static readonly string[] CacheDirs =
        {
            "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage", @"Service Worker\ScriptCache",
            "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "GraphiteDawnCache", "GrShaderCache", "ShaderCache",
            "cache2", "startupCache", "thumbnails", "jumpListCache"
        };

        static readonly string[] HistoryExtraFiles =
        {
            "Visited Links", "Top Sites", "Top Sites-journal", "Shortcuts", "Shortcuts-journal",
            "Network Action Predictor", "Network Action Predictor-journal"
        };

        static List<string> Profiles(BrowserDef d)
        {
            if (d.SingleProfile) return File.Exists(Path.Combine(d.DataPath, "Preferences")) ? new List<string> { d.DataPath } : new List<string>();
            var dirs = FileScan.Dirs(d.DataPath);
            if (d.Firefox)
                return dirs.Where(x => File.Exists(Path.Combine(x.FullName, "prefs.js")) || File.Exists(Path.Combine(x.FullName, "cookies.sqlite")))
                    .Select(x => x.FullName).ToList();
            return dirs.Where(x => !x.Name.Equals("System Profile", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(x.FullName, "Preferences")))
                .Select(x => x.FullName).ToList();
        }

        static string LocalMirror(string p)
        {
            if (!PathUtil.IsUnder(p, AppPaths.Roaming)) return null;
            string m = AppPaths.Local + p.Substring(AppPaths.Roaming.Length);
            return Directory.Exists(m) ? m : null;
        }

        static List<FileEntry> CacheFiles(BrowserDef d, List<string> profiles, int hours)
        {
            DateTime since = DateTime.Now.AddHours(-Math.Abs(hours));
            var roots = new List<string>();
            foreach (var p in profiles)
            {
                roots.Add(p);
                string m = LocalMirror(p);
                if (m != null) roots.Add(m);
            }
            if (!d.SingleProfile && !d.Firefox) roots.Add(d.DataPath);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var res = new List<FileEntry>();
            foreach (var root in roots)
                foreach (var cd in CacheDirs)
                    foreach (var f in FileScan.List(Path.Combine(root, cd), true))
                    {
                        try
                        {
                            if (hours > 0 && f.LastWriteTime < since) continue;
                            if (hours < 0 && f.LastWriteTime >= since) continue;   // se conservan las últimas |hours| horas
                            if (seen.Add(f.FullName)) res.Add(new FileEntry(f.FullName, f.Length));
                        }
                        catch { }
                    }
            return res;
        }

        static string CookiesDb(string profile, bool firefox)
        {
            if (firefox) return Path.Combine(profile, "cookies.sqlite");
            string n = Path.Combine(profile, @"Network\Cookies");
            return File.Exists(n) ? n : Path.Combine(profile, "Cookies");
        }

        // ---- Cookies de seguimiento ----

        /// <summary>
        /// Dominios de publicidad y analítica conocidos. Sus cookies sirven para seguirte entre webs;
        /// borrarlas no cierra ninguna sesión.
        /// </summary>
        static readonly string[] Trackers =
        {
            "doubleclick.net", "googlesyndication.com", "googleadservices.com", "google-analytics.com", "googletagmanager.com",
            "googletagservices.com", "2mdn.net", "adnxs.com", "adsrvr.org", "criteo.com", "criteo.net",
            "scorecardresearch.com", "quantserve.com", "quantcount.com", "taboola.com", "outbrain.com", "rubiconproject.com",
            "pubmatic.com", "openx.net", "casalemedia.com", "indexww.com", "demdex.net", "everesttech.net", "omtrdc.net", "2o7.net",
            "bluekai.com", "krxd.net", "mathtag.com", "rlcdn.com", "bidswitch.net", "3lift.com", "sharethrough.com",
            "smartadserver.com", "yieldmo.com", "adform.net", "amazon-adsystem.com", "ads-twitter.com", "analytics.twitter.com",
            "hotjar.com", "mixpanel.com", "segment.io", "addthis.com", "sharethis.com", "media.net", "contextweb.com",
            "spotxchange.com", "teads.tv", "zemanta.com", "tapad.com", "agkn.com", "crwdcntrl.net", "exelator.com", "eyeota.net",
            "lijit.com", "sovrn.com", "gumgum.com", "advertising.com", "adsymptotic.com", "doubleverify.com", "adsafeprotected.com",
            "moatads.com", "chartbeat.com", "chartbeat.net", "imrworldwide.com", "clicktale.net", "mouseflow.com", "inspectlet.com",
            "adfox.ru", "adroll.com", "steelhousemedia.com", "liadm.com", "id5-sync.com", "pippio.com", "bounceexchange.com",
            "ml314.com", "w55c.net", "simpli.fi", "dotomi.com", "emxdgt.com", "33across.com", "unrulymedia.com", "smaato.net",
            "serving-sys.com", "yieldlab.net", "adition.com", "turn.com", "rfihub.com", "bat.bing.com", "clarity.ms",
            "ct.pinterest.com", "analytics.tiktok.com", "tr.snapchat.com", "adcolony.com", "applovin.com",
            "branch.io", "appsflyer.com", "adjust.com", "kochava.com", "nr-data.net", "optimizely.com",
            "crazyegg.com", "statcounter.com", "histats.com", "mc.yandex.ru", "tremorhub.com", "springserve.com"
        };

        public static string TrackerCond(string col)
        {
            return "(" + string.Join(" OR ", Trackers.Select(d => col + "='" + d + "' OR " + col + "='." + d + "' OR " + col + " LIKE '%." + d + "'")) + ")";
        }

        /// <summary>
        /// Antes había un único elemento «cookies». Ahora se divide en «Cookies de seguimiento» y
        /// «Otras cookies»: quien tenía marcadas las cookies conserva ambas marcadas (una sola vez).
        /// </summary>
        public static void MigrateSettings()
        {
            if (Settings.Has("migr.cookiesSeguimiento")) return;
            foreach (var key in new[] { "browser.personalizado", "auto.elementos" })
            {
                if (!Settings.Has(key)) continue;
                var l = Settings.GetList(key);
                var add = l.Where(x => x.EndsWith(":cookies")).Select(x => x.Substring(0, x.Length - 8) + ":trackcookies").Where(x => !l.Contains(x)).ToList();
                if (add.Count > 0) { l.AddRange(add); Settings.PutList(key, l); }
            }
            Settings.Put("migr.cookiesSeguimiento", "1");
        }

        // ---- Intervalo de tiempo ----

        public static readonly int[] Ranges = { 0, 1, 24, 168, 672 };
        public static readonly string[] RangeNames = { "Todo", "Última hora", "Últimas 24 horas", "Últimos 7 días", "Últimas 4 semanas" };
        public static int Range
        {
            get { int h; return int.TryParse(Settings.Get("browser.intervalo", "0"), out h) && Ranges.Contains(h) ? h : 0; }
        }

        // hours > 0: solo lo de las últimas N horas; hours < 0: todo salvo lo de las últimas |N| horas (limpieza automática).
        static DateTime Since(int hours) { return DateTime.UtcNow.AddHours(-Math.Abs(hours)); }
        static string Cmp(int hours) { return hours > 0 ? " >= " : " < "; }
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        /// <summary>Chromium guarda las fechas en microsegundos desde 1601 (formato WebKit).</summary>
        static string ChromeAfter(string col, int hours)
        {
            if (hours == 0) return "1=1";
            return col + Cmp(hours) + ((Since(hours) - new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc)).Ticks / 10);
        }
        static string UnixMicroAfter(string col, int hours) { return hours == 0 ? "1=1" : col + Cmp(hours) + ((Since(hours) - Epoch).Ticks / 10); }
        static string UnixSecAfter(string col, int hours) { return hours == 0 ? "1=1" : col + Cmp(hours) + (long)(Since(hours) - Epoch).TotalSeconds; }

        // ---- Lista de cookies permitidas ----

        public static string NormalizeDomain(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().ToLowerInvariant();
            s = Regex.Replace(s, @"^[a-z]+://", "");
            int i = s.IndexOfAny(new[] { '/', ':', '?', '#' });
            if (i >= 0) s = s.Substring(0, i);
            s = s.TrimStart('.').TrimEnd('.');
            if (s.StartsWith("www.")) s = s.Substring(4);
            // "google.com" = ese dominio y subdominios; "amazon" (formato de AVG) = cualquier dominio con ese nombre
            return Regex.IsMatch(s, @"^[a-z0-9-]+(\.[a-z0-9-]+)*$") ? s : null;
        }

        /// <summary>Lista de cookies permitidas. La primera vez importa la de AVG TuneUp si existe.</summary>
        public static List<string> Whitelist()
        {
            // Copia de seguridad legible de la lista original de AVG (sobrevive a su desinstalación)
            try
            {
                string bak = Path.Combine(AppPaths.DataDir, "cookies-permitidas-AVG.txt");
                if (!File.Exists(bak))
                {
                    var orig = ReadAvgWhitelist();
                    if (orig.Count > 0)
                        File.WriteAllLines(bak, new[] { "# Lista de cookies permitidas copiada de AVG TuneUp el " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") }.Concat(orig).ToArray());
                }
            }
            catch (Exception ex) { Log.Write("No se pudo guardar la copia de la lista de AVG: " + ex.Message); }

            if (!Settings.Has(WhitelistKey))
            {
                var avg = ReadAvgWhitelist();
                Settings.PutList(WhitelistKey, avg);
                if (avg.Count > 0) Log.Write("Importada la lista de cookies permitidas de AVG TuneUp: " + string.Join(", ", avg));
            }
            return Settings.GetList(WhitelistKey);
        }

        /// <summary>Lee la lista de AVG TuneUp ([BrowserDataCleanup] WhiteList=base64 "a;b;c").</summary>
        public static List<string> ReadAvgWhitelist()
        {
            var res = new List<string>();
            try
            {
                string f = Path.Combine(AppPaths.ProgramData, @"AVG\TuneUp\usercfg.ini");
                if (!File.Exists(f)) return res;
                bool inSection = false;
                foreach (var raw in File.ReadAllLines(f))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("[")) { inSection = line.Equals("[BrowserDataCleanup]", StringComparison.OrdinalIgnoreCase); continue; }
                    if (!inSection || !line.StartsWith("WhiteList=", StringComparison.OrdinalIgnoreCase)) continue;
                    string txt = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(10)));
                    foreach (var part in txt.Split(new[] { ';', ',', '|' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string d = NormalizeDomain(part);
                        if (d != null && !res.Contains(d)) res.Add(d);
                    }
                }
            }
            catch (Exception ex) { Log.Write("No se pudo leer la lista de AVG: " + ex.Message); }
            return res;
        }

        public static string NotWhitelisted(string col, List<string> wl)
        {
            var parts = wl.Select(NormalizeDomain).Where(x => x != null).Distinct()
                .Select(d => d.Contains(".")
                    ? col + "='" + d + "' OR " + col + "='." + d + "' OR " + col + " LIKE '%." + d + "'"
                    : col + " LIKE '" + d + ".%' OR " + col + " LIKE '%." + d + ".%'").ToList();
            return parts.Count == 0 ? "1=1" : "NOT (" + string.Join(" OR ", parts) + ")";
        }

        /// <summary>Cuenta filas leyendo una copia. Devuelve -1 si el navegador abierto la tiene bloqueada.</summary>
        static long CountRows(string db, string sql)
        {
            if (!File.Exists(db)) return 0;
            string tmp = Path.Combine(Path.GetTempPath(), "afinador_" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                FileScan.CopyShared(db, tmp);
                if (File.Exists(db + "-wal")) FileScan.CopyShared(db + "-wal", tmp + "-wal");
                using (var s = new SqliteDb(tmp, true)) return Math.Max(0, s.Scalar(sql));
            }
            catch (Exception ex) { Log.Write("No se pudo leer " + db + ": " + ex.Message); return -1; }
            finally
            {
                foreach (var f in new[] { tmp, tmp + "-wal", tmp + "-shm", tmp + "-journal" }) FileScan.TryDelete(f);
            }
        }

        // ---- Análisis ----

        /// <param name="hours">Intervalo de tiempo: 0 = todo; positivo = solo lo de las últimas N horas; negativo = todo salvo lo de las últimas |N| horas.</param>
        public static List<BrowserModel> Scan(List<string> whitelist, int hours = 0)
        {
            var list = new List<BrowserModel>();
            foreach (var d in Defs())
            {
                try
                {
                    if (!Directory.Exists(d.DataPath)) continue;
                    var profiles = Profiles(d);
                    if (profiles.Count == 0) continue;
                    var m = new BrowserModel
                    {
                        Key = d.Key, Name = d.Name, ProcessName = d.Proc, IsFirefox = d.Firefox, DataPath = d.DataPath,
                        Profiles = profiles, IconPath = d.Exes.FirstOrDefault(File.Exists), RangeHours = hours
                    };

                    var files = CacheFiles(d, profiles, hours);
                    var cache = new BrowserItem { Kind = "cache", Name = "Caché", Enabled = true, Files = files, Size = files.Sum(f => f.Size), Count = files.Count };
                    cache.Text = Fmt.Size(cache.Size) + " · " + Fmt.Num(cache.Count) + " archivos (páginas, imágenes y scripts guardados)";
                    m.Add(cache);

                    const string formText = " entradas de autocompletar (no se tocan contraseñas, direcciones ni tarjetas)";
                    if (d.Firefox)
                    {
                        string ck = NotWhitelisted("host", whitelist) + " AND " + UnixMicroAfter("creationTime", hours);
                        m.Add(Rows("trackcookies", "Cookies de seguimiento", " cookies de publicidad y analítica (no cierran sesiones)",
                            profiles.Select(p => CountRows(CookiesDb(p, true), "SELECT COUNT(*) FROM moz_cookies WHERE " + TrackerCond("host") + " AND " + ck))));
                        m.Add(Rows("cookies", "Otras cookies", " cookies (se conservan las permitidas; en el resto se cerrará la sesión)",
                            profiles.Select(p => CountRows(CookiesDb(p, true), "SELECT COUNT(*) FROM moz_cookies WHERE NOT " + TrackerCond("host") + " AND " + ck))));
                        m.Add(Rows("formdata", "Datos de formularios", formText,
                            profiles.Select(p => CountRows(Path.Combine(p, "formhistory.sqlite"), "SELECT COUNT(*) FROM moz_formhistory WHERE " + UnixMicroAfter("lastUsed", hours)))));
                        m.Add(new BrowserItem { Kind = "history", Name = "Historial", Enabled = false, Text = "No disponible en Firefox: comparte archivo con los marcadores. Bórralo desde el propio Firefox." });
                    }
                    else
                    {
                        m.Add(Rows("history", "Historial de navegación", " direcciones visitadas",
                            profiles.Select(p => CountRows(Path.Combine(p, "History"), "SELECT COUNT(*) FROM urls WHERE " + ChromeAfter("last_visit_time", hours)))));
                        m.Add(Rows("downloads", "Historial de descargas", " descargas en la lista (los archivos descargados no se borran)",
                            profiles.Select(p => CountRows(Path.Combine(p, "History"), "SELECT COUNT(*) FROM downloads WHERE " + ChromeAfter("start_time", hours)))));
                        string ck = NotWhitelisted("host_key", whitelist) + " AND " + ChromeAfter("creation_utc", hours);
                        m.Add(Rows("trackcookies", "Cookies de seguimiento", " cookies de publicidad y analítica (no cierran sesiones)",
                            profiles.Select(p => CountRows(CookiesDb(p, false), "SELECT COUNT(*) FROM cookies WHERE " + TrackerCond("host_key") + " AND " + ck))));
                        m.Add(Rows("cookies", "Otras cookies", " cookies (se conservan las permitidas; en el resto se cerrará la sesión)",
                            profiles.Select(p => CountRows(CookiesDb(p, false), "SELECT COUNT(*) FROM cookies WHERE NOT " + TrackerCond("host_key") + " AND " + ck))));
                        m.Add(Rows("formdata", "Datos de formularios", formText,
                            profiles.Select(p => CountRows(Path.Combine(p, "Web Data"), "SELECT COUNT(*) FROM autofill WHERE " + UnixSecAfter("date_last_used", hours)))));
                    }
                    m.Running = Proc.IsRunning(d.Proc);
                    m.Summary = Fmt.Size(m.TotalSize) + " y " + Fmt.Num(m.TotalCount) + " elementos";
                    list.Add(m);
                }
                catch (Exception ex) { Log.Write("Navegador " + d.Name + ": " + ex.Message); }
            }
            return list;
        }

        static BrowserItem Rows(string kind, string name, string suffix, IEnumerable<long> counts)
        {
            var l = counts.ToList();
            var i = new BrowserItem { Kind = kind, Name = name, Enabled = true };
            if (l.Any(c => c < 0))
            {
                i.Unknown = true;
                i.Count = (int)l.Where(c => c > 0).Sum();
                i.Text = "No se puede contar con el navegador abierto; se limpiará al cerrarlo.";
            }
            else
            {
                i.Count = (int)l.Sum();
                i.Text = Fmt.Num(i.Count) + suffix;
            }
            return i;
        }

        // ---- Limpieza ----

        public static bool Close(string proc)
        {
            foreach (var p in Process.GetProcessesByName(proc)) { try { p.CloseMainWindow(); } catch { } p.Dispose(); }
            for (int i = 0; i < 30; i++)
            {
                Thread.Sleep(200);
                if (!Proc.IsRunning(proc)) return true;
            }
            foreach (var p in Process.GetProcessesByName(proc)) { try { p.Kill(); } catch { } p.Dispose(); }
            Thread.Sleep(1000);
            return !Proc.IsRunning(proc);
        }

        public static CleanTotals Clean(BrowserModel m, List<string> whitelist)
        {
            var t = new CleanTotals();
            int h = m.RangeHours;
            foreach (var item in m.Items.Where(i => i.Enabled && i.Checked).ToList())
            {
                switch (item.Kind)
                {
                    case "cache":
                        foreach (var f in item.Files)
                        {
                            FileScan.TryDelete(f.Path);
                            if (!File.Exists(f.Path)) { t.Freed += f.Size; t.Ok++; } else t.Failed++;
                        }
                        break;
                    case "history":
                        foreach (var p in m.Profiles)
                        {
                            if (h == 0)
                            {
                                if (Sql(Path.Combine(p, "History"), t, "DELETE FROM visits", "DELETE FROM urls", "DELETE FROM keyword_search_terms",
                                    "DELETE FROM segment_usage", "DELETE FROM segments", "DELETE FROM visit_source", "DELETE FROM clusters",
                                    "DELETE FROM clusters_and_visits", "DELETE FROM context_annotations", "DELETE FROM content_annotations"))
                                    foreach (var x in HistoryExtraFiles) FileScan.TryDelete(Path.Combine(p, x));
                            }
                            else
                            {
                                // Solo el intervalo elegido: visitas recientes y las direcciones que se quedan sin visitas
                                Sql(Path.Combine(p, "History"), t,
                                    "DELETE FROM visit_source WHERE id IN (SELECT id FROM visits WHERE " + ChromeAfter("visit_time", h) + ")",
                                    "DELETE FROM visits WHERE " + ChromeAfter("visit_time", h),
                                    "DELETE FROM urls WHERE " + ChromeAfter("last_visit_time", h) + " AND id NOT IN (SELECT url FROM visits)",
                                    "DELETE FROM keyword_search_terms WHERE url_id NOT IN (SELECT id FROM urls)",
                                    "DELETE FROM segment_usage WHERE " + ChromeAfter("time_slot", h));
                            }
                        }
                        t.Ok += item.Count;
                        break;
                    case "downloads":
                        foreach (var p in m.Profiles)
                            Sql(Path.Combine(p, "History"), t,
                                "DELETE FROM downloads WHERE " + ChromeAfter("start_time", h),
                                "DELETE FROM downloads_url_chains WHERE id NOT IN (SELECT id FROM downloads)",
                                "DELETE FROM downloads_slices WHERE download_id NOT IN (SELECT id FROM downloads)");
                        t.Ok += item.Count;
                        break;
                    case "trackcookies":
                    case "cookies":
                        {
                            string not = item.Kind == "cookies" ? "NOT " : "";
                            foreach (var p in m.Profiles)
                                Sql(CookiesDb(p, m.IsFirefox), t, m.IsFirefox
                                    ? "DELETE FROM moz_cookies WHERE " + not + TrackerCond("host") + " AND " + NotWhitelisted("host", whitelist) + " AND " + UnixMicroAfter("creationTime", h)
                                    : "DELETE FROM cookies WHERE " + not + TrackerCond("host_key") + " AND " + NotWhitelisted("host_key", whitelist) + " AND " + ChromeAfter("creation_utc", h));
                            t.Ok += item.Count;
                        }
                        break;
                    case "formdata":
                        foreach (var p in m.Profiles)
                        {
                            if (m.IsFirefox) Sql(Path.Combine(p, "formhistory.sqlite"), t, "DELETE FROM moz_formhistory WHERE " + UnixMicroAfter("lastUsed", h));
                            else Sql(Path.Combine(p, "Web Data"), t, "DELETE FROM autofill WHERE " + UnixSecAfter("date_last_used", h));
                        }
                        t.Ok += item.Count;
                        break;
                }
            }
            Log.Write("Navegador " + m.Name + ": liberados " + Fmt.Size(t.Freed) + ", " + t.Ok + " elementos, " + t.Failed + " fallos");
            return t;
        }

        static bool Sql(string db, CleanTotals t, params string[] statements)
        {
            if (!File.Exists(db)) return true;
            try
            {
                using (var s = new SqliteDb(db, false))
                {
                    foreach (var st in statements) s.TryExec(st); // algunas tablas no existen en todas las versiones
                    s.TryExec("VACUUM");
                }
                return true;
            }
            catch (Exception ex)
            {
                t.Failed++;
                Log.Write("SQLite " + db + ": " + ex.Message);
                return false;
            }
        }
    }
}
